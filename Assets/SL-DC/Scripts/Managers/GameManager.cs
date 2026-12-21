using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

public class GameManager : MonoBehaviour
{
    [Header("References")]
    [SerializeField] internal SocketIOManager socketManager;
    [SerializeField] internal UIManager uiManager;
    [SerializeField] private PopupManager popupManager;
    [SerializeField] private SlotView slotView;
    [SerializeField] private VampireSecretBonusController bonusController;

    internal GameConfig gameConfig;
    internal PlayerData playerData;
    internal SpinResult lastResult;
    internal InitData InitialServerData { get; private set; }
    internal ServerInitState InitialServerState => InitialServerData?.state;
    internal ServerInitState CurrentServerState { get; private set; }

    internal GameState currentState;
    internal SpinSpeed currentSpinSpeed;

    internal int currentBetIndex;
    internal double currentBetAmount;

    internal bool isAutoPlaying;
    internal int autoPlayTotalRounds;
    internal int autoPlayRemainingRounds;
    internal bool wasAutoPlayingBeforeFreeSpins;
    internal int savedAutoPlayRemainingRounds;
    internal int savedAutoPlayTotalRounds;

    internal bool isInFreeSpins;
    internal int freeSpinsRemaining;
    internal int freeSpinsUsed;
    internal bool waitingForFreeSpinStart;
    internal double CurrentFreeSpinWin => totalFreeSpinWin;
    internal ServerFreeGamesState CurrentFreeGamesState { get; private set; }
    internal double SpinResultBalance => pendingFreeGamesBalance ?? playerData.balance;
    internal double? BalanceSyncBeforeSpinResult { get; private set; }
    private double? pendingFreeGamesBalance;
    private bool isFreeSpinPresentationPending;
    private ServerBonusState pendingBonus;
    private double? pendingBonusBalance;
    internal bool AreBonusControlsLocked { get; private set; }
    internal bool AreFreeSpinControlsLocked =>
        isInFreeSpins ||
        waitingForFreeSpinStart ||
        isFreeSpinPresentationPending ||
        lastResult?.freeSpinData?.isTriggered == true ||
        (lastResult?.isFreeSpinActive == true && lastResult.serverSpinsRemaining > 0);

    private int totalFreeSpinsAwarded;
    private double totalFreeSpinWin;

    private List<int> wildSpinsRemaining;
    private bool allowWildContinuation;
    private Coroutine wildContinuation;
    internal bool AreWildSpinControlsLocked =>
        allowWildContinuation && wildSpinsRemaining?.Exists(count => count > 0) == true;

    internal bool isInitialized;
    internal bool initializationFailed;

    private Coroutine spinCoroutine;
    private bool stopRequested;

    #region Initialization

    private void Start()
    {
        currentState = GameState.Initializing;
        currentSpinSpeed = SpinSpeed.Normal;
        waitingForFreeSpinStart = false;
        isInitialized = false;
        initializationFailed = false;
    }

    internal void OnInitDataReceived(GameConfig config, PlayerData player, InitData initData)
    {
        gameConfig = config;
        if (slotView != null && !slotView.Configure(config))
            throw new System.InvalidOperationException("The slot scene does not match the server game configuration.");
        BalanceSyncBeforeSpinResult = null;
        pendingBonusBalance = null;
        if (pendingFreeGamesBalance.HasValue)
        {
            pendingFreeGamesBalance = player.balance;
            player.balance = playerData.balance;
        }
        playerData = player;
        InitialServerData = initData;
        CurrentServerState = initData.state;
        CancelWildContinuation();
        wildSpinsRemaining = CurrentServerState?.wildReelSpins;
        slotView?.ShowPendingWildSpins(wildSpinsRemaining);
        if (AreBonusControlsLocked)
        {
            bonusController?.CancelPresentation();
            pendingBonus = null;
            lastResult = null;
        }
        AreBonusControlsLocked = HasActiveBonus(CurrentServerState?.bonus);
        slotView?.SyncBatSockets(CurrentServerState?.batSockets);
        currentBetIndex = playerData.currentBetIndex;
        UpdateBetAmount();

        initializationFailed = false;
        currentState = GameState.Idle;

        uiManager.OnGameInitialized();
        if (AreBonusControlsLocked)
        {
            uiManager.LockForBonusPresentation();
            popupManager?.ShowDisconnectionPopup("The server reports an unfinished bonus. Please restart the game.");
        }

        isInitialized = true;
    }

