using System;
using System.Collections.Generic;
using UnityEngine;

namespace ARNgawi.Core
{
    /// <summary>
    /// Data satu pertanyaan kuis pilihan ganda bertema Ngawi & Meme Ular Tangga.
    /// </summary>
    [Serializable]
    public class QuizQuestion
    {
        public string id;

        [TextArea(2, 4)]
        public string questionText;

        public string[] options = new string[4];

        [Range(0, 3)]
        public int correctOptionIndex;

        [TextArea(1, 3)]
        public string feedbackText;
    }

    /// <summary>
    /// Hasil penyelesaian satu sesi kuis.
    /// </summary>
    [Serializable]
    public struct QuizResult
    {
        public QuizQuestion Question;
        public int SelectedOptionIndex;
        public bool IsCorrect;
        public int BonusSteps;
    }

    /// <summary>
    /// Mengelola bank soal kuis meme & kearifan lokal Ngawi secara acak tanpa pengulangan beruntun.
    /// </summary>
    public class QuizManager : MonoBehaviour
    {
        [Header("Bank Soal Kuis Meme & Ngawi")]
        [SerializeField]
        private List<QuizQuestion> questions = new List<QuizQuestion>();

        private readonly Queue<int> shuffledIndices = new Queue<int>();
        private int activePlayerId = -1;
        private int activeMinBonus = 1;
        private int activeMaxBonus = 2;
        private QuizQuestion activeQuestion;
        private Action<QuizResult> activeCallback;

        public bool IsQuizActive { get; private set; }
        public QuizQuestion CurrentQuestion => activeQuestion;
        public int ActivePlayerId => activePlayerId;
        public IReadOnlyList<QuizQuestion> Questions => questions;

        /// <summary>
        /// Dipicu saat kuis dimulai: (playerId, soal).
        /// </summary>
        public event Action<int, QuizQuestion> OnQuizStarted;

        /// <summary>
        /// Dipicu saat pemain/bot selesai menjawab kuis: (playerId, hasil).
        /// </summary>
        public event Action<int, QuizResult> OnQuizCompleted;

        private void Awake()
        {
            if (questions == null || questions.Count == 0)
            {
                PopulateDefaultQuestions();
            }
        }

        private void Reset()
        {
            PopulateDefaultQuestions();
        }

        /// <summary>
        /// Memulai sesi kuis baru untuk pemain tertentu.
        /// </summary>
        public void StartQuiz(int playerId, int minBonusSteps = 1, int maxBonusSteps = 2, Action<QuizResult> onCompleted = null)
        {
            if (questions == null || questions.Count == 0)
            {
                PopulateDefaultQuestions();
            }

            activePlayerId = playerId;
            activeMinBonus = Mathf.Clamp(minBonusSteps, 1, 6);
            activeMaxBonus = Mathf.Clamp(Mathf.Max(activeMinBonus, maxBonusSteps), 1, 6);
            activeCallback = onCompleted;
            activeQuestion = DrawNextQuestion();
            IsQuizActive = true;

            OnQuizStarted?.Invoke(playerId, activeQuestion);
        }

        /// <summary>
        /// Mengirimkan jawaban pilihan ganda (indeks 0..3) dari UI atau penguji.
        /// </summary>
        public bool SubmitAnswer(int optionIndex)
        {
            if (!IsQuizActive || activeQuestion == null)
            {
                return false;
            }

            int clampedChoice = Mathf.Clamp(optionIndex, 0, 3);
            bool isCorrect = clampedChoice == activeQuestion.correctOptionIndex;
            int bonusSteps = isCorrect
                ? UnityEngine.Random.Range(activeMinBonus, activeMaxBonus + 1)
                : 0;

            var result = new QuizResult
            {
                Question = activeQuestion,
                SelectedOptionIndex = clampedChoice,
                IsCorrect = isCorrect,
                BonusSteps = bonusSteps
            };

            int finishedPlayerId = activePlayerId;
            Action<QuizResult> callback = activeCallback;

            IsQuizActive = false;
            activeQuestion = null;
            activeCallback = null;
            activePlayerId = -1;

            callback?.Invoke(result);
            OnQuizCompleted?.Invoke(finishedPlayerId, result);
            return true;
        }

        /// <summary>
        /// Memilih jawaban otomatis untuk pemain Bot berdasarkan tingkat akurasi.
        /// </summary>
        public bool SubmitBotAnswer(float accuracy = 0.6f)
        {
            if (!IsQuizActive || activeQuestion == null)
            {
                return false;
            }

            int optionCount = activeQuestion.options != null && activeQuestion.options.Length > 0
                ? activeQuestion.options.Length
                : 4;
            int correctIndex = Mathf.Clamp(activeQuestion.correctOptionIndex, 0, optionCount - 1);

            if (UnityEngine.Random.value <= Mathf.Clamp01(accuracy))
            {
                return SubmitAnswer(correctIndex);
            }

            int wrongIndex = (correctIndex + UnityEngine.Random.Range(1, optionCount)) % optionCount;
            return SubmitAnswer(wrongIndex);
        }

        /// <summary>
        /// Membatalkan kuis aktif (misalnya saat permainan di-reset).
        /// </summary>
        public void CancelActiveQuiz()
        {
            IsQuizActive = false;
            activeQuestion = null;
            activeCallback = null;
            activePlayerId = -1;
        }

