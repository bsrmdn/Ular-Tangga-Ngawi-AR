using System;
using System.Collections.Generic;
using System.Text;
using ARNgawi.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ARNgawi.UI
{
    /// <summary>
    /// Panel kemenangan saat pemain tepat mencapai kotak 100, menampilkan ringkasan hasil,
    /// daftar riwayat pemenang lokal dari SaveSystem, serta tombol Main Lagi dan Kembali ke Menu.
    /// </summary>
    public class WinPanelUI : MonoBehaviour
    {
        [Header("Referensi Sistem")]
        [SerializeField]
        private GameManager gameManager;

        [SerializeField]
        private MainMenuUI mainMenu;

        [SerializeField]
        private GameHUD gameHud;

        [Header("Komponen Panel Menang")]
        [SerializeField]
        private GameObject panelRoot;

        [SerializeField]
        private TMP_Text winnerTitleText;

        [SerializeField]
        private TMP_Text winnerSummaryText;

        [SerializeField]
        private TMP_Text localHistoryText;

        [SerializeField]
        private Button playAgainButton;

        [SerializeField]
        private Button backToMenuButton;

        [Min(1)]
        [SerializeField]
        private int maxHistoryEntriesToDisplay = 5;

        public bool IsOpen { get; private set; }

        /// <summary>
        /// Dipicu saat panel menang dibuka atau ditutup.
        /// </summary>
        public event Action<bool> OnVisibilityChanged;

        private void Awake()
        {
            ResolveReferences();
            SetPanelActive(false);
        }

        private void OnEnable()
        {
            ResolveReferences();

            if (playAgainButton != null)
            {
                playAgainButton.onClick.AddListener(HandlePlayAgainClicked);
            }

            if (backToMenuButton != null)
            {
                backToMenuButton.onClick.AddListener(HandleBackToMenuClicked);
            }

            if (gameManager != null)
            {
                gameManager.OnWin += HandleWin;
                gameManager.OnGameStarted += HandleGameStarted;
                gameManager.OnGameStateChanged += HandleGameStateChanged;
            }
        }

        private void OnDisable()
        {
            if (playAgainButton != null)
            {
                playAgainButton.onClick.RemoveListener(HandlePlayAgainClicked);
            }

            if (backToMenuButton != null)
            {
                backToMenuButton.onClick.RemoveListener(HandleBackToMenuClicked);
            }

            if (gameManager != null)
            {
                gameManager.OnWin -= HandleWin;
                gameManager.OnGameStarted -= HandleGameStarted;
                gameManager.OnGameStateChanged -= HandleGameStateChanged;
            }
        }

        private void HandleWin(WinEventArgs args)
        {
            if (winnerTitleText != null)
            {
                string botTag = args.WinnerIsBot ? " (Bot)" : string.Empty;
                winnerTitleText.text = $"{args.WinnerName}{botTag} Menang!";
            }

            if (winnerSummaryText != null)
            {
                string modeLabel = args.GameMode == GameMode.MemeQuiz ? "Mode Kuis Meme" : "Mode Main (Klasik)";
                winnerSummaryText.text = $"{modeLabel} • Total {args.TotalTurns} giliran\nTepat mencapai kotak 100!";
            }

            PopulateLocalHistory();
            SetPanelActive(true);
        }

        private void HandleGameStarted(GameMode _, IReadOnlyList<PlayerPawn> __)
        {
            SetPanelActive(false);
        }

        private void HandleGameStateChanged(GameState state)
        {
            if (state == GameState.Idle)
            {
                SetPanelActive(false);
            }
        }

        private void HandlePlayAgainClicked()
        {
            SetPanelActive(false);

            if (mainMenu != null && mainMenu.RestartLastMatch())
            {
                return;
            }

            if (gameManager == null || gameManager.Players == null || gameManager.Players.Count < 2)
            {
                return;
            }

            GameMode mode = gameManager.CurrentMode;
            var setups = new List<PlayerSetupData>(gameManager.Players.Count);
            for (int i = 0; i < gameManager.Players.Count; i++)
            {
                PlayerPawn p = gameManager.Players[i];
                if (p != null)
                {
                    setups.Add(new PlayerSetupData(p.PlayerName, p.IsBot, p.PawnColor));
                }
            }

            if (setups.Count >= 2)
            {
                gameManager.StartNewGame(mode, setups);
            }
        }

        private void HandleBackToMenuClicked()
        {
            SetPanelActive(false);

            if (gameManager != null)
            {
                gameManager.ResetMatch();
            }

            if (gameHud != null)
            {
                gameHud.HideHUD();
            }

            if (mainMenu != null)
            {
                mainMenu.ShowMenu();
            }
        }

        private void PopulateLocalHistory()
        {
            if (localHistoryText == null)
            {
                return;
            }

            ScoreHistoryData history = gameManager != null
                ? gameManager.GetScoreHistory()
                : new SaveSystem().LoadScoreHistory();

            if (history == null || history.entries == null || history.entries.Count == 0)
            {
                localHistoryText.text = "Belum ada riwayat kemenangan lokal.";
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine("Riwayat Pemenang Lokal:");
            int count = Mathf.Min(maxHistoryEntriesToDisplay, history.entries.Count);
            for (int i = 0; i < count; i++)
            {
                ScoreHistoryEntry entry = history.entries[i];
                string botTag = entry.winnerIsBot ? " (Bot)" : string.Empty;
                string modeTag = entry.gameMode == GameMode.MemeQuiz ? "Kuis" : "Klasik";
                sb.AppendLine($"{i + 1}. {entry.winnerName}{botTag} — {modeTag} ({entry.totalTurns} giliran)");
            }

            localHistoryText.text = sb.ToString().TrimEnd();
        }

        private void SetPanelActive(bool active)
        {
            if (panelRoot != null)
            {
                panelRoot.SetActive(active);
            }

            if (IsOpen != active)
            {
                IsOpen = active;
                OnVisibilityChanged?.Invoke(IsOpen);
            }
            else
            {
                IsOpen = active;
            }
        }

        private void ResolveReferences()
        {
            if (gameManager == null)
            {
                gameManager = FindFirstObjectByType<GameManager>();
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