    #endregion

    #region Bet Management

    internal void IncreaseBet()
    {
        if (currentState != GameState.Idle || isAutoPlaying || AreFreeSpinControlsLocked ||
            AreBonusControlsLocked || AreWildSpinControlsLocked) return;
        if (gameConfig == null || gameConfig.availableBets == null || gameConfig.availableBets.Count == 0) return;

        int maxIndex = gameConfig.availableBets.Count - 1;
        int nextIndex = currentBetIndex + 1;
        if (nextIndex > maxIndex)
        {
            nextIndex = 0;
        }

        if (nextIndex == maxIndex)
        {
            AudioManager.Instance?.PlayMaxBetReached();
        }
        else
        {
            AudioManager.Instance?.PlayBetPlusMinus();
        }

        SetBetIndex(nextIndex);
    }

    internal void DecreaseBet()
    {
        if (currentState != GameState.Idle || isAutoPlaying || AreFreeSpinControlsLocked ||
            AreBonusControlsLocked || AreWildSpinControlsLocked) return;
        if (gameConfig == null || gameConfig.availableBets == null || gameConfig.availableBets.Count == 0) return;

        int maxIndex = gameConfig.availableBets.Count - 1;
        int nextIndex = currentBetIndex - 1;
        if (nextIndex < 0)
        {
            nextIndex = maxIndex;
        }

        if (nextIndex == maxIndex)
        {
            AudioManager.Instance?.PlayMaxBetReached();
        }
        else
        {
            AudioManager.Instance?.PlayBetPlusMinus();
        }

        SetBetIndex(nextIndex);
    }

    internal void SetBetIndex(int index)
    {
        if (AreFreeSpinControlsLocked || AreBonusControlsLocked || AreWildSpinControlsLocked) return;

        currentBetIndex = index;
        UpdateBetAmount();
        uiManager.UpdateBetDisplay();
        if (slotView != null) slotView.OnBetChanged();
    }

    private void UpdateBetAmount()
    {
        currentBetAmount = gameConfig.availableBets[currentBetIndex];
    }

    #endregion

    #region Spin Control
    
    internal void RequestSpin(bool isWildContinuation = false)
    {
        if (waitingForFreeSpinStart || AreBonusControlsLocked) return;
        if (AreFreeSpinControlsLocked && !isInFreeSpins) return;
        if (AreWildSpinControlsLocked && !isInFreeSpins && !isWildContinuation) return;

        if (currentState != GameState.Idle) return;
        if (!socketManager.isConnected) return;

        double totalPay = GetTotalPay();
        if (!isInFreeSpins && playerData.balance < totalPay)
        {
            if (popupManager != null)
            {
                popupManager.ShowInsufficientFundsError();
            }
            return;
        }

        StartSpin(totalPay);
    }

    internal void RequestStop()
    {
        if (AreWildSpinControlsLocked) return;

        if (currentState == GameState.Spinning || currentState == GameState.Stopping)
        {
            if (isAutoPlaying)
            {
                StopAutoPlay();
            }
            else if (!isInFreeSpins)
            {
                stopRequested = true;
                slotView?.RequestManualStop();
                uiManager.DisableSpinButtonDuringStop();
            }
        }
    }

