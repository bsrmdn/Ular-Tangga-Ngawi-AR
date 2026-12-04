using System;
using System.Collections;
using ARNgawi.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ARNgawi.UI
{
    /// <summary>
    /// Panel kuis pilihan ganda untuk Mode Kuis Meme saat pion mendarat di kotak kelipatan 10.
    /// </summary>
    public class QuizPanelUI : MonoBehaviour
    {
        private static readonly string[] OptionPrefixes = { "A. ", "B. ", "C. ", "D. " };

        [Header("Referensi Sistem")]
        [SerializeField]
        private GameManager gameManager;

        [SerializeField]
        private QuizManager quizManager;

        [Header("Komponen Panel Kuis")]
        [SerializeField]
        private GameObject panelRoot;

        [SerializeField]
        private TMP_Text headerText;

        [SerializeField]
        private TMP_Text questionText;

        [SerializeField]
        private Button[] optionButtons = new Button[4];

        [SerializeField]
        private TMP_Text[] optionLabels = new TMP_Text[4];

        [SerializeField]
        private GameObject feedbackRoot;

        [SerializeField]
        private TMP_Text feedbackText;

        [Header("Tampilan Feedback")]
        [SerializeField]
        private Color normalButtonColor = Color.white;

        [SerializeField]
        private Color correctButtonColor = new Color(0.24f, 0.78f, 0.38f, 1f);

        [SerializeField]
        private Color wrongButtonColor = new Color(0.88f, 0.28f, 0.28f, 1f);

        [Min(0.3f)]
        [SerializeField]
        private float feedbackDisplayDuration = 1.8f;

        [Tooltip("Tampilkan panel kuis secara read-only saat giliran Bot menjawab kuis.")]
        [SerializeField]
        private bool showPanelForBot = true;

        private Coroutine autoCloseRoutine;

        public bool IsOpen { get; private set; }

        /// <summary>
        /// Dipicu saat panel kuis dibuka atau ditutup.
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
            BindOptionButtons();

            if (quizManager != null)
            {
                quizManager.OnQuizStarted += HandleQuizStarted;
                quizManager.OnQuizCompleted += HandleQuizCompleted;
            }

            if (gameManager != null)
            {
                gameManager.OnGameStateChanged += HandleGameStateChanged;
            }
        }

        private void OnDisable()
        {
            UnbindOptionButtons();

            if (quizManager != null)
            {
                quizManager.OnQuizStarted -= HandleQuizStarted;
                quizManager.OnQuizCompleted -= HandleQuizCompleted;
            }

            if (gameManager != null)
            {
                gameManager.OnGameStateChanged -= HandleGameStateChanged;
            }

            StopAutoCloseRoutine();
        }

        private void HandleQuizStarted(int playerId, QuizQuestion question)
        {
            if (question == null)
            {
                return;
            }

            StopAutoCloseRoutine();

            PlayerPawn player = FindPlayerById(playerId);
            bool isBot = player != null && player.IsBot;
            if (isBot && !showPanelForBot)
            {
                return;
            }

            string playerName = player != null ? player.PlayerName : $"Pemain {playerId + 1}";
            if (headerText != null)
            {
                headerText.text = isBot
                    ? $"Kuis Meme Ngawi — {playerName} (Bot)"
                    : $"Kuis Meme Ngawi — {playerName}";
            }

            if (questionText != null)
            {
                questionText.text = question.questionText;
            }

            if (feedbackRoot != null)
            {
                feedbackRoot.SetActive(false);
            }

            if (feedbackText != null)
            {
                feedbackText.text = string.Empty;
            }

            for (int i = 0; i < 4; i++)
            {
                string optText = question.options != null && i < question.options.Length
                    ? question.options[i]
                    : string.Empty;

                if (optionLabels != null && i < optionLabels.Length && optionLabels[i] != null)
                {
                    optionLabels[i].text = OptionPrefixes[i] + optText;
                }

                if (optionButtons != null && i < optionButtons.Length && optionButtons[i] != null)
                {
                    optionButtons[i].gameObject.SetActive(!string.IsNullOrEmpty(optText));
                    optionButtons[i].interactable = !isBot;
                    SetButtonColor(optionButtons[i], normalButtonColor);
                }
            }

            SetPanelActive(true);
        }

        private void HandleQuizCompleted(int playerId, QuizResult result)
        {
            if (!IsOpen)
            {
                return;
            }

            SetAllButtonsInteractable(false);

            int correctIdx = result.Question != null ? result.Question.correctOptionIndex : -1;
            if (optionButtons != null)
            {
                if (correctIdx >= 0 && correctIdx < optionButtons.Length && optionButtons[correctIdx] != null)
                {
                    SetButtonColor(optionButtons[correctIdx], correctButtonColor);
                }

                if (!result.IsCorrect
                    && result.SelectedOptionIndex >= 0
                    && result.SelectedOptionIndex < optionButtons.Length
                    && optionButtons[result.SelectedOptionIndex] != null)
                {
                    SetButtonColor(optionButtons[result.SelectedOptionIndex], wrongButtonColor);
                }
            }

            if (feedbackRoot != null)
            {
                feedbackRoot.SetActive(true);
            }

            if (feedbackText != null)
            {
                string detail = result.Question != null ? result.Question.feedbackText : string.Empty;
                feedbackText.text = result.IsCorrect
                    ? $"Benar! Maju +{result.BonusSteps} kotak\n{detail}"
                    : $"Salah! Posisi tetap\n{detail}";
            }

            StopAutoCloseRoutine();
            autoCloseRoutine = StartCoroutine(AutoCloseAfterFeedbackRoutine());
        }

        private void HandleGameStateChanged(GameState state)
        {
            if (state == GameState.Idle || state == GameState.GameOver)
            {
                StopAutoCloseRoutine();
                SetPanelActive(false);
            }
        }

        private void OnOptionClicked(int optionIndex)
        {
            if (quizManager == null || !quizManager.IsQuizActive)
            {
                return;
            }

            SetAllButtonsInteractable(false);
            quizManager.SubmitAnswer(optionIndex);
        }

        private IEnumerator AutoCloseAfterFeedbackRoutine()
        {
            yield return new WaitForSeconds(feedbackDisplayDuration);
            autoCloseRoutine = null;
            SetPanelActive(false);
        }

        private void StopAutoCloseRoutine()
        {
            if (autoCloseRoutine != null)
            {
                StopCoroutine(autoCloseRoutine);
                autoCloseRoutine = null;
            }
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

        private void SetAllButtonsInteractable(bool interactable)
        {
            if (optionButtons == null)
            {
                return;
            }

            for (int i = 0; i < optionButtons.Length; i++)
            {
                if (optionButtons[i] != null)
                {
                    optionButtons[i].interactable = interactable;
                }
            }
        }

        private static void SetButtonColor(Button button, Color color)
        {
            if (button != null && button.targetGraphic != null)
            {
                button.targetGraphic.color = color;
            }
        }

        private PlayerPawn FindPlayerById(int playerId)
        {
            if (gameManager == null || gameManager.Players == null)
            {
                return null;
            }

            for (int i = 0; i < gameManager.Players.Count; i++)
            {
                if (gameManager.Players[i] != null && gameManager.Players[i].PlayerId == playerId)
                {
                    return gameManager.Players[i];
                }
            }

            return null;
        }

        private void BindOptionButtons()
        {
            if (optionButtons == null)
            {
                return;
            }

            for (int i = 0; i < optionButtons.Length; i++)
            {
                Button btn = optionButtons[i];
                if (btn == null)
                {
                    continue;
                }

                int capturedIndex = i;
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(() => OnOptionClicked(capturedIndex));
            }
        }

        private void UnbindOptionButtons()
        {
            if (optionButtons == null)
            {
                return;
            }

            for (int i = 0; i < optionButtons.Length; i++)
            {
                if (optionButtons[i] != null)
                {
                    optionButtons[i].onClick.RemoveAllListeners();
                }
            }
        }

        private void ResolveReferences()
        {
            if (gameManager == null)
            {
                gameManager = FindFirstObjectByType<GameManager>();
            }

            if (quizManager == null)
            {
                quizManager = FindFirstObjectByType<QuizManager>();
            }
        }
    }
}
