using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace ARNgawi.Core
{
    /// <summary>
    /// Orientasi bidang lokal papan relatif terhadap BoardRoot.
    /// </summary>
    public enum BoardSurfaceAxis
    {
        [Tooltip("Papan mendatar di bidang XZ dengan normal atas +Y (umum untuk Quad diputar X=90 atau meja AR).")]
        XZ_Horizontal_UpY = 0,

        [Tooltip("Papan berdiri di bidang XY lokal dengan normal depan -Z (default Quad Unity sebelum diputar).")]
        XY_QuadLocal = 1
    }

    /// <summary>
    /// Mengelola pemetaan koordinat grid 10x10 zig-zag, kalibrasi margin gambar papan,
    /// serta visualisasi Gizmos di Scene View dalam ruang lokal BoardRoot.
    /// </summary>
    public class BoardManager : MonoBehaviour
    {
        [Header("Referensi")]
        [SerializeField]
        private BoardConfig boardConfig;

        [Tooltip("Root transform papan (diisi otomatis oleh layer AR atau fallback ke transform ini).")]
        [SerializeField]
        private Transform boardRoot;

        [Header("Dimensi & Orientasi Papan (Meter Lokal)")]
        [SerializeField]
        private BoardSurfaceAxis surfaceAxis = BoardSurfaceAxis.XZ_Horizontal_UpY;

        [Tooltip("Lebar total visual papan dalam satuan meter lokal (default sesuai rasio 945x668 pada tinggi 0.30m).")]
        [Min(0.05f)]
        [SerializeField]
        private float boardWidth = 0.4244f;

        [Tooltip("Tinggi/panjang total visual papan dalam satuan meter lokal.")]
        [Min(0.05f)]
        [SerializeField]
        private float boardHeight = 0.30f;

        [Tooltip("Jarak angkat kecil di atas permukaan papan agar pion tidak z-fighting.")]
        [SerializeField]
        private float surfaceOffset = 0.002f;

        [Header("Kalibrasi Margin Grid (Normalized 0 - 0.5)")]
        [Range(0f, 0.5f)]
        [SerializeField]
        private float paddingLeft = 0.125f;

        [Range(0f, 0.5f)]
        [SerializeField]
        private float paddingRight = 0.138f;

        [Range(0f, 0.5f)]
        [SerializeField]
        private float paddingTop = 0.061f;

        [Range(0f, 0.5f)]
        [SerializeField]
        private float paddingBottom = 0.067f;

        [Header("Gizmos Kalibrasi Scene View")]
        [SerializeField]
        private bool showGizmos = true;

        [SerializeField]
        private bool showGridLines = true;

        [SerializeField]
        private bool showTileNumbers = true;

        [SerializeField]
        private bool showLinks = true;

        [Range(0.05f, 0.45f)]
        [SerializeField]
        private float gizmoSphereScale = 0.16f;

        private static readonly Vector2[] MultiPawnOffsets =
        {
            new Vector2(-0.22f, -0.22f),
            new Vector2(0.22f, -0.22f),
            new Vector2(-0.22f, 0.22f),
            new Vector2(0.22f, 0.22f)
        };

        public BoardConfig Config => boardConfig;
        public Transform BoardRoot => boardRoot != null ? boardRoot : transform;
        public BoardSurfaceAxis SurfaceAxis => surfaceAxis;
        public float BoardWidth => boardWidth;
        public float BoardHeight => boardHeight;
        public float PaddingLeft => paddingLeft;
        public float PaddingRight => paddingRight;
        public float PaddingTop => paddingTop;
        public float PaddingBottom => paddingBottom;

        /// <summary>
        /// Mengatur root transform papan (digunakan oleh layer AR saat meletakkan anchor).
        /// </summary>
        public void SetBoardRoot(Transform newRoot)
        {
            boardRoot = newRoot;
        }

        /// <summary>
        /// Mengatur dimensi papan dalam meter lokal.
        /// </summary>
        public void SetBoardDimensions(float width, float height)
        {
            boardWidth = Mathf.Max(0.05f, width);
            boardHeight = Mathf.Max(0.05f, height);
        }

        /// <summary>
        /// Mengatur aset BoardConfig secara runtime atau dari Editor utility.
        /// </summary>
        public void SetBoardConfig(BoardConfig config)
        {
            boardConfig = config;
        }

        /// <summary>
        /// Mengonversi nomor kotak (1-100) ke indeks kolom (0-9 kiri->kanan) dan baris (0-9 bawah->atas) zig-zag.
        /// </summary>
        public static void TileToGridCoords(int tileNumber, out int col, out int row)
        {
            int clamped = Mathf.Clamp(tileNumber, 1, BoardConfig.TotalTiles);
            int zeroBased = clamped - 1;
            row = zeroBased / BoardConfig.GridColumns;
            int colInRow = zeroBased % BoardConfig.GridColumns;
            col = (row % 2 == 0) ? colInRow : (BoardConfig.GridColumns - 1 - colInRow);
        }

        /// <summary>
        /// Menghitung koordinat UV ternormalisasi [0..1] dari titik tengah kotak (sudah memperhitungkan padding).
        /// </summary>
        public Vector2 GetTileNormalizedUV(int tileNumber)
        {
            TileToGridCoords(tileNumber, out int col, out int row);

            float usableWidth = Mathf.Max(0.05f, 1f - paddingLeft - paddingRight);
            float usableHeight = Mathf.Max(0.05f, 1f - paddingTop - paddingBottom);

            float u = paddingLeft + ((col + 0.5f) / BoardConfig.GridColumns) * usableWidth;
            float v = paddingBottom + ((row + 0.5f) / BoardConfig.GridRows) * usableHeight;
            return new Vector2(u, v);
        }

        /// <summary>
        /// Mengembalikan ukuran 1 kotak dalam satuan meter lokal (lebar, tinggi).
        /// </summary>
        public Vector2 GetCellSizeLocal()
        {
            float usableWidth = Mathf.Max(0.05f, 1f - paddingLeft - paddingRight);
            float usableHeight = Mathf.Max(0.05f, 1f - paddingTop - paddingBottom);

            return new Vector2(
                (usableWidth * boardWidth) / BoardConfig.GridColumns,
                (usableHeight * boardHeight) / BoardConfig.GridRows);
        }

        /// <summary>
        /// Mengembalikan arah normal lokal permukaan papan (arah atas bagi pion).
        /// </summary>
        public Vector3 GetLocalSurfaceNormal()
        {
            return surfaceAxis == BoardSurfaceAxis.XZ_Horizontal_UpY ? Vector3.up : Vector3.back;
        }

        /// <summary>
        /// Mengonversi koordinat UV ternormalisasi [0..1] menjadi posisi lokal terhadap BoardRoot.
        /// </summary>
        public Vector3 NormalizedToLocalPosition(float u, float v, float extraHeight = 0f)
        {
            float localX = (u - 0.5f) * boardWidth;
            float localY = (v - 0.5f) * boardHeight;
            float height = surfaceOffset + extraHeight;

            return surfaceAxis == BoardSurfaceAxis.XZ_Horizontal_UpY
                ? new Vector3(localX, height, localY)
                : new Vector3(localX, localY, -height);
        }

        /// <summary>
        /// Mengembalikan posisi lokal pion di kotak tertentu. Mendukung penyebaran otomatis 1-4 pion dalam satu kotak.
        /// </summary>
        public Vector3 GetTileLocalPosition(int tileNumber, int slotIndex = 0, int totalInTile = 1)
        {
            Vector2 cellSize = GetCellSizeLocal();
            Vector2 uv;

            if (tileNumber <= 0)
            {
                // Posisi staging tepat di bawah kotak 1 jika ada mode yang memulai dari luar papan (tile 0).
                Vector2 tile1Uv = GetTileNormalizedUV(1);
                float cellStepV = Mathf.Max(0.05f, 1f - paddingTop - paddingBottom) / BoardConfig.GridRows;
                uv = new Vector2(tile1Uv.x, tile1Uv.y - cellStepV * 0.75f);
            }
            else
            {
                uv = GetTileNormalizedUV(tileNumber);
            }

            Vector3 basePos = NormalizedToLocalPosition(uv.x, uv.y);
            if (totalInTile <= 1)
            {
                return basePos;
            }

            Vector2 offsetNorm = MultiPawnOffsets[Mathf.Abs(slotIndex) % MultiPawnOffsets.Length];
            float dx = offsetNorm.x * cellSize.x;
            float dy = offsetNorm.y * cellSize.y;

            return surfaceAxis == BoardSurfaceAxis.XZ_Horizontal_UpY
                ? basePos + new Vector3(dx, 0f, dy)
                : basePos + new Vector3(dx, dy, 0f);
        }

        /// <summary>
        /// Mengembalikan posisi world kotak dengan mentransformasikan posisi lokal melalui BoardRoot.
        /// </summary>
        public Vector3 GetTileWorldPosition(int tileNumber, int slotIndex = 0, int totalInTile = 1)
        {
            return BoardRoot.TransformPoint(GetTileLocalPosition(tileNumber, slotIndex, totalInTile));
        }

        private void OnValidate()
        {
            if (paddingLeft + paddingRight > 0.95f)
            {
                paddingRight = Mathf.Max(0f, 0.95f - paddingLeft);
            }

            if (paddingTop + paddingBottom > 0.95f)
            {
                paddingBottom = Mathf.Max(0f, 0.95f - paddingTop);
            }
        }

        private void OnDrawGizmos()
        {
            if (!showGizmos)
            {
                return;
            }

            Transform root = BoardRoot;
            Matrix4x4 previousMatrix = Gizmos.matrix;
            Gizmos.matrix = root.localToWorldMatrix;

            // 1. Batas luar gambar papan (putih)
            Gizmos.color = new Color(1f, 1f, 1f, 0.75f);
            DrawNormalizedRect(0f, 0f, 1f, 1f, 0f);

            // 2. Batas area grid terkalibrasi (kuning)
            float gridRight = 1f - paddingRight;
            float gridTop = 1f - paddingTop;
            Gizmos.color = Color.yellow;
            DrawNormalizedRect(paddingLeft, paddingBottom, gridRight, gridTop, 0.0005f);

            // 3. Garis grid 10x10
            if (showGridLines)
            {
                Gizmos.color = new Color(0f, 0.9f, 1f, 0.35f);
                for (int c = 1; c < BoardConfig.GridColumns; c++)
                {
                    float u = Mathf.Lerp(paddingLeft, gridRight, c / (float)BoardConfig.GridColumns);
                    Gizmos.DrawLine(
                        NormalizedToLocalPosition(u, paddingBottom, 0.0005f),
                        NormalizedToLocalPosition(u, gridTop, 0.0005f));
                }

                for (int r = 1; r < BoardConfig.GridRows; r++)
                {
                    float v = Mathf.Lerp(paddingBottom, gridTop, r / (float)BoardConfig.GridRows);
                    Gizmos.DrawLine(
                        NormalizedToLocalPosition(paddingLeft, v, 0.0005f),
                        NormalizedToLocalPosition(gridRight, v, 0.0005f));
                }
            }

            // 4. Titik tengah 100 kotak
            Vector2 cellSize = GetCellSizeLocal();
            float sphereRadius = Mathf.Min(cellSize.x, cellSize.y) * gizmoSphereScale;
            for (int tile = 1; tile <= BoardConfig.TotalTiles; tile++)
            {
                Vector3 localPos = GetTileLocalPosition(tile);
                if (tile == 1)
                {
                    Gizmos.color = Color.green;
                }
                else if (tile == BoardConfig.TotalTiles)
                {
                    Gizmos.color = new Color(1f, 0.85f, 0f, 1f);
                }
                else if (boardConfig != null && boardConfig.IsQuizTile(tile))
                {
                    Gizmos.color = Color.magenta;
                }
                else
                {
                    Gizmos.color = new Color(0.2f, 0.85f, 1f, 0.9f);
                }

                Gizmos.DrawSphere(localPos, sphereRadius);
            }

            // 5. Garis tangga (hijau) & ular (merah)
            if (showLinks && boardConfig != null)
            {
                float arcLift = Mathf.Min(cellSize.x, cellSize.y) * 0.35f;

                if (boardConfig.Ladders != null)
                {
                    Gizmos.color = new Color(0.15f, 0.95f, 0.3f, 0.95f);
                    for (int i = 0; i < boardConfig.Ladders.Count; i++)
                    {
                        DrawLinkGizmo(boardConfig.Ladders[i], arcLift, sphereRadius * 1.15f);
                    }
                }

                if (boardConfig.Snakes != null)
                {
                    Gizmos.color = new Color(1f, 0.25f, 0.25f, 0.95f);
                    for (int i = 0; i < boardConfig.Snakes.Count; i++)
                    {
                        DrawLinkGizmo(boardConfig.Snakes[i], arcLift, sphereRadius * 1.15f);
                    }
                }
            }

            Gizmos.matrix = previousMatrix;

#if UNITY_EDITOR
            if (showTileNumbers)
            {
                var labelStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = Color.black }
                };

                Vector3 normalOffset = GetLocalSurfaceNormal() * (sphereRadius * 1.2f);
                for (int tile = 1; tile <= BoardConfig.TotalTiles; tile++)
                {
                    Vector3 worldPos = root.TransformPoint(GetTileLocalPosition(tile) + normalOffset);
                    Handles.Label(worldPos, tile.ToString(), labelStyle);
                }
            }
#endif
        }

        private void DrawNormalizedRect(float uMin, float vMin, float uMax, float vMax, float extraHeight)
        {
            Vector3 p0 = NormalizedToLocalPosition(uMin, vMin, extraHeight);
            Vector3 p1 = NormalizedToLocalPosition(uMax, vMin, extraHeight);
            Vector3 p2 = NormalizedToLocalPosition(uMax, vMax, extraHeight);
            Vector3 p3 = NormalizedToLocalPosition(uMin, vMax, extraHeight);

            Gizmos.DrawLine(p0, p1);
            Gizmos.DrawLine(p1, p2);
            Gizmos.DrawLine(p2, p3);
            Gizmos.DrawLine(p3, p0);
        }

        private void DrawLinkGizmo(BoardLink link, float arcLift, float endRadius)
        {
            Vector3 start = GetTileLocalPosition(link.fromTile);
            Vector3 end = GetTileLocalPosition(link.toTile);
            Vector3 lift = GetLocalSurfaceNormal() * arcLift;

            Vector3 mid = Vector3.Lerp(start, end, 0.5f) + lift;
            Gizmos.DrawLine(start, mid);
            Gizmos.DrawLine(mid, end);
            Gizmos.DrawWireSphere(start, endRadius);
            Gizmos.DrawWireSphere(end, endRadius * 0.85f);
        }
    }
}