    private void StartSpin(double spinTotalPay)
    {
        if (lastResult != null)
        {
            ProcessSpinResult();
        }

        lastResult = null;
        BalanceSyncBeforeSpinResult = null;
        currentState = GameState.Spinning;
        stopRequested = false;

        // Deduct total pay from balance on spin start (except in free spins)
        if (!isInFreeSpins)
        {
            // Capture how the paid round started, even if autoplay is stopped during it.
            allowWildContinuation = !isAutoPlaying;
            playerData.balance -= spinTotalPay;
            if (playerData.balance < 0) playerData.balance = 0;
        }

        uiManager.OnSpinStarted();

        if (slotView != null)
        {
            slotView.StartSpin(wildSpinsRemaining);
        }

        socketManager.SendSpinRequest(currentBetIndex, isInFreeSpins);

        if (spinCoroutine != null)
            StopCoroutine(spinCoroutine);
        spinCoroutine = StartCoroutine(SpinRoutine(spinTotalPay));
    }

    private IEnumerator SpinRoutine(double spinTotalPay)
    {
        while (lastResult == null)
        {
            yield return null;
        }

        currentState = GameState.Stopping;

        if (slotView != null && lastResult.resultMatrix != null)
        {
            bool reelsStopped = false;
            System.Action onReelsStopped = () => reelsStopped = true;
            slotView.SetTwinReelsForResult(lastResult.serverPayload?.twinReels);
            slotView.SetSpinResult(lastResult);
            if (stopRequested)
            {
                slotView.StopSpinTogether(lastResult.resultMatrix, onReelsStopped);
            }
            else if (currentSpinSpeed == SpinSpeed.QuickSpin)
            {
                slotView.QuickStop(lastResult.resultMatrix, onReelsStopped);
            }
            else
            {
                slotView.StopSpin(lastResult.resultMatrix, onReelsStopped);
            }

            if (!reelsStopped)
                yield return new WaitUntil(() => reelsStopped);
            yield return slotView.WaitForWildReveal();
            yield return slotView.PlayWildReelExpiry();
        }

        yield return OnReelsStoppedComplete(spinTotalPay);
    }

    private bool HasFreeGamesTrigger => lastResult?.freeSpinData?.isTriggered == true;

    private IEnumerator OnReelsStoppedComplete(double spinTotalPay)
    {
        if (lastResult != null && !pendingFreeGamesBalance.HasValue)
        {
            playerData = new PlayerData
            {
                balance = lastResult.playerData != null ? lastResult.playerData.balance : playerData.balance,
                currentBetIndex = lastResult.playerData != null ? lastResult.playerData.currentBetIndex : currentBetIndex
            };
        }

        uiManager.OnSpinStopping(lastResult);

        double spinWinAmount = lastResult?.winAmount ?? 0d;
        double bigWinThreshold = spinTotalPay * 5d;

        // Allow for floating-point rounding at exactly five times the wager.
        if (!AreBonusControlsLocked &&
            spinWinAmount > 0d && !double.IsInfinity(spinWinAmount) &&
            spinWinAmount >= bigWinThreshold - bigWinThreshold * 1e-15d)
        {
            currentState = GameState.ShowingWin;
            uiManager.SetSpinStopButtonStates(isSpinningState: false, isInteractable: true);
            yield return uiManager.PlayBigWin(spinWinAmount);
        }

        spinCoroutine = null;

        if (!HasFreeGamesTrigger && !AreBonusControlsLocked &&
            lastResult != null && lastResult.winAmount > 0 &&
            lastResult.winLines != null && lastResult.winLines.Count > 0)
        {
            currentState = GameState.ShowingWin;
            uiManager.OnSpinCompleted(lastResult);
            AudioManager.Instance?.PlayNormalWin();

            if (slotView != null)
            {
                slotView.ShowWinLineAnimation(lastResult.winLines, OnWinAnimationComplete);
            }
            else
            {
                OnWinAnimationComplete();
            }
        }
        else
        {
            currentState = GameState.Idle;
            OnWinAnimationComplete();
        }
    }

    private void OnWinAnimationComplete()
    {
        if (currentState == GameState.ShowingWin)
            currentState = GameState.Idle;

        uiManager.EnableControlsAfterWinAnimation();
        StartCoroutine(ProcessSpecialFeaturesAfterWin());
    }

