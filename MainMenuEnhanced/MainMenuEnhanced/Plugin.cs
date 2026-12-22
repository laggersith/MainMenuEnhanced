using UnityEngine.Video;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace MainMenuEnhanced
{
    [BepInPlugin("com.tyce.mainmenuenhanced",
                 "Main Menu Enhancements",
                 "0.9.1")]

    public class Plugin : BaseUnityPlugin
    {
        private ConfigEntry<bool> fps, ms, right;
        private ConfigEntry<int> size;

        private bool open;
        private int tab;
        private float seconds;
        private GUIStyle style;

        private ConfigEntry<string> wallpaper;
        private string folder, status = "";
        private string[] files = new string[0];
        private int index;
        private Texture2D current, preview;
        private UnityEngine.UI.RawImage layer;
        private KSP.Game.StartupFlow.LandingHUD hud;
        private float nextSearch;

        private VideoPlayer playing, candidate;
        private string playingPath;
        private float previewStarted;
        private bool startingMovie;

        private static bool IsMovie(string path)
        {
            return string.Equals(Path.GetExtension(path), ".mp4", System.StringComparison.OrdinalIgnoreCase);
        }

        private VideoPlayer CreateMovie(string path)
        {
            var host = new GameObject("MME Video");
            host.transform.SetParent(transform, false);
            try
            {
                var player = host.AddComponent<VideoPlayer>();
                player.playOnAwake = false;
                player.source = VideoSource.Url;
                player.renderMode = VideoRenderMode.APIOnly;
                player.audioOutputMode = VideoAudioOutputMode.None;
                player.isLooping = true;
                player.waitForFirstFrame = true;
                player.errorReceived += VideoError;
                string localPath = Path.GetFullPath(path).Replace(Path.DirectorySeparatorChar, '/');
                if (!File.Exists(localPath)) throw new FileNotFoundException("Background video not found", localPath);
                player.url = localPath;
                Logger.LogInfo("Opening local video: " + Path.GetFileName(localPath));
                return player;
            }
            catch { Destroy(host); throw; }
        }

        // The incoming layer is a child of the current image, below the menu controls.
        private VideoPlayer incoming;
        private UnityEngine.UI.RawImage blend;
        private string nextPath;
        private float queuedAt, fadeStart = -1, fadeDuration;
        private bool requested;
        private readonly System.Collections.Generic.HashSet<string> failed =
            new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

        private void CancelFade()
        {
            if (blend) { blend.enabled = false; blend.texture = null; }
            if (playing) playing.isLooping = true;
            var unused = incoming;
            incoming = null;
            requested = false;
            fadeStart = -1;
            ReleaseMovie(unused);
        }

        private void SkipVideo(string reason)
        {
            Logger.LogWarning("Skipping " + nextPath + ": " + reason);
            failed.Add(nextPath);
            CancelFade();
            startingMovie = false;
        }

        private static Rect Crop(Texture tex)
        {
            float ratio = (float)Screen.width * tex.height /
                (Mathf.Max(1, Screen.height) * (float)Mathf.Max(1, tex.width));
            float u = Mathf.Min(1, ratio), v = Mathf.Min(1, 1 / ratio);
            return new Rect((1 - u) / 2, (1 - v) / 2, u, v);
        }

        private void AdvancePlaylist()
        {
            if (!playing || files.Length < 2 || !layer) return;
            double remaining = playing.length - playing.time;
            if (!incoming)
            {
                if (playing.length <= 0 || remaining > 6) return;
                int pos = System.Array.IndexOf(files, playingPath);
                for (int offset = 1; offset <= files.Length; offset++)
                {
                    string path = files[(pos + offset) % files.Length];
                    if (path == playingPath || !IsMovie(path) || failed.Contains(path)) continue;
                    nextPath = path;
                    queuedAt = Time.unscaledTime;
                    try
                    {
                        incoming = CreateMovie(path);
                        incoming.Prepare();
                    }
                    catch (System.Exception ex) { SkipVideo(ex.Message); }
                    return;
                }
                return;
            }

            if (!incoming.isPrepared)
            {
                if (Time.unscaledTime - queuedAt > 20) SkipVideo("Preparation timed out");
                return;
            }
            if (!requested)
            {
                fadeDuration = Mathf.Clamp((float)System.Math.Min(playing.length, incoming.length) * .4f, .1f, 1f);
                if (remaining > fadeDuration) return;
                requested = true;
                queuedAt = Time.unscaledTime;
                playing.isLooping = false;
                incoming.Play();
                return;
            }
            if (!incoming.texture || incoming.frame < 0)
            {
                if (Time.unscaledTime - queuedAt > 8) SkipVideo("No video frame");
                return;
            }
            if (!blend)
            {
                var go = new GameObject("MME Crossfade", typeof(RectTransform));
                go.layer = layer.gameObject.layer;
                go.transform.SetParent(layer.transform, false);
                blend = go.AddComponent<UnityEngine.UI.RawImage>();
                blend.raycastTarget = false;
                var rect = blend.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }
            if (fadeStart < 0) fadeStart = Time.unscaledTime;
            float t = Mathf.Clamp01((Time.unscaledTime - fadeStart) / fadeDuration);
            blend.texture = incoming.texture;
            blend.uvRect = Crop(incoming.texture);
            blend.color = new Color(1, 1, 1, Mathf.SmoothStep(0, 1, t));
            blend.enabled = true;
            if (t < 1) return;

            var previous = playing;
            playing = incoming;
            playingPath = nextPath;
            incoming = null;
            layer.texture = playing.texture;
            layer.uvRect = blend.uvRect;
            CancelFade();
            bool refreshPreview = candidate == previous;
            if (refreshPreview) candidate = null;
            ReleaseMovie(previous);
            startingMovie = true;
            if (refreshPreview && open && tab == 2) Browse(0);
            Logger.LogInfo("Crossfade complete: " + Path.GetFileName(playingPath));
        }

        private void ReleaseMovie(VideoPlayer player)
        {
            if (!player) return;
            player.errorReceived -= VideoError;
            player.Stop();
            Destroy(player.gameObject);
        }

        private void VideoError(VideoPlayer player, string reason)
        {
            if (player == sampler) { Logger.LogWarning("Thumbnail: " + reason); StopSample(true); return; }
            if (player == incoming) { SkipVideo(reason); return; }
            Logger.LogWarning("Video playback failed: " + reason);
            status = "Video playback failed. See BepInEx/LogOutput.log for details.";
            if (player == candidate) candidate = null;
            if (player == playing)
            {
                CancelFade();
                playing = null;
                playingPath = null;
                wallpaper.Value = "";
                if (layer) { layer.enabled = false; layer.texture = null; }
            }
            ReleaseMovie(player);
        }

        private Texture PreviewFrame()
        {
            if (candidate) return candidate.isPrepared ? candidate.texture : null;
            return preview;
        }

        private void ApplyMovie()
        {
            if (!candidate || !PreviewFrame()) return;
            CancelFade();
            failed.Clear();
            var old = playing;
            playing = candidate;
            playingPath = files[index];
            wallpaper.Value = Path.GetFileName(playingPath);
            if (current) Destroy(current);
            current = null;
            if (old != playing) ReleaseMovie(old);
            status = "Video applied. MP4s crossfade in filename order.";
            nextSearch = 0;
            SyncLayer();
        }

        private void RefreshImages(bool startup = false)
        {
            ClearGallery();
            failed.Clear();
            DiscardPreview();
            status = "";
            page = 0;
            files = new string[0];
            index = 0;
            try
            {
                Directory.CreateDirectory(folder);
                files = Directory.GetFiles(folder).Where(f =>
                    new[] { ".png", ".jpg", ".jpeg", ".mp4" }.Contains(Path.GetExtension(f).ToLowerInvariant()))
                    .OrderBy(f => f).ToArray();
                int saved = System.Array.FindIndex(files, f => Path.GetFileName(f) == wallpaper.Value);
                if (saved >= 0) index = saved;
                page = index / PageSize;
                if (startup && saved >= 0 && IsMovie(files[index]))
                {
                    playingPath = files[index];
                    playing = CreateMovie(playingPath);
                }
                else if (files.Length > 0 && (!startup || saved >= 0)) Browse(0);
            }
            catch (System.Exception ex) { Report(ex); }
        }

        private void Report(System.Exception ex)
        {
            status = "Cannot open media or folder. See BepInEx log.";
            Logger.LogWarning(ex.Message);
        }

        private void DiscardPreview()
        {
            if (candidate && candidate != playing) ReleaseMovie(candidate);
            candidate = null;
            if (preview && preview != current) Destroy(preview);
            preview = null;
        }

        private void Browse(int step)
        {
            if (files.Length == 0) return;
            DiscardPreview();
            index = (index + step + files.Length) % files.Length;
            status = "";
            Texture2D tex = null;
            try
            {
                var file = new FileInfo(files[index]);
                if (IsMovie(file.FullName))
                {
                    candidate = playing && playingPath == files[index] ? playing : CreateMovie(file.FullName);
                    previewStarted = Time.unscaledTime;
                    if (candidate != playing) candidate.Play();
                    return;
                }
                if (file.Length > 24 * 1024 * 1024) { status = "Choose an image under 24 MB."; return; }
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(file.FullName), true))
                    throw new InvalidDataException("Cannot decode " + file.Name);
                tex.wrapMode = TextureWrapMode.Clamp;
                preview = tex;
            }
            catch (System.Exception ex) { if (tex) Destroy(tex); Report(ex); }
        }

        private void SetImage(bool original)
        {
            if (!original && candidate) { ApplyMovie(); return; }
            if (!original && !preview) return;
            CancelFade();
            if (playing && playing != candidate) ReleaseMovie(playing);
            playing = null;
            playingPath = null;
            Texture2D old = current;
            current = original ? null : preview;
            wallpaper.Value = original ? "" : Path.GetFileName(files[index]);
            if (old && old != current && old != preview) Destroy(old);
            status = original ? "Original animation restored." : "Background applied.";
            nextSearch = 0;
            SyncLayer();
        }

        private void SyncLayer()
        {
            if (!current && !playing)
            {
                if (layer) { layer.texture = null; layer.enabled = false; }
                return;
            }
            if (!hud || !hud.gameObject.activeInHierarchy || !hud.isActiveAndEnabled)
            {
                if (incoming) CancelFade();
                if (playing && playing.isPlaying) playing.Pause();
                startingMovie = false;
                if (layer) layer.enabled = false;
                if (Time.unscaledTime < nextSearch) return;
                nextSearch = Time.unscaledTime + 1;
                var found = FindObjectOfType<KSP.Game.StartupFlow.LandingHUD>();
                if (found && found != hud && layer) { Destroy(layer.gameObject); layer = null; }
                hud = found;
                if (!hud || !hud.isActiveAndEnabled) return;
            }
            Texture frame = current;
            if (playing)
            {
                if (!hud.isActiveAndEnabled)
                {
                    if (playing.isPlaying) playing.Pause();
                    startingMovie = false;
                    if (layer) layer.enabled = false;
                    return;
                }
                if (requested && incoming && (!playing.isPrepared || !playing.texture))
                {
                    if (layer) AdvancePlaylist();
                    else CancelFade();
                    return;
                }
                if (!playing.isPlaying && !startingMovie)
                {
                    startingMovie = true;
                    playing.Play();
                }
                if (!playing || !playing.isPrepared || !playing.texture) return;
                frame = playing.texture;
            }
            if (!layer)
            {
                var anchor = hud.GetComponentInChildren<RectTransform>(true);
                if (!anchor) return;
                var parents = anchor.GetComponentsInParent<RectTransform>();
                if (parents.Length == 0) return;
                var go = new GameObject("MME Background", typeof(RectTransform));
                var root = parents.LastOrDefault(t => t.GetComponent("Canvas")) ?? parents[parents.Length - 1];
                go.layer = root.gameObject.layer;
                go.transform.SetParent(root, false);
                go.transform.SetAsFirstSibling();
                layer = go.AddComponent<UnityEngine.UI.RawImage>();
                layer.raycastTarget = false;
                var rect = layer.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                Logger.LogInfo("Background attached to " + root.name);
            }
            layer.enabled = hud.isActiveAndEnabled;
            if (layer.texture != frame) layer.texture = frame;
            layer.uvRect = Crop(frame);
            AdvancePlaylist();
        }

        private void OnDestroy()
        {
            RestoreTitle(); if (titleLine) Destroy(titleLine); if (buildLine) Destroy(buildLine);
            RestoreInput();
            ClearGallery();
            CancelFade();
            DiscardPreview();
            ReleaseMovie(playing);
            if (current) Destroy(current);
            if (layer) Destroy(layer.gameObject);
        }

        // Only keep the visible page in GPU memory. Decode at most one poster at a time.
        private const int PageSize = 6;
        private int page, pending = -1;
        private VideoPlayer sampler;
        private float sampleStart;
        private readonly RenderTexture[] posters = new RenderTexture[PageSize];
        private readonly bool[] unavailable = new bool[PageSize];

        private void StopSample(bool error = false)
        {
            if (pending >= 0 && error) unavailable[pending] = true;
            pending = -1;
            var old = sampler;
            sampler = null;
            ReleaseMovie(old);
        }

        private void ClearGallery()
        {
            StopSample();
            for (int i = 0; i < PageSize; ++i)
            {
                if (posters[i]) { posters[i].Release(); Destroy(posters[i]); }
                posters[i] = null;
                unavailable[i] = false;
            }
        }

        private void Capture(int slot, Texture source)
        {
            var dst = new RenderTexture(384, 216, 0);
            var prior = RenderTexture.active;
            try
            {
                float aspect = source.width / (float)Mathf.Max(1, source.height);
                var crop = new Vector2(Mathf.Min(1, (16f / 9) / aspect), Mathf.Min(1, aspect / (16f / 9)));
                Graphics.Blit(source, dst, crop, (Vector2.one - crop) * .5f);
                posters[slot] = dst;
            }
            catch { dst.Release(); Destroy(dst); throw; }
            finally { RenderTexture.active = prior; }
        }

        private void UpdateGallery()
        {
            if (!open || tab != 2)
            {
                if (sampler) StopSample();
                return;
            }
            int slot = pending;
            try
            {
                if (sampler)
                {
                    if (sampler.isPrepared && sampler.texture && sampler.frame >= 0 &&
                        (sampler.time >= .35 || Time.unscaledTime - sampleStart > 2))
                    {
                        Capture(pending, sampler.texture);
                        StopSample();
                    }
                    else if (Time.unscaledTime - sampleStart > 10) StopSample(true);
                    return;
                }
                for (slot = 0; slot < PageSize; slot++)
                {
                    int n = page * PageSize + slot;
                    if (n >= files.Length) break;
                    if (posters[slot] || unavailable[slot]) continue;
                    string path = files[n];
                    Texture live = n == index ? PreviewFrame() : null;
                    if (!live && playing && playingPath == path) live = playing.texture;
                    if (live) { Capture(slot, live); return; }
                    if (IsMovie(path))
                    {
                        if (n == index && candidate) continue;
                        if (incoming) continue;
                        pending = slot;
                        sampleStart = Time.unscaledTime;
                        sampler = CreateMovie(path);
                        sampler.Play();
                    }
                    else
                    {
                        if (new FileInfo(path).Length > 24 * 1024 * 1024)
                        { unavailable[slot] = true; continue; }
                        var image = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        try
                        {
                            if (ImageConversion.LoadImage(image, File.ReadAllBytes(path), true))
                                Capture(slot, image);
                            else unavailable[slot] = true;
                        }
                        finally { Destroy(image); }
                    }
                    return;
                }
            }
            catch (System.Exception ex)
            {
                if (slot >= 0 && slot < PageSize) unavailable[slot] = true;
                StopSample(true);
                Logger.LogWarning("Thumbnail: " + ex.Message);
            }
        }

        private void BackgroundControls(float x, float y, float width)
        {
            float s = scale, gap = 10 * s, half = (width - gap) / 2;
            float bottom = WindowBounds().height - 36 * s;
            if (Button(new Rect(x, y, half, 38 * s), "OPEN FOLDER"))
            {
                try { Directory.CreateDirectory(folder); Application.OpenURL(new System.Uri(folder).AbsoluteUri); }
                catch (System.Exception ex) { Report(ex); }
            }
            if (Button(new Rect(x + half + gap, y, half, 38 * s), "REFRESH")) RefreshImages();
            int pages = Mathf.Max(1, (files.Length + PageSize - 1) / PageSize);
            float top = y + 51 * s;
            float footer = bottom - 86 * s;
            if (pages > 1)
            {
                footer -= 40 * s;
                if (Button(new Rect(x, footer, 84 * s, 32 * s), "<"))
                { ClearGallery(); page = (page + pages - 1) % pages; }
                if (Button(new Rect(x + width - 84 * s, footer, 84 * s, 32 * s), ">"))
                { ClearGallery(); page = (page + 1) % pages; }
                Text(new Rect(x + 84 * s, footer, width - 168 * s, 32 * s), (page + 1) + " / " + pages, 15, true);
            }
            string active = playing ? Path.GetFileName(playingPath) : wallpaper.Value;
            if (files.Length == 0)
                Text(new Rect(x, top, width, 90 * s), "Add PNG, JPG or MP4 files, then refresh.", 16, true);
            float cardW = (width - 2 * gap) / 3;
            float cardH = Mathf.Min(cardW * 9 / 16 + 36 * s, (footer - top - 2 * gap) / 2);
            for (int i = 0; i < PageSize && page * PageSize + i < files.Length; i++)
            {
                int n = page * PageSize + i;
                string name = Path.GetFileName(files[n]);
                bool selected = n == index, on = active == name;
                var card = new Rect(x + (i % 3) * (cardW + gap), top + (i / 3) * (cardH + gap), cardW, cardH);
                bool hot = card.Contains(Event.current.mousePosition);
                Color mint = new Color32(88, 229, 195, 255);
                Color purple = new Color32(135, 141, 255, 255);
                Fill(card, selected ? purple : hot ? Ink : on ? mint : Line);
                float edge = selected || hot ? 3 * s : 1.5f * s;
                Rect inner = new Rect(card.x + edge, card.y + edge, cardW - 2 * edge, cardH - 2 * edge);
                Fill(inner, selected ? Selected : hot ? Hover : Field);
                Rect picture = new Rect(inner.x, inner.y, inner.width, inner.height - 32 * s);
                Fill(picture, new Color32(9, 15, 26, 255));
                Texture poster = selected ? PreviewFrame() : null;
                if (!poster) poster = posters[i];
                if (poster) GUI.DrawTexture(picture, poster, ScaleMode.ScaleAndCrop);
                else Text(picture, unavailable[i] ? "No preview" : "Loading...", 14, true);
                var badge = new Rect(picture.x + 5 * s, picture.y + 5 * s, 62 * s, 22 * s);
                Fill(badge, new Color32(5, 11, 22, 225));
                Text(badge, IsMovie(files[n]) ? "VIDEO" : "IMAGE", 12, true);
                if (on)
                {
                    badge.x = picture.xMax - 70 * s;
                    Fill(badge, new Color32(18, 103, 89, 255));
                    Text(badge, "ACTIVE", 12, true);
                }
                string title = Path.GetFileNameWithoutExtension(name);
                int limit = Mathf.Max(6, (int)((inner.width - 10 * s) / Mathf.Max(7.5f, 8.5f * s)));
                if (title.Length > limit) title = title.Substring(0, limit - 3) + "...";
                Text(new Rect(inner.x, picture.yMax, inner.width, 32 * s), title, 15, true);
                if (GUI.Button(card, GUIContent.none, GUIStyle.none))
                {
                    if (pending == i) StopSample();
                    Browse(n - index);
                }
            }
            if (PreviewFrame())
            {
                if (Button(new Rect(x, bottom - 38 * s, half, 38 * s), "APPLY", true)) SetImage(false);
            }
            else Text(new Rect(x, bottom - 38 * s, half, 38 * s), "SELECT A PREVIEW", 14, true);
            if (Button(new Rect(x + half + gap, bottom - 38 * s, half, 38 * s), "RESTORE ORIGINAL")) SetImage(true);
            string info = status != "" ? status : "Active: " + (active == "" ? "Original animation" : active);
            Text(new Rect(x, bottom - 84 * s, width, 43 * s), info, 15);
        }

        private void Awake()
        {
            fps = Config.Bind("Overlay", "ShowFPS",
                true, "Display FPS");

            ms = Config.Bind("Overlay", "ShowTime",
                true, "Display frame time");

            right = Config.Bind("Overlay", "Right",
                false, "Use top right");

            size = Config.Bind("Overlay", "Size",
                18, "Text size");
            folder = Path.Combine(Path.GetDirectoryName(Info.Location), "Backgrounds");
            wallpaper = Config.Bind("Menu", "Background", "", "Selected background file");
            RefreshImages(true);
            if (playing) return;
            if (preview && Path.GetFileName(files[index]) == wallpaper.Value) current = preview;
            else if (wallpaper.Value != "") wallpaper.Value = "";
            DiscardPreview();
        }

        // IMGUI draws our dialog separately from the uGUI landing screen.
        private readonly System.Collections.Generic.List<UnityEngine.UI.GraphicRaycaster> blocked =
            new System.Collections.Generic.List<UnityEngine.UI.GraphicRaycaster>();
        private KSP.Game.StartupFlow.LandingHUD dialogOwner;
        private bool releasePending;

        private void ShowDialog()
        {
            if (open) return;
            RestoreInput();
            dialogOwner = FindObjectOfType<KSP.Game.StartupFlow.LandingHUD>();
            if (!dialogOwner) { Logger.LogWarning("Landing screen unavailable"); return; }
            var events = UnityEngine.EventSystems.EventSystem.current;
            if (events && !events.alreadySelecting) events.SetSelectedGameObject(null);
            var parent = dialogOwner.GetComponentsInParent<UnityEngine.UI.GraphicRaycaster>(true);
            var children = dialogOwner.GetComponentsInChildren<UnityEngine.UI.GraphicRaycaster>(true);
            foreach (var ray in parent.Concat(children))
            {
                if (!ray || !ray.enabled) continue;
                blocked.Add(ray);
                ray.enabled = false;
            }
            Logger.LogInfo("Customization opened. Suspended menu raycasters: " + blocked.Count);
            open = true;
        }

        private void CloseDialog()
        {
            open = false;
            // Defer restoration until after the closing pointer event.
            releasePending = true;
        }

        private void RestoreInput()
        {
            foreach (var ray in blocked)
                if (ray) ray.enabled = true;
            blocked.Clear();
            dialogOwner = null;
            releasePending = false;
        }

        private void OnDisable()
        {
            RestoreTitle();
            open = false;
            RestoreInput();
        }

        private void Start()
        {
            SpaceWarp.API.UI.MainMenu.RegisterMenuButton(
                "Main Menu Enhancements", () =>
                {
                    menuFont = GUIFont(); tab = 0;
                    ShowDialog();
                });

            Logger.LogInfo("Customization button registered");
        }

        private KSP.Game.StartupFlow.LandingHUD titleHud;
        private Behaviour stockLabel;
        private bool suppressed;
        private float titlePoll;
        private Texture2D titleLine, buildLine;

        private void RestoreTitle()
        {
            ReleaseStockVersion();
            stockLabel = null;
            titleHud = null;
            suppressed = false;
        }

        private string ReadBuild()
        {
            // KSP's startup log includes the build suffix omitted by Application.version.
            try
            {
                using (var file = File.Open(Path.Combine(Paths.GameRootPath, "Ksp2.log"),
                    FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(file))
                {
                    for (int i = 0; i < 100; ++i)
                    {
                        string line = reader.ReadLine();
                        if (line == null) break;
                        int mark = line.IndexOf("Version Info: ", System.StringComparison.Ordinal);
                        if (mark < 0) continue;
                        string number = new string(line.Substring(mark + 14)
                            .TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
                        if (number.Length > 0 && number.Length < 32) return number;
                    }
                }
            }
            catch (System.Exception ex) { Logger.LogDebug(ex.Message); }
            return new string(Application.version.Where(c => char.IsDigit(c) || c == '.').ToArray());
        }

        private bool titleVisible;
        private void ReleaseStockVersion()
        {
            if (suppressed && stockLabel) stockLabel.enabled = true;
            stockLabel = null;
            suppressed = false;
        }

        private void HideStockVersion()
        {
            if (!stockLabel && Time.unscaledTime >= titlePoll)
            {
                titlePoll = Time.unscaledTime + .5f;
                var ui = KSP.Game.GameManager.Instance?.Game?.UI;
                if (!ui) return;
                // Access the TMP label as a Behaviour without adding a TMP project reference.
                stockLabel = typeof(KSP.Game.UIManager).GetField("TextVersionNumber")
                    ?.GetValue(ui) as Behaviour;
                suppressed = false;
                if (stockLabel) Logger.LogInfo("Located UIManager.TextVersionNumber");
            }
            if (stockLabel && stockLabel.enabled)
            {
                stockLabel.enabled = false;
                suppressed = true;
            }
        }

        private void TrackTitle()
        {
            titleVisible = titleHud && titleHud.isActiveAndEnabled;
            if (!titleVisible)
            {
                if (stockLabel) ReleaseStockVersion();
                if (Time.unscaledTime < titlePoll) return;
                titlePoll = Time.unscaledTime + .5f;
                // The game controls the stock label while leaving the landing screen.
                titleHud = FindObjectOfType<KSP.Game.StartupFlow.LandingHUD>();
                if (!titleHud || !titleHud.isActiveAndEnabled) return;
                titleVisible = true;
                titlePoll = 0;
            }
            if (!titleLine) titleLine = Lettering("Kerbal Space Program 2");
            if (!buildLine)
            {
                string build = ReadBuild();
                if (build.Length > 0)
                {
                    buildLine = Lettering(build);
                    Logger.LogInfo("Title screen build: " + build);
                }
            }
            if (titleLine && buildLine) HideStockVersion();
        }

        // Each pair of digits is an x,y point. Spaces separate strokes.
        // Rasterize once with rounded strokes and mipmaps for different resolutions.
        private static Texture2D Lettering(string text)
        {
            var glyphs = new System.Collections.Generic.Dictionary<char, string> {
                {'K',"1018 7014 435478"}, {'e',"782817142363747515"},
                {'r',"18142363"}, {'b',"1017286877746313"}, {'a',"23637478 751516172878"},
                {'l',"101728"}, {'S',"70201113246475776818"},
                {'p',"19136374756616"}, {'c',"732314172878"},
                {'P',"181020607172736414"}, {'o',"236374776828171423"},
                {'g',"73786929 73231415266675"}, {'m',"18137378 4348"},
                {'0',"206071776828171120"}, {'1',"103038"}, {'2',"106071736425161878"},
                {'3',"106071736424 6475776818"}, {'4',"6068 50141585"},
                {'5',"7010136374766717"}, {'6',"70201117286877756414"},
                {'7',"10712228"}, {'8',"206071736424131120 2415172868777564"},
                {'9',"74241311206071776818"}, {'.',"1818"}
            };
            const int k = 7;
            int advance = 0;
            foreach (char c in text) advance += c == '.' ? 3 : c == ' ' ? 5 : c == 'l' ? 4 : c == '1' ? 5 : 9;
            int width = advance * k, height = 11 * k;
            var pixels = new Color32[width * height];
            int left = 0;
            foreach (char c in text)
            {
                if (c == ' ') { left += 5 * k; continue; }
                foreach (string stroke in glyphs[c].Split(' '))
                {
                    for (int j = 2; j < stroke.Length; j += 2)
                    {
                        int ax = left + (stroke[j - 2] - '0') * k, ay = (stroke[j - 1] - '0' + 1) * k;
                        int bx = left + (stroke[j] - '0') * k, by = (stroke[j + 1] - '0' + 1) * k;
                        int steps = Mathf.Max(1, Mathf.Max(Mathf.Abs(bx - ax), Mathf.Abs(by - ay)));
                        for (int n = 0; n <= steps; n++)
                        {
                            int x = ax + (bx - ax) * n / steps, y = ay + (by - ay) * n / steps;
                            for (int dy = -4; dy <= 4; dy++) for (int dx = -4; dx <= 4; dx++)
                                if (dx * dx + dy * dy <= 16)
                                    pixels[(height - 1 - y - dy) * width + x + dx] = new Color32(255, 255, 255, 255);
                        }
                    }
                }
                left += (c == '.' ? 3 : c == 'l' ? 4 : c == '1' ? 5 : 9) * k;
            }
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        private float DrawTitle()
        {
            if (!titleVisible || !titleHud || !titleHud.isActiveAndEnabled ||
                !titleLine || !buildLine) return 15;
            float unit = .40f * Mathf.Min(Screen.width / 1190f, Screen.height / 763f);
            float edge = Screen.width - Mathf.Max(14f, 30 * unit);
            void Line(Texture2D tex, float y, float width)
            {
                var rect = new Rect(edge - width * unit, y * unit, width * unit, 36 * unit);
                var old = GUI.color;
                GUI.color = new Color(0, 0, 0, .6f);
                GUI.DrawTexture(new Rect(rect.x + unit, rect.y + unit, rect.width, rect.height), tex);
                GUI.color = Color.white;
                GUI.DrawTexture(rect, tex);
                GUI.color = old;
            }
            Line(titleLine, 27, 480);
            Line(buildLine, 73, Mathf.Min(470, buildLine.width * 255f / 623f));
            return 115 * unit;
        }

        private bool startupComplete;
        private float checkStartupAt;

        private bool PastStartup()
        {
            if (startupComplete) return true;
            if (Time.unscaledTime < checkStartupAt) return false;
            checkStartupAt = Time.unscaledTime + .25f;
            if (FindObjectOfType<SplashScreensManager>()) return false;
            var state = KSP.Game.GameManager.Instance?.Game?.GlobalGameState?.GetGameState();
            if (state == null || state.GameState != KSP.Game.GameState.MainMenu) return false;
            startupComplete = true;
            Logger.LogInfo("Startup screens closed. Enabling overlays.");
            return true;
        }

        private void Update()
        {
            if (releasePending) RestoreInput();
            if (open && (!dialogOwner || !dialogOwner.isActiveAndEnabled)) CloseDialog();
            if (!PastStartup()) return;
            TrackTitle(); UpdateGallery();
            SyncLayer();
            if ((!open || tab != 2) && (preview || candidate)) DiscardPreview();
            if (candidate && candidate != playing && !PreviewFrame() && Time.unscaledTime - previewStarted > 20)
                VideoError(candidate, "Preview timed out");
            seconds = Mathf.Lerp(
                seconds, Time.unscaledDeltaTime, 0.1f);
        }

        private void OnGUI()
        {
            if (!startupComplete) return;
            float titleBottom = DrawTitle();
            if (open)
            {
                GUI.ModalWindow(
                    GetInstanceID(),
                    WindowBounds(),
                    DrawControls,
                    "", GUIStyle.none); return;
            }

            if (seconds <= 0 || (!fps.Value && !ms.Value))
                return;

            if (style == null)
                style = new GUIStyle(GUI.skin.label);

            style.fontSize = Mathf.Clamp(size.Value, 12, 30);
            style.fontStyle = FontStyle.Bold;
            style.normal.textColor = Color.white;

            style.alignment = right.Value
                ? TextAnchor.MiddleRight
                : TextAnchor.MiddleLeft;

            string text = fps.Value
                ? $"FPS: {1f / seconds:F0}"
                : "";

            if (ms.Value)
                text += (fps.Value ? " | " : "")
                    + $"{seconds * 1000:F1} ms";

            GUI.Label(
                new Rect(15, right.Value ? titleBottom : 15, Screen.width - 30, 44),
                text,
                style);
        }

        private Font GUIFont()
        {
            foreach (var f in Resources.FindObjectsOfTypeAll<Font>())
                if (f && f.name.ToLowerInvariant().Contains("rajdhani")) return f;
            return null;
        }


        private Font menuFont;
        private GUIStyle caption;
        private float scale;
        private static readonly Color Surface = new Color32(29, 34, 44, 255);
        private static readonly Color Field = new Color32(21, 26, 33, 255);
        private static readonly Color Line = new Color32(76, 84, 99, 255);
        private static readonly Color Selected = new Color32(75, 79, 171, 255);
        private static readonly Color Hover = new Color32(67, 87, 132, 255);
        private static readonly Color Ink = new Color32(210, 219, 235, 255);

        private void Fill(Rect r, Color c)
        {
            if (Event.current.type != EventType.Repaint) return;
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private void Text(Rect r, string value, float px, bool center = false)
        {
            if (caption == null) caption = new GUIStyle(GUI.skin.label);
            caption.font = menuFont ? menuFont : GUI.skin.font;
            caption.fontSize = Mathf.Max(11, Mathf.RoundToInt(px * scale));
            caption.normal.textColor = center ? Color.white : Ink;
            caption.alignment = center ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
            caption.wordWrap = true;
            GUI.Label(r, value, caption);
        }

        private bool Button(Rect r, string title, bool active = false, bool dark = false)
        {
            bool hot = r.Contains(Event.current.mousePosition);
            Fill(r, hot ? Hover : active ? Selected : dark ? Color.black : Field);
            float edge = Mathf.Max(1, 2 * scale);
            foreach (float x in new[] { r.x, r.xMax - edge })
            {
                Fill(new Rect(x, r.y, edge, r.height), Line);
                float tip = x == r.x ? x : x - 4 * scale;
                Fill(new Rect(tip, r.y, edge + 4 * scale, edge), Line);
                Fill(new Rect(tip, r.yMax - edge, edge + 4 * scale, edge), Line);
            }
            Text(r, title, 16, true);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        // Seven rows of five dots per character.
        private const string HeadingText = "Main Menu Enhancements";
        private const string HeadingChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789.-:!?";
        private static readonly int[][] Letters = {
            new[]{14,17,17,31,17,17,17}, // A
            new[]{30,17,17,30,17,17,30}, // B
            new[]{15,16,16,16,16,16,15}, // C
            new[]{30,17,17,17,17,17,30}, // D
            new[]{31,16,16,30,16,16,31}, // E
            new[]{31,16,16,30,16,16,16}, // F
            new[]{15,16,16,23,17,17,15}, // G
            new[]{17,17,17,31,17,17,17}, // H
            new[]{14,4,4,4,4,4,14}, // I
            new[]{7,2,2,2,2,18,12}, // J
            new[]{17,18,20,24,20,18,17}, // K
            new[]{16,16,16,16,16,16,31}, // L
            new[]{17,27,21,21,17,17,17}, // M
            new[]{17,25,25,21,19,19,17}, // N
            new[]{14,17,17,17,17,17,14}, // O
            new[]{30,17,17,30,16,16,16}, // P
            new[]{14,17,17,17,21,18,13}, // Q
            new[]{30,17,17,30,20,18,17}, // R
            new[]{15,16,16,14,1,1,30}, // S
            new[]{31,4,4,4,4,4,4}, // T
            new[]{17,17,17,17,17,17,14}, // U
            new[]{17,17,17,17,17,10,4}, // V
            new[]{17,17,17,21,21,21,10}, // W
            new[]{17,17,10,4,10,17,17}, // X
            new[]{17,17,10,4,4,4,4}, // Y
            new[]{31,1,2,4,8,16,31}, // Z
            new[]{0,0,14,1,15,17,15}, // a
            new[]{16,16,30,17,17,17,30}, // b
            new[]{0,0,15,16,16,16,15}, // c
            new[]{1,1,15,17,17,17,15}, // d
            new[]{0,0,14,17,31,16,15}, // e
            new[]{6,8,8,28,8,8,8}, // f
            new[]{0,14,17,17,15,1,14}, // g
            new[]{16,16,30,17,17,17,17}, // h
            new[]{4,0,12,4,4,4,14}, // i
            new[]{2,0,6,2,2,18,12}, // j
            new[]{16,16,18,20,24,20,18}, // k
            new[]{12,4,4,4,4,4,14}, // l
            new[]{0,0,26,21,21,17,17}, // m
            new[]{0,0,30,17,17,17,17}, // n
            new[]{0,0,14,17,17,17,14}, // o
            new[]{0,30,17,17,30,16,16}, // p
            new[]{0,15,17,17,15,1,1}, // q
            new[]{0,0,22,25,16,16,16}, // r
            new[]{0,0,15,16,14,1,30}, // s
            new[]{4,4,31,4,4,4,3}, // t
            new[]{0,0,17,17,17,17,15}, // u
            new[]{0,0,17,17,17,10,4}, // v
            new[]{0,0,17,17,21,21,10}, // w
            new[]{0,0,17,10,4,10,17}, // x
            new[]{0,17,17,17,15,1,14}, // y
            new[]{0,0,31,2,4,8,31}, // z
            new[]{14,17,19,21,25,17,14}, // 0
            new[]{4,12,4,4,4,4,14}, // 1
            new[]{14,17,1,2,4,8,31}, // 2
            new[]{30,1,1,14,1,1,30}, // 3
            new[]{2,6,10,18,31,2,2}, // 4
            new[]{31,16,30,1,1,17,14}, // 5
            new[]{6,8,16,30,17,17,14}, // 6
            new[]{31,1,2,4,8,8,8}, // 7
            new[]{14,17,17,14,17,17,14}, // 8
            new[]{14,17,17,15,1,2,12}, // 9
            new[]{0,0,0,0,0,0,4}, // .
            new[]{0,0,0,14,0,0,0}, // -
            new[]{0,4,0,0,4,0,0}, // :
            new[]{4,4,4,4,4,0,4}, // !
            new[]{14,17,1,2,4,0,4}, // ?
        };

        private void Heading(float x, float y)
        {
            if (Event.current.type != EventType.Repaint) return;
            float step = scale * 3.2f;
            foreach (char ch in HeadingText)
            {
                int glyph = HeadingChars.IndexOf(ch);
                if (glyph < 0 && !char.IsWhiteSpace(ch)) glyph = HeadingChars.IndexOf('?');
                if (glyph >= 0)
                    for (int row = 0; row < 7; row++)
                        for (int col = 0; col < 5; col++)
                            if ((Letters[glyph][row] & (16 >> col)) != 0)
                                Fill(new Rect(x + col * step, y + row * step,
                                    step * .78f, step * .78f), Color.white);
                x += step * 6;
            }
        }

        private static Rect WindowBounds()
        {
            float width = Mathf.Min(Screen.width, Mathf.Max(900, Mathf.Round(Screen.width * .8f)));
            float height = Mathf.Min(Screen.height, Mathf.Max(510, Mathf.Round(Screen.height * .8f)));
            return new Rect(Mathf.Floor((Screen.width - width) / 2), Mathf.Floor((Screen.height - height) / 2), width, height);
        }

        private void DrawControls(int id)
        {
            float w = WindowBounds().width, h = WindowBounds().height;
            scale = Mathf.Clamp(Mathf.Min(w / 1600f, h / 900f), .65f, 2.5f);
            float s = scale, pad = 12 * s, top = 86 * s, bottom = h - 24 * s;
            float left = Mathf.Max(w * .19f, 245 * s);
            float mid = 32 * s + left, help = w - 24 * s - Mathf.Max(w * .175f, 230 * s);
            float end = help - 8 * s;
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                CloseDialog();
                e.Use();
            }
            Fill(new Rect(pad, pad, w - 2 * pad, h - 2 * pad), new Color32(46, 52, 64, 255));
            if (Button(new Rect(26 * s, 32 * s, 36 * s, 34 * s), "<")) CloseDialog();
            Heading(76 * s, 38 * s);
            if (Button(new Rect(w - 162 * s, 30 * s, 138 * s, 38 * s), "DONE")) CloseDialog();
            Fill(new Rect(24 * s, top, left, bottom - top), Surface);
            Fill(new Rect(mid, top, end - mid, bottom - top), Surface);
            Fill(new Rect(help, top, w - help - 24 * s, bottom - top), new Color32(2, 14, 35, 255));

            Rect Nav(float y) => new Rect(32 * s, y, left - 16 * s, 40 * s);
            if (Button(Nav(top + 16 * s), "PERFORMANCE", tab == 0)) tab = 0;
            if (Button(Nav(top + 70 * s), "APPEARANCE", tab == 1)) tab = 1;
            if (Button(Nav(top + 124 * s), "BACKGROUNDS", tab == 2)) { tab = 2; RefreshImages(); }
            void Reset(int section)
            {
                if (section == 0) { fps.Value = true; ms.Value = true; }
                else if (section == 2) SetImage(true);
                else { right.Value = false; size.Value = 18; }
            }
            string sectionName = tab == 0 ? "PERFORMANCE" : tab == 1 ? "APPEARANCE" : "BACKGROUNDS";
            if (Button(Nav(bottom - 96 * s), "RESET " + sectionName, false, true)) Reset(tab);
            if (Button(Nav(bottom - 48 * s), "RESET ALL SETTINGS", false, true))
            { Reset(0); Reset(1); Reset(2); }

            Text(new Rect(mid + pad, top + 10 * s, end - mid - 2 * pad, 40 * s), sectionName, 21);
            string hint = tab == 0 ? "Choose which measurements appear while you play."
                : "Adjust the position and size of the performance overlay.";
            Rect Row(int index, string title, string detail)
            {
                float y = top + (62 + index * 54) * s;
                float width = end - mid - 2 * pad;
                Rect row = new Rect(mid + pad, y, width, 46 * s);
                if (row.Contains(e.mousePosition)) hint = detail;
                Text(new Rect(row.x, y, width * .48f, 42 * s), title, 17);
                Fill(new Rect(row.x, y + 46 * s, width, 1.5f * s), Field);
                return new Rect(row.x + width * .49f, y + 3 * s, width * .51f, 36 * s);
            }
            void Choice(Rect r, string a, string b, ConfigEntry<bool> val)
            {
                r.width = (r.width - 4 * s) / 2;
                if (Button(r, a, !val.Value)) val.Value = false;
                r.x += r.width + 4 * s;
                if (Button(r, b, val.Value)) val.Value = true;
            }
            if (tab == 2)
            {
                hint = "Click a tile to preview it, then Apply. Videos crossfade in filename order.";
                BackgroundControls(mid + pad, top + 60 * s, end - mid - 2 * pad);
            }
            else if (tab == 0)
            {
                Choice(Row(0, "Frames per second", "FPS shows how many frames the game draws each second."), "OFF", "ON", fps);
                Choice(Row(1, "Frame time", "Time per frame in milliseconds. A lower value means faster rendering."), "OFF", "ON", ms);
            }
            else
            {
                Choice(Row(0, "Screen corner", "Place the overlay at the top left or top right."), "LEFT", "RIGHT", right);
                Rect r = Row(1, "Text size", "Choose a text size from 12 to 30 pixels.");
                Fill(r, Field);
                if (Button(new Rect(r.x, r.y, 42 * s, r.height), "-")) size.Value = Mathf.Max(12, size.Value - 1);
                if (Button(new Rect(r.xMax - 42 * s, r.y, 42 * s, r.height), "+")) size.Value = Mathf.Min(30, size.Value + 1);
                Text(new Rect(r.x + 42 * s, r.y, r.width - 84 * s, r.height), size.Value + " px", 17, true);
            }
            float x = help + pad, span = w - x - 36 * s;
            Text(new Rect(x, top + 10 * s, span, 40 * s), "MAIN MENU ENHNCEMENTS", 16);
            Text(new Rect(x, top + 48 * s, span, 115 * s), hint, 16);
            Fill(new Rect(x, top + 172 * s, span, s), Line);
            if (tab == 2)
            {
                Text(new Rect(x, top + 184 * s, span, 36 * s), candidate ? "VIDEO PREVIEW" : "IMAGE PREVIEW", 15);
                var box = new Rect(x, top + 228 * s, span, span * 0.5625f);
                if (preview) GUI.DrawTexture(box, preview, ScaleMode.ScaleToFit);
                else Text(box, "No preview", 16, true);
                return;
            }
            Text(new Rect(x, top + 184 * s, span, 36 * s), "LIVE PREVIEW", 15);
            string sample = fps.Value && seconds > 0 ? $"FPS: {1f / seconds:F0}" : "";
            if (ms.Value) sample += (sample.Length > 0 ? " | " : "") + $"{seconds * 1000:F1} ms";
            Text(new Rect(x, top + 222 * s, span, 124 * s), sample == "" ? "Overlay hidden" : sample,
                 sample == "" ? 16 : size.Value / s);
            Text(new Rect(x, bottom - 70 * s, span, 60 * s), "Changes save automatically.", 15);
        }
    }
}








