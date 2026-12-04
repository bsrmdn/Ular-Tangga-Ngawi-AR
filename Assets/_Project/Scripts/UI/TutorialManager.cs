using System;
using System.Collections.Generic;
using ARNgawi.AR;
using ARNgawi.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ARNgawi.UI
{
    /// <summary>
    /// Mode operasi tutorial: tidak aktif, pratinjau kartu di Menu Utama, atau Coach Marks kontekstual di HUD AR.
    /// </summary>
    public enum TutorialMode
    {
        None = 0,
        MenuPreview = 1,
        ContextualCoachMarks = 2
    }

    /// <summary>
    /// 4 langkah berurutan panduan bermain AR Ular Tangga: Ngawi Edition.
    /// </summary>
    public enum TutorialStep
    {
        ScanTable = 0,
        PlaceBoard = 1,
        AdjustAndLockBoard = 2,
        RollDice = 3
    }

    /// <summary>
    /// Mengelola tutorial interaktif (Contextual Coach Marks 4 langkah di HUD AR serta pratinjau kartu dari Menu Utama),
    /// menyimpan status di PlayerPrefs, dapat dibuka ulang via tombol '?', dan tidak memblokir sentuhan AR/HUD.
    /// </summary>
    public class TutorialManager : MonoBehaviour
    {
        public const string HasCompletedTutorialKey = "HasCompletedTutorial";

        [Serializable]
        private struct StepContent
        {
            public string title;
            public string description;
        }

        [Header("Referensi Sistem")]
        [SerializeField]
        private GameManager gameManager;

        [SerializeField]
        private MarkerlessBoardPlacer boardPlacer;

        [SerializeField]
        private BoardGestureController gestureController;

        [SerializeField]
        private UIDiceController diceController;

        [SerializeField]
        private MainMenuUI mainMenu;

        [SerializeField]
        private GameHUD gameHud;

        [Tooltip("Opsional: fallback jika tombol '?' tidak terhubung lewat event MainMenuUI/GameHUD.")]
        [SerializeField]
        private Button menuTutorialButton;

        [SerializeField]
        private Button hudTutorialButton;

        [Header("Target Sorotan UI")]
        [SerializeField]
        private RectTransform lockBoardButtonTarget;

        [SerializeField]
        private RectTransform rollDiceButtonTarget;

        [Header("Komponen UI TutorialOverlay")]
        [SerializeField]
        private GameObject overlayRoot;

        [SerializeField]
        private CanvasGroup overlayCanvasGroup;

        [SerializeField]
        private GameObject menuBackdropDim;

        [SerializeField]
        private RectTransform tutorialCardRect;

        [SerializeField]
        private TMP_Text stepBadgeText;

        [SerializeField]
        private TMP_Text titleText;

        [SerializeField]
        private TMP_Text descriptionText;

        [SerializeField]
        private Button prevButton;

        [SerializeField]
        private Button nextButton;

        [SerializeField]
        private TMP_Text nextButtonLabel;

        [SerializeField]
        private Button skipButton;

        [SerializeField]
        private TMP_Text skipButtonLabel;

        [SerializeField]
        private Button activateInteractiveButton;

        [SerializeField]
        private RectTransform highlightFrameRect;

        [SerializeField]
        private CanvasGroup highlightCanvasGroup;

        [Header("Pengaturan Highlight Pulse")]
        [SerializeField]
        private Vector2 highlightPadding = new Vector2(28f, 28f);

        [Min(0.5f)]
        [SerializeField]
        private float pulseSpeed = 4.5f;

        [Range(0f, 0.25f)]
        [SerializeField]
        private float pulseScaleAmplitude = 0.06f;

        [Range(0.1f, 1f)]
        [SerializeField]
        private float minPulseAlpha = 0.55f;

        [Range(0.1f, 1f)]
        [SerializeField]
        private float maxPulseAlpha = 1f;

        private static readonly StepContent[] Steps =
        {
            new StepContent
            {
                title = "Scan Meja",
                description = "Gerakkan HP perlahan mengarah ke meja datar hingga permukaan terdeteksi."
            },
            new StepContent
            {
                title = "Taruh Papan",
                description = "Tap area meja yang terdeteksi untuk meletakkan papan AR."
            },
            new StepContent
            {
                title = "Atur & Kunci Papan",
                description = "Geser 1 jari untuk pindah, 2 jari untuk putar/perbesar. Tekan tombol Kunci Papan jika posisi sudah pas."
            },
            new StepContent
            {
                title = "Lempar Dadu",
                description = "Tekan tombol Lempar Dadu untuk memulai giliranmu!"
            }
        };

        private readonly Vector3[] worldCornersBuffer = new Vector3[4];
        private bool armedInteractiveForNextPlay;
        private bool subscribedToFallbackButtons;

        public TutorialMode CurrentMode { get; private set; } = TutorialMode.None;
        public TutorialStep CurrentStep { get; private set; } = TutorialStep.ScanTable;
        public bool IsActive => CurrentMode != TutorialMode.None && overlayRoot != null && overlayRoot.activeSelf;
        public bool HasCompletedTutorial => PlayerPrefs.GetInt(HasCompletedTutorialKey, 0) == 1;

        /// <summary>
        /// Dipicu saat status tutorial berubah (mode, step).
        /// </summary>
        public event Action<TutorialMode, TutorialStep> OnTutorialStepChanged;

        /// <summary>
        /// Dipicu saat tutorial selesai atau dilewati.
        /// </summary>
        public event Action OnTutorialFinished;

        private void Awake()
        {
            ResolveReferences();
            SetOverlayActive(false);
        }

        private void OnEnable()
        {
            ResolveReferences();
            BindListeners();
        }

        private void OnDisable()
        {
            UnbindListeners();
        }

        private void LateUpdate()
        {
            if (!IsActive || CurrentMode != TutorialMode.ContextualCoachMarks)
            {
                return;
            }

            UpdateHighlightFrame();
        }

        /// <summary>
        /// Membuka pratinjau panduan 4 langkah berbasis kartu dari Menu Utama.
        /// </summary>
        public void OpenMenuPreview()
        {
            CurrentMode = TutorialMode.MenuPreview;
            CurrentStep = TutorialStep.ScanTable;

            SetOverlayActive(true);
            if (overlayCanvasGroup != null)
            {
                overlayCanvasGroup.blocksRaycasts = false;
                overlayCanvasGroup.interactable = true;
            }

            if (menuBackdropDim != null)
            {
                menuBackdropDim.SetActive(true);
            }

            SetHighlightVisible(false);
            RefreshCardVisuals();
        }

        /// <summary>
        /// Memulai panduan interaktif Contextual Coach Marks saat berada di mode bermain/AR.
        /// </summary>
        public void StartContextualTutorial(bool smartJump = true)
        {
            armedInteractiveForNextPlay = false;
            CurrentMode = TutorialMode.ContextualCoachMarks;
            CurrentStep = smartJump ? DetermineContextualStartStep() : TutorialStep.ScanTable;

            SetOverlayActive(true);
            if (overlayCanvasGroup != null)
            {
                // Jangan blokir sentuhan ke dunia AR maupun tombol HUD di luar kartu.
                overlayCanvasGroup.blocksRaycasts = false;
                overlayCanvasGroup.interactable = true;
            }

            if (menuBackdropDim != null)
            {
                menuBackdropDim.SetActive(false);
            }

            RefreshCardVisuals();
            UpdateHighlightFrame();
        }

        /// <summary>
        /// Melewati (Skip) atau menutup tutorial saat ini. Pada mode Contextual Coach Marks,
        /// flag HasCompletedTutorial disimpan ke PlayerPrefs agar tidak muncul otomatis lagi.
        /// </summary>
        public void SkipTutorial()
        {
            if (CurrentMode == TutorialMode.ContextualCoachMarks)
            {
                MarkTutorialCompleted();
            }

            CloseTutorial();
        }

        /// <summary>
        /// Menandai tutorial telah selesai dan menyimpannya ke PlayerPrefs.
        /// </summary>
        public void MarkTutorialCompleted()
        {
            PlayerPrefs.SetInt(HasCompletedTutorialKey, 1);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// Menghapus flag HasCompletedTutorial di PlayerPrefs untuk pengujian ulang tampilan awal.
        /// </summary>
        [ContextMenu("Test: Reset Flag Tutorial (PlayerPrefs)")]
        public void ResetTutorialFlag()
        {
            PlayerPrefs.SetInt(HasCompletedTutorialKey, 0);
            PlayerPrefs.Save();
            Debug.Log("[TutorialManager] HasCompletedTutorial di-reset ke 0.");
        }

        [ContextMenu("Test: Buka Panduan Menu")]
        private void EditorTestOpenMenuPreview()
        {
            OpenMenuPreview();
        }

        private void CloseTutorial()
        {
            bool wasActive = CurrentMode != TutorialMode.None;
            CurrentMode = TutorialMode.None;

            SetHighlightVisible(false);
            if (menuBackdropDim != null)
            {
                menuBackdropDim.SetActive(false);
            }

            SetOverlayActive(false);

            if (wasActive)
            {
                OnTutorialFinished?.Invoke();
            }
        }

        private TutorialStep DetermineContextualStartStep()
        {
            if (boardPlacer != null)
            {
                if (boardPlacer.IsBoardPlaced)
                {
                    if (gestureController != null && gestureController.IsLocked)
                    {
                        return TutorialStep.RollDice;
                    }

                    return TutorialStep.AdjustAndLockBoard;
                }

                if (boardPlacer.HasDetectedFirstPlane)
                {
                    return TutorialStep.PlaceBoard;
                }
            }

            return TutorialStep.ScanTable;
        }

        private void SetStep(TutorialStep step)
        {
            CurrentStep = step;
            RefreshCardVisuals();
            UpdateHighlightFrame();
            OnTutorialStepChanged?.Invoke(CurrentMode, CurrentStep);
        }

        private void RefreshCardVisuals()
        {
            int idx = Mathf.Clamp((int)CurrentStep, 0, Steps.Length - 1);
            StepContent content = Steps[idx];

            if (stepBadgeText != null)
            {
                stepBadgeText.text = $"Langkah {idx + 1}/{Steps.Length}";
            }

            if (titleText != null)
            {
                titleText.text = content.title;
            }

            if (descriptionText != null)
            {
                descriptionText.text = content.description;
            }

            bool isMenu = CurrentMode == TutorialMode.MenuPreview;
            if (prevButton != null)
            {
                prevButton.gameObject.SetActive(isMenu);
                prevButton.interactable = isMenu && idx > 0;
            }

            if (activateInteractiveButton != null)
            {
                activateInteractiveButton.gameObject.SetActive(isMenu);
            }

            if (nextButton != null)
            {
                bool showNext = isMenu || CurrentStep == TutorialStep.AdjustAndLockBoard;
                nextButton.gameObject.SetActive(showNext);
            }

            if (nextButtonLabel != null)
            {
                nextButtonLabel.text = isMenu && idx == Steps.Length - 1 ? "Selesai" : "Lanjut";
            }

            if (skipButton != null)
            {
                skipButton.gameObject.SetActive(true);
            }

            if (skipButtonLabel != null)
            {
                skipButtonLabel.text = isMenu ? "Tutup" : "Lewati";
            }
        }

        private void UpdateHighlightFrame()
        {
            if (highlightFrameRect == null)
            {
                return;
            }

            RectTransform target = CurrentStep switch
            {
                TutorialStep.AdjustAndLockBoard => ResolveLockTarget(),
                TutorialStep.RollDice => ResolveRollTarget(),
                _ => null
            };

            if (target == null || !target.gameObject.activeInHierarchy)
            {
                SetHighlightVisible(false);
                return;
            }

            RectTransform overlayRect = overlayRoot != null ? overlayRoot.GetComponent<RectTransform>() : null;
            if (overlayRect == null)
            {
                SetHighlightVisible(false);
                return;
            }

            SetHighlightVisible(true);

            target.GetWorldCorners(worldCornersBuffer);
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
            Vector2 max = new Vector2(float.MinValue, float.MinValue);

            for (int i = 0; i < 4; i++)
            {
                Vector3 localPoint = overlayRect.InverseTransformPoint(worldCornersBuffer[i]);
                if (localPoint.x < min.x) min.x = localPoint.x;
                if (localPoint.y < min.y) min.y = localPoint.y;
                if (localPoint.x > max.x) max.x = localPoint.x;
                if (localPoint.y > max.y) max.y = localPoint.y;
            }

            Vector2 center = (min + max) * 0.5f;
            Vector2 size = (max - min) + highlightPadding;

            highlightFrameRect.anchoredPosition = center;
            highlightFrameRect.sizeDelta = new Vector2(Mathf.Max(40f, size.x), Mathf.Max(40f, size.y));

            float wave = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * pulseSpeed);
            float scale = 1f + wave * pulseScaleAmplitude;
            highlightFrameRect.localScale = new Vector3(scale, scale, 1f);

            if (highlightCanvasGroup != null)
            {
                highlightCanvasGroup.alpha = Mathf.Lerp(minPulseAlpha, maxPulseAlpha, wave);
            }
        }

        private void SetHighlightVisible(bool visible)
        {
            if (highlightFrameRect != null && highlightFrameRect.gameObject.activeSelf != visible)
            {
                highlightFrameRect.gameObject.SetActive(visible);
            }
        }

        private void SetOverlayActive(bool active)
        {
            if (overlayRoot != null)
            {
                overlayRoot.SetActive(active);
            }
        }

        private RectTransform ResolveLockTarget()
        {
            if (lockBoardButtonTarget != null)
            {
                return lockBoardButtonTarget;
            }

            return gameHud != null ? gameHud.LockButtonRect : null;
        }

        private RectTransform ResolveRollTarget()
        {
            if (rollDiceButtonTarget != null)
            {
                return rollDiceButtonTarget;
            }

            return diceController != null
                ? diceController.RollButtonRect
                : (gameHud != null ? gameHud.RollButtonRect : null);
        }

        // =====================================================================
        // Event Handlers (AR, UI, Gameplay)
        // =====================================================================

        private void HandleMenuTutorialRequested()
        {
            OpenMenuPreview();
        }

        private void HandleHUDTutorialRequested()
        {
            StartContextualTutorial(smartJump: true);
        }

        private void HandleNewGameRequested(GameMode _, List<PlayerSetupData> __)
        {
            if (!HasCompletedTutorial || armedInteractiveForNextPlay)
            {
                StartContextualTutorial(smartJump: true);
            }
        }

        private void HandleGameStarted(GameMode _, IReadOnlyList<PlayerPawn> __)
        {
            if (CurrentMode == TutorialMode.None && (!HasCompletedTutorial || armedInteractiveForNextPlay))
            {
                StartContextualTutorial(smartJump: true);
            }
        }

        private void HandleGameStateChanged(GameState newState)
        {
            if (newState == GameState.Idle && CurrentMode == TutorialMode.ContextualCoachMarks)
            {
                CloseTutorial();
            }
        }

        private void HandleFirstPlaneDetected()
        {
            if (CurrentMode == TutorialMode.ContextualCoachMarks && CurrentStep == TutorialStep.ScanTable)
            {
                SetStep(TutorialStep.PlaceBoard);
            }
        }

        private void HandleBoardPlaced(Transform _)
        {
            if (CurrentMode == TutorialMode.ContextualCoachMarks &&
                (CurrentStep == TutorialStep.ScanTable || CurrentStep == TutorialStep.PlaceBoard))
            {
                SetStep(TutorialStep.AdjustAndLockBoard);
            }
        }

        private void HandleBoardResetRequested()
        {
            if (CurrentMode == TutorialMode.ContextualCoachMarks)
            {
                SetStep(TutorialStep.PlaceBoard);
            }
        }

        private void HandleLockStateChanged(bool isLocked)
        {
            if (CurrentMode == TutorialMode.ContextualCoachMarks &&
                CurrentStep == TutorialStep.AdjustAndLockBoard &&
                isLocked)
            {
                SetStep(TutorialStep.RollDice);
            }
        }

        private void HandleRollButtonPressed()
        {
            if (CurrentMode == TutorialMode.ContextualCoachMarks && CurrentStep == TutorialStep.RollDice)
            {
                MarkTutorialCompleted();
                CloseTutorial();
            }
        }

        private void HandlePrevClicked()
        {
            if (CurrentMode != TutorialMode.MenuPreview)
            {
                return;
            }

            int prevIdx = Mathf.Max(0, (int)CurrentStep - 1);
            SetStep((TutorialStep)prevIdx);
        }

        private void HandleNextClicked()
        {
            if (CurrentMode == TutorialMode.MenuPreview)
            {
                int nextIdx = (int)CurrentStep + 1;
                if (nextIdx >= Steps.Length)
                {
                    CloseTutorial();
                }
                else
                {
                    SetStep((TutorialStep)nextIdx);
                }

                return;
            }

            if (CurrentMode == TutorialMode.ContextualCoachMarks && CurrentStep == TutorialStep.AdjustAndLockBoard)
            {
                SetStep(TutorialStep.RollDice);
            }
        }

        private void HandleActivateInteractiveClicked()
        {
            ResetTutorialFlag();
            armedInteractiveForNextPlay = true;

            if (gameHud != null && gameHud.IsVisible)
            {
                StartContextualTutorial(smartJump: true);
            }
            else
            {
                CloseTutorial();
            }
        }

        private void BindListeners()
        {
            if (prevButton != null)
            {
                prevButton.onClick.AddListener(HandlePrevClicked);
            }

            if (nextButton != null)
            {
                nextButton.onClick.AddListener(HandleNextClicked);
            }

            if (skipButton != null)
            {
                skipButton.onClick.AddListener(SkipTutorial);
            }

            if (activateInteractiveButton != null)
            {
                activateInteractiveButton.onClick.AddListener(HandleActivateInteractiveClicked);
            }

            if (mainMenu != null)
            {
                mainMenu.OnTutorialRequested += HandleMenuTutorialRequested;
                mainMenu.OnNewGameRequested += HandleNewGameRequested;
            }
            else if (menuTutorialButton != null)
            {
                menuTutorialButton.onClick.AddListener(HandleMenuTutorialRequested);
                subscribedToFallbackButtons = true;
            }

            if (gameHud != null)
            {
                gameHud.OnTutorialRequested += HandleHUDTutorialRequested;
            }
            else if (hudTutorialButton != null)
            {
                hudTutorialButton.onClick.AddListener(HandleHUDTutorialRequested);
                subscribedToFallbackButtons = true;
            }

            if (gameManager != null)
            {
                gameManager.OnGameStarted += HandleGameStarted;
                gameManager.OnGameStateChanged += HandleGameStateChanged;
            }

            if (boardPlacer != null)
            {
                boardPlacer.OnFirstPlaneDetected += HandleFirstPlaneDetected;
                boardPlacer.OnBoardPlaced += HandleBoardPlaced;
                boardPlacer.OnBoardResetRequested += HandleBoardResetRequested;
            }

            if (gestureController != null)
            {
                gestureController.OnLockStateChanged += HandleLockStateChanged;
            }

            if (diceController != null)
            {
                diceController.OnRollButtonPressed += HandleRollButtonPressed;
            }
        }

        private void UnbindListeners()
        {
            if (prevButton != null)
            {
                prevButton.onClick.RemoveListener(HandlePrevClicked);
            }

            if (nextButton != null)
            {
                nextButton.onClick.RemoveListener(HandleNextClicked);
            }

            if (skipButton != null)
            {
                skipButton.onClick.RemoveListener(SkipTutorial);
            }

            if (activateInteractiveButton != null)
            {
                activateInteractiveButton.onClick.RemoveListener(HandleActivateInteractiveClicked);
            }

            if (mainMenu != null)
            {
                mainMenu.OnTutorialRequested -= HandleMenuTutorialRequested;
                mainMenu.OnNewGameRequested -= HandleNewGameRequested;
            }

            if (gameHud != null)
            {
                gameHud.OnTutorialRequested -= HandleHUDTutorialRequested;
            }

            if (subscribedToFallbackButtons)
            {
                if (menuTutorialButton != null)
                {
                    menuTutorialButton.onClick.RemoveListener(HandleMenuTutorialRequested);
                }

                if (hudTutorialButton != null)
                {
                    hudTutorialButton.onClick.RemoveListener(HandleHUDTutorialRequested);
                }

                subscribedToFallbackButtons = false;
            }

            if (gameManager != null)
            {
                gameManager.OnGameStarted -= HandleGameStarted;
                gameManager.OnGameStateChanged -= HandleGameStateChanged;
            }

            if (boardPlacer != null)
            {
                boardPlacer.OnFirstPlaneDetected -= HandleFirstPlaneDetected;
                boardPlacer.OnBoardPlaced -= HandleBoardPlaced;
                boardPlacer.OnBoardResetRequested -= HandleBoardResetRequested;
            }

            if (gestureController != null)
            {
                gestureController.OnLockStateChanged -= HandleLockStateChanged;
            }

            if (diceController != null)
            {
                diceController.OnRollButtonPressed -= HandleRollButtonPressed;
            }
        }

        private void ResolveReferences()
        {
            if (gameManager == null)
            {
                gameManager = FindFirstObjectByType<GameManager>();
            }

            if (boardPlacer == null)
            {
                boardPlacer = FindFirstObjectByType<MarkerlessBoardPlacer>();
            }

            if (gestureController == null)
            {
                gestureController = FindFirstObjectByType<BoardGestureController>();
            }

            if (diceController == null)
            {
                diceController = FindFirstObjectByType<UIDiceController>(FindObjectsInactive.Include);
            }

            if (mainMenu == null)
            {
                mainMenu = FindFirstObjectByType<MainMenuUI>(FindObjectsInactive.Include);
            }

            if (gameHud == null)
            {
                gameHud = FindFirstObjectByType<GameHUD>(FindObjectsInactive.Include);
            }
        }
    }
}