    private IEnumerator ProcessSpecialFeaturesAfterWin()
    {
        SpinResult completedResult = lastResult;
        // Wait for an active feature presentation before continuing.
        while (uiManager.IsSpecialWinActive)
        {
            yield return null;
        }

        if (completedResult == null || lastResult != completedResult || !socketManager.isConnected)
            yield break;

        if (AreBonusControlsLocked)
        {
            var triggeringResult = lastResult;
            AudioManager.Instance?.PlayBonusBg();
            AudioManager.Instance?.PlayBonusHit();
            if (slotView != null)
            {
                yield return slotView.PlayBonusTrigger(triggeringResult?.serverPayload?.bonus?.positions,
                    () => socketManager.isConnected && lastResult == triggeringResult);
            }

            if (!socketManager.isConnected || lastResult != triggeringResult)
            {
                AudioManager.Instance?.StopBonusHit();
                AudioManager.Instance?.StopBonusBg();
                yield break;
            }

            if (bonusController == null || !bonusController.Open(pendingBonus, triggeringResult?.winAmount ?? 0d, CompleteBonus))
            {
                AudioManager.Instance?.StopBonusHit();
                AudioManager.Instance?.StopBonusBg();
                popupManager?.ShowDisconnectionPopup("The bonus could not open. Please restart the game.");
            }

            yield break;
        }

        if (HasFreeGamesTrigger)
        {
            yield return StartCoroutine(DelayScatterTriggerResult());
            yield break;
        }

        ResumeAfterSpecialFeature();
    }

    private void ResumeAfterSpecialFeature()
    {
        if (isAutoPlaying || isInFreeSpins)
        {
            StartCoroutine(DelayBeforeNextRound());
        }
        else
        {
            ProcessSpinResult();
        }
    }

    private IEnumerator DelayScatterTriggerResult()
    {
        SpinResult triggeringResult = lastResult;
        slotView?.AnimateAllScatters(2);

        yield return new WaitForSeconds(2f);
        if (lastResult == triggeringResult)
            ProcessSpinResult();
    }

    private IEnumerator DelayBeforeNextRound()
    {
        SpinResult completedResult = lastResult;
        float delayTime = currentSpinSpeed == SpinSpeed.QuickSpin ? 0.3f : 0.5f;
        yield return new WaitForSeconds(delayTime);

        // Keep feature presentations in control of when the next round can start.
        while (uiManager.IsSpecialWinActive)
        {
            yield return null;
        }

        if (lastResult == completedResult)
            ProcessSpinResult();
    }

    internal void OnSpinResultReceived(SpinResult result)
    {
        BalanceSyncBeforeSpinResult = null;
        lastResult = result;
        wildSpinsRemaining = result?.wildReelSpins;
        if (result?.serverState != null) CurrentServerState = result.serverState;
        CurrentFreeGamesState = result?.freeGames;

        var bonusSnapshot = result?.serverPayload?.bonusState;
        if (result?.serverPayload?.bonusActive == true || HasActiveBonus(bonusSnapshot))
        {
            pendingBonusBalance = null;
            AreBonusControlsLocked = true;
            uiManager?.LockForBonusPresentation();
            try
            {
                pendingBonus = bonusSnapshot?.Type == JTokenType.Object
                    ? bonusSnapshot.ToObject<ServerBonusState>()
                    : null;
            }
            catch (JsonException e)
            {
                Debug.LogWarning($"[Bonus] Invalid starting state: {e.Message}");
            }
        }

        if (result?.playerData != null &&
            (pendingFreeGamesBalance.HasValue || isInFreeSpins ||
             result.freeSpinData?.isTriggered == true ||
             (result.isFreeSpinActive && result.serverSpinsRemaining > 0)))
        {
            pendingFreeGamesBalance = result.playerData.balance;
        }

        if (result?.freeSpinData != null && result.freeSpinData.isTriggered)
        {
            uiManager?.DisableSpinButtonInteraction();
        }

        if (isInFreeSpins)
        {
            ApplyFreeGamesState(result);
        }
    }

