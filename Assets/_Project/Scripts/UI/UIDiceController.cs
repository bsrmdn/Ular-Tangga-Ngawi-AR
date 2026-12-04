using System;
using ARNgawi.AR;
using ARNgawi.Core;
using ARNgawi.Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ARNgawi.UI
{
    /// <summary>
    /// Menghubungkan tombol Lempar Dadu di HUD dan tampilan RawImage (RenderTexture)
    /// ke DicePhysicsStage serta GameManager, termasuk kontrol interaktivitas tombol.
    /// </summary>
    public class UIDiceController : MonoBehaviour
    {
        [Header("Referensi Sistem")]
        [SerializeField]
        private GameManager gameManager;

        [SerializeField]
        private DicePhysicsStage diceStage;

        [SerializeField]
        private MarkerlessBoardPlacer boardPlacer;

        [SerializeField]
        private QuizPanelUI quizPanel;

        [SerializeField]
        private WinPanelUI winPanel;

        [Header("Komponen UI Dadu")]
        [SerializeField]
        private Button rollButton;

        [SerializeField]
        private TMP_Text rollButtonLabel;

        [SerializeField]
        private RawImage dicePreviewRawImage;

        [SerializeField]
        private TMP_Text diceResultText;

        [SerializeField]
        private GameObject dicePreviewContainer;

        [Header("Label Status Tombol")]
        [SerializeField]
        private string readyLabel = "Lempar Dadu";

        [SerializeField]
        private string rollingLabel = "Menggulir...";

        [SerializeField]
        private string botTurnLabel = "Giliran Bot...";

        [SerializeField]
        private string placeBoardLabel = "Taruh Papan Dulu";

        [SerializeField]
        private string waitingLabel = "Menunggu...";

        public Button RollButton => rollButton;
        public RectTransform RollButtonRect => rollButton != null ? rollButton.GetComponent<RectTransform>() : null;

        /// <summary>
        /// Dipicu tepat saat pemain menekan tombol Lempar Dadu di HUD (digunakan TutorialManager di Fase 4).
        /// </summary>
        public event Action OnRollButtonPressed;

        private void Awake()
        {
            ResolveReferences();
            BindRenderTextureToPreview();
        }

        private void OnEnable()
        {
            ResolveReferences();
            BindRenderTextureToPreview();

            if (gameManager != null && diceStage != null)
            {
                gameManager.SetUseExternalDiceRoller(true);
            }

            if (rollButton != null)
            {
                rollButton.onClick.AddListener(HandleRollButtonClicked);
            }

            if (gameManager != null)
            {
                gameManager.OnDiceRollRequested += HandleDiceRollRequested;
                gameManager.OnGameStateChanged += HandleGameStateChanged;
                gameManager.OnTurnStarted += HandleTurnStarted;
            }

            if (diceStage != null)
            {
                diceStage.OnDiceRollStarted += HandleDiceStageStarted;
                diceStage.OnDiceRollCompleted += HandleDiceStageCompleted;
            }

            if (boardPlacer != null)
            {
                boardPlacer.OnBoardPlaced += HandleBoardPlaced;
                boardPlacer.OnBoardResetRequested += HandleBoardResetRequested;
            }

            if (quizPanel != null)
            {
                quizPanel.OnVisibilityChanged += HandleModalVisibilityChanged;
            }

            if (winPanel != null)
            {
                winPanel.OnVisibilityChanged += HandleModalVisibilityChanged;
            }

            RefreshRollButtonState();
        }

        private void OnDisable()
        {
            if (rollButton != null)
            {
                rollButton.onClick.RemoveListener(HandleRollButtonClicked);
            }

            if (gameManager != null)
            {
                gameManager.OnDiceRollRequested -= HandleDiceRollRequested;
                gameManager.OnGameStateChanged -= HandleGameStateChanged;
                gameManager.OnTurnStarted -= HandleTurnStarted;
            }

            if (diceStage != null)
            {
                diceStage.OnDiceRollStarted -= HandleDiceStageStarted;
                diceStage.OnDiceRollCompleted -= HandleDiceStageCompleted;
            }

            if (boardPlacer != null)
            {
                boardPlacer.OnBoardPlaced -= HandleBoardPlaced;
                boardPlacer.OnBoardResetRequested -= HandleBoardResetRequested;
            }

            if (quizPanel != null)
            {
                quizPanel.OnVisibilityChanged -= HandleModalVisibilityChanged;
            }

            if (winPanel != null)
            {
                winPanel.OnVisibilityChanged -= HandleModalVisibilityChanged;
            }
        }

        /// <summary>
        /// Memeriksa apakah pemain manusia saat ini boleh menekan tombol Lempar Dadu.
        /// </summary>
        public bool CanHumanRoll()
        {
            if (gameManager == null)
            {
                return false;
            }

            if (boardPlacer != null && !boardPlacer.IsBoardPlaced)
            {
                return false;
            }

            if (diceStage != null && diceStage.IsRolling)
            {
                return false;
            }

            if (quizPanel != null && quizPanel.IsOpen)
            {
                return false;
            }

            if (winPanel != null && winPanel.IsOpen)
            {
                return false;
            }

            PlayerPawn current = gameManager.CurrentPlayer;
            return gameManager.CurrentState == GameState.WaitingForRoll
                   && current != null
                   && !current.IsBot;
        }

        /// <summary>
        /// Memperbarui status interactable dan label tombol Lempar Dadu sesuai state saat ini.
        /// </summary>
        public void RefreshRollButtonState()
        {
            bool canRoll = CanHumanRoll();

            if (rollButton != null)
            {
                rollButton.interactable = canRoll;
            }

            if (dicePreviewContainer != null && diceStage != null)
            {
                bool showPreview = gameManager == null || gameManager.CurrentState != GameState.Idle;
                dicePreviewContainer.SetActive(showPreview);
            }

            if (rollButtonLabel == null)
            {
                return;
            }

            if (boardPlacer != null && !boardPlacer.IsBoardPlaced)
            {
                rollButtonLabel.text = placeBoardLabel;
            }
            else if (diceStage != null && diceStage.IsRolling)
            {
                rollButtonLabel.text = rollingLabel;
            }
            else if (gameManager != null && gameManager.CurrentPlayer != null && gameManager.CurrentPlayer.IsBot)
            {
                rollButtonLabel.text = botTurnLabel;
            }
            else if (canRoll)
            {
                rollButtonLabel.text = readyLabel;
            }
            else
            {
                rollButtonLabel.text = waitingLabel;
            }
        }

        private void HandleRollButtonClicked()
        {
            if (!CanHumanRoll())
            {
                RefreshRollButtonState();
                return;
            }

            OnRollButtonPressed?.Invoke();
            gameManager.RequestRoll();
            RefreshRollButtonState();
        }

        private void HandleDiceRollRequested(int playerId)
        {
            if (diceStage != null)
            {
                diceStage.RollDice();
            }
            else if (gameManager != null)
            {
                gameManager.SubmitDiceRoll(UnityEngine.Random.Range(1, 7));
            }

            RefreshRollButtonState();
        }

        private void HandleDiceStageStarted()
        {
            if (diceResultText != null)
            {
                diceResultText.text = "...";
            }

            RefreshRollButtonState();
        }

        private void HandleDiceStageCompleted(int diceValue)
        {
            if (diceResultText != null)
            {
                diceResultText.text = diceValue.ToString();
            }

            if (gameManager != null && gameManager.CurrentState == GameState.RollingDice)
            {
                gameManager.SubmitDiceRoll(diceValue);
            }

            RefreshRollButtonState();
        }

        private void HandleGameStateChanged(GameState state)
        {
            if ((state == GameState.Idle || state == GameState.GameOver) && diceStage != null && diceStage.IsRolling)
            {
                diceStage.CancelRoll();
            }

            RefreshRollButtonState();
        }

        private void HandleTurnStarted(PlayerPawn activePawn)
        {
            RefreshRollButtonState();
        }

        private void HandleBoardPlaced(Transform _)
        {
            RefreshRollButtonState();
        }

        private void HandleBoardResetRequested()
        {
            RefreshRollButtonState();
        }

        private void HandleModalVisibilityChanged(bool _)
        {
            RefreshRollButtonState();
        }

        private void BindRenderTextureToPreview()
        {
            if (dicePreviewRawImage != null && diceStage != null && diceStage.TargetRenderTexture != null)
            {
                dicePreviewRawImage.texture = diceStage.TargetRenderTexture;
            }
        }

        private void ResolveReferences()
        {
            if (gameManager == null)
            {
                gameManager = FindFirstObjectByType<GameManager>();
            }

            if (diceStage == null)
            {
                diceStage = FindFirstObjectByType<DicePhysicsStage>();
            }

            if (boardPlacer == null)
            {
                boardPlacer = FindFirstObjectByType<MarkerlessBoardPlacer>();
            }

            if (quizPanel == null)
            {
                quizPanel = FindFirstObjectByType<QuizPanelUI>(FindObjectsInactive.Include);
            }

            if (winPanel == null)
            {
                winPanel = FindFirstObjectByType<WinPanelUI>(FindObjectsInactive.Include);
            }
        }
    }
}
