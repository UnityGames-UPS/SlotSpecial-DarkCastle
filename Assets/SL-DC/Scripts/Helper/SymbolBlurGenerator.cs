#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

public class SymbolBlurGenerator : EditorWindow
{
    private const string PrefKeyBlurStrength = "DC_SymbolBlur_Strength";
    private const string ScenePath = "Assets/SL-DC/Scenes/GameScene.unity";
    private const string SymbolFolder = "Assets/SL-DC/Art/Symbols";
    private const string OutputFolder = SymbolFolder + "/Blur";
    private const float MinimumBlurStrength = 0.01f;
    private const float MaximumBlurStrength = 0.40f;
    private const float DefaultBlurStrength = MinimumBlurStrength;

    [SerializeField] private float blurStrength = DefaultBlurStrength;

    [MenuItem("Tools/Dark Castle/Generate Blurred Symbols")]
    public static void ShowWindow()
    {
        var window = GetWindow<SymbolBlurGenerator>("Symbol Blur Generator");
        window.blurStrength = EditorPrefs.GetFloat(PrefKeyBlurStrength, DefaultBlurStrength);
        window.Show();
    }

    private void OnGUI()
    {
        EditorGUI.BeginChangeCheck();
        blurStrength = EditorGUILayout.Slider("Blur Strength (% of Height)", blurStrength,
            MinimumBlurStrength, MaximumBlurStrength);
        if (EditorGUI.EndChangeCheck())
            EditorPrefs.SetFloat(PrefKeyBlurStrength, blurStrength);

        EditorGUILayout.HelpBox(
            "Generates vertical blur sprites for the Dark Castle symbols and assigns them to the reels. Save the scene to keep the assignments.",
            MessageType.Info);

        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Generate and Assign Blurred Symbols"))
                GenerateAll(blurStrength);
        }
    }

    public static void GenerateAll(float strength = DefaultBlurStrength)
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != ScenePath)
        {
            Debug.LogError("[SymbolBlurGenerator] Open Dark Castle's GameScene in Edit mode first.");
            return;
        }

        var views = new List<SlotView>();
        foreach (GameObject root in scene.GetRootGameObjects())
            views.AddRange(root.GetComponentsInChildren<SlotView>(true));

        if (views.Count != 1)
        {
            Debug.LogError("[SymbolBlurGenerator] GameScene must contain one SlotView.");
            return;
        }

        var serializedView = new SerializedObject(views[0]);
        SerializedProperty symbols = serializedView.FindProperty("symbolVisuals");
        if (symbols == null || symbols.arraySize == 0)
        {
            Debug.LogError("[SymbolBlurGenerator] SlotView has no symbol visuals.");
            return;
        }

        var ids = new int[symbols.arraySize];
        var sourceSprites = new Sprite[symbols.arraySize];
        var uniqueIds = new HashSet<int>();
        var uniqueSprites = new HashSet<Sprite>();
        for (int i = 0; i < symbols.arraySize; i++)
        {
            SerializedProperty entry = symbols.GetArrayElementAtIndex(i);
            int id = entry.FindPropertyRelative("symbolId").intValue;
            var sprite = entry.FindPropertyRelative("sprite").objectReferenceValue as Sprite;
            if (id < 0 || !uniqueIds.Add(id) || sprite == null || !uniqueSprites.Add(sprite))
            {
                Debug.LogError("[SymbolBlurGenerator] Each entry needs a unique ID and source sprite.");
                return;
            }

            string sourcePath = AssetDatabase.GetAssetPath(sprite);
            var importer = AssetImporter.GetAtPath(sourcePath) as TextureImporter;
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(sourcePath);
            if (!string.Equals(Path.GetExtension(sourcePath), ".png", StringComparison.OrdinalIgnoreCase) ||
                importer == null || importer.spriteImportMode != SpriteImportMode.Single ||
                texture == null || sprite.rect != new Rect(0, 0, texture.width, texture.height))
            {
                Debug.LogError($"[SymbolBlurGenerator] {sprite.name} must be a single sprite covering its source PNG.");
                return;
            }

            ids[i] = id;
            sourceSprites[i] = sprite;
        }

        var generated = new Sprite[ids.Length];
        try
        {
            if (!AssetDatabase.IsValidFolder(OutputFolder))
                AssetDatabase.CreateFolder(SymbolFolder, "Blur");

            float safeStrength = Mathf.Clamp(strength, MinimumBlurStrength, MaximumBlurStrength);
            for (int i = 0; i < ids.Length; i++)
            {
                EditorUtility.DisplayProgressBar("Generating Blurred Symbols", sourceSprites[i].name,
                    (float)i / ids.Length);
                generated[i] = GenerateBlurSprite(sourceSprites[i], ids[i], safeStrength);
            }

            for (int i = 0; i < generated.Length; i++)
            {
                symbols.GetArrayElementAtIndex(i).FindPropertyRelative("blurredSprite")
                    .objectReferenceValue = generated[i];
            }

            serializedView.ApplyModifiedProperties();
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log($"[SymbolBlurGenerator] Assigned {generated.Length} blurred sprites. Save GameScene to keep them.");
        }
        catch (Exception error)
        {
            Debug.LogException(error);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    private static Sprite GenerateBlurSprite(Sprite sourceSprite, int id, float strength)
    {
        Texture2D sourceCopy = null;
        Texture2D blurred = null;
        try
        {
            string sourcePath = AssetDatabase.GetAssetPath(sourceSprite);
            sourceCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(sourceCopy, File.ReadAllBytes(sourcePath)) ||
                sourceSprite.rect.size != new Vector2(sourceCopy.width, sourceCopy.height))
                throw new InvalidOperationException($"Source PNG dimensions do not match {sourceSprite.name}.");

            blurred = ApplyVerticalGaussianBlur(sourceCopy, strength);

            string path = $"{OutputFolder}/{id:D2}_blur.png";
            File.WriteAllBytes(path, blurred.EncodeToPNG());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            var sourceImporter = (TextureImporter)AssetImporter.GetAtPath(sourcePath);
            var settings = new TextureImporterSettings();
            sourceImporter.ReadTextureSettings(settings);
            importer.SetTextureSettings(settings);
            importer.maxTextureSize = sourceImporter.maxTextureSize;
            importer.textureCompression = sourceImporter.textureCompression;
            importer.SaveAndReimport();

            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
                throw new InvalidOperationException($"Could not import generated sprite {path}.");

            return sprite;
        }
        finally
        {
            if (blurred != null) Object.DestroyImmediate(blurred);
            if (sourceCopy != null) Object.DestroyImmediate(sourceCopy);
        }
    }

    private static Texture2D ApplyVerticalGaussianBlur(Texture2D source, float strengthRatio)
    {
        int w = source.width;
        int h = source.height;

        Color[] pixels = source.GetPixels();
        float sigma = h * strengthRatio;
        int radius = Mathf.CeilToInt(2.0f * sigma);

        float[] kernel = new float[2 * radius + 1];
        float kernelSum = 0f;
        for (int i = -radius; i <= radius; i++)
        {
            float val = Mathf.Exp(-(i * i) / (2f * sigma * sigma));
            kernel[i + radius] = val;
            kernelSum += val;
        }
        for (int i = 0; i < kernel.Length; i++) kernel[i] /= kernelSum;

        float[] premulR = new float[w * h];
        float[] premulG = new float[w * h];
        float[] premulB = new float[w * h];
        float[] alpha = new float[w * h];

        for (int y = 0; y < h; y++)
        {
            int rowOffset = y * w;
            for (int x = 0; x < w; x++)
            {
                Color c = pixels[rowOffset + x];
                int colIdx = x * h + y;
                premulR[colIdx] = c.r * c.a;
                premulG[colIdx] = c.g * c.a;
                premulB[colIdx] = c.b * c.a;
                alpha[colIdx]   = c.a;
            }
        }

        float[] outR = new float[w * h];
        float[] outG = new float[w * h];
        float[] outB = new float[w * h];
        float[] outA = new float[w * h];

        Parallel.For(0, w, x =>
        {
            int colOffset = x * h;
            for (int y = 0; y < h; y++)
            {
                float rAcc = 0f, gAcc = 0f, bAcc = 0f, aAcc = 0f;
                int kMin = Mathf.Max(-radius, -y);
                int kMax = Mathf.Min(radius, h - 1 - y);

                for (int k = kMin; k <= kMax; k++)
                {
                    float wgt = kernel[k + radius];
                    int sampleIdx = colOffset + y + k;
                    rAcc += premulR[sampleIdx] * wgt;
                    gAcc += premulG[sampleIdx] * wgt;
                    bAcc += premulB[sampleIdx] * wgt;
                    aAcc += alpha[sampleIdx]   * wgt;
                }

                int outIdx = colOffset + y;
                outR[outIdx] = rAcc;
                outG[outIdx] = gAcc;
                outB[outIdx] = bAcc;
                outA[outIdx] = aAcc;
            }
        });

        Color[] outPixels = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            int rowOffset = y * w;
            for (int x = 0; x < w; x++)
            {
                int colIdx = x * h + y;
                float a = outA[colIdx];
                if (a > 0.0001f)
                {
                    float invA = 1f / a;
                    outPixels[rowOffset + x] = new Color(
                        Mathf.Clamp01(outR[colIdx] * invA),
                        Mathf.Clamp01(outG[colIdx] * invA),
                        Mathf.Clamp01(outB[colIdx] * invA),
                        Mathf.Clamp01(a)
                    );
                }
                else
                {
                    outPixels[rowOffset + x] = Color.clear;
                }
            }
        }

        Texture2D blurred = new Texture2D(w, h, TextureFormat.RGBA32, false);
        blurred.SetPixels(outPixels);
        blurred.Apply();

        return blurred;
    }
}
#endif