    private static bool HasActiveBonus(JToken snapshot)
    {
        return snapshot is JObject state && state["active"]?.Type == JTokenType.Boolean &&
            state.Value<bool>("active");
    }

    internal void OnBonusResultReceived(ServerBonusPickResult pick, double? balance)
    {
        if (!AreBonusControlsLocked || bonusController == null || !bonusController.TryApplyPick(pick))
            return;

        if (balance is double confirmedBalance && IsValidBonusBalance(confirmedBalance))
            pendingBonusBalance = confirmedBalance;
        else if (pick.isOver)
            pendingBonusBalance = null;
    }

    private static bool IsValidBonusBalance(double balance)
    {
        return !double.IsNaN(balance) && !double.IsInfinity(balance) && balance >= 0;
    }

    internal void OnUnconfirmedBonusPick()
    {
        if (AreBonusControlsLocked)
            bonusController?.HandleUnconfirmedPick();
    }

    private void CompleteBonus()
    {
        if (!AreBonusControlsLocked)
            return;

        if (pendingBonusBalance is not double confirmedBalance)
        {
            popupManager?.ShowDisconnectionPopup("The bonus balance could not be confirmed. Please restart the game.");
            return;
        }

        pendingBonusBalance = null;
        pendingBonus = null;
        AreBonusControlsLocked = false;
        ApplyBalanceSync(confirmedBalance);

        if (lastResult?.playerData != null)
            lastResult.playerData.balance = SpinResultBalance;

        if (CurrentServerState != null)
            CurrentServerState.bonus = null;

        StartCoroutine(ProcessSpecialFeaturesAfterWin());
    }

    private void ApplyFreeGamesState(SpinResult result)
    {
        ServerFreeGamesState state = result.freeGames;

        if (state != null)
        {
            int previousTotal = totalFreeSpinsAwarded;
            totalFreeSpinsAwarded = Mathf.Max(0, state.totalSpins);

            if (state.retriggered && result.freeSpinData != null)
            {
                result.freeSpinData.spinsAwarded =
                    Mathf.Max(0, totalFreeSpinsAwarded - previousTotal);
            }

            totalFreeSpinWin = System.Math.Max(0, state.featureWin ?? state.totalWinCash
                ?? (totalFreeSpinWin + result.winAmount));
        }
        else
        {
            if (result.freeSpinData?.isTriggered == true)
            {
                if (result.serverPayload?.isFreeSpin == true)
                    result.freeSpinData.spinsAwarded = Mathf.Max(0, result.serverSpinsRemaining - freeSpinsRemaining + 1);
                totalFreeSpinsAwarded += Mathf.Max(0, result.freeSpinData.spinsAwarded);
            }

            totalFreeSpinWin = result.totalFreeSpinsWin ?? (totalFreeSpinWin + result.winAmount);
        }

        freeSpinsRemaining = result.serverSpinsRemaining;
        freeSpinsUsed = Mathf.Max(0, totalFreeSpinsAwarded - freeSpinsRemaining);

        bool isRetrigger = result.freeSpinData?.isTriggered == true
            && result.freeSpinData.spinsAwarded > 0;

        // Keep the old counter visible during an extra-games announcement.
        if (!isRetrigger)
        {
            uiManager.UpdateFreeSpinCount(freeSpinsUsed, totalFreeSpinsAwarded);
        }
    }

