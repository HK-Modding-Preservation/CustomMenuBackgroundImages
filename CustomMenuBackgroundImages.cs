using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Modding;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

namespace CustomMenuBackgroundMod
{
    // Pone la imagen a pantalla completa mientras este estilo de menu esta activo.
    // La imagen se carga solo cuando el estilo se activa por primera vez.
    public class BackgroundFitter : MonoBehaviour
    {
        public string ImagePath;
        public float Distance = 20f;

        private SpriteRenderer sr;
        private Texture2D tex;
        private Camera cam;

        private void Awake()
        {
            sr = GetComponent<SpriteRenderer>();
        }

        private void OnEnable()
        {
            LoadImage();
        }

        private void OnDestroy()
        {
            if (sr != null && sr.sprite != null) Destroy(sr.sprite);
            if (tex != null) Destroy(tex);
        }

        private void LoadImage()
        {
            if (sr == null || sr.sprite != null) return;

            try
            {
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                tex.LoadImage(File.ReadAllBytes(ImagePath));
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;

                sr.sprite = Sprite.Create(
                    tex,
                    new Rect(0, 0, tex.width, tex.height),
                    new Vector2(0.5f, 0.5f),
                    100f);
            }
            catch (Exception e)
            {
                Modding.Logger.LogError("[CustomMenuBackground] No se pudo cargar " + ImagePath + ": " + e);
            }
        }

        private Camera FindCamera()
        {
            // Primero la camara de la escena del menu
            Scene scene = gameObject.scene;
            if (scene.IsValid())
            {
                Camera fallback = null;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (Camera c in root.GetComponentsInChildren<Camera>(true))
                    {
                        if (c.CompareTag("MainCamera")) return c;
                        if (fallback == null) fallback = c;
                    }
                }
                if (fallback != null) return fallback;
            }

            if (Camera.main != null) return Camera.main;
            if (Camera.allCamerasCount > 0) return Camera.allCameras[0];
            return null;
        }

        private void LateUpdate()
        {
            if (sr == null || sr.sprite == null) return;

            if (cam == null) cam = FindCamera();
            if (cam == null) return;

            Transform t = cam.transform;
            transform.position = t.position + t.forward * Distance;
            transform.rotation = t.rotation;

            float viewH;
            if (cam.orthographic)
            {
                viewH = cam.orthographicSize * 2f;
            }
            else
            {
                viewH = 2f * Distance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            }
            float viewW = viewH * cam.aspect;

            Vector2 size = sr.sprite.bounds.size;
            float scale = Mathf.Max(viewW / size.x, viewH / size.y);
            transform.localScale = new Vector3(scale, scale, 1f);
        }
    }

    public class CustomMenuBackground : Mod
    {
        private readonly List<string> files = new List<string>();
        private readonly Dictionary<string, string> names = new Dictionary<string, string>();

        // SFCore recomienda registrar los estilos en el constructor del mod.
        public CustomMenuBackground() : base("Custom Menu Background")
        {
            LoadFileList();

            if (files.Count == 0) return;

            // Las versiones antiguas de SFCore necesitaban Initialize(); las nuevas ya no lo tienen.
            // Se llama solo si existe, para que valga con las dos.
            MethodInfo init = typeof(SFCore.MenuStyleHelper).GetMethod(
                "Initialize",
                BindingFlags.Public | BindingFlags.Static,
                null,
                Type.EmptyTypes,
                null);
            if (init != null)
            {
                init.Invoke(null, null);
            }

            ModHooks.LanguageGetHook += OnLanguageGet;

            // Un estilo de menu por cada imagen de la carpeta images.
            for (int i = 0; i < files.Count; i++)
            {
                string path = files[i];
                string key = "UI_MENU_STYLE_CUSTOMBG_" + i;

                names[key] = Path.GetFileNameWithoutExtension(path).Replace('_', ' ');

                SFCore.MenuStyleHelper.AddMenuStyleHook += self => BuildStyle(self, path, key);
            }

            Log("Estilos de menu registrados: " + files.Count);
        }

        public override string GetVersion() => "0.4.0";

        private void LoadFileList()
        {
            string dir = Path.Combine(
                Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "images");

            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            files.AddRange(
                Directory.GetFiles(dir)
                    .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f));
        }

        // Nombre que sale en Extras > Estilo de menu
        private string OnLanguageGet(string key, string sheet, string orig)
        {
            string n;
            if (names.TryGetValue(key, out n)) return n;
            return orig;
        }

        private (string, GameObject, int, string, string[], MenuStyles.MenuStyle.CameraCurves, AudioMixerSnapshot)
            BuildStyle(MenuStyles self, string path, string key)
        {
            // El objeto del estilo cuelga del propio MenuStyles, como los de serie.
            // Se crea desactivado: el juego lo activa cuando se elige este estilo.
            GameObject go = new GameObject("CustomBackground_" + Path.GetFileNameWithoutExtension(path));
            go.transform.SetParent(self.transform, false);
            go.SetActive(false);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = short.MinValue;

            var fitter = go.AddComponent<BackgroundFitter>();
            fitter.ImagePath = path;

            // Sin correccion de color
            var curves = new MenuStyles.MenuStyle.CameraCurves
            {
                saturation = 1.0f,
                redChannel = new AnimationCurve(),
                greenChannel = new AnimationCurve(),
                blueChannel = new AnimationCurve()
            };
            curves.redChannel.AddKey(new Keyframe(0f, 0f));
            curves.redChannel.AddKey(new Keyframe(1f, 1f));
            curves.greenChannel.AddKey(new Keyframe(0f, 0f));
            curves.greenChannel.AddKey(new Keyframe(1f, 1f));
            curves.blueChannel.AddKey(new Keyframe(0f, 0f));
            curves.blueChannel.AddKey(new Keyframe(1f, 1f));

            // Musica normal del menu
            AudioMixerSnapshot snapshot = null;
            if (self.styles != null)
            {
                foreach (var s in self.styles)
                {
                    if (s != null && s.musicSnapshot != null)
                    {
                        snapshot = s.musicSnapshot;
                        break;
                    }
                }
            }
            if (snapshot != null && snapshot.audioMixer != null)
            {
                AudioMixerSnapshot normal = snapshot.audioMixer.FindSnapshot("Normal");
                if (normal != null) snapshot = normal;
            }

            // -1 = logo por defecto, "" = desbloqueado desde el principio
            return (key, go, -1, "", null, curves, snapshot);
        }
    }
}
