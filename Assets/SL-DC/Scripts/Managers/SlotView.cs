using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Serialization;
using DG.Tweening;
using Spine.Unity;

public class SlotView : MonoBehaviour
{
    [SerializeField, Min(1)] private int visibleRowCount = 4;
    private int VisibleRowCount => visibleRowCount;
    private int ReelCount => reelTransforms?.Length ?? 0;
    private const float LandingStartOffset = 350f;
    private const float LandingDuration = 0.25f;
    private const float NormalStopSpacing = 0.2f;
    private const float ResultAssignmentProgress = 0.95f;

    [Header("References")]
    [SerializeField] private GameManager gameManager;

    [Header("Twin Reel Boxes")]
    [Tooltip("Adjacent reel pairs in order: 0,1 through 4,5.")]
    [SerializeField] private CanvasGroup[] twinReelBoxes = System.Array.Empty<CanvasGroup>();
    [SerializeField, Min(0f)] private float twinReelFadeDuration = 0.3f;
    private int pendingTwinBoxIndex = -1;
    private bool twinReelRevealPending;
    private CanvasGroup activeTwinReelBox;
    private Tween twinReelFade;

    [Header("Wild Reels")]
    [Tooltip("Coffin and remaining-spin badge for each reel, from left to right.")]
    [SerializeField] private WildReelView[] wildReelViews = System.Array.Empty<WildReelView>();
    private IReadOnlyList<int> wildSpinsAtStart;
    private float wildRevealEndsAt;
    private readonly Dictionary<int, int> expiringWildReels = new Dictionary<int, int>();
    private readonly HashSet<int> playedFinalCoffinTriggers = new HashSet<int>();
    private Sequence wildReelExit;

    [System.Serializable]
    private sealed class WildReelView
    {
        public SkeletonGraphic coffin;
        public GameObject remainingBadge;
        public TMPro.TMP_Text remainingText;
    }

    [Header("Bat Collection")]
    [Tooltip("One group per reel from left to right, with bats in top-to-bottom row order.")]
    [SerializeField] private RectTransform batHolder;
    [Tooltip("One group per reel from left to right, with sockets in fill order.")]
    [SerializeField] private RectTransform batBar;
    [SerializeField, Min(0f)] private float batFlightDuration = 1f;
    [FormerlySerializedAs("batTrailWidth")]
    [SerializeField, Min(0f)] private float batTrailStarSize = 44f;
    [SerializeField, Min(0f)] private float batTrailLifetime = 0.50f;
    [SerializeField] private Sprite[] batTrailStarSprites = System.Array.Empty<Sprite>();
    [SerializeField] private Color batTrailColor = new Color(0.43f, 0.16f, 0.70f, 0.95f);
    private RectTransform batTrailLayer;
    private BatReel[] batReels = System.Array.Empty<BatReel>();
    private IReadOnlyList<int> previousBatSocketCounts;
    private SpinResult pendingSpinResult;

    private sealed class BatCell
    {
        public readonly RectTransform transform;
        public readonly Vector3 home;
        public readonly Quaternion homeRotation;

        public BatCell(RectTransform transform)
        {
            this.transform = transform;
            home = transform.anchoredPosition3D;
            homeRotation = transform.localRotation;
        }
    }

    private sealed class BatReel
    {
        public readonly BatCell[] cells;
        public readonly RectTransform[] sockets;
        public readonly Vector3[] socketHomeScales;
        public Sequence flight;
        public BatFlightTrail trail;

        public BatReel(int rows, int socketCount)
        {
            cells = new BatCell[rows];
            sockets = new RectTransform[socketCount];
            socketHomeScales = new Vector3[socketCount];
        }
    }

    [Header("Win Line Presentation")]
    [Tooltip("Payline objects in server lineIndex order.")]
    [SerializeField] private List<GameObject> winLineObjects = new List<GameObject>();
    [SerializeField] private TMPro.TMP_Text winAmountTopText;
    [SerializeField] private TMPro.TMP_Text winAmountMidText;
    [SerializeField] private TMPro.TMP_Text winAmountLowerMidText;
    [SerializeField] private TMPro.TMP_Text winAmountBottomText;

    [Header("Existing Winboxes - One Entry Per Reel")]
    [SerializeField] private GameObject winBoxRoot;
    [Tooltip("Each reel's winbox Images in top-to-bottom row order.")]
    [SerializeField] private List<ReelImages> winBoxImages = new List<ReelImages>();

    [System.Serializable]
    private sealed class SymbolVisual
    {
        public int symbolId;
        public Sprite sprite;
        public Sprite blurredSprite;
        public SkeletonDataAsset spineAsset;
        public string animationName;
        public SkeletonDataAsset landingSpineAsset;
        public string landingAnimationName;
    }

    [Header("Symbol Visuals - Server Symbol IDs")]
    [SerializeField] private List<SymbolVisual> symbolVisuals = new List<SymbolVisual>();
    private Sprite[] symbolSprites;
    private readonly Dictionary<Sprite, Sprite> blurredSprites = new Dictionary<Sprite, Sprite>();
    private SkeletonDataAsset[] symbolSpineAssets;
    private string[] symbolAnimationNames;
    private SkeletonDataAsset[] landingSpineAssets;
    private string[] landingAnimationNames;

    [Header("Reel Containers")]
    [SerializeField] private Transform[] reelTransforms;

    [Header("Spin Strip Images")]
    [SerializeField] private List<ReelImages> reelImagesList;

    [Header("Result Cells - One Entry Per Reel")]
    [Tooltip("The visible Images on each reel, in top-to-bottom server row order.")]
    [SerializeField] private List<ReelImages> resultImages = new List<ReelImages>();

    [Header("Win Animation Layer - SlotAnimHolderTest")]
    [Tooltip("One column per reel, with one SpineAnimController row per visible result cell.")]
    [SerializeField] private Transform slotAnimHolder;

    private SpineAnimController[,] symbolControllers;
    private RectTransform[,] animationCells;

    [System.Serializable]
    private sealed class SpinModeSettings
    {
        [Tooltip("Minimum full passes per reel. Server latency and anticipation can add passes.")]
        [Min(1)] public int resetsBeforeStopping;
        [Tooltip("Average UI units per second over a full pass. Flash easing varies the speed within each pass.")]
        [Min(1f)] public float movementSpeed;

        public SpinModeSettings(int resets, float speed)
        {
            resetsBeforeStopping = resets;
            movementSpeed = speed;
        }
    }

    [Header("Spin Modes")]
    [SerializeField] private SpinModeSettings normal = new SpinModeSettings(2, 1800f);
    [InspectorName("Fast (Turbo)"), SerializeField] private SpinModeSettings turbo = new SpinModeSettings(2, 2600f);
    [InspectorName("Skip (Quick)"), SerializeField] private SpinModeSettings quick = new SpinModeSettings(1, 5200f);

    [Header("Win Animation Settings")]
    [SerializeField] private float winPopDuration = 0.4f;
    [SerializeField] private int winPopRepeat = 3;


    [Header("Scatter Anticipation")]
    [Tooltip("Anticipation visuals for reels 2 onward, in reel order.")]
    [SerializeField] private GameObject[] scatterAnticipationObjects = System.Array.Empty<GameObject>();
    [SerializeField, Min(0f)] private float scatterAnticipationDuration = 3f;
    [SerializeField, Min(0f)] private float scatterAnticipationSoundFadeDuration = 0.4f;


    [Header("Win Animation Settings")]
    [SerializeField] private float winAnimationDuration = 3.0f; // Total duration each win symbol animation plays
    [SerializeField] private float winSymbolLoopDuration = 1.5f;
    [SerializeField] private int winSymbolLoopCount = 3;
    [Tooltip("Delay before starting an individual symbol win animation.")]
    [SerializeField] private float winLineBoxToAnimationDelay = 0.05f;

    [Header("Symbol Info Card")]
    [SerializeField] private SymbolInfoCard symbolInfoCard;


    private List<Tween> spinTweens = new List<Tween>();
    private List<Tween> winTweens = new List<Tween>();
    private List<int> reelCycleCount = new List<int>();
    private float[] reelCycleBaseDurations = System.Array.Empty<float>();
    private bool[] reelIsAnticipating = System.Array.Empty<bool>();
    private bool[] reelHasStopped = System.Array.Empty<bool>();
    private Tween[] landingPopups = System.Array.Empty<Tween>();
    private float[] reelRestingY;
    private float[] reelTravelDistances;
    private List<List<int>> pendingResultMatrix;
    private bool[] reelResultPrepared = System.Array.Empty<bool>();
    private bool manualStopRequested;
    private Coroutine stopSpinCoroutine;
    private Coroutine winAnimationCoroutine;
    private Coroutine loopingWinSymbolsCoroutine;


    internal List<List<int>> currentDisplayMatrix;

    private bool isSpinning;

    #region Initialization

    private void Awake()
    {
        foreach (CanvasGroup box in twinReelBoxes)
        {
            if (box == null) continue;
            box.alpha = 0f;
            box.gameObject.SetActive(false);
        }

        AllocateReelState();
        BuildSymbolSpriteArray();
        BindSpinStripImages();
        HasValidResultCells(true);
        BindResultAndAnimationLayer();
        HideAllWinBoxes();
        if (HasValidWinBoxes(true))
            winBoxRoot.SetActive(true);
        InitializeReels();
    }

    private void AllocateReelState()
    {
        reelCycleBaseDurations = new float[ReelCount];
        reelIsAnticipating = new bool[ReelCount];
        reelHasStopped = new bool[ReelCount];
        landingPopups = new Tween[ReelCount];
        reelResultPrepared = new bool[ReelCount];
        symbolControllers = new SpineAnimController[ReelCount, VisibleRowCount];
        animationCells = new RectTransform[ReelCount, VisibleRowCount];
        reelRestingY = new float[ReelCount];
        reelTravelDistances = new float[ReelCount];
    }