    private void ProcessSpinResult()
    {
        if (lastResult == null) return;

        if (!pendingFreeGamesBalance.HasValue && lastResult.playerData != null)
            playerData = lastResult.playerData;

        uiManager.OnSpinCompleted(lastResult);

        bool isFreeSpinRetrigger =
            isInFreeSpins &&
            lastResult.freeSpinData != null &&
            lastResult.freeSpinData.isTriggered &&
            lastResult.freeSpinData.spinsAwarded > 0;
        int retriggeredSpins = isFreeSpinRetrigger
            ? lastResult.freeSpinData.spinsAwarded
            : 0;

        int serverSpinsRemaining = lastResult.serverSpinsRemaining;
        if (isInFreeSpins && freeSpinsRemaining != serverSpinsRemaining)
        {
            freeSpinsRemaining = serverSpinsRemaining;
        }

        bool hasActiveServerSession = lastResult.isFreeSpinActive && lastResult.serverSpinsRemaining > 0;
        bool hasFreeSpinTrigger = lastResult.freeSpinData?.isTriggered == true;

        if (!isInFreeSpins && (hasActiveServerSession || hasFreeSpinTrigger))
        {
            StartFreeSpins(lastResult.freeSpinData?.spinsAwarded ?? lastResult.serverSpinsRemaining);
            lastResult = null;
            return;
        }

        if (isFreeSpinRetrigger)
        {
            // The server has already included the newly awarded games in the
            // remaining count. Pause here so Start can be shown again without
            // resetting the accumulated feature win or session state.
            waitingForFreeSpinStart = true;
            currentState = GameState.Idle;
            lastResult = null;
            uiManager.OnFreeSpinsRetriggered(retriggeredSpins);
            return;
        }

        lastResult = null;

        if (isAutoPlaying && !isInFreeSpins)
        {
            if (autoPlayTotalRounds != -1)
            {
                autoPlayRemainingRounds--;
            }

            uiManager.UpdateAutoPlayCount();

            if (autoPlayTotalRounds != -1 && autoPlayRemainingRounds <= 0)
            {
                currentState = GameState.Idle;
                StopAutoPlay();
            }
            else
            {
                // Before requesting the next spin, verify the player can still afford it.
                // If not, stop autoplay (restores all UI) then show the popup.
                double totalPay = GetTotalPay();
                if (playerData.balance < totalPay)
                {
                    currentState = GameState.Idle;
                    StopAutoPlay();
                    if (popupManager != null) popupManager.ShowInsufficientFundsError();
                }
                else
                {
                    currentState = GameState.Idle;
                    RequestSpin();
                }
            }
        }
        else if (isInFreeSpins)
        {
            if (freeSpinsRemaining <= 0)
            {
                EndFreeSpins(totalFreeSpinWin, freeSpinsUsed);
            }
            else
            {
                currentState = GameState.Idle;
                StartCoroutine(DelayBeforeNextFreeSpin());
            }
        }
        else
        {
            currentState = GameState.Idle;
            QueueWildContinuation();
        }
    }

    #endregion

    #region Spin Speed Control

    internal void SetSpinSpeed(SpinSpeed speed)
    {
        currentSpinSpeed = speed;
        slotView?.OnSpinSpeedChanged(speed);
    }

    #endregion



    #region Auto Play

    internal void StartAutoPlay(int rounds)
    {
        if (currentState != GameState.Idle || AreFreeSpinControlsLocked || AreBonusControlsLocked ||
            AreWildSpinControlsLocked) return;

        // Check balance BEFORE locking any UI — if insufficient, show popup and bail.
        double totalPay = GetTotalPay();
        if (playerData.balance < totalPay)
        {
            if (popupManager != null) popupManager.ShowInsufficientFundsError();
            return;
        }

        isAutoPlaying = true;
        autoPlayTotalRounds = rounds;
        autoPlayRemainingRounds = rounds;
        wasAutoPlayingBeforeFreeSpins = false;

        uiManager.OnAutoPlayStarted();
        RequestSpin();
    }

    internal void StopAutoPlay()
    {
        isAutoPlaying = false;
        autoPlayRemainingRounds = 0;
        wasAutoPlayingBeforeFreeSpins = false;

        uiManager.OnAutoPlayStopped();
    }

    internal bool ShouldResumeAutoPlay()
    {
        return wasAutoPlayingBeforeFreeSpins && (savedAutoPlayTotalRounds == -1 || savedAutoPlayRemainingRounds > 0);
    }

