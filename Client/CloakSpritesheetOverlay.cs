using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using HornetCloakColor.Shared;

namespace HornetCloakColor.Client
{
    // Opt-in diagnostic only. No scene scans, exports or rendering changes when closed.
    [DefaultExecutionOrder(33000)]
    [DisallowMultipleComponent]
    internal sealed class CloakSpritesheetOverlay : MonoBehaviour
    {
        public static CloakSpritesheetOverlay? Instance { get; private set; }

        private sealed class Entry
        {
            public Texture Texture = null!;
            public string Name = "";
            public string MaskPath = "";
            public string ObjectPath = "";
            public string ShaderName = "";
            public bool Applied;
            public bool Visible;
            public bool Hero;
        }

        private readonly List<Entry> _entries = new();
        private readonly List<Entry> _filtered = new();
        private bool _open, _allLoaded, _missingOnly = true;
        private bool _previousCursor;
        private CursorLockMode _previousLock;
        private string _search = "", _message = "";
        private Vector2 _scroll;
        private Entry? _selected;

        public static void EnsureCreated()
        {
            if (!CloakPaletteConfig.SpritesheetOverlayText || Instance != null) return;
            var go = new GameObject("HornetCloakColorAtlasBrowser");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<CloakSpritesheetOverlay>();
        }

        private void OnDestroy()
        {
            if (_open) Close();
            if (ReferenceEquals(Instance, this)) Instance = null;
        }

        private void Open()
        {
            if (_open) return;
            _previousCursor = Cursor.visible;
            _previousLock = Cursor.lockState;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            _open = true;
            Refresh();
        }

        private void Close()
        {
            _open = false;
            Cursor.lockState = _previousLock;
            Cursor.visible = _previousCursor;
            _entries.Clear();
            _filtered.Clear();
            _selected = null;
        }

        private static bool IsUnder(Transform t, Transform? root)
        {
            if (root == null) return false;
            for (var p = t; p != null; p = p.parent)
                if (p == root) return true;
            return false;
        }

        private static bool IsVisible(Renderer r) =>
            r.enabled && r.gameObject.activeInHierarchy && r.isVisible;