    internal bool Configure(GameConfig config)
    {
        if (config == null || config.reelCount != ReelCount || config.rowCount != VisibleRowCount ||
            !HasValidResultCells(true) || !HasValidWinBoxes(true) || !HasCompleteResultLayer())
        {
            Debug.LogError("[SlotView] The scene reels, result cells, winboxes, and animation rows must match game:init.", this);
            return false;
        }

        if (wildReelViews.Length != ReelCount)
        {
            Debug.LogError("[SlotView] Assign one coffin and remaining-spin badge for each reel.", this);
            return false;
        }

        foreach (WildReelView view in wildReelViews)
        {
            var skeletonData = view?.coffin?.SkeletonDataAsset?.GetSkeletonData(true);
            if (skeletonData?.FindAnimation("Pop_Up") == null || skeletonData.FindAnimation("Trigger") == null ||
                view.remainingBadge == null || view.remainingText == null)
            {
                Debug.LogError("[SlotView] Each Wild Reel needs a badge and a coffin with Pop_Up and Trigger clips.", this);
                return false;
            }

            view.coffin.raycastTarget = false;
            view.remainingText.raycastTarget = false;
        }

        foreach (SymbolInfo symbol in config.symbols)
        {
            if (symbol.id < 0 || symbol.id >= symbolSprites.Length || symbolSprites[symbol.id] == null)
            {
                Debug.LogError($"[SlotView] Assign the sprite for server symbol {symbol.id} ({symbol.name}).", this);
                return false;
            }
        }

        if (winLineObjects.Count != config.paylineCount)
        {
            Debug.LogError("[SlotView] Assign one line object for every server payline.", this);
            return false;
        }

        for (int index = 0; index < config.paylineCount; index++)
        {
            UILineConnector connector = winLineObjects[index] != null
                ? winLineObjects[index].GetComponent<UILineConnector>() : null;
            if (connector == null) return false;
            var points = new List<RectTransform>(ReelCount);
            for (int column = 0; column < ReelCount; column++)
                points.Add(GetNormalResultImage(column, config.paylines[index][column]).rectTransform);
            connector.SetConnectionPoints(points);
        }

        SetupSymbolButtons();
        BindBatVisuals(config.features?.bat?.sockets ?? 0);
        return true;
    }

    private void Start()
    {
        if (symbolSprites == null || symbolSprites.Length == 0)
        {
            BuildSymbolSpriteArray();
        }
        DisableAllOverlays();
        HideWinLinePresentation();
        StopAllScatterAnticipationVisuals();
        SetupSymbolButtons();
    }

    private void DisableAllOverlays()
    {
        StopAnimationOverlays();
        if (symbolInfoCard) symbolInfoCard.HideCard();
    }

    private void SetupSymbolButtons()
    {
        if (reelImagesList == null) return;
        for (int col = 0; col < reelImagesList.Count; col++)
        {
            for (int row = 0; row < VisibleRowCount; row++)
            {
                Image img = GetNormalResultImage(col, row);
                if (img != null)
                {
                    SymbolButtonHandler btnHandler = img.GetComponent<SymbolButtonHandler>();
                    if (btnHandler == null)
                    {
                        btnHandler = img.gameObject.AddComponent<SymbolButtonHandler>();
                    }
                    btnHandler.Init(col, row, this);
                }
            }
        }
    }

    private void BindSpinStripImages()
    {
        if (HasCompleteSpinStrips()) return;

        reelImagesList = new List<ReelImages>(ReelCount);
        int columnCount = ReelCount;

        for (int col = 0; col < columnCount; col++)
        {
            ReelImages strip = new ReelImages();
            strip.images.Clear();
            Transform reelTransform = reelTransforms[col];

            if (reelTransform != null)
            {
                for (int childIndex = 0; childIndex < reelTransform.childCount; childIndex++)
                {
                    Image image = reelTransform.GetChild(childIndex).GetComponent<Image>();
                    if (image != null) strip.images.Add(image);
                }
            }

            reelImagesList.Add(strip);
        }

        if (!HasCompleteSpinStrips())
            Debug.LogError("[SlotView] Each regular reel must contain at least 4 Image children.");
    }

    private bool HasCompleteSpinStrips()
    {
        if (ReelCount == 0 || reelImagesList == null || reelImagesList.Count != ReelCount) return false;

        for (int col = 0; col < ReelCount; col++)
        {
            ReelImages strip = reelImagesList[col];
            if (strip == null || strip.images == null || strip.images.Count < VisibleRowCount) return false;
            for (int index = 0; index < strip.images.Count; index++)
                if (strip.images[index] == null) return false;
        }

        return true;
    }

    private bool HasValidResultCells(bool logErrors)
    {
        if (!HasCompleteSpinStrips() || resultImages == null || resultImages.Count != ReelCount)
        {
            if (logErrors)
                Debug.LogError("[SlotView] Assign every reel container, spin strip, and visible result row before spinning.", this);
            return false;
        }

        HashSet<Image> assignedImages = new HashSet<Image>();
        for (int column = 0; column < ReelCount; column++)
        {
            for (int row = 0; row < VisibleRowCount; row++)
            {
                Image image = GetNormalResultImage(column, row);
                if (image == null || reelTransforms[column] == null ||
                    !image.transform.IsChildOf(reelTransforms[column]) ||
                    !reelImagesList[column].images.Contains(image) || !assignedImages.Add(image))
                {
                    if (logErrors)
                        Debug.LogError($"[SlotView] Result cell on reel {column + 1}, row {row + 1} is missing, duplicated, or belongs to another reel. Assign Top through Bottom under Result Cells.", this);
                    return false;
                }
            }
        }

        return true;
    }

    private void BindResultAndAnimationLayer()
    {
        if (slotAnimHolder == null)
        {
            GameObject holderObject = GameObject.Find("SlotAnimHolderTest");
            if (holderObject != null) slotAnimHolder = holderObject.transform;
        }

        if (slotAnimHolder == null || slotAnimHolder.childCount != ReelCount)
        {
            Debug.LogError($"[SlotView] Assign SlotAnimHolderTest with {ReelCount} columns and {VisibleRowCount} Spine rows per column.", this);
            return;
        }

        for (int col = 0; col < ReelCount; col++)
        {
            Transform column = slotAnimHolder.GetChild(col);
            if (column.childCount != VisibleRowCount)
            {
                Debug.LogError($"[SlotView] Animation reel {col + 1} must have four row containers.", this);
                continue;
            }

            // Keep the overlay rows at their scene-authored positions.
            LayoutGroup layout = column.GetComponent<LayoutGroup>();
            if (layout != null) layout.enabled = false;
            ContentSizeFitter fitter = column.GetComponent<ContentSizeFitter>();
            if (fitter != null) fitter.enabled = false;

            for (int row = 0; row < VisibleRowCount; row++)
            {
                Transform cell = column.GetChild(row);
                animationCells[col, row] = cell as RectTransform;
                SpineAnimController controller = cell.GetComponentInChildren<SpineAnimController>(true);
                symbolControllers[col, row] = controller;
                if (controller == null) continue;

                controller.Stop();
                controller.gameObject.SetActive(false);
                cell.gameObject.SetActive(true);
                if (controller.SkeletonGraphic != null)
                    controller.SkeletonGraphic.raycastTarget = false;
            }
        }

        if (!HasCompleteResultLayer())
            Debug.LogError("[SlotView] Every animation row needs a RectTransform and a child SpineAnimController.", this);

        for (int symbolId = 0; symbolId < symbolSprites.Length; symbolId++)
        {
            ValidateSymbolAnimation(symbolId, symbolSpineAssets[symbolId], symbolAnimationNames[symbolId]);
            ValidateSymbolAnimation(symbolId, landingSpineAssets[symbolId], landingAnimationNames[symbolId]);
        }
    }

    private void ValidateSymbolAnimation(int symbolId, SkeletonDataAsset asset, string animationName)
    {
        Spine.Animation animation = asset != null && !string.IsNullOrEmpty(animationName)
            ? asset.GetSkeletonData(false)?.FindAnimation(animationName)
            : null;
        if (animation == null || animation.Duration <= 0f)
            Debug.LogError($"[SlotView] Symbol ID {symbolId} needs a Spine asset with its configured '{animationName}' clip. Its normal sprite will remain visible.", this);
    }

    private bool HasCompleteResultLayer()
    {
        for (int col = 0; col < ReelCount; col++)
        {
            for (int row = 0; row < VisibleRowCount; row++)
                if (symbolControllers[col, row] == null || animationCells[col, row] == null) return false;
        }

        return true;
    }

    internal void HideSymbolInfoCard()
    {
        if (symbolInfoCard != null) symbolInfoCard.HideCard();
    }

    internal void OnBetChanged()
    {
        if (symbolInfoCard != null && symbolInfoCard.gameObject.activeSelf)
        {
            symbolInfoCard.RefreshCard(gameManager);
        }
    }

    internal void OnSymbolClicked(int col, int row, RectTransform symbolRect)
    {
        if (isSpinning)
        {
            if (symbolInfoCard != null) symbolInfoCard.HideCard();
            return;
        }

        if (currentDisplayMatrix == null || col >= currentDisplayMatrix.Count || row >= currentDisplayMatrix[col].Count)
        {
            return;
        }

        int symbolId = currentDisplayMatrix[col][row];
        if (symbolInfoCard != null)
        {
            symbolInfoCard.ShowCard(symbolId, col, row, symbolRect, gameManager);
        }
    }

    private SpineAnimController GetSpineController(int column, int row)
    {
        if (column < 0 || column >= ReelCount || row < 0 || row >= VisibleRowCount) return null;
        return symbolControllers[column, row];
    }

    private bool TryPrepareSymbolAnimation(int column, int row, out SpineAnimController controller, bool landing = false)
    {
        controller = IsCoffinVisible(column) ? null : GetSpineController(column, row);
        if (controller == null || GetNormalResultImage(column, row) == null ||
            animationCells[column, row] == null || currentDisplayMatrix == null ||
            column >= currentDisplayMatrix.Count || currentDisplayMatrix[column] == null ||
            row >= currentDisplayMatrix[column].Count)
            return false;

        int symbolId = currentDisplayMatrix[column][row];
        if (symbolId < 0 || symbolId >= symbolSpineAssets.Length) return false;

        SkeletonDataAsset asset = landing ? landingSpineAssets[symbolId] : symbolSpineAssets[symbolId];
        string animationName = landing ? landingAnimationNames[symbolId] : symbolAnimationNames[symbolId];
        if (asset == null || string.IsNullOrEmpty(animationName)) return false;

        controller.gameObject.SetActive(true);
        if (!controller.BeginSynchronizedPlayback(asset, animationName, loop: !landing))
        {
            controller.Stop();
            controller.gameObject.SetActive(false);
            SetNormalResultVisible(column, row, true);
            return false;
        }

        SetNormalResultVisible(column, row, false);
        return true;
    }

