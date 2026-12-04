using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace ARNgawi.Core
{
    /// <summary>
    /// State mesin utama alur permainan Ular Tangga.
    /// </summary>
    public enum GameState
    {
        Idle = 0,
        WaitingForRoll = 1,
        RollingDice = 2,
        MovingPawn = 3,
        ResolvingLink = 4,
        WaitingForQuiz = 5,
        GameOver = 6
    }

    /// <summary>
    /// Data konfigurasi awal satu pemain sebelum pertandingan dimulai.
    /// </summary>
    [Serializable]
    public struct PlayerSetupData
    {
        public string playerName;
        public bool isBot;
        public Color pawnColor;

        public PlayerSetupData(string playerName, bool isBot, Color pawnColor)
        {
            this.playerName = playerName;
            this.isBot = isBot;
            this.pawnColor = pawnColor;
        }
    }

    /// <summary>
    /// Argumen event saat satu giliran selesai dieksekusi (untuk HUD, log, atau leaderboard masa depan).
    /// </summary>
    public struct TurnEndedEventArgs
    {
        public int PlayerId;
        public string PlayerName;
        public bool IsBot;
        public int DiceRoll;
        public int StartTile;
        public int EndTile;
        public int TurnNumber;
        public BoardLinkType TriggeredLinkType;
        public BoardLink TriggeredLink;
        public bool QuizTriggered;
        public bool QuizCorrect;
        public int QuizBonusSteps;
    }

    /// <summary>
    /// Argumen event saat salah satu pemain tepat mencapai kotak 100 dan menang.
    /// </summary>
    public struct WinEventArgs
    {
        public int WinnerId;
        public string WinnerName;
        public bool WinnerIsBot;
        public int TotalTurns;
        public GameMode GameMode;
    }

    /// <summary>
    /// Mengatur state permainan 2-4 pemain (lokal & Bot), aturan pantul kotak 100,
    /// mode Klasik vs Kuis Meme, serta auto-save lokal via SaveSystem.
    /// </summary>
    public class GameManager : MonoBehaviour
    {
        [Header("Referensi Core")]
        [SerializeField]
        private BoardManager boardManager;

        [SerializeField]
        private BoardConfig boardConfig;

        [SerializeField]
        private QuizManager quizManager;

        [Tooltip("Prefab pion opsional. Jika kosong, sistem membuat pion kapsul proporsional secara otomatis.")]
        [SerializeField]
        private PlayerPawn pawnPrefab;

        [Tooltip("Material URP fallback jika pawnPrefab tidak diisi (mencegah warna ungu/magenta di URP).")]
        [SerializeField]
        private Material defaultPawnMaterial;

        [Header("Pengaturan Permainan")]
        [Tooltip("Aktifkan di Fase 3 saat memakai 3D Dice Physics Stage; nonaktifkan di Fase 1 untuk dadu acak instan.")]
        [SerializeField]
        private bool useExternalDiceRoller;

        [Range(0, 1)]
        [SerializeField]
        private int startTile = 1;

        [Min(0.1f)]
        [SerializeField]
        private float botRollDelay = 0.8f;

        [Min(0.1f)]
        [SerializeField]
        private float botQuizThinkDelay = 1.0f;

        [Range(0f, 1f)]
        [SerializeField]
        private float botQuizAccuracy = 0.6f;

        [SerializeField]
        private bool autoSaveEachTurn = true;

        [SerializeField]
        private Color[] defaultPawnColors =
        {
            new Color(0.92f, 0.24f, 0.24f, 1f),
            new Color(0.18f, 0.52f, 0.95f, 1f),
            new Color(0.18f, 0.76f, 0.36f, 1f),
            new Color(0.96f, 0.78f, 0.14f, 1f)
        };

        private readonly List<PlayerPawn> players = new List<PlayerPawn>();
        private SaveSystem saveSystem;
        private Coroutine activeTurnRoutine;
        private Coroutine activeBotRoutine;

        public GameState CurrentState { get; private set; } = GameState.Idle;
        public GameMode CurrentMode { get; private set; } = GameMode.Classic;
        public int CurrentPlayerIndex { get; private set; }
        public int TurnCount { get; private set; }
        public IReadOnlyList<PlayerPawn> Players => players;
        public PlayerPawn CurrentPlayer =>
            players.Count > 0 && CurrentPlayerIndex >= 0 && CurrentPlayerIndex < players.Count
                ? players[CurrentPlayerIndex]
                : null;

        public BoardConfig ActiveConfig =>
            boardConfig != null ? boardConfig : (boardManager != null ? boardManager.Config : null);

        public event Action<GameState> OnGameStateChanged;
        public event Action<GameMode, IReadOnlyList<PlayerPawn>> OnGameStarted;
        public event Action<PlayerPawn> OnTurnStarted;
        public event Action<int> OnDiceRollRequested;
        public event Action<int, int> OnDiceRolled;
        public event Action<int, BoardLink, BoardLinkType> OnLinkTriggered;
        public event Action<TurnEndedEventArgs> OnTurnEnded;
        public event Action<WinEventArgs> OnWin;

        private void Awake()
        {
            saveSystem ??= new SaveSystem();

            if (boardManager == null)
            {
                boardManager = FindFirstObjectByType<BoardManager>();
            }

            if (quizManager == null)
            {
                quizManager = FindFirstObjectByType<QuizManager>();
            }
        }

        /// <summary>
        /// Menghitung urutan kotak langkah demi langkah, termasuk aturan memantul mundur jika melewati kotak 100.
        /// </summary>
        public static List<int> CalculateStepPath(int currentTile, int steps, int maxTile = BoardConfig.TotalTiles)
        {
            var path = new List<int>(Mathf.Max(0, steps));
            if (steps <= 0)
            {
                return path;
            }

            int pos = Mathf.Clamp(currentTile, 0, maxTile);
            int direction = 1;

            for (int i = 0; i < steps; i++)
            {
                if (pos >= maxTile)
                {
                    direction = -1;
                }
                else if (pos <= 1 && direction < 0)
                {
                    direction = 1;
                }

                pos += direction;
                path.Add(pos);
            }

            return path;
        }

        /// <summary>
        /// Mengatur mode apakah dadu dilempar oleh stage fisika eksternal (Fase 3) atau acak internal (Fase 1).
        /// </summary>
        public void SetUseExternalDiceRoller(bool enabled)
        {
            useExternalDiceRoller = enabled;
        }

        /// <summary>
        /// Memulai pertandingan baru untuk 2-4 pemain lokal (dengan opsi Bot).
        /// </summary>
        public bool StartNewGame(GameMode mode, IList<PlayerSetupData> playerSetups)
        {
            if (boardManager == null || ActiveConfig == null)
            {
                Debug.LogError("[GameManager] BoardManager atau BoardConfig belum terpasang.", this);
                return false;
            }

            if (playerSetups == null || playerSetups.Count < 2 || playerSetups.Count > 4)
            {
                Debug.LogError("[GameManager] Jumlah pemain harus antara 2 sampai 4.", this);
                return false;
            }

            ResetMatch();

            CurrentMode = mode;
            CurrentPlayerIndex = 0;
            TurnCount = 0;

            int initialTile = Mathf.Clamp(startTile, 0, 1);
            for (int i = 0; i < playerSetups.Count; i++)
            {
                PlayerSetupData setup = playerSetups[i];
                Color color = setup.pawnColor.a > 0.01f
                    ? setup.pawnColor
                    : GetDefaultColor(i);

                PlayerPawn pawn = CreatePawnInstance(i, setup.playerName);
                pawn.Initialize(i, setup.playerName, setup.isBot, color, boardManager, initialTile, i, playerSetups.Count);
                players.Add(pawn);
            }

            RefreshAllTileOccupancies(immediate: true);

            if (autoSaveEachTurn)
            {
                SaveCurrentProgress(isMatchFinished: false, winnerId: -1);
            }

            OnGameStarted?.Invoke(CurrentMode, players);
            BeginCurrentPlayerTurn();
            return true;
        }

        /// <summary>
        /// Mengecek apakah terdapat save permainan lokal yang belum selesai untuk tombol Lanjutkan.
        /// </summary>
        public bool HasSavedGame()
        {
            saveSystem ??= new SaveSystem();
            return saveSystem.HasActiveSave();
        }

        /// <summary>
        /// Memuat dan melanjutkan permainan terakhir dari JSON lokal.
        /// </summary>
        public bool ContinueSavedGame()
        {
            if (boardManager == null || ActiveConfig == null)
            {
                Debug.LogError("[GameManager] BoardManager atau BoardConfig belum terpasang.", this);
                return false;
            }

            saveSystem ??= new SaveSystem();
            if (!saveSystem.TryLoadGame(out GameSaveData data) || data.isMatchFinished)
            {
                Debug.LogWarning("[GameManager] Tidak ada data permainan aktif yang bisa dilanjutkan.");
                return false;
            }

            ResetMatch();

            CurrentMode = data.gameMode;
            TurnCount = Mathf.Max(0, data.turnCount);
            CurrentPlayerIndex = Mathf.Clamp(data.currentPlayerIndex, 0, data.players.Count - 1);

            for (int i = 0; i < data.players.Count; i++)
            {
                SavedPlayerState saved = data.players[i];
                PlayerPawn pawn = CreatePawnInstance(saved.playerId, saved.playerName);
                pawn.Initialize(
                    saved.playerId,
                    saved.playerName,
                    saved.isBot,
                    saved.pawnColor,
                    boardManager,
                    Mathf.Clamp(saved.currentTile, 0, BoardConfig.TotalTiles),
                    i,
                    data.players.Count);
                pawn.SetQuizStats(saved.quizzesAnswered, saved.quizzesCorrect);
                players.Add(pawn);
            }

            RefreshAllTileOccupancies(immediate: true);
            OnGameStarted?.Invoke(CurrentMode, players);
            BeginCurrentPlayerTurn();
            return true;
        }

        /// <summary>
        /// Mengembalikan riwayat kemenangan lokal dari SaveSystem.
        /// </summary>
        public ScoreHistoryData GetScoreHistory()
        {
            saveSystem ??= new SaveSystem();
            return saveSystem.LoadScoreHistory();
        }

        /// <summary>
        /// Dipanggil oleh tombol HUD "Lempar Dadu" atau otomatis oleh Bot saat giliran menunggu lemparan.
        /// </summary>
        public void RequestRoll()
        {
            if (CurrentState != GameState.WaitingForRoll || CurrentPlayer == null)
            {
                return;
            }

            if (activeBotRoutine != null)
            {
                StopCoroutine(activeBotRoutine);
                activeBotRoutine = null;
            }

            SetState(GameState.RollingDice);

            if (useExternalDiceRoller && OnDiceRollRequested != null)
            {
                OnDiceRollRequested.Invoke(CurrentPlayer.PlayerId);
                return;
            }

            int rolled = UnityEngine.Random.Range(1, 7);
            SubmitDiceRoll(rolled);
        }

        /// <summary>
        /// Menerima hasil dadu (1-6) baik dari lemparan acak internal maupun dari 3D Dice Physics Stage.
        /// </summary>
        public void SubmitDiceRoll(int diceValue)
        {
            if (CurrentState != GameState.RollingDice || CurrentPlayer == null)
            {
                return;
            }

            int clampedDice = Mathf.Clamp(diceValue, 1, 6);
            OnDiceRolled?.Invoke(CurrentPlayer.PlayerId, clampedDice);

            if (activeTurnRoutine != null)
            {
                StopCoroutine(activeTurnRoutine);
            }
            Debug.Log("SubmitDiceRoll: " + clampedDice);
            activeTurnRoutine = StartCoroutine(ExecuteTurnRoutine(CurrentPlayer, clampedDice));
        }

        /// <summary>
        /// Membersihkan pion, menghentikan coroutine aktif, dan mengembalikan state ke Idle.
        /// </summary>
        public void ResetMatch()
        {
            if (activeTurnRoutine != null)
            {
                StopCoroutine(activeTurnRoutine);
                activeTurnRoutine = null;
            }

            if (activeBotRoutine != null)
            {
                StopCoroutine(activeBotRoutine);
                activeBotRoutine = null;
            }

            if (quizManager != null)
            {
                quizManager.CancelActiveQuiz();
            }

            for (int i = 0; i < players.Count; i++)
            {
                if (players[i] != null)
                {
                    players[i].StopMovement();
                    Destroy(players[i].gameObject);
                }
            }

            players.Clear();
            CurrentPlayerIndex = 0;
            TurnCount = 0;
            SetState(GameState.Idle);
        }

        private IEnumerator ExecuteTurnRoutine(PlayerPawn pawn, int diceRoll)
        {
            BoardConfig config = ActiveConfig;
            int turnStartTile = pawn.CurrentTile;
            BoardLinkType triggeredLinkType = BoardLinkType.None;
            BoardLink triggeredLink = default;
            bool quizTriggered = false;
            bool quizCorrect = false;
            int quizBonusSteps = 0;

            // 1. Gerak langkah demi langkah sesuai angka dadu (+ aturan pantul di 100)
            SetState(GameState.MovingPawn);
            List<int> path = CalculateStepPath(pawn.CurrentTile, diceRoll, BoardConfig.TotalTiles);
            yield return MovePawnAlongPathWithOccupancy(pawn, path);

            // 2. Cek kemenangan tepat di kotak 100
            if (pawn.CurrentTile == BoardConfig.TotalTiles)
            {
                FinishTurnAndWin(pawn, diceRoll, turnStartTile, triggeredLinkType, triggeredLink, quizTriggered, quizCorrect, quizBonusSteps);
                yield break;
            }

            // 3. Cek ular atau tangga pada kotak pendaratan
            if (config.TryGetLink(pawn.CurrentTile, out BoardLink link, out BoardLinkType linkType))
            {
                triggeredLinkType = linkType;
                triggeredLink = link;
                yield return ResolveBoardLinkRoutine(pawn, link, linkType);

                if (pawn.CurrentTile == BoardConfig.TotalTiles)
                {
                    FinishTurnAndWin(pawn, diceRoll, turnStartTile, triggeredLinkType, triggeredLink, quizTriggered, quizCorrect, quizBonusSteps);
                    yield break;
                }
            }

            // 4. Cek Mode Kuis Meme (kelipatan 10, maksimal 1x kuis per giliran)
            if (CurrentMode == GameMode.MemeQuiz && config.IsQuizTile(pawn.CurrentTile) && quizManager != null)
            {
                quizTriggered = true;
                SetState(GameState.WaitingForQuiz);

                bool quizDone = false;
                QuizResult quizResult = default;
                quizManager.StartQuiz(
                    pawn.PlayerId,
                    config.QuizBonusMinSteps,
                    config.QuizBonusMaxSteps,
                    result =>
                    {
                        quizResult = result;
                        quizDone = true;
                    });

                if (pawn.IsBot)
                {
                    yield return new WaitForSeconds(botQuizThinkDelay);
                    if (!quizDone && quizManager.IsQuizActive)
                    {
                        quizManager.SubmitBotAnswer(botQuizAccuracy);
                    }
                }

                while (!quizDone)
                {
                    yield return null;
                }

                quizCorrect = quizResult.IsCorrect;
                quizBonusSteps = quizResult.BonusSteps;
                pawn.RecordQuizResult(quizCorrect);

                if (quizCorrect && quizBonusSteps > 0)
                {
                    SetState(GameState.MovingPawn);
                    List<int> bonusPath = CalculateStepPath(pawn.CurrentTile, quizBonusSteps, BoardConfig.TotalTiles);
                    yield return MovePawnAlongPathWithOccupancy(pawn, bonusPath);

                    if (pawn.CurrentTile == BoardConfig.TotalTiles)
                    {
                        FinishTurnAndWin(pawn, diceRoll, turnStartTile, triggeredLinkType, triggeredLink, quizTriggered, quizCorrect, quizBonusSteps);
                        yield break;
                    }

                    // Cek ulang ular/tangga setelah maju bonus kuis.
                    if (config.TryGetLink(pawn.CurrentTile, out BoardLink postQuizLink, out BoardLinkType postQuizLinkType))
                    {
                        triggeredLinkType = postQuizLinkType;
                        triggeredLink = postQuizLink;
                        yield return ResolveBoardLinkRoutine(pawn, postQuizLink, postQuizLinkType);

                        if (pawn.CurrentTile == BoardConfig.TotalTiles)
                        {
                            FinishTurnAndWin(pawn, diceRoll, turnStartTile, triggeredLinkType, triggeredLink, quizTriggered, quizCorrect, quizBonusSteps);
                            yield break;
                        }
                    }
                }
            }

            // 5. Akhiri giliran, simpan progres, dan pindah ke pemain berikutnya
            TurnCount++;
            OnTurnEnded?.Invoke(new TurnEndedEventArgs
            {
                PlayerId = pawn.PlayerId,
                PlayerName = pawn.PlayerName,
                IsBot = pawn.IsBot,
                DiceRoll = diceRoll,
                StartTile = turnStartTile,
                EndTile = pawn.CurrentTile,
                TurnNumber = TurnCount,
                TriggeredLinkType = triggeredLinkType,
                TriggeredLink = triggeredLink,
                QuizTriggered = quizTriggered,
                QuizCorrect = quizCorrect,
                QuizBonusSteps = quizBonusSteps
            });

            CurrentPlayerIndex = (CurrentPlayerIndex + 1) % players.Count;

            if (autoSaveEachTurn)
            {
                SaveCurrentProgress(isMatchFinished: false, winnerId: -1);
            }

            activeTurnRoutine = null;
            BeginCurrentPlayerTurn();
        }

        private IEnumerator MovePawnAlongPathWithOccupancy(PlayerPawn pawn, List<int> path)
        {
            int previousTile = pawn.CurrentTile;
            yield return pawn.MoveAlongPathRoutine(
                path,
                targetTile => GetTargetLocalPositionForMovingPawn(pawn, targetTile),
                null);

            RefreshTileOccupancy(previousTile, immediate: false, movingPawn: null);
            RefreshTileOccupancy(pawn.CurrentTile, immediate: false, movingPawn: null);
        }

        private IEnumerator ResolveBoardLinkRoutine(PlayerPawn pawn, BoardLink link, BoardLinkType linkType)
        {
            SetState(GameState.ResolvingLink);
            OnLinkTriggered?.Invoke(pawn.PlayerId, link, linkType);

            int previousTile = pawn.CurrentTile;
            Vector3 destinationLocal = GetTargetLocalPositionForMovingPawn(pawn, link.toTile);
            yield return pawn.MoveByLinkRoutine(link.toTile, linkType, destinationLocal);

            RefreshTileOccupancy(previousTile, immediate: false, movingPawn: null);
            RefreshTileOccupancy(pawn.CurrentTile, immediate: false, movingPawn: null);
        }

        private void FinishTurnAndWin(
            PlayerPawn winner,
            int diceRoll,
            int turnStartTile,
            BoardLinkType triggeredLinkType,
            BoardLink triggeredLink,
            bool quizTriggered,
            bool quizCorrect,
            int quizBonusSteps)
        {
            TurnCount++;

            OnTurnEnded?.Invoke(new TurnEndedEventArgs
            {
                PlayerId = winner.PlayerId,
                PlayerName = winner.PlayerName,
                IsBot = winner.IsBot,
                DiceRoll = diceRoll,
                StartTile = turnStartTile,
                EndTile = winner.CurrentTile,
                TurnNumber = TurnCount,
                TriggeredLinkType = triggeredLinkType,
                TriggeredLink = triggeredLink,
                QuizTriggered = quizTriggered,
                QuizCorrect = quizCorrect,
                QuizBonusSteps = quizBonusSteps
            });

            activeTurnRoutine = null;
            HandleWin(winner);
        }

        private void HandleWin(PlayerPawn winner)
        {
            SetState(GameState.GameOver);

            saveSystem ??= new SaveSystem();
            saveSystem.RecordMatchResult(new ScoreHistoryEntry
            {
                playedAtUtc = DateTime.UtcNow.ToString("o"),
                winnerName = winner.PlayerName,
                winnerIsBot = winner.IsBot,
                gameMode = CurrentMode,
                playerCount = players.Count,
                totalTurns = TurnCount
            });
            saveSystem.DeleteSave();

            OnWin?.Invoke(new WinEventArgs
            {
                WinnerId = winner.PlayerId,
                WinnerName = winner.PlayerName,
                WinnerIsBot = winner.IsBot,
                TotalTurns = TurnCount,
                GameMode = CurrentMode
            });
        }

        private void BeginCurrentPlayerTurn()
        {
            PlayerPawn activePawn = CurrentPlayer;
            if (activePawn == null)
            {
                return;
            }

            SetState(GameState.WaitingForRoll);
            OnTurnStarted?.Invoke(activePawn);

            if (activePawn.IsBot)
            {
                if (activeBotRoutine != null)
                {
                    StopCoroutine(activeBotRoutine);
                }

                activeBotRoutine = StartCoroutine(BotRollDelayRoutine());
            }
        }

        private IEnumerator BotRollDelayRoutine()
        {
            yield return new WaitForSeconds(botRollDelay);
            activeBotRoutine = null;

            if (CurrentState == GameState.WaitingForRoll && CurrentPlayer != null && CurrentPlayer.IsBot)
            {
                RequestRoll();
            }
        }

        private Vector3 GetTargetLocalPositionForMovingPawn(PlayerPawn movingPawn, int tile)
        {
            int countOnTile = 0;
            for (int i = 0; i < players.Count; i++)
            {
                PlayerPawn other = players[i];
                if (other != null && other != movingPawn && other.CurrentTile == tile)
                {
                    countOnTile++;
                }
            }

            return boardManager.GetTileLocalPosition(tile, countOnTile, countOnTile + 1);
        }

        private void RefreshAllTileOccupancies(bool immediate)
        {
            var visitedTiles = new HashSet<int>();
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i] != null && visitedTiles.Add(players[i].CurrentTile))
                {
                    RefreshTileOccupancy(players[i].CurrentTile, immediate, null);
                }
            }
        }

        private void RefreshTileOccupancy(int tile, bool immediate, PlayerPawn movingPawn)
        {
            var occupants = new List<PlayerPawn>(4);
            for (int i = 0; i < players.Count; i++)
            {
                PlayerPawn p = players[i];
                if (p != null && p != movingPawn && p.CurrentTile == tile)
                {
                    occupants.Add(p);
                }
            }

            for (int slot = 0; slot < occupants.Count; slot++)
            {
                if (immediate)
                {
                    occupants[slot].SetTileImmediate(tile, slot, occupants.Count);
                }
                else
                {
                    occupants[slot].RepositionInTile(slot, occupants.Count);
                }
            }
        }

        private PlayerPawn CreatePawnInstance(int playerId, string playerName)
        {
            if (pawnPrefab != null)
            {
                PlayerPawn instance = Instantiate(pawnPrefab, boardManager.BoardRoot);
                instance.name = $"Pawn_{playerId + 1}_{playerName}";
                return instance;
            }

            // Fallback pion kapsul proporsional terhadap ukuran 1 kotak papan agar siap diuji di Fase 1.
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = $"Pawn_{playerId + 1}_{playerName}";

            if (go.TryGetComponent(out Collider col))
            {
                Destroy(col);
            }

            Vector2 cellSize = boardManager.GetCellSizeLocal();
            float minCell = Mathf.Min(cellSize.x, cellSize.y);
            float diameter = Mathf.Max(0.008f, minCell * 0.42f);
            go.transform.localScale = new Vector3(diameter, diameter * 0.85f, diameter);
            go.transform.SetParent(boardManager.BoardRoot, false);

            if (go.TryGetComponent(out Renderer pawnRenderer))
            {
                if (defaultPawnMaterial != null)
                {
                    pawnRenderer.sharedMaterial = defaultPawnMaterial;
                }
                else
                {
                    Shader urpShader = Shader.Find("Universal Render Pipeline/Lit")
                        ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                        ?? Shader.Find("Universal Render Pipeline/Unlit");
                    if (urpShader != null)
                    {
                        pawnRenderer.material = new Material(urpShader);
                    }
                }
            }

            return go.AddComponent<PlayerPawn>();
        }

        private Color GetDefaultColor(int index)
        {
            if (defaultPawnColors != null && defaultPawnColors.Length > 0)
            {
                return defaultPawnColors[index % defaultPawnColors.Length];
            }

            return Color.white;
        }

        private void SaveCurrentProgress(bool isMatchFinished, int winnerId)
        {
            saveSystem ??= new SaveSystem();

            var data = new GameSaveData
            {
                savedAtUtc = DateTime.UtcNow.ToString("o"),
                gameMode = CurrentMode,
                currentPlayerIndex = CurrentPlayerIndex,
                turnCount = TurnCount,
                isMatchFinished = isMatchFinished,
                winnerPlayerId = winnerId,
                players = new List<SavedPlayerState>(players.Count)
            };

            for (int i = 0; i < players.Count; i++)
            {
                PlayerPawn p = players[i];
                data.players.Add(new SavedPlayerState
                {
                    playerId = p.PlayerId,
                    playerName = p.PlayerName,
                    isBot = p.IsBot,
                    currentTile = p.CurrentTile,
                    pawnColor = p.PawnColor,
                    quizzesAnswered = p.QuizzesAnswered,
                    quizzesCorrect = p.QuizzesCorrect
                });
            }

            saveSystem.SaveGame(data);
        }

        private void SetState(GameState newState)
        {
            if (CurrentState == newState)
            {
                return;
            }

            CurrentState = newState;
            OnGameStateChanged?.Invoke(newState);
        }

        #region ContextMenu Pengujian Fase 1 di Unity Editor

        [ContextMenu("Test: Mulai Game Klasik (2P Lokal)")]
        private void EditorTestStartClassic2P()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[GameManager] Masuk ke Play Mode terlebih dahulu untuk menjalankan test.");
                return;
            }

            StartNewGame(GameMode.Classic, new[]
            {
                new PlayerSetupData("Pemain 1", false, GetDefaultColor(0)),
                new PlayerSetupData("Pemain 2", false, GetDefaultColor(1))
            });
            Debug.Log("[Test Fase 1] Game Klasik 2 Pemain dimulai. Gunakan 'Test: Lempar Dadu' di ContextMenu.");
        }

        [ContextMenu("Test: Mulai Mode Kuis (1P + 1 Bot)")]
        private void EditorTestStartQuiz1P1Bot()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[GameManager] Masuk ke Play Mode terlebih dahulu untuk menjalankan test.");
                return;
            }

            StartNewGame(GameMode.MemeQuiz, new[]
            {
                new PlayerSetupData("Pemain 1", false, GetDefaultColor(0)),
                new PlayerSetupData("Bot Ngawi", true, GetDefaultColor(1))
            });
            Debug.Log("[Test Fase 1] Mode Kuis Meme (1P + 1 Bot) dimulai.");
        }

        [ContextMenu("Test: Lanjutkan Save Terakhir")]
        private void EditorTestContinueSave()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[GameManager] Masuk ke Play Mode terlebih dahulu untuk menjalankan test.");
                return;
            }

            bool ok = ContinueSavedGame();
            Debug.Log(ok
                ? "[Test Fase 1] Berhasil melanjutkan permainan dari save JSON lokal."
                : "[Test Fase 1] Tidak ada save game aktif untuk dilanjutkan.");
        }

        [ContextMenu("Test: Lempar Dadu")]
        private void EditorTestRollDice()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[GameManager] Masuk ke Play Mode terlebih dahulu untuk menjalankan test.");
                return;
            }

            RequestRoll();
        }

        [ContextMenu("Test: Jawab Kuis Benar")]
        private void EditorTestAnswerQuizCorrect()
        {
            if (!Application.isPlaying || quizManager == null || !quizManager.IsQuizActive)
            {
                Debug.LogWarning("[GameManager] Tidak ada kuis aktif saat ini.");
                return;
            }

            quizManager.SubmitAnswer(quizManager.CurrentQuestion.correctOptionIndex);
        }

        [ContextMenu("Test: Jawab Kuis Salah")]
        private void EditorTestAnswerQuizWrong()
        {
            if (!Application.isPlaying || quizManager == null || !quizManager.IsQuizActive)
            {
                Debug.LogWarning("[GameManager] Tidak ada kuis aktif saat ini.");
                return;
            }

            int wrongIdx = (quizManager.CurrentQuestion.correctOptionIndex + 1) % 4;
            quizManager.SubmitAnswer(wrongIdx);
        }

        [ContextMenu("Test: Hapus Save & Riwayat Skor")]
        private void EditorTestClearStorage()
        {
            saveSystem ??= new SaveSystem();
            saveSystem.DeleteSave();
            saveSystem.ClearScoreHistory();
            Debug.Log($"[Test Fase 1] Save & riwayat skor dihapus dari {Application.persistentDataPath}.");
        }

        #endregion
    }
}
