using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ARNgawi.Core
{
    /// <summary>
    /// Mode permainan yang tersedia pada AR Ular Tangga: Ngawi Edition.
    /// </summary>
    public enum GameMode
    {
        Classic = 0,
        MemeQuiz = 1
    }

    /// <summary>
    /// Status satu pemain yang disimpan ke JSON lokal.
    /// </summary>
    [Serializable]
    public class SavedPlayerState
    {
        public int playerId;
        public string playerName;
        public bool isBot;
        public int currentTile;
        public Color pawnColor;
        public int quizzesAnswered;
        public int quizzesCorrect;
    }

    /// <summary>
    /// Data progres permainan aktif untuk fitur Lanjutkan (auto-save tiap giliran).
    /// </summary>
    [Serializable]
    public class GameSaveData
    {
        public int schemaVersion = 1;
        public string savedAtUtc;
        public GameMode gameMode;
        public int currentPlayerIndex;
        public int turnCount;
        public bool isMatchFinished;
        public int winnerPlayerId = -1;
        public List<SavedPlayerState> players = new List<SavedPlayerState>();
    }

    /// <summary>
    /// Satu catatan riwayat pemenang pertandingan lokal.
    /// </summary>
    [Serializable]
    public class ScoreHistoryEntry
    {
        public string playedAtUtc;
        public string winnerName;
        public bool winnerIsBot;
        public GameMode gameMode;
        public int playerCount;
        public int totalTurns;
    }

    /// <summary>
    /// Kumpulan riwayat skor lokal.
    /// </summary>
    [Serializable]
    public class ScoreHistoryData
    {
        public int schemaVersion = 1;
        public List<ScoreHistoryEntry> entries = new List<ScoreHistoryEntry>();
    }

    /// <summary>
    /// Sistem penyimpanan lokal berbasis JSON di Application.persistentDataPath
    /// (tanpa ketergantungan backend/Firebase).
    /// </summary>
    public class SaveSystem
    {
        private const string SaveFileName = "ar_ngawi_save.json";
        private const string HistoryFileName = "ar_ngawi_history.json";

        private readonly string baseDirectory;

        public string SaveFilePath => Path.Combine(baseDirectory, SaveFileName);
        public string HistoryFilePath => Path.Combine(baseDirectory, HistoryFileName);

        public SaveSystem(string customDirectory = null)
        {
            baseDirectory = string.IsNullOrEmpty(customDirectory)
                ? Application.persistentDataPath
                : customDirectory;
        }

        /// <summary>
        /// Mengecek apakah terdapat file simpanan progres yang masih valid dan belum selesai.
        /// </summary>
        public bool HasActiveSave()
        {
            return TryLoadGame(out GameSaveData data) && !data.isMatchFinished;
        }

        /// <summary>
        /// Menyimpan state pertandingan saat ini ke file JSON lokal.
        /// </summary>
        public bool SaveGame(GameSaveData data)
        {
            if (data == null)
            {
                return false;
            }

            if (string.IsNullOrEmpty(data.savedAtUtc))
            {
                data.savedAtUtc = DateTime.UtcNow.ToString("o");
            }

            string json = JsonUtility.ToJson(data, true);
            return WriteTextAtomic(SaveFilePath, json);
        }

        /// <summary>
        /// Membaca data simpanan permainan terakhir dari JSON lokal.
        /// </summary>
        public bool TryLoadGame(out GameSaveData data)
        {
            data = null;
            if (!File.Exists(SaveFilePath))
            {
                return false;
            }

            try
            {
                string json = File.ReadAllText(SaveFilePath);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return false;
                }

                data = JsonUtility.FromJson<GameSaveData>(json);
                return data != null && data.players != null && data.players.Count >= 2;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SaveSystem] Gagal membaca save game: {ex.Message}");
                data = null;
                return false;
            }
        }

        /// <summary>
        /// Menghapus file simpanan progres pertandingan aktif.
        /// </summary>
        public void DeleteSave()
        {
            try
            {
                if (File.Exists(SaveFilePath))
                {
                    File.Delete(SaveFilePath);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SaveSystem] Gagal menghapus save game: {ex.Message}");
            }
        }

        /// <summary>
        /// Memuat riwayat skor pertandingan lokal.
        /// </summary>
        public ScoreHistoryData LoadScoreHistory()
        {
            if (!File.Exists(HistoryFilePath))
            {
                return new ScoreHistoryData();
            }

            try
            {
                string json = File.ReadAllText(HistoryFilePath);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new ScoreHistoryData();
                }

                ScoreHistoryData loaded = JsonUtility.FromJson<ScoreHistoryData>(json);
                if (loaded == null || loaded.entries == null)
                {
                    return new ScoreHistoryData();
                }

                return loaded;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SaveSystem] Gagal membaca riwayat skor: {ex.Message}");
                return new ScoreHistoryData();
            }
        }

        /// <summary>
        /// Menambahkan satu entri pemenang ke riwayat skor lokal.
        /// </summary>
        public bool RecordMatchResult(ScoreHistoryEntry entry, int maxEntries = 50)
        {
            if (entry == null)
            {
                return false;
            }

            if (string.IsNullOrEmpty(entry.playedAtUtc))
            {
                entry.playedAtUtc = DateTime.UtcNow.ToString("o");
            }

            ScoreHistoryData history = LoadScoreHistory();
            history.entries.Insert(0, entry);

            int safeMax = Mathf.Max(1, maxEntries);
            if (history.entries.Count > safeMax)
            {
                history.entries.RemoveRange(safeMax, history.entries.Count - safeMax);
            }

            string json = JsonUtility.ToJson(history, true);
            return WriteTextAtomic(HistoryFilePath, json);
        }

        /// <summary>
        /// Menghapus seluruh riwayat skor lokal.
        /// </summary>
        public void ClearScoreHistory()
        {
            try
            {
                if (File.Exists(HistoryFilePath))
                {
                    File.Delete(HistoryFilePath);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SaveSystem] Gagal menghapus riwayat skor: {ex.Message}");
            }
        }

        private static bool WriteTextAtomic(string targetPath, string content)
        {
            try
            {
                string directory = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                string tempPath = targetPath + ".tmp";
                File.WriteAllText(tempPath, content);

                if (File.Exists(targetPath))
                {
                    File.Delete(targetPath);
                }

                File.Move(tempPath, targetPath);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SaveSystem] Gagal menulis file '{targetPath}': {ex.Message}");
                return false;
            }
        }
    }
}