    private bool HasValidWinBoxes(bool logErrors)
    {
        if (winBoxRoot == null)
        {
            if (logErrors)
                Debug.LogError("[SlotView] Assign the Winbox parent object.", this);
            return false;
        }

        if (winBoxImages == null || winBoxImages.Count != ReelCount)
        {
            if (logErrors)
                Debug.LogError($"[SlotView] Assign {ReelCount} existing Winbox reels, with {VisibleRowCount} row Images per reel.", this);
            return false;
        }

        HashSet<Image> assignedImages = new HashSet<Image>();
        for (int column = 0; column < ReelCount; column++)
        {
            List<Image> images = winBoxImages[column]?.images;
            if (images == null || images.Count != VisibleRowCount)
            {
                if (logErrors)
                    Debug.LogError($"[SlotView] Winbox reel {column + 1} must contain Images 1 through 4 in row order.", this);
                return false;
            }

            for (int row = 0; row < VisibleRowCount; row++)
            {
                if (images[row] == null || !images[row].transform.IsChildOf(winBoxRoot.transform) ||
                    !assignedImages.Add(images[row]))
                {
                    if (logErrors)
                        Debug.LogError($"[SlotView] Winbox on reel {column + 1}, row {row + 1} must be a unique Image under the Winbox parent.", this);
                    return false;
                }
            }
        }

        return true;
    }

    private ImageAnimation SetWinBoxVisible(int column, int row, bool visible)
    {
        if (winBoxImages == null || column < 0 || column >= winBoxImages.Count)
            return null;

        List<Image> images = winBoxImages[column]?.images;
        if (images == null || row < 0 || row >= images.Count)
            return null;

        Image box = images[row];
        if (box == null) return null;

        if (IsCoffinVisible(column))
            visible = false;

        if (visible && gameManager?.gameConfig?.scatterSymbolId is int scatterId &&
            currentDisplayMatrix != null && column < currentDisplayMatrix.Count &&
            currentDisplayMatrix[column] is List<int> symbols &&
            row < symbols.Count && symbols[row] == scatterId)
        {
            visible = false;
        }

        box.raycastTarget = false;
        box.gameObject.SetActive(visible);
        if (!visible) return null;

        ImageAnimation animation = box.GetComponent<ImageAnimation>();
        animation?.BeginSynchronizedPlayback();
        return animation;
    }

    private void HideAllWinBoxes()
    {
        if (winBoxImages == null) return;

        foreach (ReelImages reel in winBoxImages)
        {
            if (reel?.images == null) continue;

            foreach (Image box in reel.images)
            {
                if (box == null) continue;
                box.raycastTarget = false;
                box.gameObject.SetActive(false);
            }
        }
    }

    private void BuildSymbolSpriteArray()
    {
        blurredSprites.Clear();
        int count = 0;
        foreach (SymbolVisual visual in symbolVisuals)
            if (visual != null) count = Mathf.Max(count, visual.symbolId + 1);

        symbolSprites = new Sprite[count];
        symbolSpineAssets = new SkeletonDataAsset[count];
        symbolAnimationNames = new string[count];
        landingSpineAssets = new SkeletonDataAsset[count];
        landingAnimationNames = new string[count];
        var assignedIds = new HashSet<int>();
        foreach (SymbolVisual visual in symbolVisuals)
        {
            if (visual == null || visual.symbolId < 0 || !assignedIds.Add(visual.symbolId))
            {
                Debug.LogError("[SlotView] Symbol visuals must have unique nonnegative server IDs.", this);
                continue;
            }

            symbolSprites[visual.symbolId] = visual.sprite;
            if (visual.sprite != null && visual.blurredSprite != null)
                blurredSprites[visual.sprite] = visual.blurredSprite;
            symbolSpineAssets[visual.symbolId] = visual.spineAsset;
            symbolAnimationNames[visual.symbolId] = visual.animationName;
            landingSpineAssets[visual.symbolId] = visual.landingSpineAsset != null
                ? visual.landingSpineAsset : visual.spineAsset;
            landingAnimationNames[visual.symbolId] = visual.landingAnimationName;
            if (visual.sprite == null)
                Debug.LogError($"[SlotView] Assign the sprite for symbol ID {visual.symbolId}.", this);
        }
    }

    private void InitializeReels()
    {
        int rowCount = VisibleRowCount;
        reelCycleCount.Clear();

        currentDisplayMatrix = new List<List<int>>();
        for (int col = 0; col < ReelCount; col++)
        {
            RectTransform reel = reelTransforms[col] as RectTransform;
            if (reel != null) reelRestingY[col] = reel.anchoredPosition.y;
            List<Image> strip = reelImagesList[col].images;
            VerticalLayoutGroup layout = reel != null ? reel.GetComponent<VerticalLayoutGroup>() : null;
            float step = strip.Count > 0 && strip[0] != null
                ? strip[0].rectTransform.rect.height + (layout != null ? layout.spacing : 0f)
                : 1f;
            reelTravelDistances[col] = Mathf.Max(1f, (strip.Count - VisibleRowCount) * step);
            var defaultCol = new List<int>();
            for (int r = 0; r < rowCount; r++)
            {
                Image sceneImage = GetNormalResultImage(col, r);
                defaultCol.Add(GetSymbolId(sceneImage != null ? sceneImage.sprite : null));
            }
            currentDisplayMatrix.Add(defaultCol);
            reelCycleCount.Add(0);
        }
    }

    #endregion

    #region Symbol Display

    private void SetResultSymbols(int columnIndex, List<int> visibleSymbolIds)
    {
        if (reelImagesList == null || columnIndex < 0 || columnIndex >= reelImagesList.Count)
        {
            Debug.LogError($"SetResultSymbols: Invalid column index {columnIndex}");
            return;
        }

        int rowCount = VisibleRowCount;

        if (visibleSymbolIds == null || visibleSymbolIds.Count != rowCount)
        {
            Debug.LogError($"SetResultSymbols: Invalid visibleSymbolIds count {visibleSymbolIds?.Count}, expected {rowCount}");
            return;
        }

        for (int row = 0; row < rowCount; row++)
        {
            Image resultImage = GetNormalResultImage(columnIndex, row);
            if (resultImage != null)
            {
                int symbolId = visibleSymbolIds[row];
                resultImage.gameObject.SetActive(true);
                resultImage.enabled = true;
                resultImage.sprite = GetSymbolSprite(symbolId);
                resultImage.preserveAspect = true;
                resultImage.transform.localScale = Vector3.one;
                Color color = resultImage.color;
                resultImage.color = new Color(color.r, color.g, color.b, 1f);
            }
        }
    }

    private Image GetNormalResultImage(int column, int row)
    {
        if (resultImages == null || column < 0 || column >= resultImages.Count) return null;
        List<Image> rows = resultImages[column]?.images;
        return rows != null && row >= 0 && row < rows.Count ? rows[row] : null;
    }

    private void HideAnimationColumn(int column)
    {
        if (column < 0 || column >= ReelCount) return;

        for (int row = 0; row < VisibleRowCount; row++)
        {
            ResetSymbolScale(column, row);
        }
    }

    private void SetNormalResultVisible(int column, int row, bool visible)
    {
        Image image = GetNormalResultImage(column, row);
        if (image == null) return;

        image.DOKill();
        Color color = image.color;
        image.color = new Color(color.r, color.g, color.b, 1f);
        // Keep the cell in the VerticalLayoutGroup when its overlay is shown.
        image.enabled = visible;
    }

    private void StopAnimationOverlays()
    {
        HideAllWinBoxes();
        for (int col = 0; col < ReelCount; col++)
            HideAnimationColumn(col);
    }

    private Sprite GetSymbolSprite(int symbolId)
    {
        if (symbolSprites == null || symbolSprites.Length == 0)
        {
            BuildSymbolSpriteArray();
        }

        if (symbolSprites == null || symbolSprites.Length == 0)
        {
            Debug.LogError("[SlotView] symbolSprites array is null or empty after BuildSymbolSpriteArray!");
            return null;
        }

        // Symbol IDs are supplied by game:init and mapped in the scene.
        if (symbolId < 0 || symbolId >= symbolSprites.Length)
        {
            Debug.LogWarning($"[SlotView] Invalid symbolId {symbolId}, using default sprite 0. Total sprites: {symbolSprites.Length}");
            return symbolSprites[0];
        }

        if (symbolSprites[symbolId] == null)
        {
            Debug.LogError($"[SlotView] Symbol sprite for ID {symbolId} is null!");
            return symbolSprites[0];
        }

        return symbolSprites[symbolId];
    }

    private int GetSymbolId(Sprite sprite)
    {
        if (sprite != null && symbolSprites != null)
        {
            for (int symbolId = 0; symbolId < symbolSprites.Length; symbolId++)
            {
                if (symbolSprites[symbolId] == sprite) return symbolId;
            }
        }

        return 0;
    }

    #endregion

    #region Twin Reel Presentation

    internal void SetTwinReelsForResult(IReadOnlyList<int> reels)
    {
        pendingTwinBoxIndex = -1;
        twinReelRevealPending = false;
        if (!isActiveAndEnabled || reels == null || reels.Count != 2) return;

        int left = Mathf.Min(reels[0], reels[1]);
        int right = Mathf.Max(reels[0], reels[1]);
        if (left < 0 || right >= ReelCount || right != left + 1 ||
            left >= twinReelBoxes.Length || twinReelBoxes[left] == null)
            return;

        pendingTwinBoxIndex = left;
        twinReelRevealPending = true;
        if (activeTwinReelBox == null)
            ShowPendingTwinReelBox();
    }

    private void FadeOutTwinReelBox()
    {
        pendingTwinBoxIndex = -1;
        twinReelRevealPending = false;
        CanvasGroup box = activeTwinReelBox;
        if (box == null) return;

        twinReelFade?.Kill();
        twinReelFade = box.DOFade(0f, twinReelFadeDuration).SetEase(Ease.Linear)
            .OnComplete(() =>
            {
                box.gameObject.SetActive(false);
                activeTwinReelBox = null;
                twinReelFade = null;
                ShowPendingTwinReelBox();
            });
    }

