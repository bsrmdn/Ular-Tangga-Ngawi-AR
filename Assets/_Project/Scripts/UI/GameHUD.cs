using System;
using System.Collections;
using System.Collections.Generic;
using ARNgawi.AR;
using ARNgawi.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ARNgawi.UI
{
    /// <summary>
    /// HUD utama selama bermain: indikator giliran, hasil dadu, notifikasi kejadian papan,
    /// tombol Lock/Unlock Papan, Reset Posisi Papan (progres tetap aman), tombol '?' Tutorial,
    /// menu jeda, serta banner panduan scan meja AR.
    /// </summary>
    public class GameHUD : MonoBehaviour
    {
        [Header("Referensi Sistem")]
        [SerializeField]
        private GameObject hudRoot;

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

        [Header("Indikator Giliran & Dadu")]
        [SerializeField]
        private TMP_Text activePlayerNameText;

        [SerializeField]
        private Image activePlayerColorImage;

        [SerializeField]
        private TMP_Text activePlayerTileText;

        [SerializeField]
        private TMP_Text modeIndicatorText;

        [SerializeField]
        private TMP_Text lastDiceText;

        [Header("Notifikasi Singkat")]
        [SerializeField]
        private GameObject notificationRoot;

        [SerializeField]
        private TMP_Text notificationText;

        [Min(0.5f)]
        [SerializeField]
        private float notificationDuration = 2.5f;

        [Header("Panduan Scan Meja AR")]
        [SerializeField]
        private GameObject scanGuideRoot;

        [SerializeField]
        private TMP_Text scanGuideText;

        [SerializeField]
        private string defaultScanGuideMessage = "Gerakkan HP perlahan ke arah meja, lalu tap untuk menaruh papan";

        [SerializeField]
        private string repositionScanGuideMessage = "Gerakkan HP ke meja lalu tap untuk memindahkan papan (progres aman)";

        [Header("Tombol Kontrol HUD")]
        [SerializeField]
        private Button lockBoardButton;

        [SerializeField]
        private TMP_Text lockBoardLabel;

        [SerializeField]
        private Image lockBoardIcon;

        [SerializeField]
        private Sprite lockedSprite;

        [SerializeField]
        private Sprite unlockedSprite;

        [SerializeField]
        private Button resetBoardButton;

        [SerializeField]
        private Button tutorialButton;

        [SerializeField]
        private Button menuPauseButton;

        [Header("Panel Pause / Menu (Opsional)")]
        [SerializeField]
        private GameObject pausePanelRoot;

        [SerializeField]
        private Button resumeButton;

        [SerializeField]
        private Button returnToMenuButton;

        private Coroutine notificationRoutine;

        public bool IsVisible => hudRoot != null && hudRoot.activeSelf;
        public RectTransform LockButtonRect => lockBoardButton != null ? lockBoardButton.GetComponent<RectTransform>() : null;
        public RectTransform RollButtonRect => diceController != null ? diceController.RollButtonRect : null;

        /// <summary>
        /// Dipicu saat user menekan tombol '?' Tutorial di HUD (digunakan TutorialManager di Fase 4).
        /// </summary>
        public event Action OnTutorialRequested;

        private void Awake()
        {
            ResolveReferences();

            if (notificationRoot != null)
            {
                notificationRoot.SetActive(false);
            }

            if (pausePanelRoot != null)
            {
                pausePanelRoot.SetActive(false);
            }

            if (hudRoot != null && (mainMenu == null || mainMenu.IsOpen))
            {
                hudRoot.SetActive(false);
            }
        }

        private void OnEnable()
        {
            ResolveReferences();
            BindListeners();
            RefreshScanGuideState();
            RefreshLockButtonVisual(gestureController != null && gestureController.IsLocked);
            RefreshActivePlayerVisual();
        }

        private void OnDisable()
        {
            UnbindListeners();
            StopNotificationRoutine();
        }

        /// <summary>
        /// Menampilkan HUD permainan dan menyinkronkan status scan AR serta giliran aktif.
        /// </summary>
        public void ShowHUD()
        {
            if (hudRoot != null)
            {
                hudRoot.SetActive(true);
            }

            if (pausePanelRoot != null)
            {
                pausePanelRoot.SetActive(false);
            }

            RefreshScanGuideState();
            RefreshLockButtonVisual(gestureController != null && gestureController.IsLocked);
            RefreshActivePlayerVisual();
            diceController?.RefreshRollButtonState();
        }

        /// <summary>
        /// Menyembunyikan HUD permainan (misal saat kembali ke Menu Utama).
        /// </summary>
        public void HideHUD()
        {
            StopNotificationRoutine();
            if (notificationRoot != null)
            {
                notificationRoot.SetActive(false);
            }

            if (pausePanelRoot != null)
            {
                pausePanelRoot.SetActive(false);
            }

            if (hudRoot != null)
            {
                hudRoot.SetActive(false);
            }
        }

        /// <summary>
        /// Menampilkan pesan notifikasi sementara di HUD.
        /// </summary>
        public void ShowNotification(string message, float duration = -1f)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            if (notificationText != null)
            {
                notificationText.text = message;
            }

            if (notificationRoot != null)
            {
                notificationRoot.SetActive(true);
            }

            StopNotificationRoutine();
            float waitTime = duration > 0f ? duration : notificationDuration;
            notificationRoutine = StartCoroutine(HideNotificationAfterDelayRoutine(waitTime));
        }

        private void HandleGameStarted(GameMode mode, IReadOnlyList<PlayerPawn> _)
        {
            if (modeIndicatorText != null)
            {
                modeIndicatorText.text = mode == GameMode.MemeQuiz ? "Mode Kuis Meme" : "Mode Main";
            }

            if (lastDiceText != null)
            {
                lastDiceText.text = "-";
            }

            RefreshActivePlayerVisual();
            RefreshScanGuideState();
        }

        private void HandleTurnStarted(PlayerPawn activePawn)
        {
            RefreshActivePlayerVisual(activePawn);
        }

        private void HandleDiceRolled(int playerId, int diceValue)
        {
            if (lastDiceText != null)
            {
                lastDiceText.text = diceValue.ToString();
            }

            if (gameManager != null && gameManager.CurrentPlayer != null)
            {
                PlayerPawn pawn = gameManager.CurrentPlayer;
                if (pawn.CurrentTile + diceValue > BoardConfig.TotalTiles)
                {
                    ShowNotification($"Mundur dari {BoardConfig.TotalTiles}! Kelebihan langkah.");
                }
            }
        }

        private void HandleLinkTriggered(int playerId, BoardLink link, BoardLinkType linkType)
        {
            if (linkType == BoardLinkType.Ladder)
            {
                ShowNotification($"Naik Tangga! ({link.fromTile} → {link.toTile})");
            }
            else if (linkType == BoardLinkType.Snake)
            {
                ShowNotification($"Kena Ular! ({link.fromTile} → {link.toTile})");
            }
        }

        private void HandleTurnEnded(TurnEndedEventArgs args)
        {
            if (args.QuizTriggered)
            {
                ShowNotification(args.QuizCorrect
                    ? $"Kuis Benar! +{args.QuizBonusSteps} kotak"
                    : "Kuis Salah! Posisi tetap");
            }

            RefreshActivePlayerVisual();
        }

        private void HandleBoardPlaced(Transform _)
        {
            if (scanGuideRoot != null)
            {
                scanGuideRoot.SetActive(false);
            }

            ShowNotification("Papan terpasang! Atur posisi atau Kunci Papan.");
        }

        private void HandleBoardResetRequested()
        {
            if (scanGuideRoot != null)
            {
                scanGuideRoot.SetActive(true);
            }

            if (scanGuideText != null)
            {
                scanGuideText.text = repositionScanGuideMessage;
            }

            ShowNotification("Pilih titik meja baru untuk memindahkan papan.");
        }

        private void HandleLockStateChanged(bool isLocked)
        {
            RefreshLockButtonVisual(isLocked);
            ShowNotification(isLocked ? "Posisi papan dikunci." : "Posisi papan dibuka (bisa digeser/skala).");
        }

        private void HandleLockButtonClicked()
        {
            if (gestureController != null)
            {
                gestureController.ToggleLock();
            }
        }

        private void HandleResetBoardButtonClicked()
        {
            if (boardPlacer != null)
            {
                boardPlacer.ResetBoardPlacement();
            }
        }

        private void HandleTutorialButtonClicked()
        {
            OnTutorialRequested?.Invoke();
        }

        private void HandleMenuPauseButtonClicked()
        {
            if (pausePanelRoot != null)
            {
                pausePanelRoot.SetActive(!pausePanelRoot.activeSelf);
                return;
            }

            ReturnToMainMenu();
        }

        private void HandleResumeButtonClicked()
        {
            if (pausePanelRoot != null)
            {
                pausePanelRoot.SetActive(false);
            }
        }

        private void ReturnToMainMenu()
        {
            if (pausePanelRoot != null)
            {
                pausePanelRoot.SetActive(false);
            }

            if (mainMenu != null)
            {
                mainMenu.CancelPendingMatchStart();
            }

            if (gameManager != null)
            {
                gameManager.ResetMatch();
            }

            HideHUD();
            if (mainMenu != null)
            {
                mainMenu.ShowMenu();
            }
        }

        private void RefreshActivePlayerVisual(PlayerPawn explicitPawn = null)
        {
            PlayerPawn pawn = explicitPawn != null
                ? explicitPawn
                : (gameManager != null ? gameManager.CurrentPlayer : null);

            if (pawn == null)
            {
                if (activePlayerNameText != null)
                {
                    activePlayerNameText.text = "Menunggu Papan AR...";
                }

                if (activePlayerTileText != null)
                {
                    activePlayerTileText.text = "Kotak: -";
                }

                return;
            }

            if (activePlayerNameText != null)
            {
                activePlayerNameText.text = pawn.IsBot
                    ? $"{pawn.PlayerName} (Bot)"
                    : pawn.PlayerName;
            }

            if (activePlayerColorImage != null)
            {
                activePlayerColorImage.color = pawn.PawnColor;
            }

            if (activePlayerTileText != null)
            {
                activePlayerTileText.text = $"Kotak: {pawn.CurrentTile} / {BoardConfig.TotalTiles}";
            }
        }

        private void RefreshScanGuideState()
        {
            bool boardPlaced = boardPlacer == null || boardPlacer.IsBoardPlaced;
            if (scanGuideRoot != null)
            {
                scanGuideRoot.SetActive(!boardPlaced);
            }

            if (!boardPlaced && scanGuideText != null && string.IsNullOrEmpty(scanGuideText.text))
            {
                scanGuideText.text = defaultScanGuideMessage;
            }
        }

        private void RefreshLockButtonVisual(bool isLocked)
        {
            if (lockBoardLabel != null)
            {
                lockBoardLabel.text = isLocked ? "Buka Papan" : "Kunci Papan";
            }

            if (lockBoardIcon != null)
            {
                Sprite targetSprite = isLocked ? lockedSprite : unlockedSprite;
                if (targetSprite != null)
                {
                    lockBoardIcon.sprite = targetSprite;
                }
            }
        }

        private IEnumerator HideNotificationAfterDelayRoutine(float delay)
        {
            yield return new WaitForSeconds(delay);
            notificationRoutine = null;

            if (notificationRoot != null)
            {
                notificationRoot.SetActive(false);
            }
        }

        private void StopNotificationRoutine()
        {
            if (notificationRoutine != null)
            {
                StopCoroutine(notificationRoutine);
                notificationRoutine = null;
            }
        }

        private void BindListeners()
        {
            if (lockBoardButton != null)
            {
                lockBoardButton.onClick.AddListener(HandleLockButtonClicked);
            }

            if (resetBoardButton != null)
            {
                resetBoardButton.onClick.AddListener(HandleResetBoardButtonClicked);
            }

            if (tutorialButton != null)
            {
                tutorialButton.onClick.AddListener(HandleTutorialButtonClicked);
            }

            if (menuPauseButton != null)
            {
                menuPauseButton.onClick.AddListener(HandleMenuPauseButtonClicked);
            }

            if (resumeButton != null)
            {
                resumeButton.onClick.AddListener(HandleResumeButtonClicked);
            }

            if (returnToMenuButton != null)
            {
                returnToMenuButton.onClick.AddListener(ReturnToMainMenu);
            }

            if (gameManager != null)
            {
                gameManager.OnGameStarted += HandleGameStarted;
                gameManager.OnTurnStarted += HandleTurnStarted;
                gameManager.OnDiceRolled += HandleDiceRolled;
                gameManager.OnLinkTriggered += HandleLinkTriggered;
                gameManager.OnTurnEnded += HandleTurnEnded;
            }

            if (boardPlacer != null)
            {
                boardPlacer.OnBoardPlaced += HandleBoardPlaced;
                boardPlacer.OnBoardResetRequested += HandleBoardResetRequested;
            }

            if (gestureController != null)
            {
                gestureController.OnLockStateChanged += HandleLockStateChanged;
            }
        }

        private void UnbindListeners()
        {
            if (lockBoardButton != null)
            {
                lockBoardButton.onClick.RemoveListener(HandleLockButtonClicked);
            }

            if (resetBoardButton != null)
            {
                resetBoardButton.onClick.RemoveListener(HandleResetBoardButtonClicked);
            }

            if (tutorialButton != null)
            {
                tutorialButton.onClick.RemoveListener(HandleTutorialButtonClicked);
            }

            if (menuPauseButton != null)
            {
                menuPauseButton.onClick.RemoveListener(HandleMenuPauseButtonClicked);
            }

            if (resumeButton != null)
            {
                resumeButton.onClick.RemoveListener(HandleResumeButtonClicked);
            }

            if (returnToMenuButton != null)
            {
                returnToMenuButton.onClick.RemoveListener(ReturnToMainMenu);
            }

            if (gameManager != null)
            {
                gameManager.OnGameStarted -= HandleGameStarted;
                gameManager.OnTurnStarted -= HandleTurnStarted;
                gameManager.OnDiceRolled -= HandleDiceRolled;
                gameManager.OnLinkTriggered -= HandleLinkTriggered;
                gameManager.OnTurnEnded -= HandleTurnEnded;
            }

            if (boardPlacer != null)
            {
                boardPlacer.OnBoardPlaced -= HandleBoardPlaced;
                boardPlacer.OnBoardResetRequested -= HandleBoardResetRequested;
            }

            if (gestureController != null)
            {
                gestureController.OnLockStateChanged -= HandleLockStateChanged;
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
        }
    }
}
