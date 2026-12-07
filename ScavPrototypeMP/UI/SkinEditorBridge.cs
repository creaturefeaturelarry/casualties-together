using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Together;

// Loopback bridge so https://casutogether.com/skineditor can POST a skin into a running client.
//
// Website button (drop-in):
//   const PORT = 27123;
//   async function sendToGame(species, name, skinJson) {
//     const ping = await fetch(`http://127.0.0.1:${PORT}/v1/ping`, { method: 'GET' })
//       .catch(() => null);
//     if (!ping || !ping.ok) throw new Error('Open Casualties Together first');
//     const res = await fetch(`http://127.0.0.1:${PORT}/v1/import-skin`, {
//       method: 'POST',
//       // HTTPS→HTTP strips Referer unless unsafe-url; header is the path lock fallback.
//       referrerPolicy: 'unsafe-url',
//       headers: {
//         'Content-Type': 'application/json',
//         'X-Together-Skin-Editor': '1'
//       },
//       body: JSON.stringify({ species, name, skin: skinJson })
//     });
//     if (!res.ok) throw new Error(await res.text());
//     // Pick a slot in-game
//   }
internal static class SkinEditorBridge {
    internal const int Port = 27123;
    const string AllowedOrigin = "https://casutogether.com";
    const string AllowedRefererPrefix = "https://casutogether.com/skineditor";
    const string Prefix = "http://127.0.0.1:27123/";

    static readonly ConcurrentQueue<PendingImport> Pending = new ConcurrentQueue<PendingImport>();
    static HttpListener _listener;
    static Thread _thread;
    static volatile bool _running;
    static SkinEditorBridgePump _pump;

    struct PendingImport {
        public string Json;
        public int Species;
        public string Name;
    }

    internal static bool IsRunning => _running && _listener != null && _listener.IsListening;

    internal static void Start() {
        if (_running)
            return;
        if (Plugin.cmd_start__is_dedicated_server) {
            Plugin.log.LogInfo("Skin editor bridge skipped (dedicated server).");
            return;
        }

        try {
            HttpListener listener = new HttpListener();
            listener.Prefixes.Add(Prefix);
            listener.Start();
            _listener = listener;
            _running = true;
            _thread = new Thread(ListenLoop) {
                IsBackground = true,
                Name = "TogetherSkinEditorBridge"
            };
            _thread.Start();
            EnsurePump();
            Plugin.log.LogInfo("Skin editor bridge listening on " + Prefix);
        } catch (Exception ex) {
            _running = false;
            _listener = null;
            Plugin.log.LogWarning("Skin editor bridge failed to start: " + ex.Message);
        }
    }

    internal static void Stop() {
        _running = false;
        try {
            _listener?.Stop();
        } catch {
            // ignore
        }
        try {
            _listener?.Close();
        } catch {
            // ignore
        }
        _listener = null;
        if (_pump != null) {
            UnityEngine.Object.Destroy(_pump.gameObject);
            _pump = null;
        }
        while (Pending.TryDequeue(out _)) { }
    }

    internal static void PumpMainThread() {
        while (Pending.TryDequeue(out PendingImport import)) {
            try {
                Plugin.log.LogInfo("Skin editor import opening slot picker for \"" + import.Name + "\"");
                if (!SkinLock.CanChangeLocal) {
                    Plugin.log.LogWarning("Skin editor import ignored: skins locked / cooldown");
                    continue;
                }
                bool ok = SkinSlotReplaceUI.OfferReplace(import.Json, import.Species, import.Name);
                if (!ok)
                    Plugin.log.LogWarning("Skin editor import could not open slot picker");
                else
                    Plugin.log.LogInfo("Skin editor slot picker opened");
            } catch (Exception ex) {
                Plugin.log.LogWarning("Skin editor import pump: " + ex);
            }
        }
    }

    static void EnsurePump() {
        if (_pump != null)
            return;
        GameObject go = new GameObject("TogetherSkinEditorBridgePump");
        UnityEngine.Object.DontDestroyOnLoad(go);
        _pump = go.AddComponent<SkinEditorBridgePump>();
        if (_pump == null)
            Plugin.log.LogWarning("Skin editor bridge pump component missing; Plugin.Update will drain imports");
    }