    private void ShowPendingTwinReelBox()
    {
        if (pendingTwinBoxIndex < 0 || !isActiveAndEnabled) return;

        CanvasGroup box = twinReelBoxes[pendingTwinBoxIndex];
        pendingTwinBoxIndex = -1;
        if (box == null)
        {
            twinReelRevealPending = false;
            return;
        }

        activeTwinReelBox = box;
        box.alpha = 0f;
        box.gameObject.SetActive(true);
        twinReelFade = box.DOFade(1f, twinReelFadeDuration).SetEase(Ease.Linear)
            .OnComplete(() =>
            {
                twinReelFade = null;
                twinReelRevealPending = false;
            });
    }

    internal void ClearTwinReelBox()
    {
        pendingTwinBoxIndex = -1;
        twinReelRevealPending = false;
        twinReelFade?.Kill();
        twinReelFade = null;
        if (activeTwinReelBox != null)
        {
            activeTwinReelBox.alpha = 0f;
            activeTwinReelBox.gameObject.SetActive(false);
        }
        activeTwinReelBox = null;
    }

    #endregion

    #region Wild Reel Presentation

    internal void ShowPendingWildSpins(IReadOnlyList<int> counts)
    {
        ResetWildReelExpiry();
        wildSpinsAtStart = null;
        wildRevealEndsAt = 0f;

        for (int column = 0; column < ReelCount && column < wildReelViews.Length; column++)
        {
            SetWildReel(column, false, counts?[column]);
        }
    }

    private bool IsCoffinVisible(int column)
    {
        return column >= 0 && column < wildReelViews.Length &&
            wildReelViews[column]?.coffin != null && wildReelViews[column].coffin.gameObject.activeSelf;
    }

    private void ApplyWildResultColumn(int column)
    {
        SpinResult result = pendingSpinResult;
        // A Twin Reel can land Wild without owning a Wild Reel award.
        bool covered = wildSpinsAtStart?[column] > 0 &&
            result?.wildReels?.Contains(column) == true;
        bool hasNewAward = result?.batAwardedReels?.Contains(column) == true;
        int? remaining = hasNewAward
            ? wildSpinsAtStart?[column]
            : result?.wildReelSpins?[column];

        if (covered && remaining == 0)
            expiringWildReels[column] = GetBatSocketCount(result.serverPayload?.batSockets, column, 0);

        SetWildReel(column, covered, covered ? remaining : null);
    }

    private void RevealAwardedWildReels()
    {
        SpinResult result = pendingSpinResult;
        if (result?.batAwardedReels == null)
            return;

        foreach (int column in result.batAwardedReels)
            SetWildReel(column, true, result.wildReelSpins[column]);
    }

    internal IEnumerator WaitForWildReveal()
    {
        if (Time.time < wildRevealEndsAt)
            yield return new WaitUntil(() => Time.time >= wildRevealEndsAt);
    }

    private void SetWildReel(int column, bool covered, int? remaining)
    {
        WildReelView view = wildReelViews[column];
        if (view?.coffin == null || view.remainingBadge == null || view.remainingText == null)
            return;

        int count = remaining.GetValueOrDefault();
        bool showBadge = count > 0 || (covered && remaining == 0);
        view.remainingBadge.SetActive(showBadge);
        if (showBadge)
        {
            var digits = new System.Text.StringBuilder();
            foreach (char digit in count.ToString(System.Globalization.CultureInfo.InvariantCulture))
            {
                digits.Append("<sprite name=\"Artboard 2_")
                    .Append(digit - '0' + 1)
                    .Append("\">");
            }

            view.remainingText.text = digits.ToString();
        }

        if (IsCoffinVisible(column) == covered)
            return;

        HideAnimationColumn(column);
        reelTransforms[column].gameObject.SetActive(!covered);
        view.coffin.gameObject.SetActive(covered);

        if (!covered)
        {
            view.coffin.AnimationState?.ClearTracks();
            return;
        }

        view.coffin.AnimationState.ClearTracks();
        view.coffin.Skeleton.SetToSetupPose();
        var reveal = view.coffin.AnimationState.SetAnimation(0, "Pop_Up", false);
        AudioManager.Instance?.PlayWildIcon();
        wildRevealEndsAt = Mathf.Max(wildRevealEndsAt, Time.time + reveal.Animation.Duration);
    }

    internal IEnumerator PlayWildReelExpiry()
    {
        if (expiringWildReels.Count == 0)
            yield break;

        var triggers = new List<(SkeletonGraphic Coffin, Spine.AnimationState State, Spine.TrackEntry Entry)>();
        foreach (int column in expiringWildReels.Keys)
        {
            SkeletonGraphic coffin = wildReelViews[column].coffin;
            if (coffin == null || !coffin.isActiveAndEnabled)
                continue;

            var state = coffin.AnimationState;
            triggers.Add((coffin, state, state.SetAnimation(1, "Trigger", false)));
            playedFinalCoffinTriggers.Add(column);
        }

        if (triggers.Count > 0)
        {
            yield return new WaitUntil(() => triggers.TrueForAll(trigger =>
                trigger.Coffin == null || !trigger.Coffin.isActiveAndEnabled ||
                trigger.State.GetCurrent(1) != trigger.Entry || trigger.Entry.IsComplete));
        }

        foreach (var trigger in triggers)
        {
            if (trigger.Coffin != null && trigger.State.GetCurrent(1) == trigger.Entry)
                trigger.State.SetEmptyAnimation(1, 0.1f);
        }

        const float growDuration = 0.12f;
        const float shrinkDuration = 0.18f;
        Sequence exit = null;

        foreach (int column in expiringWildReels.Keys)
        {
            wildReelViews[column].remainingBadge.SetActive(false);
            if (column >= batReels.Length)
                continue;

            BatReel reel = batReels[column];
            for (int index = 0; index < reel.sockets.Length; index++)
            {
                RectTransform socket = reel.sockets[index];
                if (socket == null || !socket.gameObject.activeSelf)
                    continue;

                exit ??= DOTween.Sequence().Pause();
                exit.Insert(0f, socket.DOScale(reel.socketHomeScales[index] * 1.15f, growDuration)
                    .SetEase(Ease.OutQuad));
                exit.Insert(growDuration, socket.DOScale(Vector3.zero, shrinkDuration)
                    .SetEase(Ease.InQuad));
            }
        }

        if (exit != null)
        {
            wildReelExit = exit;
            yield return exit.Play().WaitForCompletion();
            wildReelExit = null;
        }

        SettleExpiredWildReelSockets();
    }

    private void SettleExpiredWildReelSockets()
    {
        foreach (var expiry in expiringWildReels)
        {
            if (expiry.Key >= batReels.Length)
                continue;

            BatReel reel = batReels[expiry.Key];
            SetBatSocketCount(reel, 0);
            if (expiry.Value > 0)
                SetBatSocketCount(reel, expiry.Value);
        }

        expiringWildReels.Clear();
    }

    private void ResetWildReelExpiry()
    {
        wildReelExit?.Kill();
        wildReelExit = null;
        foreach (int column in expiringWildReels.Keys)
        {
            GameObject badge = wildReelViews[column]?.remainingBadge;
            if (badge != null)
                badge.SetActive(false);
        }

        SettleExpiredWildReelSockets();
        playedFinalCoffinTriggers.Clear();
    }

    #endregion

    #region Bat Collection

    private void BindBatVisuals(int socketCount)
    {
        ResetBatFlights();
        ResetWildReelExpiry();
        ResetBatSockets();
        batReels = System.Array.Empty<BatReel>();
        if (socketCount <= 0 || (batHolder == null && batBar == null)) return;

        if (batHolder == null || batBar == null || batHolder.childCount != ReelCount ||
            batBar.childCount != ReelCount)
        {
            Debug.LogWarning("[SlotView] BatHolder and BatBar need one group per reel.", this);
            return;
        }

        var reels = new BatReel[ReelCount];
        for (int column = 0; column < reels.Length; column++)
        {
            Transform cells = batHolder.GetChild(column);
            Transform sockets = batBar.GetChild(column);
            if (cells.childCount != VisibleRowCount || sockets.childCount != socketCount)
            {
                Debug.LogWarning($"[SlotView] Bat visuals on reel {column} need one cell per row and {socketCount} sockets.", this);
                return;
            }

            var reel = new BatReel(VisibleRowCount, socketCount);
            for (int row = 0; row < reel.cells.Length; row++)
            {
                if (!(cells.GetChild(row) is RectTransform cell)) return;
                reel.cells[row] = new BatCell(cell);
            }
            for (int index = 0; index < reel.sockets.Length; index++)
            {
                if (!(sockets.GetChild(index) is RectTransform socket)) return;
                reel.sockets[index] = socket;
                reel.socketHomeScales[index] = socket.localScale;
            }
            reels[column] = reel;
        }

        for (int column = 0; column < reels.Length; column++)
            reels[column].trail = GetBatFlightTrail(column);

        batReels = reels;
    }

    internal void SyncBatSockets(IReadOnlyList<int> counts)
    {
        for (int column = 0; column < batReels.Length; column++)
            SetBatSocketCount(batReels[column], GetBatSocketCount(counts, column, 0));
    }

    private static int GetBatSocketCount(IReadOnlyList<int> counts, int column, int fallback)
    {
        return counts != null && column < counts.Count ? counts[column] : fallback;
    }

    private int GetBatResultDisplayCount(int column, int resultCount)
    {
        return expiringWildReels.ContainsKey(column)
            ? Mathf.Max(resultCount, GetBatSocketCount(previousBatSocketCounts, column, 0))
            : resultCount;
    }

    private static void SetBatSocketCount(BatReel reel, int count)
    {
        for (int index = 0; index < reel.sockets.Length; index++)
        {
            RectTransform socket = reel.sockets[index];
            if (socket == null) continue;

            socket.gameObject.SetActive(index < count);
            socket.localScale = reel.socketHomeScales[index];
        }
    }

    internal void SetSpinResult(SpinResult result)
    {
        if (isActiveAndEnabled) pendingSpinResult = result;
    }

    private void ShowLandingBats(int column)
    {
        List<List<bool>> bats = pendingSpinResult?.serverPayload?.bats;
        if (column >= batReels.Length || bats == null) return;

        BatCell[] cells = batReels[column].cells;
        for (int row = 0; row < cells.Length && row < bats.Count; row++)
        {
            List<bool> markers = bats[row];
            if (markers != null && column < markers.Count && markers[column])
                cells[row].transform.gameObject.SetActive(true);
        }
    }

