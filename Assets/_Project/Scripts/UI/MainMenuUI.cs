using System;
using System.Collections.Generic;
using System.Text;
using ARNgawi.AR;
using ARNgawi.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ARNgawi.UI
{
    /// <summary>
    /// Referensi UI satu slot pemain pada Menu Utama.
    /// </summary>
    [Serializable]
    public class PlayerSlotUI
    {
        public GameObject slotRoot;
        public TMP_InputField nameInput;
        public Toggle botToggle;
        public Image colorIndicator;
        public Color defaultColor = Color.white;
    }

    /// <summary>
    /// Mengelola Menu Utama: jumlah pemain (2-4), toggle Bot (minimal 1 manusia), nama pemain,
    /// pilihan Mode Main / Mode Kuis Meme, tombol Lanjutkan & Riwayat Skor Lokal (SaveSystem),
    /// serta tombol Tutorial (?).
    /// </summary>
    public class MainMenuUI : MonoBehaviour
    {
        private enum PendingMatchAction
        {
            None = 0,
            NewGame = 1,
            ContinueSave = 2
        }

        [Header("Referensi Sistem")]
        [SerializeField]
        private GameObject menuRoot;

        [SerializeField]
        private GameManager gameManager;

        [SerializeField]
        private MarkerlessBoardPlacer boardPlacer;

        [SerializeField]
        private GameHUD gameHud;

        [Header("Konfigurasi Pemain & Mode")]
        [SerializeField]
        private TMP_Dropdown playerCountDropdown;

        [SerializeField]
        private PlayerSlotUI[] playerSlots = new PlayerSlotUI[4];

        [SerializeField]
        private TMP_Dropdown modeDropdown;

        [SerializeField]
        private TMP_Text validationWarningText;

        [Header("Tombol Utama")]
        [SerializeField]
        private Button startNewButton;

        [SerializeField]
        private Button continueButton;

        [SerializeField]
        private Button historyButton;

        [SerializeField]
        private Button tutorialButton;

        [Header("Panel Riwayat Skor Lokal")]
        [SerializeField]
        private GameObject historyPanelRoot;

        [SerializeField]
        private TMP_Text historyListText;

        [SerializeField]
        private Button closeHistoryButton;

        [SerializeField]
        private Button clearHistoryButton;

        [Min(1)]
        [SerializeField]
        private int maxHistoryEntries = 10;

        [Header("Opsi Tampilan Awal")]
        [SerializeField]
        private bool showOnStart = true;

        private static readonly Color[] FallbackColors =
        {
            new Color(0.92f, 0.24f, 0.24f, 1f),
            new Color(0.18f, 0.52f, 0.95f, 1f),
            new Color(0.18f, 0.76f, 0.36f, 1f),
            new Color(0.96f, 0.78f, 0.14f, 1f)
        };

        private SaveSystem saveSystem;
        private int selectedPlayerCount = 2;
        private GameMode selectedMode = GameMode.Classic;
        private bool suppressToggleCallback;

        private PendingMatchAction pendingAction = PendingMatchAction.None;
        private GameMode lastUsedMode = GameMode.Classic;
        private readonly List<PlayerSetupData> lastUsedPlayerSetups = new List<PlayerSetupData>(4);

        public bool IsOpen => menuRoot != null && menuRoot.activeSelf;

        /// <summary>
        /// Dipicu saat user menekan tombol '?' Tutorial di Menu Utama.
        /// </summary>
        public event Action OnTutorialRequested;

        /// <summary>
        /// Dipicu saat user memulai permainan baru dari Menu Utama.
        /// </summary>
        public event Action<GameMode, List<PlayerSetupData>> OnNewGameRequested;

        private void Awake()
        {
            saveSystem ??= new SaveSystem();
            ResolveReferences();
            InitializeDropdownsAndSlots();

            if (historyPanelRoot != null)
            {
                historyPanelRoot.SetActive(false);
            }

            if (validationWarningText != null)
            {
                validationWarningText.text = string.Empty;
            }
        }

        private void Start()
        {
            if (showOnStart)
            {
                ShowMenu();
            }
            else
            {
                RefreshMenuState();
            }
        }

        private void OnEnable()
        {
            ResolveReferences();
            BindListeners();
            RefreshMenuState();
        }

        private void OnDisable()
        {
            UnbindListeners();
        }

        /// <summary>
        /// Membuka Menu Utama, menyembunyikan HUD/riwayat sementara, dan menyegarkan status save lokal.
        /// </summary>
        public void ShowMenu()
        {
            pendingAction = PendingMatchAction.None;

            if (menuRoot != null)
            {
                menuRoot.SetActive(true);
            }

            if (historyPanelRoot != null)
            {
                historyPanelRoot.SetActive(false);
            }

            if (gameHud != null)
            {
                gameHud.HideHUD();
            }

            RefreshMenuState();
        }

        /// <summary>
        /// Menutup Menu Utama.
        /// </summary>
        public void HideMenu()
        {
            if (historyPanelRoot != null)
            {
                historyPanelRoot.SetActive(false);
            }

            if (menuRoot != null)
            {
                menuRoot.SetActive(false);
            }
        }

        /// <summary>
        /// Membatalkan antrean mulai otomatis jika pemain kembali ke menu sebelum menaruh papan AR.
        /// </summary>
        public void CancelPendingMatchStart()
        {
            pendingAction = PendingMatchAction.None;
        }

        /// <summary>
        /// Menyegarkan status tombol Lanjutkan berdasarkan SaveSystem dan tampilan slot aktif.
        /// </summary>
        public void RefreshMenuState()
        {
            saveSystem ??= new SaveSystem();
            bool hasSave = gameManager != null ? gameManager.HasSavedGame() : saveSystem.HasActiveSave();

            if (continueButton != null)
            {
                continueButton.interactable = hasSave;
            }

            UpdateActivePlayerSlots();
        }

        /// <summary>
        /// Mengatur jumlah pemain aktif (2-4) dari UI atau skrip lain.
        /// </summary>
        public void SetPlayerCount(int count)
        {
            selectedPlayerCount = Mathf.Clamp(count, 2, 4);

            if (playerCountDropdown != null)
            {
                int targetIndex = selectedPlayerCount - 2;
                if (playerCountDropdown.value != targetIndex)
                {
                    playerCountDropdown.SetValueWithoutNotify(targetIndex);
                }
            }

            UpdateActivePlayerSlots();
            EnsureAtLeastOneHumanSlot(-1);
        }

        /// <summary>
        /// Mengatur mode permainan (Mode Main / Mode Kuis Meme).
        /// </summary>
        public void SetGameMode(GameMode mode)
        {
            selectedMode = mode;
            if (modeDropdown != null)
            {
                int targetIndex = mode == GameMode.MemeQuiz ? 1 : 0;
                if (modeDropdown.value != targetIndex)
                {
                    modeDropdown.SetValueWithoutNotify(targetIndex);
                }
            }
        }

        /// <summary>
        /// Mengulang pertandingan menggunakan konfigurasi pemain & mode terakhir (dipanggil WinPanelUI).
        /// </summary>
        public bool RestartLastMatch()
        {
            if (gameManager == null || lastUsedPlayerSetups.Count < 2)
            {
                return false;
            }

            HideMenu();
            if (gameHud != null)
            {
                gameHud.ShowHUD();
            }

            if (boardPlacer != null && !boardPlacer.IsBoardPlaced)
            {
                pendingAction = PendingMatchAction.NewGame;
                return true;
            }

            return gameManager.StartNewGame(lastUsedMode, lastUsedPlayerSetups);
        }

        private void HandleStartNewClicked()
        {
            if (gameManager == null)
            {
                Debug.LogError("[MainMenuUI] GameManager tidak ditemukan di scene.", this);
                return;
            }

            List<PlayerSetupData> setups = BuildValidatedPlayerSetups();
            if (setups.Count < 2)
            {
                SetWarning("Minimal diperlukan 2 pemain.");
                return;
            }

            lastUsedMode = selectedMode;
            lastUsedPlayerSetups.Clear();
            lastUsedPlayerSetups.AddRange(setups);

            SetWarning(string.Empty);
            OnNewGameRequested?.Invoke(lastUsedMode, new List<PlayerSetupData>(lastUsedPlayerSetups));

            HideMenu();
            if (gameHud != null)
            {
                gameHud.ShowHUD();
            }

            // Jika papan AR belum diletakkan, tampilkan HUD & tunggu event OnBoardPlaced sebelum spawn pion.
            if (boardPlacer != null && !boardPlacer.IsBoardPlaced)
            {
                pendingAction = PendingMatchAction.NewGame;
                return;
            }

            pendingAction = PendingMatchAction.None;
            gameManager.StartNewGame(lastUsedMode, lastUsedPlayerSetups);
        }

        private void HandleContinueClicked()
        {
            if (gameManager == null || !gameManager.HasSavedGame())
            {
                RefreshMenuState();
                return;
            }

            SetWarning(string.Empty);
            HideMenu();
            if (gameHud != null)
            {
                gameHud.ShowHUD();
            }

            if (boardPlacer != null && !boardPlacer.IsBoardPlaced)
            {
                pendingAction = PendingMatchAction.ContinueSave;
                return;
            }

            pendingAction = PendingMatchAction.None;
            if (!gameManager.ContinueSavedGame())
            {
                ShowMenu();
            }
        }

        private void HandleBoardPlaced(Transform _)
        {
            if (pendingAction == PendingMatchAction.None || gameManager == null)
            {
                return;
            }

            PendingMatchAction actionToRun = pendingAction;
            pendingAction = PendingMatchAction.None;

            if (actionToRun == PendingMatchAction.NewGame)
            {
                if (lastUsedPlayerSetups.Count >= 2)
                {
                    gameManager.StartNewGame(lastUsedMode, lastUsedPlayerSetups);
                }
            }
            else if (actionToRun == PendingMatchAction.ContinueSave)
            {
                if (!gameManager.ContinueSavedGame())
                {
                    ShowMenu();
                }
            }
        }

        private void HandlePlayerCountDropdownChanged(int dropdownIndex)
        {
            SetPlayerCount(dropdownIndex + 2);
        }

        private void HandleModeDropdownChanged(int dropdownIndex)
        {
            selectedMode = dropdownIndex == 1 ? GameMode.MemeQuiz : GameMode.Classic;
        }

        private void HandleBotToggleChanged(int slotIndex, bool isBot)
        {
            if (suppressToggleCallback)
            {
                return;
            }

            if (!EnsureAtLeastOneHumanSlot(slotIndex))
            {
                SetWarning("Minimal harus ada 1 pemain manusia!");
            }
            else
            {
                SetWarning(string.Empty);
            }

            UpdateDefaultSlotNameIfBlank(slotIndex, isBot);
        }

        private void HandleOpenHistoryClicked()
        {
            if (historyPanelRoot != null)
            {
                historyPanelRoot.SetActive(true);
            }

            RenderScoreHistory();
        }

        private void HandleCloseHistoryClicked()
        {
            if (historyPanelRoot != null)
            {
                historyPanelRoot.SetActive(false);
            }
        }

        private void HandleClearHistoryClicked()
        {
            saveSystem ??= new SaveSystem();
            saveSystem.ClearScoreHistory();
            RenderScoreHistory();
        }

        private void HandleTutorialClicked()
        {
            OnTutorialRequested?.Invoke();
        }

        private void RenderScoreHistory()
        {
            if (historyListText == null)
            {
                return;
            }

            saveSystem ??= new SaveSystem();
            ScoreHistoryData history = gameManager != null
                ? gameManager.GetScoreHistory()
                : saveSystem.LoadScoreHistory();

            if (history == null || history.entries == null || history.entries.Count == 0)
            {
                historyListText.text = "Belum ada riwayat pertandingan lokal.";
                return;
            }

            var sb = new StringBuilder();
            int count = Mathf.Min(maxHistoryEntries, history.entries.Count);
            for (int i = 0; i < count; i++)
            {
                ScoreHistoryEntry entry = history.entries[i];
                string botTag = entry.winnerIsBot ? " (Bot)" : string.Empty;
                string modeLabel = entry.gameMode == GameMode.MemeQuiz ? "Mode Kuis Meme" : "Mode Main";
                sb.AppendLine($"{i + 1}. {entry.winnerName}{botTag} — {modeLabel} • {entry.playerCount}P • {entry.totalTurns} giliran");
            }

            historyListText.text = sb.ToString().TrimEnd();
        }

        private List<PlayerSetupData> BuildValidatedPlayerSetups()
        {
            EnsureAtLeastOneHumanSlot(-1);

            var list = new List<PlayerSetupData>(selectedPlayerCount);
            for (int i = 0; i < selectedPlayerCount; i++)
            {
                PlayerSlotUI slot = playerSlots != null && i < playerSlots.Length ? playerSlots[i] : null;
                bool isBot = slot != null && slot.botToggle != null && slot.botToggle.isOn;

                string rawName = slot != null && slot.nameInput != null ? slot.nameInput.text : string.Empty;
                string finalName = string.IsNullOrWhiteSpace(rawName)
                    ? (isBot ? $"Bot {i + 1}" : $"Pemain {i + 1}")
                    : rawName.Trim();

                Color color = GetSlotColor(i, slot);
                list.Add(new PlayerSetupData(finalName, isBot, color));
            }

            return list;
        }

        private bool EnsureAtLeastOneHumanSlot(int changedSlotIndex)
        {
            if (playerSlots == null || playerSlots.Length == 0)
            {
                return true;
            }

            int activeLimit = Mathf.Min(selectedPlayerCount, playerSlots.Length);
            bool hasHuman = false;
            for (int i = 0; i < activeLimit; i++)
            {
                PlayerSlotUI slot = playerSlots[i];
                if (slot != null && (slot.botToggle == null || !slot.botToggle.isOn))
                {
                    hasHuman = true;
                    break;
                }
            }

            if (hasHuman)
            {
                return true;
            }

            int slotToRestore = changedSlotIndex >= 0 && changedSlotIndex < activeLimit ? changedSlotIndex : 0;
            if (playerSlots[slotToRestore] != null && playerSlots[slotToRestore].botToggle != null)
            {
                suppressToggleCallback = true;
                playerSlots[slotToRestore].botToggle.isOn = false;
                suppressToggleCallback = false;
            }

            return false;
        }

        private void UpdateActivePlayerSlots()
        {
            if (playerSlots == null)
            {
                return;
            }

            for (int i = 0; i < playerSlots.Length; i++)
            {
                PlayerSlotUI slot = playerSlots[i];
                if (slot == null)
                {
                    continue;
                }

                bool isActive = i < selectedPlayerCount;
                if (slot.slotRoot != null)
                {
                    slot.slotRoot.SetActive(isActive);
                }

                if (slot.colorIndicator != null)
                {
                    slot.colorIndicator.color = GetSlotColor(i, slot);
                }
            }
        }

        private void InitializeDropdownsAndSlots()
        {
            if (playerCountDropdown != null)
            {
                if (playerCountDropdown.options.Count < 3)
                {
                    playerCountDropdown.ClearOptions();
                    playerCountDropdown.AddOptions(new List<string> { "2 Pemain", "3 Pemain", "4 Pemain" });
                }

                selectedPlayerCount = Mathf.Clamp(playerCountDropdown.value + 2, 2, 4);
            }

            if (modeDropdown != null)
            {
                if (modeDropdown.options.Count < 2)
                {
                    modeDropdown.ClearOptions();
                    modeDropdown.AddOptions(new List<string> { "Mode Main (Klasik)", "Mode Kuis Meme" });
                }

                selectedMode = modeDropdown.value == 1 ? GameMode.MemeQuiz : GameMode.Classic;
            }

            if (playerSlots != null)
            {
                for (int i = 0; i < playerSlots.Length; i++)
                {
                    PlayerSlotUI slot = playerSlots[i];
                    if (slot == null)
                    {
                        continue;
                    }

                    if (slot.defaultColor.a < 0.01f)
                    {
                        slot.defaultColor = FallbackColors[i % FallbackColors.Length];
                    }

                    if (slot.nameInput != null && string.IsNullOrWhiteSpace(slot.nameInput.text))
                    {
                        bool isBot = slot.botToggle != null && slot.botToggle.isOn;
                        slot.nameInput.text = isBot ? $"Bot {i + 1}" : $"Pemain {i + 1}";
                    }
                }
            }

            UpdateActivePlayerSlots();
            EnsureAtLeastOneHumanSlot(-1);
        }

        private void UpdateDefaultSlotNameIfBlank(int slotIndex, bool isBot)
        {
            if (playerSlots == null || slotIndex < 0 || slotIndex >= playerSlots.Length)
            {
                return;
            }

            PlayerSlotUI slot = playerSlots[slotIndex];
            if (slot == null || slot.nameInput == null)
            {
                return;
            }

            string current = slot.nameInput.text.Trim();
            string defaultHuman = $"Pemain {slotIndex + 1}";
            string defaultBot = $"Bot {slotIndex + 1}";

            if (string.IsNullOrEmpty(current) || current == defaultHuman || current == defaultBot)
            {
                slot.nameInput.SetTextWithoutNotify(isBot ? defaultBot : defaultHuman);
            }
        }

        private static Color GetSlotColor(int index, PlayerSlotUI slot)
        {
            if (slot != null && slot.defaultColor.a > 0.01f)
            {
                return slot.defaultColor;
            }

            return FallbackColors[index % FallbackColors.Length];
        }

        private void SetWarning(string message)
        {
            if (validationWarningText != null)
            {
                validationWarningText.text = message;
            }
        }

        private void BindListeners()
        {
            if (playerCountDropdown != null)
            {
                playerCountDropdown.onValueChanged.AddListener(HandlePlayerCountDropdownChanged);
            }

            if (modeDropdown != null)
            {
                modeDropdown.onValueChanged.AddListener(HandleModeDropdownChanged);
            }

            if (playerSlots != null)
            {
                for (int i = 0; i < playerSlots.Length; i++)
                {
                    PlayerSlotUI slot = playerSlots[i];
                    if (slot != null && slot.botToggle != null)
                    {
                        int capturedIdx = i;
                        slot.botToggle.onValueChanged.AddListener(val => HandleBotToggleChanged(capturedIdx, val));
                    }
                }
            }

            if (startNewButton != null)
            {
                startNewButton.onClick.AddListener(HandleStartNewClicked);
            }

            if (continueButton != null)
            {
                continueButton.onClick.AddListener(HandleContinueClicked);
            }

            if (historyButton != null)
            {
                historyButton.onClick.AddListener(HandleOpenHistoryClicked);
            }

            if (closeHistoryButton != null)
            {
                closeHistoryButton.onClick.AddListener(HandleCloseHistoryClicked);
            }

            if (clearHistoryButton != null)
            {
                clearHistoryButton.onClick.AddListener(HandleClearHistoryClicked);
            }

            if (tutorialButton != null)
            {
                tutorialButton.onClick.AddListener(HandleTutorialClicked);
            }

            if (boardPlacer != null)
            {
                boardPlacer.OnBoardPlaced += HandleBoardPlaced;
            }
        }

        private void UnbindListeners()
        {
            if (playerCountDropdown != null)
            {
                playerCountDropdown.onValueChanged.RemoveListener(HandlePlayerCountDropdownChanged);
            }

            if (modeDropdown != null)
            {
                modeDropdown.onValueChanged.RemoveListener(HandleModeDropdownChanged);
            }

            if (playerSlots != null)
            {
                for (int i = 0; i < playerSlots.Length; i++)
                {
                    if (playerSlots[i] != null && playerSlots[i].botToggle != null)
                    {
                        playerSlots[i].botToggle.onValueChanged.RemoveAllListeners();
                    }
                }
            }

            if (startNewButton != null)
            {
                startNewButton.onClick.RemoveListener(HandleStartNewClicked);
            }

            if (continueButton != null)
            {
                continueButton.onClick.RemoveListener(HandleContinueClicked);
            }

            if (historyButton != null)
            {
                historyButton.onClick.RemoveListener(HandleOpenHistoryClicked);
            }

            if (closeHistoryButton != null)
            {
                closeHistoryButton.onClick.RemoveListener(HandleCloseHistoryClicked);
            }

            if (clearHistoryButton != null)
            {
                clearHistoryButton.onClick.RemoveListener(HandleClearHistoryClicked);
            }

            if (tutorialButton != null)
            {
                tutorialButton.onClick.RemoveListener(HandleTutorialClicked);
            }

            if (boardPlacer != null)
            {
                boardPlacer.OnBoardPlaced -= HandleBoardPlaced;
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

            if (gameHud == null)
            {
                gameHud = FindFirstObjectByType<GameHUD>(FindObjectsInactive.Include);
            }
        }
    }
}
