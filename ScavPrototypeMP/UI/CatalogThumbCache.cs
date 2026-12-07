using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using BepInEx;
using UnityEngine;

namespace Together;

// Persistent catalog preview PNGs keyed by skin id (+ etag so an updated skin redownloads).
internal static class CatalogThumbCache {
    const int TimeoutMs = 10000;
    const string UserAgent = "CasualtiesTogether-SkinBrowser/1.0";

    static readonly Dictionary<int, Sprite> Memory = new Dictionary<int, Sprite>();
    static readonly Dictionary<int, string> MemoryEtags = new Dictionary<int, string>();
    static string _dir;

    static string Dir {
        get {
            if (_dir != null)
                return _dir;
            _dir = Path.Combine(Paths.CachePath, "TogetherCatalogPreviews");
            Directory.CreateDirectory(_dir);
            return _dir;
        }
    }

    static string PngPath(int id) => Path.Combine(Dir, id + ".png");
    static string MetaPath(int id) => Path.Combine(Dir, id + ".etag");

    internal static bool TryGetSprite(int id, out Sprite sprite) {
        if (Memory.TryGetValue(id, out sprite) && sprite != null)
            return true;
        sprite = null;
        if (!TryReadBytes(id, out byte[] bytes))
            return false;
        sprite = BytesToSprite(id, bytes);
        if (sprite == null)
            return false;
        Memory[id] = sprite;
        MemoryEtags[id] = ReadEtag(id);
        return true;
    }

    internal static bool TryReadBytes(int id, out byte[] bytes) {
        bytes = null;
        string path = PngPath(id);
        if (!File.Exists(path))
            return false;
        try {
            bytes = File.ReadAllBytes(path);
            return bytes != null && bytes.Length > 0;
        } catch {
            bytes = null;
            return false;
        }
    }

    internal static void Put(int id, byte[] png, string etag) {
        if (png == null || png.Length == 0)
            return;
        try {
            Directory.CreateDirectory(Dir);
            File.WriteAllBytes(PngPath(id), png);
            if (!string.IsNullOrEmpty(etag))
                File.WriteAllText(MetaPath(id), etag);
            else if (File.Exists(MetaPath(id)))
                File.Delete(MetaPath(id));
        } catch (Exception ex) {
            Plugin.log.LogWarning("Catalog thumb disk cache write failed: " + ex.Message);
        }

        if (Memory.TryGetValue(id, out Sprite old) && old != null) {
            if (old.texture != null)
                UnityEngine.Object.Destroy(old.texture);
            UnityEngine.Object.Destroy(old);
        }
        Sprite sprite = BytesToSprite(id, png);
        if (sprite == null)
            return;
        Memory[id] = sprite;
        MemoryEtags[id] = etag ?? "";
    }

    // Returns: 1 = got bytes (new or replaced), 0 = not modified (use cache), -1 = fail/timeout.
    internal static int Fetch(int id, string url, out byte[] bytes, out string etag, out string error) {
        bytes = null;
        etag = null;
        error = null;
        string cachedEtag = MemoryEtags.TryGetValue(id, out string mem) ? mem : ReadEtag(id);
        bool haveDisk = File.Exists(PngPath(id));

        try {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = UserAgent;
            req.Timeout = TimeoutMs;
            req.ReadWriteTimeout = TimeoutMs;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (haveDisk && !string.IsNullOrEmpty(cachedEtag))
                req.Headers[HttpRequestHeader.IfNoneMatch] = cachedEtag;

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) {
                if (resp.StatusCode == HttpStatusCode.NotModified) {
                    etag = cachedEtag;
                    return 0;
                }
                etag = resp.Headers[HttpResponseHeader.ETag];
                using (Stream stream = resp.GetResponseStream())
                using (var ms = new MemoryStream()) {
                    stream.CopyTo(ms);
                    bytes = ms.ToArray();
                }
                if (bytes == null || bytes.Length < 8) {
                    error = "empty preview";
                    return -1;
                }
                // PNG magic — reject non-images (html error pages, etc).
                if (bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47) {
                    error = "preview was not a PNG";
                    return -1;
                }
                return 1;
            }
        } catch (WebException ex) {
            if (ex.Response is HttpWebResponse http && http.StatusCode == HttpStatusCode.NotModified) {
                etag = cachedEtag;
                return 0;
            }
            error = ex.Status == WebExceptionStatus.Timeout ? "timeout" : ex.Message;
            return -1;
        } catch (Exception ex) {
            error = ex.Message;
            return -1;
        }
    }

    static string ReadEtag(int id) {
        try {
            string path = MetaPath(id);
            return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
        } catch {
            return "";
        }
    }

    static Sprite BytesToSprite(int id, byte[] png) {
        Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "CatalogThumb_" + id
        };
        if (!ImageConversion.LoadImage(tex, png)) {
            UnityEngine.Object.Destroy(tex);
            return null;
        }
        Sprite sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height),
            new Vector2(0.5f, 0.5f), 8f);
        sprite.name = "CatalogThumbSprite_" + id;
        return sprite;
    }
}