    private void UpdateLandingBats(int column, RectTransform reel)
    {
        if (column >= batReels.Length || pendingSpinResult?.serverPayload?.bats == null) return;

        float offset = reel.anchoredPosition.y - reelRestingY[column];
        Vector3 worldOffset = reel.parent.TransformVector(0f, offset, 0f);
        foreach (BatCell cell in batReels[column].cells)
        {
            RectTransform bat = cell.transform;
            if (bat.gameObject.activeSelf)
                bat.anchoredPosition3D = cell.home + bat.parent.InverseTransformVector(worldOffset);
        }
    }

    private void PlayBatFlights(int column)
    {
        ServerPayload payload = pendingSpinResult?.serverPayload;
        if (column >= batReels.Length || payload == null) return;

        BatReel reel = batReels[column];
        int nextSocket = Mathf.Clamp(GetBatSocketCount(previousBatSocketCounts, column, 0), 0, reel.sockets.Length);
        int resultCount = GetBatSocketCount(payload.batSockets, column, nextSocket);
        Sequence flight = null;

        foreach (BatCell cell in reel.cells)
        {
            if (!cell.transform.gameObject.activeSelf) continue;
            if (nextSocket >= reel.sockets.Length)
            {
                ResetBatCell(cell);
                continue;
            }

            if (flight == null)
                flight = DOTween.Sequence();
            AppendBatFlight(flight, cell, reel.sockets[nextSocket], reel.trail);
            nextSocket++;
        }

        if (flight == null)
        {
            SetBatSocketCount(reel, GetBatResultDisplayCount(column, resultCount));
            return;
        }

        // Keep a newly filled socket visible through this result if the server already cleared the count.
        // The next spin restores the authoritative pre-spin count.
        int displayCount = Mathf.Max(resultCount, nextSocket);
        reel.flight = flight.OnComplete(() =>
        {
            SetBatSocketCount(reel, displayCount);
            reel.flight = null;
        });
    }

    private BatFlightTrail GetBatFlightTrail(int column)
    {
        if (batTrailLayer == null)
        {
            batTrailLayer = CreateBatTrailRect(batHolder.parent, "Bat Flight Trails");
            batTrailLayer.SetSiblingIndex(batHolder.GetSiblingIndex());
        }

        while (batTrailLayer.childCount <= column)
        {
            RectTransform reelTrail = CreateBatTrailRect(batTrailLayer, $"Reel {batTrailLayer.childCount + 1}");
            reelTrail.gameObject.AddComponent<BatFlightTrail>();
        }

        BatFlightTrail trail = batTrailLayer.GetChild(column).GetComponent<BatFlightTrail>();
        float trailWindow = batFlightDuration > 0f
            ? Mathf.Clamp01(batTrailLifetime / batFlightDuration)
            : 0f;

        trail.Configure(batTrailStarSprites, trailWindow);
        trail.color = batTrailColor;
        return trail;
    }

