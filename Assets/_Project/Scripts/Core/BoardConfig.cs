using System;
using System.Collections.Generic;
using UnityEngine;

namespace ARNgawi.Core
{
    /// <summary>
    /// Jenis tautan khusus pada kotak papan Ular Tangga.
    /// </summary>
    public enum BoardLinkType
    {
        None = 0,
        Ladder = 1,
        Snake = 2
    }

    /// <summary>
    /// Representasi pasangan kotak awal ke kotak tujuan (Tangga atau Ular).
    /// </summary>
    [Serializable]
    public struct BoardLink
    {
        [Tooltip("Nomor kotak asal (1-100). Untuk tangga = pangkal bawah; untuk ular = kepala.")]
        [Range(1, BoardConfig.TotalTiles)]
        public int fromTile;

        [Tooltip("Nomor kotak tujuan (1-100). Untuk tangga = ujung atas; untuk ular = ekor.")]
        [Range(1, BoardConfig.TotalTiles)]
        public int toTile;

        [Tooltip("Label opsional untuk memudahkan identifikasi di Inspector.")]
        public string label;

        public BoardLink(int fromTile, int toTile, string label = "")
        {
            this.fromTile = fromTile;
            this.toTile = toTile;
            this.label = label;
        }
    }

    /// <summary>
    /// Konfigurasi aturan papan Ular Tangga: Ngawi Edition (tangga, ular, dan aturan kuis).
    /// </summary>
    [CreateAssetMenu(fileName = "BoardConfig_Ngawi", menuName = "AR Ngawi/Board Config", order = 0)]
    public class BoardConfig : ScriptableObject
    {
        public const int GridColumns = 10;
        public const int GridRows = 10;
        public const int TotalTiles = GridColumns * GridRows;

        [Header("Pasangan Tangga (Bawah -> Atas)")]
        [SerializeField]
        private List<BoardLink> ladders = new List<BoardLink>
        {
            new BoardLink(4, 38, "Tangga 1 (4 -> 38)"),
            new BoardLink(9, 32, "Tangga 2 (9 -> 32)"),
            new BoardLink(37, 85, "Tangga 3 (37 -> 85)"),
            new BoardLink(59, 62, "Tangga 4 (59 -> 62)"),
            new BoardLink(52, 89, "Tangga 5 (52 -> 89)")
        };

        [Header("Pasangan Ular (Kepala -> Ekor)")]
        [SerializeField]
        private List<BoardLink> snakes = new List<BoardLink>
        {
            new BoardLink(97, 78, "Ular 1 (97 -> 78)"),
            new BoardLink(74, 49, "Ular 2 (74 -> 49)"),
            new BoardLink(71, 50, "Ular 3 (71 -> 50)"),
            new BoardLink(60, 23, "Ular 4 (60 -> 23)"),
            new BoardLink(46, 14, "Ular 5 (46 -> 14)")
        };

        [Header("Aturan Mode Kuis Meme")]
        [Tooltip("Kotak kelipatan angka ini memicu kuis (kecuali kotak 100).")]
        [Min(2)]
        [SerializeField]
        private int quizTileMultiple = 10;

        [Tooltip("Langkah bonus minimum jika jawaban kuis benar.")]
        [Range(1, 6)]
        [SerializeField]
        private int quizBonusMinSteps = 1;

        [Tooltip("Langkah bonus maksimum jika jawaban kuis benar.")]
        [Range(1, 6)]
        [SerializeField]
        private int quizBonusMaxSteps = 2;

        public IReadOnlyList<BoardLink> Ladders => ladders;
        public IReadOnlyList<BoardLink> Snakes => snakes;
        public int QuizTileMultiple => Mathf.Max(2, quizTileMultiple);
        public int QuizBonusMinSteps => Mathf.Clamp(quizBonusMinSteps, 1, 6);
        public int QuizBonusMaxSteps => Mathf.Clamp(Mathf.Max(quizBonusMinSteps, quizBonusMaxSteps), 1, 6);

        /// <summary>
        /// Mengembalikan daftar tangga dan ular ke konfigurasi default Ngawi Edition.
        /// </summary>
        [ContextMenu("Reset ke Data Default Ngawi")]
        public void ResetToDefaultNgawiLinks()
        {
            ladders = new List<BoardLink>
            {
                new BoardLink(4, 38, "Tangga 1 (4 -> 38)"),
                new BoardLink(9, 32, "Tangga 2 (9 -> 32)"),
                new BoardLink(37, 85, "Tangga 3 (37 -> 85)"),
                new BoardLink(59, 62, "Tangga 4 (59 -> 62)"),
                new BoardLink(52, 89, "Tangga 5 (52 -> 89)")
            };

            snakes = new List<BoardLink>
            {
                new BoardLink(97, 78, "Ular 1 (97 -> 78)"),
                new BoardLink(74, 49, "Ular 2 (74 -> 49)"),
                new BoardLink(71, 50, "Ular 3 (71 -> 50)"),
                new BoardLink(60, 23, "Ular 4 (60 -> 23)"),
                new BoardLink(46, 14, "Ular 5 (46 -> 14)")
            };

            quizTileMultiple = 10;
            quizBonusMinSteps = 1;
            quizBonusMaxSteps = 2;
        }

