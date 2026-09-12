using System.IO;
using SuperLig.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace SuperLig.Editor
{
    /// <summary>
    /// Menü: SuperLig ▸ Sahneyi Kur. PanelSettings + tema + Main sahnesi (UIDocument + GameBootstrap) oluşturur.
    /// Tekrar çalıştırmak güvenlidir (varsa üzerine yazar).
    /// </summary>
    public static class SceneSetup
    {
        private const string UiDir = "Assets/SuperLig/UI";
        private const string SceneDir = "Assets/SuperLig/Scenes";

        [MenuItem("SuperLig/Sahneyi Kur")]
        public static void Setup()
        {
            Directory.CreateDirectory(SceneDir);

            // Tema (.tss): Unity varsayılan runtime temasını içe alır
            string tssPath = UiDir + "/SuperLigTheme.tss";
            if (!File.Exists(tssPath))
            {
                File.WriteAllText(tssPath, "@import url(\"unity-theme://default\");\n");
                AssetDatabase.ImportAsset(tssPath);
            }
            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(tssPath);

            // PanelSettings
            string psPath = UiDir + "/SuperLigPanel.asset";
            var ps = AssetDatabase.LoadAssetAtPath<PanelSettings>(psPath);
            if (ps == null)
            {
                ps = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(ps, psPath);
            }
            ps.themeStyleSheet = theme;
            // Not: ScaleWithScreenSize ile Game view'da işaretçi konumu kayabiliyor (satırın bir üstü seçiliyor).
            // Şimdilik 1:1 piksel; ölçekleme ihtiyacı olursa tekrar bakılır.
            ps.scaleMode = PanelScaleMode.ConstantPixelSize;
            ps.scale = 1f;
            ps.referenceDpi = 96f;
            ps.fallbackDpi = 96f;
            EditorUtility.SetDirty(ps);

            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UiDir + "/MainShell.uxml");
            if (uxml == null) { Debug.LogError("MainShell.uxml bulunamadı"); return; }

            // Sahne
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cam = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            cam.tag = "MainCamera";
            var c = cam.GetComponent<Camera>(); c.clearFlags = CameraClearFlags.SolidColor; c.backgroundColor = new Color(0.08f, 0.085f, 0.11f);

            var boot = new GameObject("GameBootstrap", typeof(GameBootstrap));
            boot.GetComponent<GameBootstrap>().seed = 0;   // 0 = her Play'de yeni kura
            var ui = new GameObject("UI", typeof(UIDocument), typeof(UIShell));
            var doc = ui.GetComponent<UIDocument>();
            doc.panelSettings = ps;
            doc.visualTreeAsset = uxml;

            string scenePath = SceneDir + "/Main.unity";
            EditorSceneManager.SaveScene(scene, scenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("SuperLig sahnesi kuruldu: " + scenePath + " — Play'e bas.");
        }
    }
}