    static void ListenLoop() {
        while (_running && _listener != null) {
            HttpListenerContext ctx = null;
            try {
                ctx = _listener.GetContext();
            } catch (HttpListenerException) {
                break;
            } catch (ObjectDisposedException) {
                break;
            } catch (Exception ex) {
                if (_running)
                    Plugin.log.LogWarning("Skin editor bridge accept: " + ex.Message);
                continue;
            }
            if (ctx == null)
                continue;
            try {
                Handle(ctx);
            } catch (Exception ex) {
                try {
                    WriteResponse(ctx.Response, 500, "text/plain", "error: " + ex.Message, null);
                } catch {
                    // ignore
                }
            }
        }
    }

    static void Handle(HttpListenerContext ctx) {
        HttpListenerRequest req = ctx.Request;
        HttpListenerResponse resp = ctx.Response;

        if (!IsLoopback(req)) {
            WriteResponse(resp, 403, "text/plain", "forbidden", null);
            return;
        }

        string path = req.Url != null ? req.Url.AbsolutePath : "";
        string origin = req.Headers["Origin"];
        string referer = req.Headers["Referer"];

        if (string.Equals(req.HttpMethod, "OPTIONS", StringComparison.OrdinalIgnoreCase)) {
            if (!IsEditorOrigin(origin)) {
                WriteResponse(resp, 403, "text/plain", "forbidden origin", null);
                return;
            }
            // Preflight for import also wants editor referer when browsers send it.
            WriteCors(resp, origin);
            resp.StatusCode = 204;
            resp.Close();
            return;
        }

        if (string.Equals(path, "/v1/ping", StringComparison.OrdinalIgnoreCase)
            && string.Equals(req.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase)) {
            // CORS only for editor Origin so other sites cannot read the response.
            string acao = IsEditorOrigin(origin) ? AllowedOrigin : null;
            string body = "{\"ok\":true,\"version\":\"" + EscapeJson(Plugin.FULL_MOD_VERSION) + "\",\"port\":" + Port + "}";
            WriteResponse(resp, 200, "application/json", body, acao);
            return;
        }

        if (string.Equals(path, "/v1/import-skin", StringComparison.OrdinalIgnoreCase)
            && string.Equals(req.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase)) {
            string editorHeader = req.Headers["X-Together-Skin-Editor"];
            if (!IsEditorAllowed(origin, referer, editorHeader)) {
                WriteResponse(resp, 403, "text/plain", "forbidden: editor only",
                    IsEditorOrigin(origin) ? AllowedOrigin : null);
                return;
            }

            string raw;
            using (var reader = new StreamReader(req.InputStream, req.ContentEncoding ?? Encoding.UTF8))
                raw = reader.ReadToEnd();
            if (string.IsNullOrEmpty(raw) || raw.Length > SkinJson.MaxJsonChars) {
                WriteResponse(resp, 413, "text/plain", "payload too large or empty", AllowedOrigin);
                return;
            }

            if (!TryParseImport(raw, out string skinJson, out int species, out string name, out string error)) {
                WriteResponse(resp, 400, "text/plain", error ?? "bad request", AllowedOrigin);
                return;
            }

            if (!SkinJson.TryParse(skinJson, species, out SkinJsonSet set, out string parseError)
                || set == null || set.Right == null || set.Right.Count == 0) {
                WriteResponse(resp, 400, "text/plain", parseError ?? "invalid skin", AllowedOrigin);
                return;
            }

            Pending.Enqueue(new PendingImport {
                Json = skinJson,
                Species = species,
                Name = name
            });
            Plugin.log.LogInfo("Skin editor import queued: \"" + name + "\" species=" + species
                + " (" + Pending.Count + " pending)");
            WriteResponse(resp, 200, "application/json",
                "{\"ok\":true,\"message\":\"Pick a slot in-game\"}", AllowedOrigin);
            return;
        }

        WriteResponse(resp, 404, "text/plain", "not found",
            IsEditorOrigin(origin) ? AllowedOrigin : null);
    }