        private static string ObjectPath(Transform t)
        {
            string path = t.name;
            for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        private static bool Contains(string text, string value) =>
            text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;

        private void Refresh()
        {
            _entries.Clear();
            _selected = null;
            _scroll = Vector2.zero;
            _message = "";
            var seen = new Dictionary<string, Entry>(StringComparer.Ordinal);
            var hero = HeroController.instance ?? HeroController.SilentInstance;
            Transform? root = hero != null ? hero.transform : null;
            var inactive = _allLoaded ? FindObjectsInactive.Include : FindObjectsInactive.Exclude;

            void Add(Renderer renderer, Texture tex, string name, string maskPath, string key)
            {
                if (tex == null) return;
                var visible = IsVisible(renderer);
                var isHero = IsUnder(renderer.transform, root);
                if (!_allLoaded && !visible && !(isHero && renderer.enabled && renderer.gameObject.activeInHierarchy))
                    return;

                var mat = renderer.sharedMaterial;
                var shader = mat != null ? mat.shader : null;
                var applied = shader != null && shader == CloakShaderManager.Shader;
                var path = ObjectPath(renderer.transform);

                if (seen.TryGetValue(key, out var existing))
                {
                    bool allApplied = existing.Applied && applied;
                    if ((visible && !existing.Visible) || (isHero && !existing.Hero))
                    {
                        existing.ObjectPath = path;
                        existing.Name = name;
                        existing.ShaderName = shader != null ? shader.name : "(none)";
                        existing.Applied = applied;
                    }
                    existing.Visible |= visible;
                    existing.Hero |= isHero;
                    // If one actual renderer is unmasked, keep the atlas visible in the filter.
                    existing.Applied = allApplied;
                    return;
                }

                var entry = new Entry
                {
                    Texture = tex, Name = name, MaskPath = maskPath, ObjectPath = path,
                    ShaderName = shader != null ? shader.name : "(none)",
                    Applied = applied, Visible = visible, Hero = isHero
                };
                seen.Add(key, entry);
                _entries.Add(entry);
            }

            try
            {
                foreach (var renderer in FindObjectsByType<MeshRenderer>(inactive, FindObjectsSortMode.None))
                {
                    if (renderer == null) continue;
                    if (!_allLoaded && !IsVisible(renderer) && !IsUnder(renderer.transform, root)) continue;
                    var mat = renderer.sharedMaterial;
                    if (mat == null || !mat.HasProperty(CloakShaderManager.MainTexId)) continue;
                    var tex = mat.mainTexture;
                    if (tex == null) continue;
                    var sprite = CloakMaterialApplier.ResolveTk2dSprite(renderer);
                    if (sprite == null) continue;
                    var collection = sprite.Collection != null ? sprite.Collection.name : "(unknown collection)";
                    var maskPath = CloakSpritesheetPaths.FormatTk2dMaskPath(collection, tex);
                    Add(renderer, tex, collection + " / " + tex.name, maskPath,
                        "tk2d:" + tex.GetInstanceID() + ":" + collection);
                }
                foreach (var renderer in FindObjectsByType<SpriteRenderer>(inactive, FindObjectsSortMode.None))
                {
                    if (renderer == null || renderer.sprite == null || renderer.sprite.texture == null) continue;
                    var sprite = renderer.sprite;
                    var tex = sprite.texture;
                    var stem = string.IsNullOrEmpty(sprite.name) ? tex.name : sprite.name;
                    Add(renderer, tex, stem + " / " + tex.name,
                        CloakSpritesheetPaths.FormatTexture2DMaskPath(stem),
                        "sprite:" + tex.GetInstanceID());
                }
            }
            catch (Exception ex) { _message = "Scan error: " + ex.Message; Log.Warn(_message); }

            // Prioritize player and candidate names, then visible objects. Everything else remains searchable.
            int Rank(Entry e) => e.Hero ? 0 :
                Contains(e.Name + e.ObjectPath, "hornet") || Contains(e.Name + e.ObjectPath, "knight") ||
                Contains(e.Name + e.ObjectPath, "fishing") || Contains(e.Name + e.ObjectPath, "boat") ? 1 :
                e.Visible ? 2 : 3;
            _entries.Sort((a, b) =>
            {
                int cmp = Rank(a).CompareTo(Rank(b));
                return cmp != 0 ? cmp : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            });
            Refilter();
        }

        private void Refilter()
        {
            _filtered.Clear();
            foreach (var e in _entries)
            {
                if (e.Texture == null || (_missingOnly && e.Applied)) continue;
                if (_search.Length > 0 && !Contains(e.Name + " " + e.MaskPath + " " + e.ObjectPath, _search)) continue;
                _filtered.Add(e);
            }
            if (_selected != null && !_filtered.Contains(_selected)) _selected = null;
            if (_selected == null && _filtered.Count > 0) _selected = _filtered[0];
            _scroll = Vector2.zero;
        }

        private void Export(Entry e)
        {
            if (e.Texture == null) { _message = "Texture unloaded. Refresh."; return; }
            var tex = e.Texture;
            var previous = RenderTexture.active;
            RenderTexture? rt = null;
            Texture2D? copy = null;
            try
            {
                var baseDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
                string name = CloakDiskNames.SanitizeFileStem(e.Name.Replace("/", "-"));
                if (name.Length > 90) name = name.Substring(0, 90);
                string dest = Path.Combine(baseDir, "CloakDiagnostics", "Browser",
                    name + "-" + tex.GetInstanceID());
                Directory.CreateDirectory(dest);
                rt = RenderTexture.GetTemporary(tex.width, tex.height, 0,
                    RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                copy = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false, true);
                copy.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
                copy.Apply(false, false);
                File.WriteAllBytes(Path.Combine(dest, "original.png"), copy.EncodeToPNG());
                File.WriteAllText(Path.Combine(dest, "info.txt"),
                    "Texture: " + e.Name + "\nSize: " + tex.width + " x " + tex.height +
                    "\nObject: " + e.ObjectPath + "\nSuggested mask: " + e.MaskPath +
                    "\nShader: " + e.ShaderName + "\nCloak shader active: " + e.Applied + "\n");
                _message = "Exported: CloakDiagnostics/Browser/" + Path.GetFileName(dest);
                Log.Info("[AtlasBrowser] " + _message);
            }
            catch (Exception ex) { _message = "Export error: " + ex.Message; Log.Warn(_message); }
            finally
            {
                RenderTexture.active = previous;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (copy != null) UnityEngine.Object.Destroy(copy);
            }
        }

        private void OnGUI()
        {
            if (!CloakPaletteConfig.SpritesheetOverlayText) return;
            var ev = Event.current;
            if (ev != null && ev.type == EventType.KeyDown && ev.keyCode == KeyCode.F8)
            {
                if (_open) Close(); else Open();
                ev.Use();
            }
            if (!_open)
            {
                if (GUI.Button(new Rect(12, 12, 140, 27), "Atlas browser (F8)")) Open();
                return;
            }
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            float w = Mathf.Min(Screen.width - 24, 1250);
            float h = Mathf.Min(Screen.height - 24, 850);
            if (w < 400 || h < 300) return;
            GUI.Box(new Rect(12, 12, w, h), "");
            GUI.BeginGroup(new Rect(12, 12, w, h));
            if (GUI.Button(new Rect(w - 95, 8, 85, 30), "Close F8"))
            {
                GUI.EndGroup(); Close(); return;
            }
            GUI.Label(new Rect(12, 10, 250, 28), "Hornet - texture browser");
            if (GUI.Button(new Rect(12, 42, 105, 28), "Refresh")) Refresh();
            bool all = GUI.Toggle(new Rect(125, 43, 175, 27), _allLoaded, "All loaded sprites");
            if (all != _allLoaded) { _allLoaded = all; Refresh(); }
            bool missing = GUI.Toggle(new Rect(305, 43, 155, 27), _missingOnly, "Without cloak shader");
            if (missing != _missingOnly) { _missingOnly = missing; Refilter(); }
            GUI.Label(new Rect(12, 76, 80, 24), "Search:");
            string search = GUI.TextField(new Rect(84, 76, Mathf.Max(140, w - 260), 24), _search);
            if (search != _search) { _search = search; Refilter(); }
            GUI.Label(new Rect(w - 165, 76, 150, 24), _filtered.Count + " / " + _entries.Count + " atlases");

            float listWidth = Mathf.Min(465, w * .47f);
            float bodyHeight = h - 145;
            const float rowHeight = 48;
            float contentWidth = listWidth - 22;
            _scroll = GUI.BeginScrollView(new Rect(12, 110, listWidth, bodyHeight), _scroll,
                new Rect(0, 0, contentWidth, Mathf.Max(bodyHeight, _filtered.Count * rowHeight)));
            int start = Mathf.Max(0, (int)(_scroll.y / rowHeight));
            int end = Mathf.Min(_filtered.Count, start + (int)(bodyHeight / rowHeight) + 2);
            for (int i = start; i < end; i++)
            {
                var e = _filtered[i];
                float y = i * rowHeight;
                if (GUI.Button(new Rect(0, y, contentWidth, rowHeight - 2), ""))
                    _selected = e;
                if (e.Texture != null)
                    GUI.DrawTexture(new Rect(3, y + 3, 42, rowHeight - 6), e.Texture, ScaleMode.ScaleToFit, true);
                GUI.Label(new Rect(50, y + 1, contentWidth - 54, 22), e.Name);
                GUI.Label(new Rect(50, y + 22, contentWidth - 54, 22),
                    (ReferenceEquals(e, _selected) ? "> " : "") + (e.Applied ? "Cloak shader active" : "No cloak shader") +
                    (e.Hero ? " | Hero" : e.Visible ? " | Visible" : " | Loaded"));
            }
            GUI.EndScrollView();

            var sel = _selected;
            float right = listWidth + 26;
            float rightWidth = w - right - 12;
            if (sel != null && sel.Texture != null)
            {
                GUI.Label(new Rect(right, 110, rightWidth, 24), sel.Name + "  " + sel.Texture.width + " x " + sel.Texture.height);
                var wrap = new GUIStyle(GUI.skin.label) { wordWrap = true, fontSize = 12 };
                GUI.Label(new Rect(right, 133, rightWidth, 55), sel.ObjectPath + "\n" + sel.MaskPath, wrap);
                GUI.DrawTexture(new Rect(right, 190, rightWidth, Mathf.Max(60, h - 265)),
                    sel.Texture, ScaleMode.ScaleToFit, true);
                if (GUI.Button(new Rect(right, h - 67, rightWidth, 28), "Export selected PNG + info")) Export(sel);
            }
            GUI.Label(new Rect(12, h - 34, w - 24, 28), _message);
            GUI.EndGroup();
        }
    }
}
