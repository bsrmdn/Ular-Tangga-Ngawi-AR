using ARNgawi.Core;
using UnityEditor;
using UnityEngine;

namespace ARNgawi.Editor
{
    /// <summary>
    /// Utilitas Editor untuk membuat aset default BoardConfig, Material papan Ngawi (URP),
    /// serta rig uji kalibrasi grid & gameplay Fase 1 secara non-destruktif.
    /// </summary>
    public static class NgawiBoardSetupUtility
    {
        private const string DataFolder = "Assets/_Project/Data";
        private const string MaterialsFolder = "Assets/_Project/Materials";
        private const string TexturesFolder = "Assets/_Project/Textures";

        private const string BoardConfigAssetPath = DataFolder + "/BoardConfig_Ngawi.asset";
        private const string BoardMaterialAssetPath = MaterialsFolder + "/Mat_Board_Ngawi.mat";

        private static readonly string[] TextureCandidatePaths =
        {
            TexturesFolder + "/AR_Ular_Tangga_Ngawi.jpg",
            TexturesFolder + "/AR_Ular_Tangga_Ngawi.png",
            TexturesFolder + "/AR Ular Tangga Ngawi.png",
            TexturesFolder + "/AR Ular Tangga Ngawi.jpg"
        };

        /// <summary>
        /// Membuat BoardConfig_Ngawi.asset dan Mat_Board_Ngawi.mat jika belum ada,
        /// lalu mengikat tekstur papan dari Assets/_Project/Textures/.
        /// </summary>
        [MenuItem("Tools/AR Ngawi/1. Buat Aset Default (BoardConfig & Material Papan)", priority = 1)]
        public static void CreateDefaultBoardAssets()
        {
            EnsureFolderHierarchy(DataFolder);
            EnsureFolderHierarchy(MaterialsFolder);

            BoardConfig config = CreateOrLoadBoardConfig();
            Texture2D boardTexture = FindBoardTexture(out string texturePath);
            Material boardMaterial = CreateOrUpdateBoardMaterial(boardTexture);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            if (config != null)
            {
                EditorGUIUtility.PingObject(config);
                Selection.activeObject = config;
            }
            else if (boardMaterial != null)
            {
                EditorGUIUtility.PingObject(boardMaterial);
            }

            if (boardTexture != null)
            {
                float aspect = (float)boardTexture.width / Mathf.Max(1, boardTexture.height);
                Debug.Log($"[AR Ngawi Setup] Selesai. Tekstur papan: '{texturePath}' ({boardTexture.width}x{boardTexture.height}, rasio {aspect:F4}).");
            }
            else
            {
                Debug.LogWarning("[AR Ngawi Setup] Material dibuat, tetapi tekstur papan tidak ditemukan di Assets/_Project/Textures/. Pasang tekstur secara manual di Mat_Board_Ngawi.mat.");
            }
        }

        /// <summary>
        /// Membuat hierarki uji sementara di Scene aktif untuk kalibrasi padding Gizmos dan uji Play Mode Fase 1.
        /// </summary>
        [MenuItem("Tools/AR Ngawi/2. Buat Rig Uji Kalibrasi di Scene (Fase 1)", priority = 2)]
        public static void CreateCalibrationTestRigInScene()
        {
            BoardConfig config = CreateOrLoadBoardConfig();
            Texture2D boardTexture = FindBoardTexture(out _);
            Material boardMaterial = CreateOrUpdateBoardMaterial(boardTexture);
            AssetDatabase.SaveAssets();

            float boardHeight = 0.30f;
            float aspect = boardTexture != null && boardTexture.height > 0
                ? (float)boardTexture.width / boardTexture.height
                : (945f / 668f);
            float boardWidth = boardHeight * aspect;

            GameObject rigRoot = new GameObject("Ngawi_Fase1_TestRig");
            Undo.RegisterCreatedObjectUndo(rigRoot, "Buat Rig Uji Kalibrasi AR Ngawi");

            GameObject boardRootGo = new GameObject("BoardRoot");
            boardRootGo.transform.SetParent(rigRoot.transform, false);
            BoardManager boardManager = boardRootGo.AddComponent<BoardManager>();
            boardManager.SetBoardRoot(boardRootGo.transform);
            boardManager.SetBoardConfig(config);
            boardManager.SetBoardDimensions(boardWidth, boardHeight);

            // Quad diputar 90 derajat pada sumbu X agar UV (0,0) berada di kiri-bawah (-X, -Z)
            // dan sisi depan menghadap ke atas (+Y), cocok dengan BoardSurfaceAxis.XZ_Horizontal_UpY.
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "BoardVisual_Quad";
            quad.transform.SetParent(boardRootGo.transform, false);
            quad.transform.localPosition = Vector3.zero;
            quad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            quad.transform.localScale = new Vector3(boardWidth, boardHeight, 1f);

            if (quad.TryGetComponent(out Collider quadCollider))
            {
                Object.DestroyImmediate(quadCollider);
            }

            if (boardMaterial != null && quad.TryGetComponent(out MeshRenderer quadRenderer))
            {
                quadRenderer.sharedMaterial = boardMaterial;
            }

            GameObject gameSystemGo = new GameObject("GameSystem");
            gameSystemGo.transform.SetParent(rigRoot.transform, false);
            QuizManager quizManager = gameSystemGo.AddComponent<QuizManager>();
            GameManager gameManager = gameSystemGo.AddComponent<GameManager>();

            // Hubungkan serialized field melalui SerializedObject agar tidak butuh setter publik ekstra.
            SerializedObject gmSerialized = new SerializedObject(gameManager);
            gmSerialized.FindProperty("boardManager").objectReferenceValue = boardManager;
            gmSerialized.FindProperty("boardConfig").objectReferenceValue = config;
            gmSerialized.FindProperty("quizManager").objectReferenceValue = quizManager;
            gmSerialized.ApplyModifiedPropertiesWithoutUndo();

            Selection.activeGameObject = boardRootGo;
            if (SceneView.lastActiveSceneView != null)
            {
                SceneView.lastActiveSceneView.FrameSelected();
            }

            Debug.Log("[AR Ngawi Setup] Rig uji kalibrasi 'Ngawi_Fase1_TestRig' berhasil dibuat di Scene aktif. Pilih 'BoardRoot' untuk melihat Gizmos 100 kotak & kalibrasi padding.");
        }