    static bool TryParseImport(string raw, out string skinJson, out int species, out string name, out string error) {
        skinJson = null;
        species = 0;
        name = "skin";
        error = null;
        try {
            JObject root = JObject.Parse(raw);
            JToken skinTok = root["skin"];
            if (skinTok == null) {
                error = "missing skin";
                return false;
            }
            if (skinTok.Type == JTokenType.String) {
                skinJson = skinTok.Value<string>();
            } else if (skinTok.Type == JTokenType.Object) {
                skinJson = skinTok.ToString(Newtonsoft.Json.Formatting.None);
            } else {
                error = "skin must be object or string";
                return false;
            }
            if (string.IsNullOrWhiteSpace(skinJson)) {
                error = "empty skin";
                return false;
            }

            JToken sp = root["species"];
            if (sp != null) {
                if (sp.Type == JTokenType.Integer)
                    species = Mathf.Clamp(sp.Value<int>(), 0, 2);
                else {
                    string s = sp.Value<string>() ?? "";
                    if (s.Equals("milky", StringComparison.OrdinalIgnoreCase))
                        species = 1;
                    else if (s.Equals("dune", StringComparison.OrdinalIgnoreCase))
                        species = 2;
                    else if (s.Equals("expie", StringComparison.OrdinalIgnoreCase)
                             || s.Equals("experiment", StringComparison.OrdinalIgnoreCase))
                        species = 0;
                    else if (int.TryParse(s, out int n))
                        species = Mathf.Clamp(n, 0, 2);
                }
            }

            string display = root.Value<string>("name");
            if (!string.IsNullOrWhiteSpace(display))
                name = display.Trim();
            return true;
        } catch (Exception ex) {
            error = ex.Message;
            return false;
        }
    }

    static bool IsLoopback(HttpListenerRequest req) {
        try {
            IPEndPoint remote = req.RemoteEndPoint;
            if (remote == null)
                return false;
            return IPAddress.IsLoopback(remote.Address);
        } catch {
            return false;
        }
    }

    static bool IsEditorOrigin(string origin) {
        return string.Equals(origin, AllowedOrigin, StringComparison.Ordinal);
    }

    static bool IsEditorReferer(string referer) {
        if (string.IsNullOrEmpty(referer))
            return false;
        return referer.StartsWith(AllowedRefererPrefix, StringComparison.Ordinal);
    }

    // Origin must be the site. Prefer Referer under /skineditor. When browsers strip Referer on
    // HTTPS→HTTP, require the editor-only header (still blocked for other Origins via CORS).
    static bool IsEditorAllowed(string origin, string referer, string editorHeader) {
        if (!IsEditorOrigin(origin))
            return false;
        if (IsEditorReferer(referer))
            return true;
        return string.Equals(editorHeader, "1", StringComparison.Ordinal);
    }

    static void WriteCors(HttpListenerResponse resp, string origin) {
        if (IsEditorOrigin(origin))
            resp.Headers["Access-Control-Allow-Origin"] = AllowedOrigin;
        resp.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
        resp.Headers["Access-Control-Allow-Headers"] = "Content-Type, X-Together-Skin-Editor";
        resp.Headers["Access-Control-Allow-Private-Network"] = "true";
        resp.Headers["Vary"] = "Origin";
    }

    static void WriteResponse(HttpListenerResponse resp, int status, string contentType, string body, string acao) {
        try {
            if (!string.IsNullOrEmpty(acao))
                resp.Headers["Access-Control-Allow-Origin"] = acao;
            resp.Headers["Access-Control-Allow-Private-Network"] = "true";
            resp.Headers["Vary"] = "Origin";
            resp.StatusCode = status;
            resp.ContentType = contentType + "; charset=utf-8";
            byte[] bytes = Encoding.UTF8.GetBytes(body ?? "");
            resp.ContentLength64 = bytes.Length;
            resp.OutputStream.Write(bytes, 0, bytes.Length);
            resp.OutputStream.Close();
        } catch {
            try { resp.Close(); } catch { /* ignore */ }
        }
    }

    static string EscapeJson(string s) {
        if (string.IsNullOrEmpty(s))
            return "";
        return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}

public sealed class SkinEditorBridgePump : MonoBehaviour {
    void Update() {
        SkinEditorBridge.PumpMainThread();
    }
}