    internal void ResumeAutoPlay()
    {
        if (AreFreeSpinControlsLocked || AreBonusControlsLocked || !ShouldResumeAutoPlay()) return;

        int remaining = savedAutoPlayRemainingRounds;
        int total = savedAutoPlayTotalRounds;
        wasAutoPlayingBeforeFreeSpins = false;

        if (currentState != GameState.Idle) return;

        double totalPay = GetTotalPay();
        if (playerData.balance < totalPay)
        {
            if (popupManager != null) popupManager.ShowInsufficientFundsError();
            return;
        }

        isAutoPlaying = true;
        autoPlayTotalRounds = total;
        autoPlayRemainingRounds = remaining;

        uiManager.OnAutoPlayStarted();
        RequestSpin();
    }

    #endregion

    #region Free Spins

    private void StartFreeSpins(int spins)
    {
        isFreeSpinPresentationPending = true;
        ServerFreeGamesState state = CurrentFreeGamesState;
        bool resumeExisting = lastResult?.freeSpinData?.isTriggered != true
            && state?.active == true && !state.isCompleted;

        isInFreeSpins = true;
        freeSpinsRemaining = Mathf.Max(0, state?.spinsRemaining ?? spins);
        totalFreeSpinsAwarded = Mathf.Max(0, state?.totalSpins ?? spins);
        freeSpinsUsed = Mathf.Max(0, totalFreeSpinsAwarded - freeSpinsRemaining);
        totalFreeSpinWin = System.Math.Max(0, state?.featureWin ?? state?.totalWinCash ?? 0);
        waitingForFreeSpinStart = true;
        AudioManager.Instance?.PlayFreeSpinBg();

        int prevTotal = autoPlayTotalRounds;
        int prevRemaining = autoPlayRemainingRounds;

        if (isAutoPlaying)
        {
            StopAutoPlay();
            wasAutoPlayingBeforeFreeSpins = true;
            savedAutoPlayTotalRounds = prevTotal;
            savedAutoPlayRemainingRounds = (prevTotal != -1) ? (prevRemaining - 1) : -1;
        }

        double triggeringGameWin = System.Math.Max(0,
            CurrentFreeGamesState?.gameWin ?? lastResult?.winAmount ?? 0);
        uiManager.OnFreeSpinsStarted(freeSpinsRemaining, triggeringGameWin, resumeExisting);

        currentState = GameState.Idle;
    }

    internal void StartFirstFreeSpin()
    {
        if (!isInFreeSpins || !waitingForFreeSpinStart) return;

        waitingForFreeSpinStart = false;

        StartCoroutine(DelayBeforeFirstFreeSpin());
    }

    internal void ContinueFreeSpinsAfterRetrigger()
    {
        if (!isInFreeSpins || !waitingForFreeSpinStart) return;

        waitingForFreeSpinStart = false;
        currentState = GameState.Idle;
        StartCoroutine(DelayBeforeFirstFreeSpin());
    }


    private IEnumerator DelayBeforeFirstFreeSpin()
    {
        yield return new WaitForSeconds(0.5f);
        RequestSpin();
    }

    private IEnumerator DelayBeforeNextFreeSpin()
    {
        yield return WaitForNextFeatureSpin();
        RequestSpin();
    }

    internal void QueueWildContinuation()
    {
        if (AreWildSpinControlsLocked && !isAutoPlaying && !AreFreeSpinControlsLocked &&
            !AreBonusControlsLocked && currentState == GameState.Idle && wildContinuation == null)
        {
            wildContinuation = StartCoroutine(DelayBeforeNextWildSpin());
        }
    }

    private IEnumerator DelayBeforeNextWildSpin()
    {
        yield return WaitForNextFeatureSpin();
        wildContinuation = null;

        if (!socketManager.isConnected || currentState != GameState.Idle ||
            !AreWildSpinControlsLocked || AreFreeSpinControlsLocked || AreBonusControlsLocked)
            yield break;

        if (!CanAffordBet())
        {
            allowWildContinuation = false;
            uiManager.EnableControlsAfterWinAnimation();
            popupManager?.ShowInsufficientFundsError();
            yield break;
        }

        RequestSpin(isWildContinuation: true);
    }