        /// <summary>
        /// Menjalankan Validate() pada BoardConfig yang dipilih atau aset default.
        /// </summary>
        [MenuItem("Tools/AR Ngawi/3. Validasi BoardConfig", priority = 3)]
        public static void ValidateSelectedOrDefaultBoardConfig()
        {
            BoardConfig target = Selection.activeObject as BoardConfig;
            if (target == null)
            {
                target = AssetDatabase.LoadAssetAtPath<BoardConfig>(BoardConfigAssetPath);
            }

            if (target == null)
            {
                Debug.LogWarning("[AR Ngawi Setup] Tidak ada BoardConfig yang dipilih dan BoardConfig_Ngawi.asset belum dibuat.");
                return;
            }

            bool ok = target.Validate();
            if (ok)
            {
                Debug.Log($"[AR Ngawi Setup] Validasi '{target.name}' SUKSES! ({target.Ladders.Count} tangga, {target.Snakes.Count} ular).", target);
            }
        }

        private static BoardConfig CreateOrLoadBoardConfig()
        {
            BoardConfig existing = AssetDatabase.LoadAssetAtPath<BoardConfig>(BoardConfigAssetPath);
            if (existing != null)
            {
                existing.Validate();
                return existing;
            }

            BoardConfig created = ScriptableObject.CreateInstance<BoardConfig>();
            created.ResetToDefaultNgawiLinks();
            AssetDatabase.CreateAsset(created, BoardConfigAssetPath);
            EditorUtility.SetDirty(created);
            created.Validate();
            Debug.Log($"[AR Ngawi Setup] BoardConfig dibuat di '{BoardConfigAssetPath}'.", created);
            return created;
        }

        private static Material CreateOrUpdateBoardMaterial(Texture2D boardTexture)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(BoardMaterialAssetPath);
            if (mat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                    ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                    ?? Shader.Find("Standard");

                if (shader == null)
                {
                    Debug.LogError("[AR Ngawi Setup] Shader URP Lit maupun Standard tidak ditemukan.");
                    return null;
                }

                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, BoardMaterialAssetPath);
                Debug.Log($"[AR Ngawi Setup] Material papan dibuat di '{BoardMaterialAssetPath}' menggunakan shader '{shader.name}'.", mat);
            }

            if (boardTexture != null)
            {
                if (mat.HasProperty("_BaseMap"))
                {
                    mat.SetTexture("_BaseMap", boardTexture);
                }
                mat.mainTexture = boardTexture;
            }

            if (mat.HasProperty("_BaseColor"))
            {
                mat.SetColor("_BaseColor", Color.white);
            }
            if (mat.HasProperty("_Smoothness"))
            {
                mat.SetFloat("_Smoothness", 0.2f);
            }
            if (mat.HasProperty("_Metallic"))
            {
                mat.SetFloat("_Metallic", 0f);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Texture2D FindBoardTexture(out string resolvedPath)
        {
            for (int i = 0; i < TextureCandidatePaths.Length; i++)
            {
                Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TextureCandidatePaths[i]);
                if (tex != null)
                {
                    resolvedPath = TextureCandidatePaths[i];
                    return tex;
                }
            }

            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { TexturesFolder });
            if (guids != null && guids.Length > 0)
            {
                resolvedPath = AssetDatabase.GUIDToAssetPath(guids[0]);
                return AssetDatabase.LoadAssetAtPath<Texture2D>(resolvedPath);
            }

            resolvedPath = string.Empty;
            return null;
        }

        private static void EnsureFolderHierarchy(string fullAssetPath)
        {
            if (AssetDatabase.IsValidFolder(fullAssetPath))
            {
                return;
            }

            string[] parts = fullAssetPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }
    }
}