    private static RectTransform CreateBatTrailRect(Transform parent, string name)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        return rect;
    }

    private void AppendBatFlight(
        Sequence flight, BatCell cell, RectTransform socket, BatFlightTrail trail)
    {
        RectTransform bat = cell.transform;
        Vector3 startAngles = bat.localEulerAngles;
        Vector3 start = bat.localPosition;
        Vector3 end = bat.parent.InverseTransformPoint(socket.position);
        Vector3 delta = end - start;
        Vector3 center = (start + end) * 0.5f - new Vector3(delta.y, -delta.x, 0f) * 0.5f;

        Vector3 PointOnArc(float progress)
        {
            Vector3 point = center + Quaternion.AngleAxis(90f * progress, Vector3.forward) * (start - center);
            point.z = Mathf.Lerp(start.z, end.z, progress);
            return point;
        }

        Matrix4x4 batToTrail = trail.rectTransform.worldToLocalMatrix * bat.parent.localToWorldMatrix;
        System.Func<float, Vector3> samplePath = time =>
        {
            float progress = DOVirtual.EasedValue(0f, 1f, time, Ease.InOutSine);
            Vector3 point = batToTrail.MultiplyPoint3x4(PointOnArc(progress));
            point.z = 0f;
            return point;
        };

        flight.Append(DOVirtual.Float(0f, 1f, batFlightDuration, time =>
        {
            float progress = DOVirtual.EasedValue(0f, 1f, time, Ease.InOutSine);
            bat.localPosition = PointOnArc(progress);
            bat.localEulerAngles = new Vector3(
                startAngles.x, startAngles.y, Mathf.LerpAngle(startAngles.z, -30f, progress));
            trail.Draw(samplePath, time, batTrailStarSize);
        }).SetEase(Ease.Linear));
        flight.AppendCallback(() =>
        {
            trail.Clear();
            ResetBatCell(cell);
            socket.gameObject.SetActive(true);
        });
    }

    private static void ResetBatCell(BatCell cell)
    {
        RectTransform bat = cell.transform;
        if (bat == null) return;
        bat.gameObject.SetActive(false);
        bat.anchoredPosition3D = cell.home;
        bat.localRotation = cell.homeRotation;
    }

    private void ResetBatFlights()
    {
        AudioManager.Instance?.StopBatFlight();
        pendingSpinResult = null;
        foreach (BatReel reel in batReels)
        {
            reel.flight?.Kill();
            reel.flight = null;
            if (reel.trail != null)
                reel.trail.Clear();
            foreach (BatCell cell in reel.cells)
                ResetBatCell(cell);
        }
    }

    private void ResetBatSockets()
    {
        previousBatSocketCounts = null;
        SyncBatSockets(null);
    }

    private void FinishBatsWithoutFlight()
    {
        List<int> sockets = pendingSpinResult?.serverPayload?.batSockets;
        if (sockets != null)
        {
            for (int column = 0; column < batReels.Length; column++)
            {
                int resultCount = GetBatSocketCount(sockets, column, 0);
                SetBatSocketCount(batReels[column], GetBatResultDisplayCount(column, resultCount));
            }
        }
        RevealAwardedWildReels();
        ResetBatFlights();
    }

    #endregion

    #region Spin Animation

    internal void StartSpin(IReadOnlyList<int> wildSpinsRemaining)
    {
        if (isSpinning || !HasValidResultCells(true)) return;
        if (symbolInfoCard != null) symbolInfoCard.HideCard();

        KillAllTweens();
        wildSpinsAtStart = wildSpinsRemaining;
        FadeOutTwinReelBox();
        previousBatSocketCounts = gameManager?.CurrentServerState?.batSockets;
        SyncBatSockets(previousBatSocketCounts);
        pendingResultMatrix = null;
        isSpinning = true;
        manualStopRequested = false;
        AudioManager.Instance?.PlaySpinningReel();
        DisableAllOverlays();

        for (int column = 0; column < ReelCount; column++)
        {
            reelCycleCount[column] = 0;
            reelHasStopped[column] = false;
            reelResultPrepared[column] = false;
            int? remaining = wildSpinsAtStart?[column];
            SetWildReel(column, remaining > 0, remaining);
            StartReelCycle(column);
        }
    }


    private void StartReelCycle(int columnIndex)
    {
        if (!isSpinning || columnIndex >= reelTransforms.Length) return;

        RectTransform reel = reelTransforms[columnIndex] as RectTransform;
        if (reel == null)
        {
            Debug.LogError($"[SlotView] Reel {columnIndex + 1} needs a RectTransform.");
            return;
        }

        // A one-second base tween lets timeScale express the configured speed.
        const float baseCycleDuration = 1f;
        reelCycleBaseDurations[columnIndex] = baseCycleDuration;
        SetReelY(columnIndex, reelRestingY[columnIndex]);
        Tween cycleTween = reel
            .DOAnchorPosY(reelRestingY[columnIndex] - reelTravelDistances[columnIndex], baseCycleDuration)
            .SetLoops(-1, LoopType.Restart)
            .SetEase(Ease.Flash)
            .OnKill(() => SetReelBlur(columnIndex, false))
            .OnUpdate(() => TryApplyPendingReelResult(columnIndex))
            .OnStepComplete(() =>
            {
                if (!isSpinning) return;

                // Handles a frame that skips over the 95% trigger.
                TryApplyPendingReelResult(columnIndex, force: true);
                reelCycleCount[columnIndex]++;
            });

        if (spinTweens.Count <= columnIndex)
            spinTweens.Add(cycleTween);
        else
            spinTweens[columnIndex] = cycleTween;

        SetReelBlur(columnIndex, true);
        ApplyCurrentSpinSpeedToReel(columnIndex);
    }

    private void SetReelBlur(int column, bool enabled)
    {
        if (reelImagesList == null || column < 0 || column >= reelImagesList.Count) return;
        List<Image> images = reelImagesList[column]?.images;
        if (images == null) return;

        foreach (Image image in images)
        {
            if (image == null) continue;

            image.overrideSprite = enabled && image.sprite != null &&
                blurredSprites.TryGetValue(image.sprite, out Sprite blurred)
                ? blurred
                : null;
        }
    }

    private void TryApplyPendingReelResult(int columnIndex, bool force = false)
    {
        if (!isSpinning ||
            columnIndex < 0 ||
            columnIndex >= reelResultPrepared.Length ||
            reelResultPrepared[columnIndex] ||
            pendingResultMatrix == null ||
            columnIndex >= pendingResultMatrix.Count)
            return;

        List<int> symbols = pendingResultMatrix[columnIndex];
        if (symbols == null || symbols.Count != VisibleRowCount)
            return;

        if (!force)
        {
            RectTransform reel = reelTransforms[columnIndex] as RectTransform;
            if (reel == null) return;

            float progress = Mathf.InverseLerp(
                reelRestingY[columnIndex], reelRestingY[columnIndex] - reelTravelDistances[columnIndex],
                reel.anchoredPosition.y);

            if (progress < ResultAssignmentProgress)
                return;
        }

        SetResultSymbols(columnIndex, symbols);
        if (reelCycleBaseDurations[columnIndex] > 0f)
            SetReelBlur(columnIndex, true);
        reelResultPrepared[columnIndex] = true;
    }

    private void SetReelY(int columnIndex, float y)
    {
        if (reelTransforms == null || columnIndex >= reelTransforms.Length) return;
        RectTransform reel = reelTransforms[columnIndex] as RectTransform;
        if (reel == null) return;
        Vector2 position = reel.anchoredPosition;
        position.y = y;
        reel.anchoredPosition = position;
    }

    private bool SkipStopWaits()
    {
        return manualStopRequested ||
            (gameManager != null && gameManager.currentSpinSpeed == SpinSpeed.QuickSpin);
    }

    private float GetStopTimeScale()
    {
        if (gameManager == null || gameManager.currentSpinSpeed != SpinSpeed.Turbo)
            return 1f;

        return Mathf.Max(1f, turbo.movementSpeed / Mathf.Max(1f, normal.movementSpeed));
    }

    private bool CanPlayScatterAnticipation()
    {
        return !manualStopRequested &&
            (gameManager == null || gameManager.currentSpinSpeed == SpinSpeed.Normal);
    }

    internal void RequestManualStop()
    {
        if (!isSpinning) return;
        manualStopRequested = true;
        StopAllScatterAnticipationVisuals();
    }

    private void OnValidate()
    {
        normal ??= new SpinModeSettings(2, 1800f);
        turbo ??= new SpinModeSettings(2, 2600f);
        quick ??= new SpinModeSettings(1, 5200f);
        foreach (SpinModeSettings settings in new[] { normal, turbo, quick })
        {
            settings.resetsBeforeStopping = Mathf.Max(1, settings.resetsBeforeStopping);
            settings.movementSpeed = Mathf.Max(1f, settings.movementSpeed);
        }
    }

    private void Update()
    {
        if (!isSpinning) return;
        // Inspector edits also take effect during an active spin.
        for (int column = 0; column < ReelCount; column++)
            ApplyCurrentSpinSpeedToReel(column);
    }

    internal void OnSpinSpeedChanged(SpinSpeed speed)
    {
        if (!isSpinning) return;

        if (speed != SpinSpeed.Normal)
        {
            // Anticipation is Normal-only. Fast keeps its first-reel boundary wait;
            // Skip bypasses the boundary and spacing waits.
            StopAllScatterAnticipationVisuals();
        }

        for (int reelIndex = 0; reelIndex < reelCycleBaseDurations.Length; reelIndex++)
        {
            ApplyCurrentSpinSpeedToReel(reelIndex);
        }
    }

    private void ApplyCurrentSpinSpeedToReel(int reelIndex)
    {
        if (reelIndex < 0 || reelIndex >= reelCycleBaseDurations.Length ||
            reelIndex >= spinTweens.Count)
            return;

        Tween reelTween = spinTweens[reelIndex];
        float baseCycleDuration = reelCycleBaseDurations[reelIndex];
        if (baseCycleDuration <= 0f || reelTween == null || !reelTween.IsActive())
            return;

        SpinSpeed speed = gameManager != null
            ? gameManager.currentSpinSpeed
            : SpinSpeed.Normal;
        float targetCycleDuration = GetCycleDurationForSpeed(speed, reelIndex);
        float targetTimeScale = baseCycleDuration / targetCycleDuration;

        reelTween.timeScale = targetTimeScale;
    }

    private SpinModeSettings GetSpinSettings(SpinSpeed speed)
    {
        return speed switch
        {
            SpinSpeed.Turbo => turbo,
            SpinSpeed.QuickSpin => quick,
            _ => normal
        };
    }

    private float GetCycleDurationForSpeed(SpinSpeed speed, int reelIndex)
    {
        return reelTravelDistances[reelIndex] /
            Mathf.Max(1f, GetSpinSettings(speed).movementSpeed);
    }

    #endregion

    #region Stop Spin

    internal void StopSpin(List<List<int>> resultMatrix, System.Action onComplete)
    {
        if (!isSpinning)
        {
            currentDisplayMatrix = resultMatrix;
            for (int col = 0; col < ReelCount; col++)
            {
                SetResultSymbols(col, resultMatrix[col]);
                HideAnimationColumn(col);
                SetReelY(col, reelRestingY[col]);
                ApplyWildResultColumn(col);
            }
            FinishBatsWithoutFlight();
            onComplete?.Invoke();
            return;
        }

        if (stopSpinCoroutine == null)
            stopSpinCoroutine = StartCoroutine(StopSpinSequence(resultMatrix, onComplete, false));
    }

    internal void StopSpinTogether(List<List<int>> resultMatrix, System.Action onComplete)
    {
        if (!isSpinning)
        {
            currentDisplayMatrix = resultMatrix;
            for (int col = 0; col < ReelCount; col++)
            {
                SetResultSymbols(col, resultMatrix[col]);
                HideAnimationColumn(col);
                SetReelY(col, reelRestingY[col]);
                ApplyWildResultColumn(col);
            }
            FinishBatsWithoutFlight();
            onComplete?.Invoke();
            return;
        }

        RequestManualStop();
        if (stopSpinCoroutine == null)
            stopSpinCoroutine = StartCoroutine(StopSpinSequence(resultMatrix, onComplete, true));
    }

    private IEnumerator StopSpinSequence(
        List<List<int>> resultMatrix,
        System.Action onComplete,
        bool stopTogether)
    {
        currentDisplayMatrix = resultMatrix;
        pendingResultMatrix = resultMatrix;
        if (stopTogether) RequestManualStop();

        int stoppedScatterCount = 0;
        for (int column = 0; column < ReelCount; column++)
        {
            int anticipationCount = Mathf.Max(1,
                (gameManager?.gameConfig?.features?.scatter?.minTriggerCount ?? 3) - 1);
            if (CanPlayScatterAnticipation() && stoppedScatterCount == anticipationCount)
                yield return PlayScatterAnticipation(column, scatterAnticipationDuration);

            // Normal requests each reel's next boundary after a pause.
            // Fast uses timed spacing after the first reel's boundary.
            // Skip and manual Stop advance to the next reel after one frame.
            yield return StopSingleReel(column, resultMatrix[column]);
            stoppedScatterCount += CountScatterSymbols(resultMatrix[column]);
        }

        // Landings can overlap because launch spacing can be less than 0.25 seconds.
        // Finish the result after the last reel settles and its presentation finishes.
        yield return new WaitUntil(() => System.Array.TrueForAll(reelHasStopped, stopped => stopped));
        AudioManager.Instance?.StopSpinningReel();
        yield return new WaitUntil(() => System.Array.TrueForAll(
            landingPopups, popup => popup == null || !popup.IsActive()));

        for (int column = 0; column < batReels.Length; column++)
            PlayBatFlights(column);

        if (System.Array.Exists(batReels, reel => reel.flight?.IsActive() == true))
        {
            AudioManager.Instance?.PlayBatFlight();
            yield return new WaitUntil(() => System.Array.TrueForAll(
                batReels, reel => reel.flight?.IsActive() != true));
            AudioManager.Instance?.StopBatFlight();
        }

        RevealAwardedWildReels();
        pendingSpinResult = null;
        isSpinning = false;
        stopSpinCoroutine = null;
        onComplete?.Invoke();
    }

    private IEnumerator StopSingleReel(
        int columnIndex,
        List<int> targetSymbols)
    {
        int cycleWhenRequested = reelCycleCount[columnIndex];
        while (true)
        {
            SpinSpeed speed = gameManager != null
                ? gameManager.currentSpinSpeed
                : SpinSpeed.Normal;
            int requiredResets = Mathf.Max(1, GetSpinSettings(speed).resetsBeforeStopping);
            bool minimumMet = manualStopRequested ||
                reelCycleCount[columnIndex] >= requiredResets;
            bool boundaryReady = SkipStopWaits() ||
                (speed == SpinSpeed.Turbo && columnIndex > 0) ||
                reelCycleCount[columnIndex] > cycleWhenRequested;
            if (minimumMet && boundaryReady && !twinReelRevealPending) break;

            yield return null;
        }

        spinTweens[columnIndex]?.Kill();
        // Prevent live movement-speed changes from scaling the landing tween.
        reelCycleBaseDurations[columnIndex] = 0f;
        SetReelY(columnIndex, reelRestingY[columnIndex] + LandingStartOffset);
        TryApplyPendingReelResult(columnIndex, force: true);
        HideAnimationColumn(columnIndex);

        RectTransform reel = (RectTransform)reelTransforms[columnIndex];
        ShowLandingBats(columnIndex);
        UpdateLandingBats(columnIndex, reel);
        spinTweens[columnIndex] = reel
            .DOAnchorPosY(reelRestingY[columnIndex], LandingDuration / GetStopTimeScale())
            .SetEase(Ease.OutBack)
            .SetSpeedBased(false)
            .OnUpdate(() => UpdateLandingBats(columnIndex, reel))
            .OnComplete(() =>
            {
                UpdateLandingBats(columnIndex, reel);
                ApplyWildResultColumn(columnIndex);
                landingPopups[columnIndex] = PlayLandingPopups(columnIndex);
                reelHasStopped[columnIndex] = true;
                AudioManager.Instance?.PlayReelStop();
                if (CountScatterSymbols(targetSymbols) > 0)
                    AudioManager.Instance?.PlayScatterInReel();
                if (gameManager?.gameConfig != null && targetSymbols.Contains(gameManager.gameConfig.bonusSymbolId))
                    AudioManager.Instance?.PlayBonusIcon();
            });

        float elapsed = 0f;
        while (true)
        {
            yield return null;
            elapsed += Time.deltaTime;

            float stopInterval = gameManager != null &&
                gameManager.currentSpinSpeed == SpinSpeed.Turbo &&
                columnIndex < reelHasStopped.Length - 1
                ? GetCycleDurationForSpeed(SpinSpeed.Normal, columnIndex) * 0.5f
                : NormalStopSpacing / GetStopTimeScale();
            if (elapsed >= stopInterval || SkipStopWaits()) break;
        }
    }

    private int CountScatterSymbols(IReadOnlyList<int> symbols)
    {
        int scatterSymbolId = gameManager?.gameConfig?.scatterSymbolId ?? -1;
        if (scatterSymbolId < 0 || symbols == null) return 0;

        int scatterCount = 0;
        int visibleRowCount = Mathf.Min(VisibleRowCount, symbols.Count);
        for (int row = 0; row < visibleRowCount; row++)
        {
            if (symbols[row] == scatterSymbolId)
            {
                scatterCount++;
            }
        }
        return scatterCount;
    }

    private IEnumerator PlayScatterAnticipation(int reelIndex, float duration)
    {
        if (duration <= 0f || reelIndex <= 0 || reelIndex >= ReelCount || !CanPlayScatterAnticipation())
            yield break;

        reelIsAnticipating[reelIndex] = true;
        ApplyCurrentSpinSpeedToReel(reelIndex);

        GameObject anticipationVisual = GetScatterAnticipationVisual(reelIndex);
        ImageAnimation anticipationAnimation = anticipationVisual != null
            ? anticipationVisual.GetComponent<ImageAnimation>()
            : null;
        if (anticipationVisual != null)
        {
            anticipationVisual.SetActive(true);
            if (anticipationAnimation != null)
            {
                anticipationAnimation.doLoopAnimation = true;
                anticipationAnimation.StopAnimation();
                anticipationAnimation.StartAnimation();
            }
        }

        AudioManager.Instance?.PlayReelTension();

        float elapsed = 0f;
        float fadeDuration = Mathf.Min(scatterAnticipationSoundFadeDuration, duration);
        bool fadeStarted = false;
        while (elapsed < duration && reelIsAnticipating[reelIndex] && CanPlayScatterAnticipation())
        {
            float remaining = duration - elapsed;
            if (!fadeStarted && fadeDuration > 0f && remaining <= fadeDuration)
            {
                fadeStarted = true;
                AudioManager.Instance?.FadeOutReelTension(fadeDuration);
            }

            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        StopScatterAnticipationVisual(reelIndex);
        AudioManager.Instance?.StopReelTension();
        reelIsAnticipating[reelIndex] = false;
        ApplyCurrentSpinSpeedToReel(reelIndex);
    }

    private GameObject GetScatterAnticipationVisual(int reelIndex)
    {
        int anticipationIndex = reelIndex - 1;
        return scatterAnticipationObjects != null &&
            anticipationIndex >= 0 && anticipationIndex < scatterAnticipationObjects.Length
                ? scatterAnticipationObjects[anticipationIndex]
                : null;
    }

    private void StopScatterAnticipationVisual(int reelIndex)
    {
        GameObject anticipationVisual = GetScatterAnticipationVisual(reelIndex);
        if (anticipationVisual == null) return;

        ImageAnimation animation = anticipationVisual.GetComponent<ImageAnimation>();
        if (animation != null)
        {
            animation.doLoopAnimation = false;
            animation.StopAnimation();
        }
        anticipationVisual.SetActive(false);
    }

    private void StopAllScatterAnticipationVisuals()
    {
        AudioManager.Instance?.StopReelTension();

        for (int reelIndex = 0; reelIndex < reelIsAnticipating.Length; reelIndex++)
        {
            reelIsAnticipating[reelIndex] = false;
        }

        if (scatterAnticipationObjects == null) return;

        for (int index = 0; index < scatterAnticipationObjects.Length; index++)
        {
            StopScatterAnticipationVisual(index + 1);
        }
    }


    #endregion

    #region Quick Spin

    internal void QuickStop(List<List<int>> resultMatrix, System.Action onComplete = null)
    {
        StopSpin(resultMatrix, onComplete);
    }

    #endregion

    #region Stop Symbol Animations

    private Tween PlayLandingPopups(int column)
    {
        Canvas.ForceUpdateCanvases();
        Sequence sequence = null;

        for (int row = 0; row < VisibleRowCount; row++)
        {
            if (!TryPrepareSymbolAnimation(column, row, out var controller, landing: true))
                continue;

            sequence ??= DOTween.Sequence();
            int landedRow = row;
            float duration = controller.SynchronizedClipDuration;
            sequence.Join(DOVirtual.Float(0f, duration, duration,
                    elapsed => controller.SetSynchronizedTime(elapsed, duration))
                .SetEase(Ease.Linear)
                .OnComplete(() => ResetSymbolScale(column, landedRow)));
        }

        return sequence?.OnKill(() => landingPopups[column] = null);
    }

    internal void AnimateAllScatters(int loopCount)
    {
        if (currentDisplayMatrix == null) return;

        // Clear any individual hit animations before starting the collective one
        KillWinTweens();

        int actualScatterId = gameManager?.gameConfig != null ? gameManager.gameConfig.scatterSymbolId : -1;
        if (actualScatterId < 0) return;
        
        for (int col = 0; col < ReelCount; col++)
        {
            for (int row = 0; row < currentDisplayMatrix[col].Count; row++)
            {
                if (currentDisplayMatrix[col][row] == actualScatterId)
                {
                    AnimateSymbolSingleLoop(col, row, loopCount);
                }
            }
        }
    }

    internal IEnumerator PlayBonusTrigger(List<ServerLineWinPosition> positions,
        System.Func<bool> continuePlayback)
    {
        var bonusPositions = ResolveBonusTriggerPositions(positions);
        if (bonusPositions.Count == 0 || !continuePlayback())
            yield break;

        KillWinTweens();
        yield return AnimateWinPositions(bonusPositions, 1, continuePlayback, showWinBoxes: false);
    }

    private HashSet<int> ResolveBonusTriggerPositions(List<ServerLineWinPosition> positions)
    {
        var bonusPositions = new HashSet<int>();
        if (currentDisplayMatrix == null || gameManager?.gameConfig == null)
            return bonusPositions;

        int bonusSymbolId = gameManager.gameConfig.bonusSymbolId;
        if (positions != null)
        {
            foreach (var position in positions)
            {
                if (position == null) continue;
                var coordinates = position.position;
                int row = position.row ?? (coordinates?.Count >= 2 ? coordinates[0] : -1);
                int column = position.col ?? (coordinates?.Count >= 2 ? coordinates[1] : -1);
                if (IsLandedBonusSymbol(column, row, bonusSymbolId))
                    bonusPositions.Add(row * ReelCount + column);
            }
        }

        if (bonusPositions.Count == 0)
        {
            for (int column = 0; column < ReelCount; column++)
            {
                for (int row = 0; row < VisibleRowCount; row++)
                {
                    if (IsLandedBonusSymbol(column, row, bonusSymbolId))
                        bonusPositions.Add(row * ReelCount + column);
                }
            }
        }

        return bonusPositions;
    }

    private bool IsLandedBonusSymbol(int column, int row, int symbolId)
    {
        if (column < 0 || column >= ReelCount || column >= currentDisplayMatrix.Count ||
            row < 0 || row >= VisibleRowCount)
            return false;

        var reel = currentDisplayMatrix[column];
        return reel != null && row < reel.Count && reel[row] == symbolId;
    }

    private void AnimateSymbolSingleLoop(int column, int row, int loopCount = 1)
    {
        Canvas.ForceUpdateCanvases();
        if (!TryPrepareSymbolAnimation(column, row, out SpineAnimController controller)) return;

        ImageAnimation winBox = SetWinBoxVisible(column, row, true);
        float loopDuration = Mathf.Max(0.01f, winSymbolLoopDuration);
        float duration = loopDuration * Mathf.Max(1, loopCount);
        float elapsedTime = 0f;
        Tween playback = DOTween.To(
                () => elapsedTime,
                value =>
                {
                    elapsedTime = value;
                    if (value >= duration) return;
                    controller.SetSynchronizedTime(value, loopDuration);
                    winBox?.SetSynchronizedTime(value, loopDuration);
                },
                duration,
                duration)
            .SetEase(Ease.Linear)
            .OnComplete(() => ResetSymbolScale(column, row));
        winTweens.Add(playback);
    }

    #endregion

    #region Win Line Animation

    internal void ShowWinLineAnimation(List<WinLine> winLines, System.Action onComplete)
    {
        // The first phase is the total-win presentation, so line artwork and
        // individual line amounts must start hidden.
        HideWinLinePresentation();

        if (winLines == null || winLines.Count == 0)
        {
            onComplete?.Invoke();
            return;
        }

        KillWinTweens();
        winAnimationCoroutine = StartCoroutine(PlayTwoPhaseWinLines(winLines, onComplete));
    }

    private IEnumerator PlayTwoPhaseWinLines(List<WinLine> winLines, System.Action onComplete)
    {
        const int triggerCycles = 2;
        var allWinPositions = new HashSet<int>();
        var displayWinLines = new List<WinLine>();

        foreach (WinLine line in winLines)
        {
            if (line?.positions == null || line.positions.Count == 0)
                continue;

            allWinPositions.UnionWith(line.positions);
            displayWinLines.Add(line);
        }

        bool freeSpinTrigger = gameManager?.lastResult?.freeSpinData?.isTriggered == true;
        yield return AnimateWinPositions(
            allWinPositions,
            triggerCycles,
            onStarted: () => AudioManager.Instance?.PlayWinningSymbolSounds(displayWinLines));
        AudioManager.Instance?.StopWinningSymbolSounds();

        HideAllWinLineTexts();
        HideWinLinePresentation();

        if (freeSpinTrigger || gameManager?.AreBonusControlsLocked == true || gameManager?.isInFreeSpins == true ||
            gameManager?.isAutoPlaying == true || gameManager?.AreWildSpinControlsLocked == true ||
            displayWinLines.Count == 0)
        {
            KillWinTweens(false);
            winAnimationCoroutine = null;
            onComplete?.Invoke();
            yield break;
        }

        onComplete?.Invoke();

        foreach (WinLine line in displayWinLines)
        {
            AudioManager.Instance?.PlayWinLineSwitch();
            ShowWinLinePresentation(line);
            yield return AnimateWinPositions(line.positions, triggerCycles);
        }

        KillWinTweens(false);
        winAnimationCoroutine = null;
    }

    private IEnumerator AnimateWinPositions(
        IEnumerable<int> flatPositions, int loopCount, System.Func<bool> continuePlayback = null,
        bool showWinBoxes = true, System.Action onStarted = null)
    {
        int reelCount = ReelCount;
        if (flatPositions == null || reelCount == 0) yield break;

        float loopDuration = Mathf.Max(0.01f, winSymbolLoopDuration);
        float duration = loopDuration * Mathf.Max(1, loopCount);
        var active = new List<(int column, int row, SpineAnimController controller, ImageAnimation winBox)>();
        var preparedPositions = new HashSet<int>();
        var triggeredCoffins = new HashSet<int>();
        Canvas.ForceUpdateCanvases();

        foreach (int flatIndex in flatPositions)
        {
            if (flatIndex < 0 || flatIndex >= reelCount * VisibleRowCount ||
                !preparedPositions.Add(flatIndex))
                continue;

            int row = flatIndex / reelCount;
            int column = flatIndex % reelCount;
            if (IsCoffinVisible(column))
            {
                if (showWinBoxes && !playedFinalCoffinTriggers.Contains(column) && triggeredCoffins.Add(column))
                {
                    var state = wildReelViews[column].coffin.AnimationState;
                    var trigger = state.SetAnimation(1, "Trigger", false);
                    state.AddEmptyAnimation(1, 0.1f, trigger.Animation.Duration);
                }

                continue;
            }

            if (TryPrepareSymbolAnimation(column, row, out var controller))
            {
                ImageAnimation winBox = showWinBoxes ? SetWinBoxVisible(column, row, true) : null;
                active.Add((column, row, controller, winBox));
            }
        }

        onStarted?.Invoke();

        if (active.Count == 0)
        {
            yield return new WaitForSeconds(duration);
            yield break;
        }

        float elapsed = 0f;
        while (true)
        {
            yield return null;
            elapsed += Time.deltaTime;
            // The looping Spine track would wrap at the start of the next cycle.
            if (elapsed >= duration || continuePlayback?.Invoke() == false) break;

            foreach (var symbol in active)
            {
                symbol.controller.SetSynchronizedTime(elapsed, loopDuration);
                symbol.winBox?.SetSynchronizedTime(elapsed, loopDuration);
            }
        }

        foreach (var symbol in active)
            ResetSymbolScale(symbol.column, symbol.row);
    }

    private void ShowWinLineTextOnIcon(int col, int row, double winAmount)
    {
        Image symbolImage = GetNormalResultImage(col, row);
        if (symbolImage == null) return;

        Transform textTransform = symbolImage.transform.Find("WinLineText");
        if (textTransform != null)
        {
            var tmpText = textTransform.GetComponent<TMPro.TMP_Text>();
            if (tmpText != null)
            {
                tmpText.text = winAmount.ToString("0.###");
            }
            AnimateTextScaleAppear(textTransform);
        }
    }

    private void HideAllWinLineTexts()
    {
        for (int col = 0; col < ReelCount; col++)
        {
            for (int row = 0; row < VisibleRowCount; row++)
            {
                Image image = GetNormalResultImage(col, row);
                if (image != null)
                {
                    Transform textTransform = image.transform.Find("WinLineText");
                    if (textTransform != null)
                    {
                        textTransform.DOKill();
                        textTransform.localScale = Vector3.one;
                        textTransform.gameObject.SetActive(false);
                    }
                }
            }
        }
    }

    private void ShowWinLinePresentation(WinLine winLine)
    {
        HideWinLinePresentation();
        if (winLine == null || winLine.positions == null || winLine.positions.Count == 0) return;

        // Server lineIndex is zero-based, matching the configured line objects.
        int lineIndex = winLine.lineId;
        if (lineIndex >= 0 && lineIndex < winLineObjects.Count && winLineObjects[lineIndex] != null)
        {
            winLineObjects[lineIndex].SetActive(true);
        }

        int amountRow = GetWinAmountRow(winLine);
        TMPro.TMP_Text amountText = amountRow switch
        {
            0 => winAmountTopText,
            1 => winAmountMidText,
            2 => winAmountLowerMidText,
            _ => winAmountBottomText
        };

        if (amountText != null)
        {
            string amount = winLine.winAmount.ToString(
                "0.###",
                System.Globalization.CultureInfo.InvariantCulture);

            var builder = new System.Text.StringBuilder(amount.Length * 11);

            foreach (char character in amount)
            {
                if (character >= '0' && character <= '9')
                    builder.Append("<sprite=").Append(character - '0').Append('>');
                else if (character == '.')
                    builder.Append("<sprite=10>");
            }

            if (amountText.spriteAsset == null && winAmountTopText != null)
                amountText.spriteAsset = winAmountTopText.spriteAsset;

            amountText.richText = true;
            amountText.text = builder.ToString();
            amountText.gameObject.SetActive(true);
        }
    }

    private int GetWinAmountRow(WinLine winLine)
    {
        int centerReelIndex = gameManager != null && gameManager.gameConfig != null
            ? gameManager.gameConfig.reelCount / 2
            : 2;

        // Use the complete configured payline rather than only the winning
        // symbols. A partial win can stop before the centre reel, while its
        // line still crosses Top, Mid, or Bottom there.
        List<List<int>> paylines = gameManager?.gameConfig?.paylines;
        if (paylines != null &&
            winLine.lineId >= 0 && winLine.lineId < paylines.Count &&
            paylines[winLine.lineId] != null &&
            centerReelIndex >= 0 && centerReelIndex < paylines[winLine.lineId].Count)
        {
            return Mathf.Clamp(paylines[winLine.lineId][centerReelIndex], 0, VisibleRowCount - 1);
        }

        // Safe fallback for incomplete configuration data.
        foreach (int flatIndex in winLine.positions)
        {
            if (flatIndex % ReelCount == centerReelIndex)
            {
                return Mathf.Clamp(flatIndex / ReelCount, 0, VisibleRowCount - 1);
            }
        }

        return Mathf.Clamp(winLine.positions[0] / ReelCount, 0, VisibleRowCount - 1);
    }

    private void HideWinLinePresentation()
    {
        if (winLineObjects != null)
        {
            foreach (GameObject lineObject in winLineObjects)
            {
                if (lineObject != null) lineObject.SetActive(false);
            }
        }

        if (winAmountTopText) winAmountTopText.gameObject.SetActive(false);
        if (winAmountMidText) winAmountMidText.gameObject.SetActive(false);
        if (winAmountLowerMidText) winAmountLowerMidText.gameObject.SetActive(false);
        if (winAmountBottomText) winAmountBottomText.gameObject.SetActive(false);
    }

    private void AnimateTextScaleAppear(Transform textTransform, float popScale = 1.2f, float durationUp = 0.15f, float durationDown = 0.10f)
    {
        if (textTransform == null) return;
        textTransform.DOKill();
        textTransform.localScale = Vector3.zero;
        textTransform.gameObject.SetActive(true);

        Sequence seq = DOTween.Sequence();
        seq.Append(textTransform.DOScale(popScale, durationUp).SetEase(Ease.OutQuad));
        seq.Append(textTransform.DOScale(1.0f, durationDown).SetEase(Ease.InQuad));
        winTweens.Add(seq);
    }
    private void ResetSymbolScale(int col, int row)
    {
        SetWinBoxVisible(col, row, false);
        Image resultImage = GetNormalResultImage(col, row);
        if (resultImage != null)
        {
            resultImage.DOKill();
            resultImage.gameObject.SetActive(true);
            resultImage.transform.localScale = Vector3.one;
            // Restore alpha to full opacity
            Color c = resultImage.color;
            resultImage.color = new Color(c.r, c.g, c.b, 1f);
        }

        SpineAnimController controller = GetSpineController(col, row);
        if (controller != null)
        {
            controller.Stop();
            controller.gameObject.SetActive(false);
        }
        if (resultImage != null && currentDisplayMatrix != null && col < currentDisplayMatrix.Count &&
            currentDisplayMatrix[col] != null && row < currentDisplayMatrix[col].Count)
            resultImage.sprite = GetSymbolSprite(currentDisplayMatrix[col][row]);
        SetNormalResultVisible(col, row, true);
    }


    private void AnimateWinSymbol(int column, int row)
    {
        int loopCount = (gameManager != null && (gameManager.isInFreeSpins || gameManager.isAutoPlaying)) ? 1 : winSymbolLoopCount;
        Sequence sequence = DOTween.Sequence();
        if (winLineBoxToAnimationDelay > 0f)
            sequence.AppendInterval(winLineBoxToAnimationDelay);
        sequence.AppendCallback(() => AnimateSymbolSingleLoop(column, row, loopCount));
        winTweens.Add(sequence);
    }

    internal void PrepareForFreeGamesTransition()
    {
        KillWinTweens();
    }

    private void KillWinTweens(bool stopCoroutine = true)
    {
        AudioManager.Instance?.StopWinningSymbolSounds();
        for (int column = 0; column < ReelCount; column++)
        {
            if (!IsCoffinVisible(column)) continue;

            var state = wildReelViews[column].coffin.AnimationState;
            if (state?.GetCurrent(1) != null)
                state.SetEmptyAnimation(1, 0f);
        }

        HideAllWinBoxes();
        foreach (var tween in winTweens)
        {
            tween?.Kill();
        }
        winTweens.Clear();

        if (stopCoroutine && winAnimationCoroutine != null)
        {
            StopCoroutine(winAnimationCoroutine);
            winAnimationCoroutine = null;
        }

        if (stopCoroutine && loopingWinSymbolsCoroutine != null)
        {
            StopCoroutine(loopingWinSymbolsCoroutine);
            loopingWinSymbolsCoroutine = null;
        }

        StopAnimationOverlays();

        HideAllWinLineTexts();
        HideWinLinePresentation();
    }

    #endregion


    internal List<List<int>> GetCurrentDisplayMatrix()
    {
        return currentDisplayMatrix;
    }

    internal bool IsSpinning()
    {
        return isSpinning;
    }


    private void KillAllTweens()
    {
        ResetBatFlights();
        if (stopSpinCoroutine != null)
        {
            StopCoroutine(stopSpinCoroutine);
            stopSpinCoroutine = null;
        }
        StopAllScatterAnticipationVisuals();

        foreach (var tween in spinTweens)
        {
            tween?.Kill();
        }
        spinTweens.Clear();

        for (int reelIndex = 0; reelIndex < reelCycleBaseDurations.Length; reelIndex++)
        {
            reelCycleBaseDurations[reelIndex] = 0f;
            landingPopups[reelIndex]?.Kill();
            landingPopups[reelIndex] = null;
        }

        KillWinTweens();
        ResetWildReelExpiry();
    }

    #region Cleanup

    internal void CancelSpinPresentation()
    {
        bool wasSpinning = isSpinning;
        isSpinning = false;
        pendingResultMatrix = null;
        KillAllTweens();
        if (wasSpinning)
        {
            AudioManager.Instance?.StopSpinningReel();
            for (int column = 0; column < ReelCount; column++)
                SetReelY(column, reelRestingY[column]);
        }

        ClearTwinReelBox();
        ResetBatSockets();
        ShowPendingWildSpins(null);
    }

    private void OnDisable()
    {
        CancelSpinPresentation();
    }

    private void OnDestroy()
    {
        if (batTrailLayer != null)
            Destroy(batTrailLayer.gameObject);
    }

    #endregion
}

[System.Serializable]
public class ReelImages
{
    public List<Image> images = new List<Image>(16);
}