    private void CancelWildContinuation()
    {
        allowWildContinuation = false;
        if (wildContinuation == null) return;

        StopCoroutine(wildContinuation);
        wildContinuation = null;
    }

    private IEnumerator WaitForNextFeatureSpin()
    {
        yield return new WaitForSeconds(0.3f);

        while (uiManager.IsSpecialWinActive)
        {
            yield return null;
        }
    }

    private void EndFreeSpins(double totalRoundWin, int totalSpinsUsed)
    {
        isFreeSpinPresentationPending = true;
        isInFreeSpins = false;
        freeSpinsRemaining = 0;
        totalFreeSpinsAwarded = 0;
        AudioManager.Instance?.PlayMainBg();

        uiManager.OnFreeSpinsEnded(totalRoundWin, totalSpinsUsed);

        currentState = GameState.Idle;
    }

    internal void CompleteFreeSpinPresentation()
    {
        if (pendingFreeGamesBalance.HasValue)
        {
            playerData.balance = pendingFreeGamesBalance.Value;
            pendingFreeGamesBalance = null;
            uiManager?.UpdateBalanceDisplay();
        }

        isFreeSpinPresentationPending = false;
    }

    internal void ApplyBalanceSync(double balance)
    {
        if (currentState == GameState.Spinning && lastResult == null)
        {
            // A sync can arrive before the result identifies a Free Games trigger.
            BalanceSyncBeforeSpinResult = balance;
            return;
        }

        if (AreBonusControlsLocked)
        {
            if (IsValidBonusBalance(balance))
                pendingBonusBalance = balance;
            return;
        }

        if (pendingFreeGamesBalance.HasValue)
        {
            pendingFreeGamesBalance = balance;
            return;
        }

        playerData.balance = balance;
        uiManager?.UpdateBalanceDisplay();
    }

    #endregion

    #region Connection Events

    internal void OnDisconnected()
    {
        BalanceSyncBeforeSpinResult = null;
        pendingBonusBalance = null;
        bonusController?.CancelPresentation();
        lastResult = null;
        wildSpinsRemaining = null;
        CancelWildContinuation();
        if (spinCoroutine != null)
        {
            StopCoroutine(spinCoroutine);
            spinCoroutine = null;
        }
        uiManager?.HideBigWin();
        uiManager?.StopFeatureWinAudio();
        slotView?.CancelSpinPresentation();

        currentState = GameState.Idle;
        wasAutoPlayingBeforeFreeSpins = false;
        if (isAutoPlaying)
        {
            StopAutoPlay();
        }

        // Note: The disconnection popup is shown by SocketIOManager.OnSocketDisconnected()
        // to avoid duplicates. GameManager only cleans up state here.
    }

    internal void ExitGame()
    {
        socketManager.CloseSocket();

    }

    #endregion

    #region Helper Methods

    internal double GetTotalPay()
    {
        if (gameConfig == null ||
            gameConfig.totalBets == null ||
            currentBetIndex < 0 ||
            currentBetIndex >= gameConfig.totalBets.Count)
        {
            throw new System.InvalidOperationException(
                "No server total bet is available for the selected bet.");
        }

        return gameConfig.totalBets[currentBetIndex];
    }

    internal bool CanAffordBet()
    {
        double totalPay = GetTotalPay();
        return playerData.balance >= totalPay;
    }

    internal bool IsSpinning()
    {
        return currentState == GameState.Spinning || currentState == GameState.Stopping;
    }

    /// <summary>
    /// Returns true if at least one scatter symbol appears anywhere in the result matrix.
    /// Uses the server-configured scatterSymbolId (default 12) as the reference ID.
    /// </summary>
    private bool ResultMatrixHasScatter(List<List<int>> matrix)
    {
        if (matrix == null) return false;

        int scatterId = gameConfig != null ? gameConfig.scatterSymbolId : 1;

        foreach (var col in matrix)
        {
            if (col == null) continue;
            foreach (int sym in col)
            {
                if (sym == scatterId) return true;
            }
        }

        return false;
    }

    #endregion
}