        /// <summary>
        /// Mencari apakah kotak tertentu memiliki tangga atau ular.
        /// </summary>
        public bool TryGetLink(int tileNumber, out BoardLink link, out BoardLinkType linkType)
        {
            if (ladders != null)
            {
                for (int i = 0; i < ladders.Count; i++)
                {
                    if (ladders[i].fromTile == tileNumber)
                    {
                        link = ladders[i];
                        linkType = BoardLinkType.Ladder;
                        return true;
                    }
                }
            }

            if (snakes != null)
            {
                for (int i = 0; i < snakes.Count; i++)
                {
                    if (snakes[i].fromTile == tileNumber)
                    {
                        link = snakes[i];
                        linkType = BoardLinkType.Snake;
                        return true;
                    }
                }
            }

            link = default;
            linkType = BoardLinkType.None;
            return false;
        }

        /// <summary>
        /// Menentukan apakah kotak memicu kuis di Mode Kuis Meme (kelipatan 10, bukan kotak menang 100).
        /// </summary>
        public bool IsQuizTile(int tileNumber)
        {
            int multiple = QuizTileMultiple;
            return tileNumber > 0 && tileNumber < TotalTiles && (tileNumber % multiple == 0);
        }

        /// <summary>
        /// Memvalidasi konsistensi seluruh pasangan tangga, ular, dan aturan kuis, lalu mencetak hasilnya ke Console.
        /// </summary>
        public bool Validate()
        {
            bool isValid = Validate(out List<string> errors);
            if (!isValid)
            {
                for (int i = 0; i < errors.Count; i++)
                {
                    Debug.LogError($"[BoardConfig:{name}] {errors[i]}", this);
                }
            }

            return isValid;
        }

        /// <summary>
        /// Memvalidasi konfigurasi papan dan mengembalikan daftar pesan galat jika tidak valid.
        /// </summary>
        public bool Validate(out List<string> errors)
        {
            errors = new List<string>();
            var usedFromTiles = new HashSet<int>();
            var allLinks = new List<(BoardLink link, BoardLinkType type)>();

            if (quizBonusMaxSteps < quizBonusMinSteps)
            {
                errors.Add($"quizBonusMaxSteps ({quizBonusMaxSteps}) tidak boleh lebih kecil dari quizBonusMinSteps ({quizBonusMinSteps}).");
            }

            ValidateLinkList(ladders, BoardLinkType.Ladder, usedFromTiles, allLinks, errors);
            ValidateLinkList(snakes, BoardLinkType.Snake, usedFromTiles, allLinks, errors);

            // Deteksi tautan berantai (tujuan suatu link menjadi pangkal link lain) agar tidak terjadi lompatan ganda tak terduga.
            for (int i = 0; i < allLinks.Count; i++)
            {
                var current = allLinks[i];
                if (usedFromTiles.Contains(current.link.toTile))
                {
                    errors.Add($"{current.type} {current.link.fromTile}->{current.link.toTile} berantai ke tautan lain pada kotak {current.link.toTile}.");
                }
            }

            return errors.Count == 0;
        }

        private static void ValidateLinkList(
            List<BoardLink> list,
            BoardLinkType expectedType,
            HashSet<int> usedFromTiles,
            List<(BoardLink link, BoardLinkType type)> allLinks,
            List<string> errors)
        {
            if (list == null)
            {
                return;
            }

            for (int i = 0; i < list.Count; i++)
            {
                BoardLink item = list[i];
                string prefix = $"{expectedType}[{i}] ({item.fromTile}->{item.toTile})";

                if (item.fromTile < 1 || item.fromTile > TotalTiles || item.toTile < 1 || item.toTile > TotalTiles)
                {
                    errors.Add($"{prefix}: Nomor kotak harus berada di rentang 1..{TotalTiles}.");
                }

                if (item.fromTile == 1 || item.fromTile == TotalTiles)
                {
                    errors.Add($"{prefix}: Kotak awal tidak boleh berada di kotak 1 atau {TotalTiles}.");
                }

                if (expectedType == BoardLinkType.Ladder && item.toTile <= item.fromTile)
                {
                    errors.Add($"{prefix}: Tangga harus mengarah naik (toTile > fromTile).");
                }
                else if (expectedType == BoardLinkType.Snake && item.toTile >= item.fromTile)
                {
                    errors.Add($"{prefix}: Ular harus mengarah turun (toTile < fromTile).");
                }

                if (!usedFromTiles.Add(item.fromTile))
                {
                    errors.Add($"{prefix}: Duplikasi kotak awal {item.fromTile} ditemukan.");
                }

                allLinks.Add((item, expectedType));
            }
        }

        private void OnValidate()
        {
            if (quizBonusMaxSteps < quizBonusMinSteps)
            {
                quizBonusMaxSteps = quizBonusMinSteps;
            }

            if (!Validate(out List<string> errors))
            {
                for (int i = 0; i < errors.Count; i++)
                {
                    Debug.LogWarning($"[BoardConfig:{name}] {errors[i]}", this);
                }
            }
        }
    }
}