        /// <summary>
        /// Mengisi 12 soal default bertema budaya Ngawi & meme Ular Tangga.
        /// </summary>
        [ContextMenu("Reset Bank Soal Default Ngawi")]
        public void PopulateDefaultQuestions()
        {
            questions = new List<QuizQuestion>
            {
                CreateQuestion(
                    "ngawi_julukan",
                    "Apa julukan resmi Kabupaten Ngawi di Provinsi Jawa Timur?",
                    "Kota Ramah", "Kota Reog", "Kota Wali", "Kota Hujan", 0,
                    "Ngawi dikenal dengan julukan Ngawi Ramah!"),
                CreateQuestion(
                    "ngawi_benteng",
                    "Benteng bersejarah peninggalan Belanda yang ikonik di Ngawi bernama...",
                    "Benteng Vredeburg", "Benteng Pendem (Van den Bosch)", "Benteng Marlborough", "Benteng Belgica", 1,
                    "Benteng Pendem / Fort Van den Bosch adalah ikon wisata sejarah Ngawi."),
                CreateQuestion(
                    "ngawi_trinil",
                    "Museum purbakala terkenal di Ngawi yang menyimpan fosil Pithecanthropus erectus adalah...",
                    "Museum Sangiran", "Museum Brawidjaya", "Museum Trinil", "Museum Trowulan", 2,
                    "Museum Trinil berada di Desa Kawu, Kecamatan Kedunggalar, Ngawi."),
                CreateQuestion(
                    "ngawi_kuliner",
                    "Kuliner khas Ngawi berbahan irisan ketupat/lontong, tahu, taoge, dan kuah kecap kacang disebut...",
                    "Rujak Cingur", "Tepo Tahu", "Rawon Setan", "Pecel Madiun", 1,
                    "Tepo Tahu Ngawi juara bikin kenyang!"),
                CreateQuestion(
                    "ngawi_oleh",
                    "Oleh-oleh renyah paling legendaris dari sentra Prandon, Ngawi adalah...",
                    "Bapia Pathok", "Keripik Tempe Ngawi", "Lapis Surabaya", "Wingko Babat", 1,
                    "Keripik Tempe Ngawi tipis, gurih, dan renyah."),
                CreateQuestion(
                    "ngawi_gunung",
                    "Gunung berapi megah di perbatasan selatan Ngawi - Magetan - Karanganyar adalah...",
                    "Gunung Bromo", "Gunung Semeru", "Gunung Lawu", "Gunung Kelud", 2,
                    "Pemandangan Gunung Lawu sangat ikonik dari wilayah Ngawi."),
                CreateQuestion(
                    "ngawi_sungai",
                    "Dua sungai besar yang bertemu (tempuran) di dekat Benteng Pendem Ngawi adalah...",
                    "Brantas & Konto", "Bengawan Solo & Kali Madiun", "Citarum & Ciliwung", "Progo & Opak", 1,
                    "Benteng Van den Bosch berdiri tepat di pertemuan Bengawan Solo dan Kali Madiun."),
                CreateQuestion(
                    "meme_tangga",
                    "Di papan Ngawi Edition, ekspresi meme di kotak 37 pas dapat tangga panjang ke 85 adalah...",
                    "Aku Sedih", "Nak Ikot!", "Tewas Mengenaskan", "Mode Serius", 1,
                    "Langsung naik ke 85: 'Nak Ikot!'"),
                CreateQuestion(
                    "meme_ular",
                    "Kalau pionmu sudah di kotak 97 lalu kena kepala ular turun ke 78, reaksi paling tepat adalah...",
                    "Hore!", "Alhamdulillah", "Aku Sedih", "Ayo Berangkat", 2,
                    "Sabar wak, hampir finis malah meluncur ke 78!"),
                CreateQuestion(
                    "ngawi_tugu",
                    "Ikon tugu gading gajah raksasa yang berada di perempatan pusat kota Ngawi dikenal sebagai...",
                    "Tugu Pahlawan", "Tugu Kartonyono", "Tugu Muda", "Tugu Jogja", 1,
                    "Tugu Kartonyono Medot Janji jadi landmark favorit di Ngawi."),
                CreateQuestion(
                    "ngawi_kebun",
                    "Perkebunan teh sejuk di kaki Gunung Lawu wilayah Kabupaten Ngawi terletak di...",
                    "Jamusan / Kebun Teh Jamus", "Wonosari", "Rancabali", "Kemuning", 0,
                    "Kebun Teh Jamus berada di Kecamatan Sine, Kabupaten Ngawi."),
                CreateQuestion(
                    "meme_aturan",
                    "Jika posisi pionmu di kotak 98 lalu dadu keluar angka 5, ke kotak berapa pion berakhir?",
                    "Menang di 100", "Diam di 98", "Mantul ke 97", "Mundur ke 93", 2,
                    "98 -> 99 -> 100 -> 99 -> 98 -> 97 (dan hati-hati kena ular 97!).")
            };

            shuffledIndices.Clear();
        }

        private QuizQuestion DrawNextQuestion()
        {
            if (shuffledIndices.Count == 0)
            {
                RefillShuffledDeck();
            }

            int index = shuffledIndices.Dequeue();
            return questions[index];
        }

        private void RefillShuffledDeck()
        {
            var indices = new List<int>(questions.Count);
            for (int i = 0; i < questions.Count; i++)
            {
                indices.Add(i);
            }

            for (int i = indices.Count - 1; i > 0; i--)
            {
                int swapIdx = UnityEngine.Random.Range(0, i + 1);
                (indices[i], indices[swapIdx]) = (indices[swapIdx], indices[i]);
            }

            shuffledIndices.Clear();
            for (int i = 0; i < indices.Count; i++)
            {
                shuffledIndices.Enqueue(indices[i]);
            }
        }

        private static QuizQuestion CreateQuestion(
            string id,
            string text,
            string optA,
            string optB,
            string optC,
            string optD,
            int correctIdx,
            string feedback)
        {
            return new QuizQuestion
            {
                id = id,
                questionText = text,
                options = new[] { optA, optB, optC, optD },
                correctOptionIndex = correctIdx,
                feedbackText = feedback
            };
        }
    }
}
