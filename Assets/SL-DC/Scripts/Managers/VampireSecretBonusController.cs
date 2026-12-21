using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DG.Tweening;
using Spine.Unity;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class VampireSecretBonusController : MonoBehaviour
{
    [Serializable]
    private sealed class ChestView
    {
        [SerializeField] internal Button button;
        [SerializeField] internal SkeletonGraphic animation;
        [SerializeField] internal TMP_Text winAmount;
        [SerializeField] internal GameObject arrow;
        [SerializeField] internal RectTransform timesCollect;
        [SerializeField] internal TMP_Text times;

        internal Image image;
        internal Image collectImage;
        internal Sprite closedSprite;
        internal Color iconColor;
        internal Vector2 winRestPosition;
        internal Vector2 collectRestPosition;
        internal bool revealed;
        internal bool looping;
    }

    [Serializable]
    private sealed class RowView
    {
        [SerializeField] internal GameObject cover;
        [SerializeField] internal ChestView[] chests;

        internal int itemCount;
        internal bool uncovered;
    }

    private enum Phase
    {
        Hidden, OpeningIntro, Intro, EnteringBoard, Picking, WaitingForResult, Revealing,
        OpeningSummary, Summary, ClosingSummary, Failed
    }

    [Header("Bonus Panels")]
    [SerializeField] private SocketIOManager socketManager;
    [SerializeField] private UIManager uiManager;
    [SerializeField] private PopupManager popupManager;
    [SerializeField] private GameObject backdrop;
    [SerializeField] private GameObject introPanel;
    [SerializeField] private GameObject board;
    [SerializeField] private GameObject summaryPanel;
    [SerializeField] private CanvasGroup boardFade;
    [SerializeField] private CanvasGroup bonusFade;
    [SerializeField] private Button startButton;
    [SerializeField] private Button collectButton;
    [SerializeField] private TMP_Text boardWin;
    [SerializeField] private ImageAnimation boardWinEffect;
    [SerializeField] private TMP_Text summaryWin;
    [SerializeField] private SkeletonGraphic introGraphic;
    [SerializeField] private SkeletonGraphic summaryGraphic;
    [SerializeField] private RectTransform[] introLabels;
    [SerializeField] private RectTransform[] summaryLabels;
    [SerializeField] private RowView[] rows;

    [Header("Background and Reels")]
    [SerializeField] private Image landscapeBackground;
    [SerializeField] private Image portraitBackground;
    [SerializeField] private Sprite normalBackground;
    [SerializeField] private Sprite bonusBackground;
    [SerializeField] private CanvasGroup reels;
    [SerializeField] private GameObject backpanel;

    [Header("Chest Icons")]
    [SerializeField] private Sprite collectedChestSprite;
    [SerializeField] private Sprite uncollectedChestSprite;

    [Header("Collect Labels")]
    [SerializeField] private Sprite claimedCollectSprite;
    [SerializeField] private Sprite unclaimedCollectSprite;

    [Header("Timing")]
    [SerializeField, Min(0.01f)] private float panelFadeDuration = 0.25f;
    [SerializeField, Min(0f)] private float labelRise = 16f;
    [SerializeField, Min(0.01f)] private float labelRiseDuration = 0.18f;
    [SerializeField, Min(0f)] private float finalRevealHold = 0.8f;
    [SerializeField, Min(1f)] private float responseTimeout = 12f;

    private Phase phase;
    private bool configured;
    private int currentRow;
    private int pendingIndex;
    private double startingTotal;
    private double triggeringSpinWin;
    private double displayedBoardWin;
    private double boardWinTarget;
    private Action onComplete;
    private Spine.TrackEntry selectedTrigger;
    private Coroutine pickTimeout;
    private Tween labelPop;
    private Tween presentationTween;
    private Tween boardWinTween;
    private bool hasPresentationSnapshot;
    private (bool active, bool interactable, bool blocksRaycasts, bool freeGamesMidWasActive)
        originalSlot;

    private void Awake()
    {
        CancelPresentation();
        if (normalBackground != null)
            SetBackground(normalBackground);

        configured = socketManager != null && uiManager != null && popupManager != null &&
            backdrop != null && introPanel != null && board != null && summaryPanel != null &&
            boardFade != null && bonusFade != null &&
            startButton != null && collectButton != null && summaryWin != null &&
            UIManager.HasFeaturePopupAnimations(introGraphic) && UIManager.HasFeaturePopupAnimations(summaryGraphic) &&
            HasPopupLabels(introLabels) && HasPopupLabels(summaryLabels) &&
            landscapeBackground != null && portraitBackground != null &&
            normalBackground != null && bonusBackground != null && reels != null && backpanel != null &&
            rows != null && rows.Length > 0;
        if (!configured)
            return;

        introGraphic.UnscaledTime = true;
        summaryGraphic.UnscaledTime = true;

        for (int row = 0; row < rows.Length; row++)
        {
            var view = rows[row];
            if (view?.chests == null || view.chests.Length == 0)
            {
                configured = false;
                return;
            }

            for (int index = 0; index < view.chests.Length; index++)
            {
                var chest = view.chests[index];
                if (!BindChest(chest, row, index))
                {
                    configured = false;
                    return;
                }
            }
        }

        startButton.onClick.AddListener(StartPicking);
        collectButton.onClick.AddListener(CloseSummary);
        if (boardWinEffect != null)
            boardWinEffect.onLoopComplete += OnBoardWinEffectComplete;
    }

    private static bool HasPopupLabels(RectTransform[] labels)
    {
        return labels != null && labels.Length > 0 && Array.TrueForAll(labels, label => label != null);
    }

    private bool BindChest(ChestView chest, int row, int index)
    {
        if (chest == null || chest.button == null || chest.button.image == null ||
            chest.animation == null || chest.winAmount == null || chest.arrow == null ||
            chest.timesCollect == null || chest.times == null)
            return false;

        var skeleton = chest.animation.SkeletonDataAsset?.GetSkeletonData(true);
        if (skeleton?.FindAnimation("Loop") == null || skeleton.FindAnimation("Trigger") == null)
            return false;

        chest.image = chest.button.image;
        chest.collectImage = chest.timesCollect.Find("Collect")?.GetComponent<Image>();
        chest.closedSprite = chest.image.sprite;
        chest.iconColor = chest.image.color;
        chest.winRestPosition = chest.winAmount.rectTransform.anchoredPosition;
        chest.collectRestPosition = chest.timesCollect.anchoredPosition;
        chest.button.transition = Selectable.Transition.None;
        chest.image.canvasRenderer.cullTransparentMesh = false;
        chest.animation.UnscaledTime = true;

        // The closed icon remains the button's hit area while the Spine art is visible.
        foreach (var graphic in chest.button.GetComponentsInChildren<Graphic>(true))
            graphic.raycastTarget = graphic == chest.image;

        chest.button.onClick.AddListener(() => PickChest(row, index));
        return true;
    }

    internal bool Open(ServerBonusState state, double triggeringWin, Action complete)
    {
        if (!configured || !isActiveAndEnabled || phase != Phase.Hidden ||
            state == null || !state.active || state.row < 0 || state.row >= rows.Length ||
            state.itemCounts?.Count != rows.Length || !IsValidAmount(state.totalBonusWin))
            return false;

        for (int row = 0; row < rows.Length; row++)
        {
            if (state.itemCounts[row] <= 0 || state.itemCounts[row] > rows[row].chests.Length)
                return false;
        }

        currentRow = state.row;
        startingTotal = state.totalBonusWin;
        triggeringSpinWin = IsValidAmount(triggeringWin) ? triggeringWin : 0d;
        onComplete = complete;
        for (int row = 0; row < rows.Length; row++)
        {
            var view = rows[row];
            view.itemCount = state.itemCounts[row];
            view.uncovered = row <= currentRow;
            for (int index = 0; index < view.chests.Length; index++)
            {
                var chest = view.chests[index];
                chest.revealed = false;
                chest.button.interactable = false;
                chest.winAmount.rectTransform.anchoredPosition = chest.winRestPosition;
                chest.timesCollect.anchoredPosition = chest.collectRestPosition;
                chest.winAmount.gameObject.SetActive(false);
                chest.timesCollect.gameObject.SetActive(false);
                chest.arrow.SetActive(false);
                SetChestIcon(chest, chest.closedSprite);
                chest.button.gameObject.SetActive(index < view.itemCount);
            }
        }

        UpdateRowCovers();
        phase = Phase.OpeningIntro;
        SavePresentation();
        startButton.interactable = false;
        SetPanels(showIntro: true, showBoard: false, showSummary: false);
        StartCoroutine(OpenIntro());
        return true;
    }

    private IEnumerator OpenIntro()
    {
        yield return uiManager.PlayFeaturePopupPhase(introGraphic, introLabels, startButton, opening: true);
        phase = Phase.Intro;
        startButton.interactable = true;
        uiManager.SetBonusBottomActions(start: StartPicking);
    }

    private void StartPicking()
    {
        if (phase != Phase.Intro)
            return;

        phase = Phase.EnteringBoard;
        startButton.interactable = false;
        uiManager.SetBonusBottomActions();
        AudioManager.Instance?.StopBonusHit();
        AudioManager.Instance?.PlayButton();
        StartCoroutine(EnterBoard());
    }

    private IEnumerator EnterBoard()
    {
        AudioManager.Instance?.PlayFeatureTransition();
        SetBackground(bonusBackground);
        SetMainSlotActive(false);
        boardFade.alpha = 0f;
        double runningWin = triggeringSpinWin + startingTotal;
        boardWinTarget = runningWin;
        UpdateBoardWin(runningWin);
        SetPanels(showIntro: false, showBoard: true, showSummary: false);

        presentationTween = boardFade.DOFade(1f, panelFadeDuration).SetUpdate(true);
        yield return presentationTween.WaitForCompletion();
        presentationTween = null;

        phase = Phase.Picking;
        uiManager.ShowBonusWin(runningWin);
        if (triggeringSpinWin > 0d)
            PlayBoardWinEffect();
        RefreshChestButtonsAndLoops();
    }

    private void SetPanels(bool showIntro, bool showBoard, bool showSummary)
    {
        backdrop.SetActive(showIntro || showSummary);
        introPanel.SetActive(showIntro);
        if (!showBoard)
            HideBoardWinEffect();
        board.SetActive(showBoard);
        summaryPanel.SetActive(showSummary);
    }

    private void SavePresentation()
    {
        bool freeGamesMidWasActive = uiManager.SetFreeGamesMidPanelActiveForBonus(false);
        originalSlot = (reels.gameObject.activeSelf, reels.interactable,
            reels.blocksRaycasts, freeGamesMidWasActive);
        hasPresentationSnapshot = true;
        reels.interactable = false;
        reels.blocksRaycasts = false;
    }

    private void SetMainSlotActive(bool active)
    {
        if (reels != null)
            reels.gameObject.SetActive(active);
        if (backpanel != null)
            backpanel.SetActive(active);
    }

    private void SetBackground(Sprite sprite)
    {
        if (landscapeBackground != null)
        {
            landscapeBackground.sprite = sprite;
            landscapeBackground.preserveAspect = true;
        }

        if (portraitBackground != null)
        {
            portraitBackground.sprite = sprite;
            portraitBackground.preserveAspect = true;
        }
    }

    private void PickChest(int row, int index)
    {
        if (phase != Phase.Picking || row != currentRow || index >= rows[row].itemCount ||
            rows[row].chests[index].revealed)
            return;

        pendingIndex = index;
        phase = Phase.WaitingForResult;

        var activeRow = rows[row];
        foreach (var chest in activeRow.chests)
            chest.button.interactable = false;

        selectedTrigger = PlayChestAnimation(activeRow.chests[index], "Trigger", false);

        if (!socketManager.TrySendBonusPick(index))
        {
            HandleUnconfirmedPick();
            return;
        }

        if (phase == Phase.WaitingForResult)
            pickTimeout = StartCoroutine(WaitForPickTimeout());
    }

    internal bool TryApplyPick(ServerBonusPickResult pick)
    {
        if (phase != Phase.WaitingForResult)
            return false;

        if (pick != null && (pick.row != currentRow || pick.index != pendingIndex))
            return false;

        if (pick == null || !IsValidAmount(pick.win) || !IsValidAmount(pick.totalBonusWin) ||
            !IsValidAmount(pick.multiplier) ||
            (!pick.isOver && (pick.nextRow < currentRow || pick.nextRow >= rows.Length)))
        {
            HandleUnconfirmedPick();
            return false;
        }

        StopPickTimeout();
        phase = Phase.Revealing;
        rows[pick.row].chests[pick.index].revealed = true;
        AudioManager.Instance?.PlayChestOpening(pick.pickType == "COLLECT");
        StartCoroutine(PresentPick(pick));
        return true;
    }

    private IEnumerator PresentPick(ServerBonusPickResult pick)
    {
        var trigger = selectedTrigger;
        float halfway = (trigger.AnimationEnd - trigger.AnimationStart) * 0.5f;
        if (trigger.TrackTime < halfway)
            yield return new WaitUntil(() => trigger.TrackTime >= halfway);

        var chest = rows[pick.row].chests[pick.index];
        double runningWin = triggeringSpinWin + pick.totalBonusWin;
        uiManager.ShowBonusWin(runningWin);
        AnimateBoardWin(runningWin);
        if (pick.win > 0d)
            PlayBoardWinEffect();
        labelPop = CreateLabelPop(chest, pick.pickType, pick.win, pick.multiplier, selected: true)
            .SetUpdate(true);

        if (!trigger.IsComplete)
            yield return new WaitUntil(() => trigger.IsComplete);

        SetChestIcon(chest, collectedChestSprite);
        if (labelPop.IsActive() && !labelPop.IsComplete())
            yield return labelPop.WaitForCompletion();

        labelPop = null;

        var unpicked = new List<(ChestView chest, ServerBonusReveal result)>();
        if (pick.isOver)
        {
            AddUnpicked(pick.row, pick.unclicked, unpicked);
            if (pick.unclickedRows != null)
            {
                foreach (var row in pick.unclickedRows)
                    AddUnpicked(row.Key, row.Value, unpicked);
            }

            foreach (var row in rows)
                row.uncovered = true;
            UpdateRowCovers();
            yield return RevealUnpicked(unpicked);
            yield return new WaitForSecondsRealtime(finalRevealHold);
            if (boardWinTween != null)
                yield return boardWinTween.WaitForCompletion();
            yield return ShowSummary(runningWin);
            yield break;
        }

        if (pick.nextRow != currentRow)
        {
            AddUnpicked(pick.row, pick.unclicked, unpicked);
            yield return RevealUnpicked(unpicked);
            currentRow = pick.nextRow;
            rows[currentRow].uncovered = true;
            UpdateRowCovers();
        }

        phase = Phase.Picking;
        RefreshChestButtonsAndLoops();
    }

    private void AddUnpicked(int row, List<ServerBonusReveal> results,
        List<(ChestView chest, ServerBonusReveal result)> reveals)
    {
        if (results == null || row < 0 || row >= rows.Length)
            return;

        foreach (var result in results)
        {
            if (result == null || result.index < 0 || result.index >= rows[row].itemCount ||
                !IsValidAmount(result.value) || !IsValidAmount(result.multiplier))
                continue;

            var chest = rows[row].chests[result.index];
            if (chest.revealed)
                continue;

            chest.revealed = true;
            reveals.Add((chest, result));
        }
    }

    private IEnumerator RevealUnpicked(List<(ChestView chest, ServerBonusReveal result)> reveals)
    {
        if (reveals.Count == 0)
            yield break;

        var tracks = new List<Spine.TrackEntry>(reveals.Count);
        foreach (var reveal in reveals)
            tracks.Add(PlayChestAnimation(reveal.chest, "Trigger", false));
        if (reveals.Exists(reveal => reveal.result.pickType != "COLLECT"))
            AudioManager.Instance?.PlayChestOpening(false);
        if (reveals.Exists(reveal => reveal.result.pickType == "COLLECT"))
            AudioManager.Instance?.PlayChestOpening(true);

        yield return new WaitUntil(() => tracks.TrueForAll(track => track.IsComplete));

        var pops = DOTween.Sequence().SetUpdate(true);
        foreach (var (chest, result) in reveals)
            pops.Join(CreateLabelPop(chest, result.pickType, result.value, result.multiplier, selected: false));

        labelPop = pops;
        yield return pops.WaitForCompletion();
        labelPop = null;

        foreach (var reveal in reveals)
            SetChestIcon(reveal.chest, uncollectedChestSprite);
    }

    private void RefreshChestButtonsAndLoops()
    {
        for (int row = 0; row < rows.Length; row++)
        {
            var view = rows[row];
            for (int index = 0; index < view.itemCount; index++)
            {
                var chest = view.chests[index];
                bool canPick = phase == Phase.Picking && row == currentRow && view.uncovered && !chest.revealed;
                chest.button.interactable = canPick;
                if (canPick && !chest.looping)
                    PlayChestAnimation(chest, "Loop", true);
                else if (!canPick && chest.looping)
                    SetChestIcon(chest, chest.closedSprite);
            }
        }
    }

    private static Spine.TrackEntry PlayChestAnimation(ChestView chest, string animation, bool loop)
    {
        var graphic = chest.animation;
        graphic.gameObject.SetActive(true);
        graphic.Initialize(false);
        ResetChestPose(graphic);
        var track = graphic.AnimationState.SetAnimation(0, animation, loop);
        track.MixDuration = 0f;
        chest.looping = loop;
        graphic.Update(0f);
        graphic.UpdateMesh();

        var hiddenIcon = chest.iconColor;
        hiddenIcon.a = 0f;
        chest.image.color = hiddenIcon;
        return track;
    }

    private static void SetChestIcon(ChestView chest, Sprite sprite)
    {
        chest.looping = false;
        ResetChestPose(chest.animation);
        chest.animation.gameObject.SetActive(false);
        chest.image.sprite = sprite != null ? sprite : chest.closedSprite;
        chest.image.color = chest.iconColor;
    }

    private static void ResetChestPose(SkeletonGraphic graphic)
    {
        graphic.AnimationState?.ClearTracks();
        graphic.Skeleton?.SetToSetupPose();
    }

    private void UpdateRowCovers()
    {
        foreach (var row in rows)
        {
            if (row.cover != null)
                row.cover.SetActive(!row.uncovered);
        }
    }

    private Tween CreateLabelPop(ChestView chest, string pickType, double amount,
        double multiplier, bool selected)
    {
        bool isCollect = pickType == "COLLECT";
        chest.arrow.SetActive(pickType == "ADVANCE");
        chest.winAmount.gameObject.SetActive(!isCollect);
        chest.timesCollect.gameObject.SetActive(isCollect);

        RectTransform label;
        Vector2 restingPosition;
        if (isCollect)
        {
            if (chest.collectImage != null)
                chest.collectImage.overrideSprite = selected ? claimedCollectSprite : unclaimedCollectSprite;

            chest.times.text = FormatChestSprites(multiplier, selected, isMultiplier: true);
            label = chest.timesCollect;
            restingPosition = chest.collectRestPosition;
        }
        else
        {
            chest.winAmount.text = FormatChestSprites(amount, selected, isMultiplier: false);
            label = chest.winAmount.rectTransform;
            restingPosition = chest.winRestPosition;
        }

        label.anchoredPosition = restingPosition;
        return label.DOAnchorPosY(restingPosition.y + labelRise, labelRiseDuration)
            .SetEase(Ease.OutQuad).SetLoops(2, LoopType.Yoyo);
    }

    private void AnimateBoardWin(double targetWin)
    {
        if (boardWin == null || targetWin == boardWinTarget)
            return;

        boardWinTarget = targetWin;
        boardWinTween?.Kill();
        boardWinTween = DOTween.To(() => displayedBoardWin, UpdateBoardWin, targetWin, 0.8f)
            .SetEase(Ease.OutCubic)
            .SetUpdate(true)
            .OnComplete(() =>
            {
                UpdateBoardWin(targetWin);
                boardWinTween = null;
            });
    }

    private void UpdateBoardWin(double amount)
    {
        displayedBoardWin = amount;
        if (boardWin != null)
            boardWin.text = FormatChestSprites(amount, selected: true, isMultiplier: false);
    }

    private void PlayBoardWinEffect()
    {
        if (boardWinEffect == null || !boardWinEffect.HasAnimationFrames())
            return;

        boardWinEffect.gameObject.SetActive(true);
        boardWinEffect.StartAnimation();
    }

    private void OnBoardWinEffectComplete(int _)
    {
        StartCoroutine(HideBoardWinEffectAfterFrame());
    }

    private IEnumerator HideBoardWinEffectAfterFrame()
    {
        yield return null;
        if (boardWinEffect != null && boardWinEffect.currentAnimationState == ImageAnimation.ImageState.NONE)
            HideBoardWinEffect();
    }

    private void HideBoardWinEffect()
    {
        if (boardWinEffect != null)
            boardWinEffect.gameObject.SetActive(false);
    }

    private static string FormatChestSprites(double value, bool selected, bool isMultiplier)
    {
        // TEXT_7 (2) stores digits, decimal point, and multiply sign for each color.
        const int decimalPointIndex = 10;
        const int multiplierIndex = 11;
        int offset = selected ? 12 : 0;
        string number = value.ToString(isMultiplier ? "0.##" : "0.00", CultureInfo.InvariantCulture);
        var text = new StringBuilder();
        if (isMultiplier)
            text.Append("<sprite=").Append(offset + multiplierIndex).Append('>');

        foreach (char digit in number)
        {
            if (digit >= '0' && digit <= '9')
                text.Append("<sprite=").Append(offset + digit - '0').Append('>');
            else if (digit == '.')
                text.Append("<sprite=").Append(offset + decimalPointIndex).Append('>');
        }

        return text.ToString();
    }

    private static bool IsValidAmount(double amount)
    {
        return !double.IsNaN(amount) && !double.IsInfinity(amount) && amount >= 0d;
    }

    private IEnumerator ShowSummary(double amount)
    {
        phase = Phase.OpeningSummary;
        collectButton.interactable = false;
        summaryWin.text = UIManager.FormatSpriteAmount(0d);
        SetPanels(showIntro: false, showBoard: true, showSummary: true);
        yield return uiManager.PlayFeaturePopupPhase(summaryGraphic, summaryLabels, collectButton, opening: true);

        presentationTween = uiManager.CountFeatureWin(summaryWin, amount).SetUpdate(true);
        yield return presentationTween.WaitForCompletion();
        presentationTween = null;
        summaryWin.text = UIManager.FormatSpriteAmount(amount);
        phase = Phase.Summary;
        collectButton.interactable = true;
        uiManager.SetBonusBottomActions(take: CloseSummary);
    }

    private void CloseSummary()
    {
        if (phase != Phase.Summary)
            return;

        phase = Phase.ClosingSummary;
        collectButton.interactable = false;
        uiManager.SetBonusBottomActions();
        AudioManager.Instance?.PlayTakeButton();
        StartCoroutine(ReturnToReels());
    }

    private IEnumerator ReturnToReels()
    {
        yield return uiManager.PlayFeaturePopupPhase(
            summaryGraphic, summaryLabels, collectButton, opening: false);
        SetPanels(showIntro: false, showBoard: true, showSummary: false);

        presentationTween = bonusFade.DOFade(0f, panelFadeDuration).SetUpdate(true);
        yield return presentationTween.WaitForCompletion();
        presentationTween = null;

        var complete = onComplete;
        CancelPresentation();
        complete?.Invoke();
    }

    private IEnumerator WaitForPickTimeout()
    {
        yield return new WaitForSecondsRealtime(responseTimeout);
        pickTimeout = null;
        HandleUnconfirmedPick();
    }

    private void StopPickTimeout()
    {
        if (pickTimeout != null)
            StopCoroutine(pickTimeout);
        pickTimeout = null;
    }

    internal void HandleUnconfirmedPick()
    {
        if (phase != Phase.WaitingForResult)
            return;

        StopPickTimeout();
        phase = Phase.Failed;
        popupManager.ShowDisconnectionPopup("The bonus pick could not be confirmed. Please restart the game.");
    }

    internal void CancelPresentation()
    {
        AudioManager.Instance?.StopBonusHit();
        AudioManager.Instance?.StopBonusBg();
        StopAllCoroutines();
        if (uiManager != null)
            uiManager.SetBonusBottomActions();
        pickTimeout = null;
        labelPop?.Kill();
        labelPop = null;
        presentationTween?.Kill();
        presentationTween = null;
        boardWinTween?.Kill();
        boardWinTween = null;
        HideBoardWinEffect();
        if (introPanel != null) introPanel.SetActive(false);
        if (board != null) board.SetActive(false);
        if (summaryPanel != null) summaryPanel.SetActive(false);
        if (backdrop != null) backdrop.SetActive(false);
        if (boardFade != null) boardFade.alpha = 1f;
        if (bonusFade != null) bonusFade.alpha = 1f;

        if (hasPresentationSnapshot)
        {
            SetBackground(normalBackground);
            if (reels != null)
            {
                reels.interactable = originalSlot.interactable;
                reels.blocksRaycasts = originalSlot.blocksRaycasts;
            }

            SetMainSlotActive(originalSlot.active);
            if (originalSlot.freeGamesMidWasActive && uiManager != null)
                uiManager.SetFreeGamesMidPanelActiveForBonus(true);

            hasPresentationSnapshot = false;
        }

        phase = Phase.Hidden;
        onComplete = null;
        selectedTrigger = null;
    }

    private void OnDisable()
    {
        CancelPresentation();
    }

    private void OnDestroy()
    {
        if (boardWinEffect != null)
            boardWinEffect.onLoopComplete -= OnBoardWinEffectComplete;
    }
}
