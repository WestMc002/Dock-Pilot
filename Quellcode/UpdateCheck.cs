// Dock Pilot – Programmleiste am Bildschirmrand (Nachfolger von RocketDock)
// Copyright (C) 2026 Günther Schoder · https://www.westmc002.de
// Lizenz: GNU General Public License v3.0 oder später (siehe LICENSE)
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DockPilot
{
    /// <summary>Neueste Veröffentlichung auf GitHub.</summary>
    internal sealed class ReleaseInfo
    {
        public string Version, PageUrl, ZipUrl;
        /// <summary>SHA-256 des ZIP aus dem signierten Manifest (Großbuchstaben); ohne gültige Signatur bleibt ZipUrl leer.</summary>
        public string Sha256;
        /// <summary>Kurzmeldung, warum das Update nicht installiert wird (z. B. „Nicht signiert.“), sonst null.</summary>
        public string Problem;
        /// <summary>Ausführlicher Text zu <see cref="Problem"/> (für „Details“).</summary>
        public string ProblemDetail;
        /// <summary>Das geprüfte Manifest (Bytes wie auf GitHub); das Update-Skript prüft es selbst noch einmal.</summary>
        public byte[] Manifest;
        /// <summary>Größe des ZIP laut GitHub (Bytes, 0 = unbekannt); der Download wird darauf begrenzt.</summary>
        public long ZipSize;
    }

    /// <summary>
    /// Update-Prüfung über die GitHub-Releases und Selbst-Update (Vorlage: Fensterpositionen wiederherstellen).
    /// Abgefragt wird nur die öffentliche GitHub-Schnittstelle, ohne Anmeldung; übertragen wird nur die
    /// Programmversion im User-Agent.
    /// </summary>
    internal static class Updater
    {
        public const string Repository = "WestMc002/Dock-Pilot";
        public const string ReleasesPage = "https://github.com/" + Repository + "/releases";

        /// <summary>Arbeitsordner für Download und Hilfsskript.</summary>
        public static string Folder { get { return Path.Combine(Path.GetTempPath(), "DockPilot-Update"); } }
        public static string LogFile { get { return Path.Combine(Folder, "Update.log"); } }

        /// <summary>Gefundene neuere Version (null = keine bekannt).</summary>
        public static ReleaseInfo Available { get; private set; }

        /// <summary>Fehler der letzten Prüfung von Hand (null = kein Fehler).</summary>
        private static string _error;
        private static string _errorMore; // technischer Originaltext zum Fehler (für „Details“), kann fehlen

        /// <summary>Fehler beim automatischen Aktualisieren (Originaltext für „Details“); null = keiner.</summary>
        private static string _installError;

        /// <summary>Wird ausgelöst, wenn sich <see cref="Available"/> geändert hat (im UI-Thread).</summary>
        public static event EventHandler AvailableChanged;

        /// <summary>Das Update-Skript läuft – Dock Pilot muss sich jetzt beenden.</summary>
        public static event EventHandler ExitRequested;

        private static string UserAgent { get { return "DockPilot/" + AppInfo.Version; } }

        private static void PrepareTls()
        {
            // .NET 4: TLS 1.2 (3072) für github.com einschalten
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
        }

        // ------------------------------------------------------------------ Abfrage

        /// <summary>Kein Fehler: Es gibt noch keine fertige Version (Vorabversionen zählen bei „latest“ nicht).</summary>
        private const string NoRelease = "Auf GitHub ist noch keine fertige Version veröffentlicht.";

        public static ReleaseInfo GetLatest()
        {
            PrepareTls();
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repository + "/releases/latest");
            request.UserAgent = UserAgent;
            request.Accept = "application/vnd.github+json";
            request.Timeout = 15000;
            request.ReadWriteTimeout = 15000;
            string json;
            try
            {
                // Antwort auf 1 MB begrenzen (übliche Antworten haben wenige KB)
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                using (Stream stream = response.GetResponseStream())
                    json = Encoding.UTF8.GetString(ReadLimited(stream, 1024 * 1024));
            }
            catch (WebException ex)
            {
                HttpWebResponse http = ex.Response as HttpWebResponse;
                if (http != null && http.StatusCode == HttpStatusCode.NotFound) throw new Exception(NoRelease);
                // kurze Meldung für das Info-Fenster: Vor dem Knopf ist Platz für etwa 29 Zeichen, mit „Details“
                // dahinter für etwa 20. Der Originaltext steht hinter „Details“.
                string brief = L.T("Nicht erreichbar.");
                if (http != null && (int)http.StatusCode == 403) brief = L.T("Zu viele Anfragen.");
                else if (ex.Status == WebExceptionStatus.NameResolutionFailure || ex.Status == WebExceptionStatus.ConnectFailure) brief = L.T("Keine Verbindung.");
                else if (ex.Status == WebExceptionStatus.Timeout) brief = L.T("Keine Antwort.");
                Exception shown = new Exception(brief);
                shown.Data["Detail"] = ex.Message;
                throw shown;
            }

            // Antwort richtig als JSON lesen (nicht per Suchmuster: Der Release-Text könnte sonst
            // Adressen vortäuschen) und nur das erwartete ZIP mit Prüfsumme übernehmen
            Dictionary<string, object> obj;
            try { obj = MiniJson.Parse(json) as Dictionary<string, object>; }
            catch { obj = null; }
            if (obj == null) throw new Exception(L.T("Antwort unlesbar."));
            ReleaseInfo info = new ReleaseInfo();
            info.PageUrl = ReleasesPage;
            string tag = (MiniJson.Text(obj, "tag_name") ?? "").Trim();
            if (tag.StartsWith("v", StringComparison.OrdinalIgnoreCase)) tag = tag.Substring(1);
            Version parsed;
            if (tag.Length == 0 || !Version.TryParse(tag, out parsed)) throw new Exception(L.T("Antwort unlesbar."));
            info.Version = tag;
            string page = MiniJson.Text(obj, "html_url");
            if (page != null && page.StartsWith("https://github.com/" + Repository + "/releases/", StringComparison.OrdinalIgnoreCase))
                info.PageUrl = page;
            // ZIP und signiertes Manifest suchen: nur mit den erwarteten Namen und von der Download-Adresse
            // dieses Repositorys
            string wanted = AssetName(info.Version);
            string wantedManifest = ManifestName(info.Version);
            string prefix = "https://github.com/" + Repository + "/releases/download/";
            string zipUrl = null, manifestUrl = null;
            long zipSize = 0;
            object list;
            if (obj.TryGetValue("assets", out list) && list is List<object>)
            {
                foreach (object entry in (List<object>)list)
                {
                    Dictionary<string, object> asset = entry as Dictionary<string, object>;
                    if (asset == null) continue;
                    string name = MiniJson.Text(asset, "name");
                    string url = MiniJson.Text(asset, "browser_download_url");
                    if (url == null || !url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(name, wanted, StringComparison.Ordinal))
                    {
                        zipUrl = url;
                        object size;
                        if (asset.TryGetValue("size", out size) && size is double) zipSize = (long)(double)size;
                    }
                    else if (string.Equals(name, wantedManifest, StringComparison.Ordinal)) manifestUrl = url;
                }
            }
            if (zipUrl == null) return info; // kein ZIP: nur die Release-Seite
            // Die Prüfsumme kommt nur aus dem signierten Manifest, nicht von GitHub: Wer das Release austauscht,
            // kann ohne den privaten Schlüssel keine passende Signatur erzeugen.
            if (manifestUrl == null)
            {
                info.Problem = L.T("Nicht signiert.");
                info.ProblemDetail = "Im Release fehlt die Signatur (" + wantedManifest + "). Dock Pilot installiert nur signierte Updates.";
                return info;
            }
            byte[] manifest;
            try { manifest = DownloadSmall(manifestUrl, 8192); }
            catch (Exception ex)
            {
                info.Problem = L.T("Signatur nicht lesbar.");
                info.ProblemDetail = "Die Signatur konnte nicht geladen werden: " + ex.Message;
                return info;
            }
            string sha, detail;
            string problem = CheckManifest(manifest, info.Version, out sha, out detail);
            if (problem != null)
            {
                info.Problem = problem;
                info.ProblemDetail = detail;
                return info;
            }
            info.ZipUrl = zipUrl;
            info.ZipSize = zipSize;
            info.Sha256 = sha;
            info.Manifest = manifest;
            return info;
        }

        /// <summary>true, wenn <paramref name="remote"/> neuer ist als die laufende Version.</summary>
        public static bool IsNewer(string remote)
        {
            Version a, b;
            if (!Version.TryParse(remote, out a) || !Version.TryParse(AppInfo.Version, out b)) return false;
            return a > b;
        }

        // ------------------------------------------------------------------ Prüfung mit Einstellungen

        private static DateTime LastCheck(Settings s)
        {
            DateTime last;
            if (!string.IsNullOrEmpty(s.LastUpdateCheck) &&
                DateTime.TryParse(s.LastUpdateCheck, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out last))
                return last;
            return DateTime.MinValue;
        }

        /// <summary>Nachprüfung im laufenden Betrieb fällig? Höchstens alle 20 Stunden (beim Start gilt die Sperre nicht).</summary>
        public static bool Due(Settings s)
        {
            if (Demo.Active || !s.UpdateCheck) return false;
            DateTime last = LastCheck(s);
            return last == DateTime.MinValue || (DateTime.UtcNow - last.ToUniversalTime()).TotalHours >= 20;
        }

        /// <summary>Stand für das Info-Fenster: Symbol, Überschrift und zweite Zeile (Vorlage: Wake on LAN).</summary>
        public static UpdateStatus Status(Settings s)
        {
            if (Demo.Active) return new UpdateStatus(UpdateKind.Current, L.T("Aktuell"), L.F("Zuletzt geprüft {0}", L.Date(DateTime.Today)));
            DateTime last = LastCheck(s);
            string lastText = last == DateTime.MinValue ? "" : L.F("Zuletzt geprüft {0}", L.Date(last.ToLocalTime()));
            if (Available != null)
            {
                if (_installError != null)
                {
                    // automatisches Aktualisieren ist gescheitert: Kurzmeldung mit „Details“ statt der letzten Prüfung
                    UpdateStatus broken = new UpdateStatus(UpdateKind.Available, L.F("Version {0} verfügbar", AppInfo.ShortVersion(Available.Version)), L.T("Update fehlgeschlagen."));
                    broken.More = _installError;
                    return broken;
                }
                if (Available.Problem != null)
                {
                    // neue Version da, aber nicht (gültig) signiert: wird nicht installiert
                    UpdateStatus unsigned = new UpdateStatus(UpdateKind.Available, L.F("Version {0} verfügbar", AppInfo.ShortVersion(Available.Version)), Available.Problem);
                    unsigned.More = Available.ProblemDetail;
                    return unsigned;
                }
                if (string.IsNullOrEmpty(Available.ZipUrl))
                    return new UpdateStatus(UpdateKind.Available, L.F("Version {0} verfügbar", AppInfo.ShortVersion(Available.Version)), L.T("Keine passende ZIP-Datei.")); // Knopf: Release-Seite
                return new UpdateStatus(UpdateKind.Available, L.F("Version {0} verfügbar", AppInfo.ShortVersion(Available.Version)), lastText);
            }
            // noch nichts Fertiges veröffentlicht: neutral melden, das ist kein Fehler
            if (_error == NoRelease) return new UpdateStatus(UpdateKind.Unknown, L.T("Nur Vorabversionen"), L.T("Noch keine fertige Version.")); // beide Zeilen kurz: wenig Platz
            if (_error != null)
            {
                UpdateStatus failed = new UpdateStatus(UpdateKind.Failed, L.T("Prüfung nicht möglich"), _error);
                failed.More = _errorMore;
                return failed;
            }
            if (last == DateTime.MinValue) return new UpdateStatus(UpdateKind.Unknown, L.T("Noch nicht geprüft"), "");
            return new UpdateStatus(UpdateKind.Current, L.T("Aktuell"), lastText);
        }

        /// <summary>Name des ZIP im Release (wie ihn der Workflow anlegt).</summary>
        public static string AssetName(string version)
        {
            return "Dock-Pilot-" + version + ".zip";
        }

        /// <summary>Name des signierten Manifests neben dem ZIP.</summary>
        public static string ManifestName(string version)
        {
            return "Dock-Pilot-" + version + ".manifest";
        }

        /// <summary>Kein passendes ZIP im Release: dann nur die Release-Seite.</summary>
        private static string NoZip { get { return L.T("Im Release ist keine passende ZIP-Datei angehängt."); } }

        // ------------------------------------------------------------------ Signatur

        // Öffentliche Schlüssel (RSA 3072) des Herausgebers: Haupt- und Reserveschlüssel. Signiert wird mit dem
        // Hauptschlüssel; der Reserveschlüssel liegt nur in KeePass und ersetzt ihn, falls er verloren geht.
        private const string MainKey = "<RSAKeyValue><Modulus>tLtylaHt5SgGCrTrEaM0H3Z/UqIQWSL2c3rCpuhZEYnCyJVDIYFCNuLbZ2OeapsJgCttOnwv5djvmpHTcGV6DeFM059O699xepTE0QWKYYM69sCFG4gunH2xh39bM20q9qWbui1Fyy+nN4cqzy26eR7tzXyClAJSS1zCKBuoF1uAtt2c1f1fcCHXdHsjWXZA6Z8OZeiIOizYSfiVHNIJFr8kSFQfnGRaygwp2ta27Hv0z0oKM6Zrvld/vXkgL2um7X1+GV24IzIVT7J8nxmar//yPoc6ugYhgcLjUMBgjwe/5m4REJQFWwntMF1uj5Jf+ehBFZS87kGtSvTykh7mea71JMdLpvAuhicMaP4T8Fr1uTYCPKR4cuiRI+6uogKVOZN23BuZS5iBj1zZkcmopNOXbQupsOkYp2QwejMHoEV7cEc71ZlRqqJed0vBqO8B5H21mrBGJm3kKHxa2QFzY5BZY7ZcC4EG2TZIkC8eZRNUXXmZOdAWGR+aPKeJg7DZ</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
        private const string ReserveKey = "<RSAKeyValue><Modulus>zY/NkGbkd4IZHMMuGty2WLmQ0hm6lEZBql2v84BPf3NT+rpenfLK0kk7aKfRXgFS1G8tz+tHHd58GhioFFhnXN2syFTUus7u5csblitORGoNjTf9Rlicxw6Ut3hX7tkn2u+2PRKE5xOOL+epZV1YvBgr/W67WTt5RZEyfA0Vgn8llhrXaSD32iVNEzkeY5yy1bvQAmoxAk3KjNcD8Uuia9XP9qs/orDO0giIj/xsfY2D7qp/rkhSaIOnt/+gRWHbjhC/PGPga3dmcIMC1C3X0Z/meg6XgI+zWeXOOxFe8jCVRlaeGDoRJlJJGvg6uzIJlLCQeNxnSEufZCD10e+ex2xx75Gp3bqCvBvr49VXEC+pLxQteQMj2V5tuhq23MtIeSV0huaKZ1SPm1kxFjG5vj/11bo2VCkcx9dhfEBDdsucJqdUecbLJp58Y6smM2Ah4Qh7nILSNHHcpWey100qMN3WdwXsfzPVuRtD1c16KgC3TQIov2/2fGQGUxn1Awox</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

        private static readonly string[] ManifestKeys = { "Programm", "Version", "Datei", "SHA256", "Schluessel", "Erstellt" };

        /// <summary>
        /// Manifest prüfen (Aufbau wie Signieren.ps1: UTF-8, LF, feste Reihenfolge, letzte Zeile „Signatur=“ mit
        /// RSA-SHA256/PKCS#1 v1.5 über alle Bytes davor). Rückgabe: null = gültig (dann <paramref name="sha"/> gesetzt),
        /// sonst Kurzmeldung; <paramref name="detail"/> erklärt sie.
        /// </summary>
        public static string CheckManifest(byte[] data, string version, out string sha, out string detail)
        {
            sha = null;
            detail = null;
            string Invalid = L.T("Signatur ungültig.");
            byte[] marker = Encoding.ASCII.GetBytes("\nSignatur=");
            int at = IndexOf(data, marker);
            if (at < 0) { detail = "Im Manifest fehlt die Zeile „Signatur=“."; return Invalid; }
            byte[] signed = new byte[at + 1];
            Array.Copy(data, signed, signed.Length);
            byte[] signature;
            try
            {
                string text = Encoding.ASCII.GetString(data, at + marker.Length, data.Length - at - marker.Length).Trim();
                signature = Convert.FromBase64String(text);
            }
            catch { detail = "Die Signatur im Manifest ist nicht lesbar."; return Invalid; }
            string[] lines;
            try { lines = new UTF8Encoding(false, true).GetString(signed).Split('\n'); }
            catch { detail = "Das Manifest ist kein gültiger UTF-8-Text."; return Invalid; }
            if (lines.Length != ManifestKeys.Length + 1 || lines[ManifestKeys.Length].Length != 0)
            {
                detail = "Das Manifest hat nicht den erwarteten Aufbau.";
                return Invalid;
            }
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < ManifestKeys.Length; i++)
            {
                if (!lines[i].StartsWith(ManifestKeys[i] + "=", StringComparison.Ordinal))
                {
                    detail = "Im Manifest fehlt oder steht falsch: " + ManifestKeys[i] + ".";
                    return Invalid;
                }
                values[ManifestKeys[i]] = lines[i].Substring(ManifestKeys[i].Length + 1);
            }
            string keyName = values["Schluessel"];
            string keyXml = keyName == "Haupt" ? MainKey : keyName == "Reserve" ? ReserveKey : null;
            if (keyXml == null) { detail = "Unbekannter Schlüssel im Manifest: " + keyName; return Invalid; }
            bool ok;
            try
            {
                // PROV_RSA_AES (24): RSA mit SHA-256 auch unter .NET 4
                using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(new CspParameters(24)))
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.FromXmlString(keyXml);
                    ok = rsa.VerifyData(signed, "SHA256", signature);
                }
            }
            catch (Exception ex) { detail = "Die Signatur konnte nicht geprüft werden: " + ex.Message; return Invalid; }
            if (!ok)
            {
                detail = "Die Signatur passt nicht zum " + (keyName == "Haupt" ? "Haupt" : "Reserve") +
                         "schlüssel von Dock Pilot. Das Release wurde nicht vom Herausgeber signiert oder nachträglich verändert.";
                return Invalid;
            }
            // gültig signiert: Inhalt muss genau zu diesem Programm und dieser Version passen
            if (values["Programm"] != "Dock Pilot") { detail = "Das Manifest gehört zu „" + values["Programm"] + "“, nicht zu Dock Pilot."; return Invalid; }
            if (values["Version"] != version) { detail = "Das Manifest nennt Version " + values["Version"] + ", das Release " + version + "."; return Invalid; }
            if (values["Datei"] != AssetName(version)) { detail = "Das Manifest nennt die Datei „" + values["Datei"] + "“."; return Invalid; }
            bool shaOk;
            try { shaOk = Regex.IsMatch(values["SHA256"], "^[0-9a-f]{64}$", RegexOptions.None, RxTimeout); }
            catch (RegexMatchTimeoutException) { shaOk = false; } // nicht eindeutig prüfbar = ungültig
            if (!shaOk) { detail = "Die Prüfsumme im Manifest ist ungültig."; return Invalid; }
            sha = values["SHA256"].ToUpperInvariant();
            return null;
        }

        private static int IndexOf(byte[] data, byte[] pattern)
        {
            for (int i = 0; i + pattern.Length <= data.Length; i++)
            {
                int j = 0;
                while (j < pattern.Length && data[i + j] == pattern[j]) j++;
                if (j == pattern.Length) return i;
            }
            return -1;
        }

        /// <summary>Obergrenze für das Update-ZIP (Dock Pilot selbst ist unter 1 MB).</summary>
        private const long MaxZip = 64L * 1024 * 1024;

        /// <summary>Stream lesen, höchstens <paramref name="max"/> Bytes – sonst Abbruch.</summary>
        private static byte[] ReadLimited(Stream stream, int max)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int n;
                while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ms.Write(buffer, 0, n);
                    if (ms.Length > max) throw new Exception(L.T("Antwort zu groß."));
                }
                return ms.ToArray();
            }
        }

        /// <summary>Datei laden und beim Lesen auf <paramref name="max"/> Bytes begrenzen (danach Abbruch, Datei weg).</summary>
        private static void DownloadLimited(string url, string file, long max)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = UserAgent;
            request.Timeout = 30000;
            request.ReadWriteTimeout = 30000;
            bool ok = false;
            try
            {
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                {
                    if (response.ContentLength > max) throw new Exception(L.T("Das Update ist größer als erwartet."));
                    using (Stream stream = response.GetResponseStream())
                    using (FileStream fs = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
                    {
                        byte[] buffer = new byte[81920];
                        long total = 0;
                        int n;
                        while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            total += n;
                            if (total > max) throw new Exception(L.T("Das Update ist größer als erwartet."));
                            fs.Write(buffer, 0, n);
                        }
                    }
                }
                ok = true;
            }
            finally
            {
                if (!ok) try { File.Delete(file); } catch { }
            }
        }

        /// <summary>Kleine Datei laden (höchstens <paramref name="max"/> Bytes).</summary>
        private static byte[] DownloadSmall(string url, int max)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = UserAgent;
            request.Timeout = 15000;
            request.ReadWriteTimeout = 15000;
            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            using (Stream stream = response.GetResponseStream())
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buffer = new byte[4096];
                int n;
                while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ms.Write(buffer, 0, n);
                    if (ms.Length > max) throw new Exception(L.T("Die Datei ist zu groß."));
                }
                return ms.ToArray();
            }
        }

        /// <summary>Kann das Update direkt installiert werden (ZIP vorhanden, nicht im Projektordner)?</summary>
        public static bool CanInstall()
        {
            if (Available == null || string.IsNullOrEmpty(Available.ZipUrl) || string.IsNullOrEmpty(Available.Sha256)) return false;
            QuietCleanup();
            return InstallBlocker() == null;
        }

        /// <summary>
        /// Neueste Version im Hintergrund abfragen. Automatisch (manual = false) still: Fehler werden nicht gemeldet.
        /// <paramref name="done"/> bekommt den neuen Stand für das Info-Fenster (im Thread von <paramref name="invoker"/>).
        /// </summary>
        public static void CheckAsync(Settings s, Control invoker, bool manual, Action<UpdateStatus> done)
        {
            if (Demo.Active) { if (done != null) done(Status(s)); return; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                ReleaseInfo release = null;
                string error = null, more = null;
                try { release = GetLatest(); }
                catch (Exception ex)
                {
                    error = ex.Message;
                    more = ex.Data["Detail"] as string;
                    if (error != NoRelease)
                        Log.Write(manual ? "Update-Prüfung" : "Update-Prüfung (automatisch)", error + (more != null ? " – " + more : ""));
                    // unerwarteter Fehler mit langem Text: Die Überschrift „Prüfung nicht möglich“ sagt schon alles,
                    // darunter steht nur „Details“ mit dem Text
                    if (more == null && error != null && error != NoRelease && error.Length > 36) { more = error; error = ""; }
                }
                try
                {
                    invoker.BeginInvoke((MethodInvoker)delegate
                    {
                        if (release != null)
                        {
                            _error = null;
                            _errorMore = null;
                            s.LastUpdateCheck = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                            s.Save();
                            SetAvailable(IsNewer(release.Version) ? release : null);
                        }
                        else if (manual)
                        {
                            _error = error;
                            _errorMore = more;
                        }
                        if (done != null) done(Status(s));
                    });
                }
                catch { }
            });
        }

        private static void SetAvailable(ReleaseInfo release)
        {
            bool changed = (Available == null) != (release == null) ||
                           (Available != null && release != null && Available.Version != release.Version);
            Available = release;
            if (changed) _installError = null;
            if (changed && AvailableChanged != null) AvailableChanged(null, EventArgs.Empty);
        }

        // ------------------------------------------------------------------ Installation

        /// <summary>
        /// Warum nicht installiert wird (null = kann installiert werden):
        /// - im Projektordner (mit Erstellen.bat): dort entsteht die EXE beim Bauen
        /// - Dock Pilot läuft selbst mit Administratorrechten: Skript und Neustart liefen dann erhöht mit Arbeitsordner
        ///   im Temp-Ordner, sobald die Schreibprobe gelingt (normal gestartet nimmt das Update den geschützten Weg)
        /// - ein früheres Update wurde nicht abgeschlossen (PendingText): erst wiederherstellen (OfferRepair)
        /// Liest nur und löscht nichts.
        /// </summary>
        public static string InstallBlocker()
        {
            if (InProjectFolder)
                return L.T("Im Projektordner (mit Erstellen.bat) wird nicht automatisch aktualisiert – dort entsteht die EXE beim Erstellen.");
            // mit Administratorrechten nur aktualisieren, wenn es auf diesem System keine normalen Rechte gibt (dann über
            // den geschützten Arbeitsordner unter ProgramData); sonst mit normalen Rechten neu starten (RestartUnelevated)
            if (Autostart.IsElevated && !AlwaysElevated) return ShellIsOtherUser ? OtherUserText : ElevatedText;
            if (PendingRestore() != null) return PendingText;
            return null;
        }

        private static string ElevatedText { get { return L.T("Dock Pilot läuft gerade mit Administratorrechten. Bitte Dock Pilot normal starten und dann aktualisieren."); } }

        private static string OtherUserText { get { return L.T("Dock Pilot läuft mit den Administratorrechten eines anderen Benutzerkontos als die Windows-Oberfläche. Bitte Dock Pilot in diesem Benutzerkonto normal starten und dann aktualisieren."); } }

        /// <summary>
        /// Steht dem Update nur im Weg, dass Dock Pilot mit Administratorrechten läuft? Dann startet es sich mit normalen
        /// Rechten neu (RestartUnelevated) und installiert dort – mit Administratorrechten wird nie aktualisiert.
        /// </summary>
        public static bool OnlyElevationBlocks()
        {
            ReleaseInfo r = Available;
            if (r == null || string.IsNullOrEmpty(r.ZipUrl) || string.IsNullOrEmpty(r.Sha256)) return false;
            return InstallBlocker() == ElevatedText;
        }

        /// <summary>
        /// Dock Pilot mit normalen Rechten neu starten („--aktualisieren &lt;ID&gt; &lt;Kennung&gt; [/tray]“): Der Explorer
        /// der Windows-Oberfläche startet das Programm wie bei einem Doppelklick (IShellDispatch2.ShellExecute über das
        /// Desktop-Fenster). Kein Kopieren oder Verwenden fremder Token (bis 1.89 DuplicateTokenEx/CreateProcessWithTokenW –
        /// dieses Muster lösten Virenscanner bei einem anderen Programm als Fehlalarm aus; Vorgabe vom 29.11.2026).
        /// Gestartet wird nur, wenn die Oberfläche mit normalen Rechten im eigenen Benutzerkonto läuft.
        /// Updateauftrag ab 1.97 (globale Vorgabe vom 07.12.2026): Diese
        /// Instanz legt vor dem Start einen Kanal (Named Pipe, nur eine Verbindung, nur das eigene Benutzerkonto) mit einer
        /// einmaligen Kennung an. Die neue Instanz verbindet sich, prüft, dass der Kanal von dieser Instanz (Prozess-ID und
        /// dieselbe EXE) stammt, übernimmt den Auftrag und bestätigt ihn (AcceptRestart). Diese Instanz prüft ihrerseits, dass
        /// die Gegenseite dieselbe EXE ist, quittiert die Bestätigung mit „DANKE“ (ab 1.114) und meldet erst danach Erfolg; dann
        /// beendet sich der Aufrufer. Ohne diese Quittung installiert die neue Instanz nichts. Dauer: meist wenige Sekunden, im
        /// ungünstigsten Fall rund 23 s – Start über den Explorer bis 15 s (ShellExecuteAsDesktop), Verbindung der neuen Instanz
        /// bis 5 s, „OK“ noch mindestens 1 s, „DANKE“ bis 2 s (HandOverRestart). So lange wartet der Aufrufer.
        /// Der Auftrag nennt die Version und die Prüfsumme aus dem signierten Manifest des Release, dem der Benutzer
        /// zugestimmt hat (bzw. das das automatische Update gewählt hat); die neue Instanz installiert nur genau dieses
        /// Release ohne Rückfrage (Program.ApprovedVersion/ApprovedSha256, TrayContext).
        /// Bis 1.96 genügte irgendeine neu gestartete Instanz derselben EXE (NewInstanceRunning), und „--aktualisieren“
        /// installierte ohne Auftrag einer alten Instanz. Die neue Instanz wartet danach auf das bestätigte Ende dieser
        /// Instanz (WaitForOldInstance) und die Einzelinstanz-Sperre und installiert dann ohne weitere Rückfrage.
        /// </summary>
        /// <param name="postponed">true = nur verschoben, weil Dock Pilot beschäftigt ist (zählt nicht als gescheitert)</param>
        public static bool RestartUnelevated(bool tray, ReleaseInfo release, out bool postponed)
        {
            postponed = false;
            if (!IsOrderVersion(release == null ? null : release.Version) || !IsOrderSha(release == null ? null : release.Sha256))
            {
                Log.Write("Update", "Kein Neustart mit normalen Rechten – Version oder Prüfsumme des Updates fehlen.");
                return false;
            }
            // keine neue Arbeit mehr beginnen; läuft gerade welche (dieser Aufruf kommt aus dem UI-Thread und darf nicht
            // warten), kein Neustart – das automatische Update versucht es später erneut
            if (!Work.Close(0))
            {
                postponed = true;
                Log.Write("Update", "Kein Neustart mit normalen Rechten – Dock Pilot ist gerade beschäftigt.");
                return false;
            }
            bool ok = false;
            try { ok = RestartUnelevatedCore(tray, release); return ok; }
            finally { if (!ok) Work.Open(); }
        }

        private static bool RestartUnelevatedCore(bool tray, ReleaseInfo release)
        {
            try
            {
                bool otherUser;
                if (!ShellIsNormal(out otherUser))
                {
                    Log.Write("Update", otherUser
                        ? "Kein Neustart mit normalen Rechten – die Windows-Oberfläche gehört einem anderen Benutzerkonto."
                        : "Kein Neustart mit normalen Rechten – die Windows-Oberfläche läuft nicht nachweislich mit normalen Rechten.");
                    return false;
                }
                string exe = Application.ExecutablePath;
                int self = Process.GetCurrentProcess().Id;
                string token = Guid.NewGuid().ToString("N");
                string args = "--aktualisieren " + self.ToString(CultureInfo.InvariantCulture) + " " + token + (tray ? " /tray" : "");
                NamedPipeServerStream pipe;
                try { pipe = CreateRestartPipe(token); }
                catch (Exception ex)
                {
                    Log.Write("Update", "Kein Neustart mit normalen Rechten – Kanal für den Updateauftrag nicht angelegt: " + ex.Message);
                    return false;
                }
                using (pipe)
                {
                    Stopwatch timer = Stopwatch.StartNew();
                    ShellExecuteAsDesktop(exe, args, Path.GetDirectoryName(exe));
                    // Auftrag übergeben und Bestätigung abwarten: Frist für Verbindung und „OK“ 10 s ab dem Start, nach einem
                    // langsamen Start (bis 15 s) aber mindestens 5 s; „DANKE“ kommt mit eigener Frist dazu. Zusammen höchstens rund 23 s
                    string problem = HandOverRestart(pipe, token, self, release.Version, release.Sha256.ToLowerInvariant(),
                        Math.Max(5000, 10000 - (int)timer.ElapsedMilliseconds));
                    if (problem == null)
                    {
                        Log.Write("Update", "Mit normalen Rechten neu gestartet, die neue Instanz hat den Updateauftrag übernommen.");
                        return true;
                    }
                    Log.Write("Update", "Neustart mit normalen Rechten nicht bestätigt – " + problem + ".");
                    return false;
                }
            }
            catch (Exception ex) { Log.Write("Update", ex); return false; }
        }

        // Updateauftrag über eine Named Pipe (ab 1.97)
        // Zeile 1 (alte → neue Instanz): "<RestartOrder> <Kennung> <Prozess-ID der alten Instanz> <Version> <SHA-256>"
        //   (Version und SHA-256 aus dem signierten Manifest des zugestimmten Release)
        // Zeile 2 (neue → alte Instanz): "OK <Kennung>"
        // Zeile 3 (alte → neue Instanz): "DANKE <Kennung>" (ab 1.114). Erst damit gilt der Auftrag auf beiden Seiten als
        //   übernommen: Die alte Instanz hat das „OK“ geprüft und beendet sich, die neue darf installieren. Fehlt die Zeile oder
        //   ist sie falsch, installiert die neue Instanz nichts. Ersetzt WaitForPipeDrain, das ohne Frist wartete und nur zeigte,
        //   dass die Gegenseite gelesen hat, nicht, dass sie die Antwort angenommen hat.
        private const string RestartOrder = "DOCK-PILOT-UPDATEAUFTRAG-3";
        private const int ThanksTimeout = 5000; // so lange wartet die neue Instanz höchstens auf „DANKE“ (ms)

        /// <summary>Version im Auftrag: 2 bis 4 Zahlen mit Punkten, höchstens 32 Zeichen.</summary>
        private static bool IsOrderVersion(string v)
        {
            if (v == null || v.Length > 32) return false;
            try { return Regex.IsMatch(v, "^[0-9]{1,9}(\\.[0-9]{1,9}){1,3}$", RegexOptions.None, RxTimeout); }
            catch (RegexMatchTimeoutException) { return false; }
        }

        /// <summary>Prüfsumme im Auftrag: SHA-256 als 64 Hex-Zeichen (Groß- oder Kleinschreibung).</summary>
        private static bool IsOrderSha(string sha)
        {
            if (sha == null || sha.Length != 64) return false;
            try { return Regex.IsMatch(sha, "^[0-9a-fA-F]{64}$", RegexOptions.None, RxTimeout); }
            catch (RegexMatchTimeoutException) { return false; }
        }

        private static string RestartPipeName(string token) { return "Dock-Pilot-Updateauftrag-" + token; }

        /// <summary>
        /// Kanal der alten Instanz: nur eine Instanz, Zugriff nur für das eigene Benutzerkonto (sonst dürfte die neue
        /// Instanz mit normalen Rechten den Kanal der erhöhten nicht öffnen; wie bei der Einzelinstanz-Sperre).
        /// </summary>
        private static NamedPipeServerStream CreateRestartPipe(string token)
        {
            SecurityIdentifier user = WindowsIdentity.GetCurrent().User;
            if (user == null) throw new InvalidOperationException("Benutzerkonto nicht lesbar.");
            PipeSecurity sec = new PipeSecurity();
            sec.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
            return new NamedPipeServerStream(RestartPipeName(token), PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 256, 256, sec);
        }

        /// <summary>
        /// Alte Instanz: auf die neue warten, prüfen, dass sie dieselbe EXE ist, Auftrag senden, Bestätigung lesen und mit
        /// „DANKE“ quittieren. null = übernommen, sonst der Grund (für das Protokoll).
        /// </summary>
        private static string HandOverRestart(NamedPipeServerStream pipe, string token, int self, string version, string sha256, int timeout)
        {
            Stopwatch timer = Stopwatch.StartNew();
            IAsyncResult wait = pipe.BeginWaitForConnection(null, null);
            if (!wait.AsyncWaitHandle.WaitOne(timeout))
                return "keine Verbindung der neuen Instanz innerhalb von " + (timeout / 1000).ToString(CultureInfo.InvariantCulture) + " Sekunden";
            pipe.EndWaitForConnection(wait);
            uint client;
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out client))
                return "Prozess-ID der Gegenseite nicht lesbar (Fehler " + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture) + ")";
            if (!IsThisExe((int)client))
                return "Verbindung von einem anderen Programm (Prozess-ID " + client.ToString(CultureInfo.InvariantCulture) + ")";
            string order = RestartOrder + " " + token + " " + self.ToString(CultureInfo.InvariantCulture) + " " + version + " " + sha256;
            string answer = PipeExchange(pipe, order, Math.Max(1000, timeout - (int)timer.ElapsedMilliseconds));
            if (answer == null) return "keine Bestätigung des Updateauftrags";
            if (answer != "OK " + token) return "unerwartete Antwort der neuen Instanz";
            // Danach schließt der Aufrufer den Kanal nur (kein Disconnect): Die Zeile bleibt für die neue Instanz lesbar,
            // Disconnect würde sie verwerfen, wenn sie noch nicht gelesen ist
            if (!PipeSend(pipe, "DANKE " + token, 2000)) return "Quittung an die neue Instanz nicht zugestellt";
            return null;
        }

        /// <summary>
        /// Neue Instanz nach „--aktualisieren &lt;Prozess-ID&gt; &lt;Kennung&gt;“: den Auftrag über den Kanal der alten Instanz
        /// übernehmen, bestätigen und auf die Quittung „DANKE“ warten (ab 1.114, höchstens 5 s). Nur wenn das alles gelingt,
        /// wird ohne Rückfrage installiert. Geprüft wird, dass der Kanal
        /// von genau der übergebenen Prozess-ID stammt, dass dieser Prozess dieselbe EXE ist und dass der Auftrag Kennung
        /// und Prozess-ID enthält. oldStart = Startzeit der alten Instanz, gelesen vor der Bestätigung (solange sie
        /// sicher noch läuft), für WaitForOldInstance. version/sha256: das zugestimmte Release; installiert wird
        /// später ohne Rückfrage nur, wenn das dann gefundene Release genau diese Version und Prüfsumme hat.
        /// null = übernommen, sonst der Grund.
        /// </summary>
        public static string AcceptRestart(int oldPid, string token, out long oldStart, out string version, out string sha256)
        {
            oldStart = 0;
            version = null;
            sha256 = null;
            if (!IsAttemptId(token)) return "ohne gültige Kennung";
            if (oldPid <= 0 || oldPid == Process.GetCurrentProcess().Id) return "ohne gültige Prozess-ID der alten Instanz";
            try
            {
                // Asynchronous: Schließen bricht ein laufendes Lesen ab (PipeStep). Identification: Die Gegenseite darf nur
                // feststellen, welches Benutzerkonto verbunden ist, nicht mit dessen Rechten handeln
                using (NamedPipeClientStream pipe = new NamedPipeClientStream(".", RestartPipeName(token), PipeDirection.InOut,
                    PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
                {
                    try { pipe.Connect(5000); }
                    catch (TimeoutException) { return "kein Updateauftrag der alten Instanz vorhanden"; }
                    uint server;
                    if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out server))
                        return "Herkunft des Updateauftrags nicht lesbar (Fehler " + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture) + ")";
                    if ((int)server != oldPid)
                        return "Updateauftrag nicht von der alten Instanz (Prozess-ID " + server.ToString(CultureInfo.InvariantCulture) + ")";
                    if (!IsThisExe(oldPid)) return "die alte Instanz ist nicht dieses Programm";
                    long start = StartFileTime(oldPid);
                    if (start <= 0) return "Startzeit der alten Instanz nicht lesbar";
                    string head = RestartOrder + " " + token + " " + oldPid.ToString(CultureInfo.InvariantCulture) + " ";
                    string order = PipeExchange(pipe, null, 5000);
                    if (order == null) return "kein Updateauftrag erhalten";
                    string[] parts = order.StartsWith(head, StringComparison.Ordinal) ? order.Substring(head.Length).Split(' ') : new string[0];
                    if (parts.Length != 2 || !IsOrderVersion(parts[0]) || !IsOrderSha(parts[1])) return "Updateauftrag ungültig";
                    string thanks = PipeExchange(pipe, "OK " + token, ThanksTimeout);
                    if (thanks == null) return "keine Quittung der alten Instanz";
                    if (thanks != "DANKE " + token) return "unerwartete Quittung der alten Instanz";
                    oldStart = start;
                    version = parts[0];
                    sha256 = parts[1].ToLowerInvariant();
                    return null;
                }
            }
            catch (Exception ex) { return "Updateauftrag nicht übernommen: " + ex.Message; }
        }

        /// <summary>
        /// Ein Schritt über den Kanal: send schicken (falls angegeben) und eine Zeile lesen. Liefert die Zeile oder null, wenn
        /// innerhalb von timeout Millisekunden keine kam oder die Gegenseite geschlossen hat.
        /// </summary>
        private static string PipeExchange(PipeStream pipe, string send, int timeout)
        {
            return PipeStep(pipe, delegate ()
            {
                if (send != null) WritePipeLine(pipe, send);
                return ReadPipeLine(pipe);
            }, timeout);
        }

        /// <summary>Eine Zeile schicken, ohne auf eine Antwort zu warten; false, wenn die Gegenseite geschlossen hat.</summary>
        private static bool PipeSend(PipeStream pipe, string send, int timeout)
        {
            return PipeStep(pipe, delegate () { WritePipeLine(pipe, send); return send; }, timeout) != null;
        }

        /// <summary>
        /// Höchstens timeout Millisekunden auf einen Schritt warten (ab 1.114, Muster FlatOut 2 Controller, Starthelfer.MitFrist).
        /// Läuft die Frist ab, wird der Kanal sofort geschlossen: Das bricht ein noch laufendes Lesen oder Schreiben ab (dafür
        /// öffnen ihn beide Seiten mit PipeOptions.Asynchronous), nichts bleibt im Hintergrund hängen. Danach ist er nicht mehr
        /// benutzbar. Liefert das Ergebnis des Schritts, null bei Fristablauf oder Fehler.
        /// </summary>
        private static string PipeStep(PipeStream pipe, Func<string> step, int timeout)
        {
            Task<string> t = Task.Run(delegate ()
            {
                try { return step(); }
                catch (Exception) { return null; } // Gegenseite beendet oder Kanal nach Fristablauf geschlossen
            });
            if (t.Wait(timeout)) return t.Result;
            pipe.Dispose();
            return null;
        }

        private static void WritePipeLine(Stream s, string line)
        {
            byte[] data = Encoding.ASCII.GetBytes(line + "\n");
            s.Write(data, 0, data.Length);
            s.Flush();
        }

        /// <summary>Eine Zeile (ASCII, ohne Zeilenende, höchstens 200 Zeichen) lesen; null bei Ende oder zu lang.
        /// Der längste Auftrag hat 26 + 32 + 10 + 32 + 64 Zeichen und 4 Leerzeichen (168).</summary>
        private static string ReadPipeLine(Stream s)
        {
            StringBuilder line = new StringBuilder();
            while (line.Length < 200)
            {
                int b = s.ReadByte();
                if (b < 0) return null;
                if (b == '\n') return line.ToString();
                line.Append((char)b);
            }
            return null;
        }

        /// <summary>Läuft im Prozess mit dieser ID dieselbe EXE (vollständiger Pfad, auch bei Prozessen mit Adminrechten lesbar)?</summary>
        private static bool IsThisExe(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, (uint)pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return false;
            try
            {
                StringBuilder path = new StringBuilder(1024);
                int size = path.Capacity;
                return QueryFullProcessImageName(h, 0, path, ref size) &&
                    string.Equals(path.ToString(0, size), Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
            }
            finally { CloseHandle(h); }
        }

        /// <summary>Startzeit eines Prozesses als FILETIME (UTC), wie GetProcessTimes sie liefert; 0 = nicht lesbar.</summary>
        private static long StartFileTime(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, (uint)pid);
            if (h == IntPtr.Zero) return 0;
            try
            {
                long c, e, k, u;
                return GetProcessTimes(h, out c, out e, out k, out u) ? c : 0;
            }
            finally { CloseHandle(h); }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint clientProcessId);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint serverProcessId);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

        /// <summary>
        /// Programm über den Explorer der Windows-Oberfläche starten (läuft dann mit dessen Rechten, also normal):
        /// ShellWindows → Desktop-Fenster → IShellBrowser → aktive Ansicht → Hintergrund-Objekt → Application
        /// (IShellDispatch2) → ShellExecute. Läuft auf einem eigenen STA-Thread, egal von wo aus aufgerufen. Nur für den
        /// Neustart beim Update; Dock-Einträge, Dateien und Ordner öffnet ShellOpen (dort ohne Warten).
        /// </summary>
        private static void ShellExecuteAsDesktop(string file, string args, string dir)
        {
            Exception error = null;
            Thread t = new Thread(delegate ()
            {
                try { ShellExecuteAsDesktopSta(file, args, dir); }
                catch (Exception ex) { error = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            if (!t.Join(15000)) throw new TimeoutException("Der Explorer hat den Start nicht rechtzeitig angenommen.");
            if (error != null) throw error;
        }

        private static void ShellExecuteAsDesktopSta(string file, string args, string dir)
        {
            object windows = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"))); // ShellWindows
            try
            {
                object loc = 0x0000; // CSIDL_DESKTOP
                object root = null;  // VT_EMPTY
                int hwnd;
                object desktop = ((IShellWindows)windows).FindWindowSW(ref loc, ref root, 8 /* SWC_DESKTOP */, out hwnd, 1 /* SWFO_NEEDDISPATCH */);
                if (desktop == null) throw new InvalidOperationException("Desktop der Windows-Oberfläche nicht gefunden.");
                Guid sidBrowser = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"); // SID_STopLevelBrowser
                Guid iidBrowser = typeof(IShellBrowser).GUID;
                object browserObj = ((IServiceProvider)desktop).QueryService(ref sidBrowser, ref iidBrowser);
                IShellView view;
                ((IShellBrowser)browserObj).QueryActiveShellView(out view);
                Guid iidDispatch = new Guid("00020400-0000-0000-C000-000000000046"); // IDispatch
                object background;
                view.GetItemObject(0 /* SVGIO_BACKGROUND */, ref iidDispatch, out background);
                // IShellFolderViewDual.Application → IShellDispatch2.ShellExecute (spätes Binden über IDispatch, ohne „dynamic“)
                object shell = background.GetType().InvokeMember("Application", System.Reflection.BindingFlags.GetProperty, null, background, null);
                shell.GetType().InvokeMember("ShellExecute", System.Reflection.BindingFlags.InvokeMethod, null, shell,
                    new object[] { file, args, dir, "open", 1 /* SW_SHOWNORMAL */ });
            }
            finally { Marshal.FinalReleaseComObject(windows); }
        }

        [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
        private interface IShellWindows
        {
            [DispId(0x60020008)]
            [return: MarshalAs(UnmanagedType.IDispatch)]
            object FindWindowSW(ref object pvarLoc, ref object pvarLocRoot, int swClass, out int phwnd, int swfwOptions);
        }

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IServiceProvider
        {
            [return: MarshalAs(UnmanagedType.IUnknown)]
            object QueryService(ref Guid guidService, ref Guid riid);
        }

        [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellBrowser
        {
            void GetWindow(out IntPtr hwnd);                          // IOleWindow
            void ContextSensitiveHelp(bool enter);
            void InsertMenusSB(IntPtr a, IntPtr b);
            void SetMenuSB(IntPtr a, IntPtr b, IntPtr c);
            void RemoveMenusSB(IntPtr a);
            void SetStatusTextSB(IntPtr a);
            void EnableModelessSB(bool a);
            void TranslateAcceleratorSB(IntPtr a, short b);
            void BrowseObject(IntPtr a, uint b);
            void GetViewStateStream(uint a, out IntPtr b);
            void GetControlWindow(uint a, out IntPtr b);
            void SendControlMsg(uint a, uint b, IntPtr c, IntPtr d, out IntPtr e);
            void QueryActiveShellView(out IShellView view);
        }

        [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellView
        {
            void GetWindow(out IntPtr hwnd);                          // IOleWindow
            void ContextSensitiveHelp(bool enter);
            void TranslateAccelerator(IntPtr a);
            void EnableModeless(bool a);
            void UIActivate(uint a);
            void Refresh();
            void CreateViewWindow(IntPtr a, IntPtr b, IntPtr c, IntPtr d, out IntPtr e);
            void DestroyViewWindow();
            void GetCurrentInfo(IntPtr a);
            void AddPropertySheetPages(uint a, IntPtr b, IntPtr c);
            void SaveViewState();
            void SelectItem(IntPtr a, uint b);
            void GetItemObject(uint uItem, ref Guid riid, [MarshalAs(UnmanagedType.IDispatch)] out object ppv);
        }

        /// <summary>
        /// Gehört die Windows-Oberfläche (mit normalen Rechten) einem anderen Benutzerkonto als Dock Pilot? Dann weder
        /// Neustart über sie noch „keine normalen Rechte“ annehmen.
        /// </summary>
        private static bool ShellIsOtherUser
        {
            get
            {
                if (!Autostart.IsElevated) return false;
                bool otherUser;
                ShellIsNormal(out otherUser);
                return otherUser;
            }
        }

        /// <summary>
        /// Läuft die Windows-Oberfläche (Explorer) mit normalen Rechten im eigenen Benutzerkonto? Das Token wird nur gelesen
        /// (TOKEN_QUERY: Erhöhung und Benutzer-SID), nicht kopiert oder verwendet. otherUser = true, wenn sie zu einem
        /// anderen Benutzerkonto gehört; eine nicht lesbare SID gilt ebenso als anderes Konto. Im Zweifel false.
        /// </summary>
        private static bool ShellIsNormal(out bool otherUser)
        {
            otherUser = false;
            IntPtr proc = IntPtr.Zero, token = IntPtr.Zero, buffer = IntPtr.Zero;
            try
            {
                IntPtr shell = GetShellWindow();
                if (shell == IntPtr.Zero) return false;
                uint pid;
                GetWindowThreadProcessId(shell, out pid);
                if (pid == 0) return false;
                proc = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
                if (proc == IntPtr.Zero) return false;
                if (!OpenProcessToken(proc, 0x0008, out token)) { token = IntPtr.Zero; return false; } // TOKEN_QUERY
                int elevated, len;
                // zuerst das Konto (ab 1.114): Benutzer-SID der Oberfläche (TokenUser) mit dem eigenen Konto vergleichen. Sonst
                // gälte die Oberfläche eines anderen Administrators in AlwaysElevated als „keine normalen Rechte“
                bool same = false;
                try
                {
                    GetTokenInformation(token, 1, IntPtr.Zero, 0, out len);
                    if (len > 0 && len < 4096)
                    {
                        buffer = Marshal.AllocHGlobal(len);
                        if (GetTokenInformation(token, 1, buffer, len, out len))
                        {
                            System.Security.Principal.SecurityIdentifier shellSid = new System.Security.Principal.SecurityIdentifier(Marshal.ReadIntPtr(buffer));
                            using (System.Security.Principal.WindowsIdentity me = System.Security.Principal.WindowsIdentity.GetCurrent())
                                same = me.User != null && shellSid.Equals(me.User);
                        }
                    }
                }
                catch { same = false; }
                if (!same) { otherUser = true; return false; }
                // dann die Rechte (TokenElevation)
                return GetTokenInformation(token, 20, out elevated, 4, out len) && elevated == 0;
            }
            catch { return false; }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                if (token != IntPtr.Zero) CloseHandle(token);
                if (proc != IntPtr.Zero) CloseHandle(proc);
            }
        }

        /// <summary>
        /// Läuft Dock Pilot mit Administratorrechten auf einem System ohne normale Rechte (Benutzerkontensteuerung aus
        /// oder eingebautes Konto „Administrator“, z. B. auf Windows Server)? Dann gibt es keinen Neustart mit normalen
        /// Rechten; das Update läuft mit Administratorrechten, aber immer über den geschützten Arbeitsordner unter
        /// %ProgramData% (Abweichung „ohne normale Rechte“). Nur bei eindeutig erkanntem Systemzustand:
        /// Benutzerkontensteuerung aus (EnableLUA = 0) oder eingebautes Konto „Administrator“ (RID 500) ohne Filter
        /// (FilterAdministratorToken = 0 oder nicht gesetzt, z. B. Windows Server). Ein fehlendes oder nicht lesbares
        /// Token der Oberfläche allein reicht nicht – dann bleibt es bei „bitte normal starten“. Liefert die Oberfläche
        /// ein normales Token, wird ohnehin neu gestartet; gehört sie einem anderen Konto, gilt das nicht als
        /// „keine normalen Rechte“.
        /// </summary>
        public static bool AlwaysElevated
        {
            get
            {
                if (!Autostart.IsElevated) return false;
                bool otherUser;
                if (ShellIsNormal(out otherUser)) return false;
                // Oberfläche eines anderen Kontos: es kann normale Rechte geben, nur nicht über diese Oberfläche
                if (otherUser) return false;
                return NoUnelevatedRights();
            }
        }

        /// <summary>Gibt es auf diesem System nachweislich keine normalen Rechte für das aktuelle Konto? Im Zweifel false.</summary>
        private static bool NoUnelevatedRights()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System"))
                {
                    if (key == null) return false;
                    object lua = key.GetValue("EnableLUA");
                    if (lua is int && (int)lua == 0) return true; // Benutzerkontensteuerung aus
                    if (!(lua is int)) return false;              // unklar
                    using (System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent())
                    {
                        System.Security.Principal.SecurityIdentifier sid = id.User;
                        // eingebautes Konto „Administrator“: Konto-SID (S-1-5-21-…) mit RID 500
                        bool builtin = sid != null && sid.IsAccountSid() && sid.Value.EndsWith("-500", StringComparison.Ordinal);
                        if (!builtin) return false;
                        object filter = key.GetValue("FilterAdministratorToken");
                        if (filter == null) return true;          // Standard: kein Filter
                        return filter is int && (int)filter == 0;
                    }
                }
            }
            catch { return false; }
        }


        /// <summary>
        /// „--aktualisieren“: auf das bestätigte Ende der alten Instanz (Prozess-ID plus Startzeit) warten, höchstens
        /// timeoutMs. true = beendet (kein Prozess mehr mit dieser ID, oder die ID gehört inzwischen einem Prozess mit
        /// anderer Startzeit); false = läuft noch, Angaben fehlen oder nicht prüfbar – dann nicht installieren.
        /// </summary>
        public static bool WaitForOldInstance(int pid, long startTime, int timeoutMs)
        {
            if (pid <= 0 || startTime <= 0) return false;
            DateTime until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true)
            {
                IntPtr h = OpenProcess(0x00101000, false, (uint)pid); // SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION
                if (h == IntPtr.Zero)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err == 87) return true; // ERROR_INVALID_PARAMETER: kein Prozess mit dieser ID mehr
                    // anderer Fehler (z. B. kein Zugriff): nur ein sicher fehlender Prozess gilt als beendet
                    try
                    {
                        bool found = false;
                        foreach (Process p in Process.GetProcesses())
                        {
                            if (p.Id == pid) found = true;
                            p.Dispose();
                        }
                        if (!found) return true;
                    }
                    catch { }
                    if (DateTime.UtcNow >= until) return false;
                    Thread.Sleep(250);
                    continue;
                }
                try
                {
                    long creation, exit, kernel, user;
                    if (!GetProcessTimes(h, out creation, out exit, out kernel, out user)) return false;
                    if (creation != startTime) return true; // ID neu vergeben: die alte Instanz ist beendet
                    int left = (int)Math.Max(0, (until - DateTime.UtcNow).TotalMilliseconds);
                    return WaitForSingleObject(h, (uint)left) == 0; // WAIT_OBJECT_0: beendet
                }
                finally { CloseHandle(h); }
            }
        }

        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returned);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returned);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern uint WaitForSingleObject(IntPtr handle, uint ms);

        /// <summary>Läuft die EXE im Projektordner (Erstellen.bat daneben)? Dort entsteht sie beim Bauen.</summary>
        private static bool InProjectFolder
        {
            get { return File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Erstellen.bat")); }
        }

        /// <summary>Schreibprobe mit Zufallsnamen, CreateNew und DeleteOnClose: berührt nie eine vorhandene Datei.</summary>
        private static bool CanWrite(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, ".schreibprobe-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch { return false; }
        }

        /// <summary>Diese Dateien übernimmt das Update aus dem ZIP – sonst nichts.</summary>
        // Anleitung deutsch und englisch (Manual.txt ab der zweisprachigen Version; fehlt sie im ZIP, bleibt alles wie bisher)
        private const string ExeName = "Dock Pilot.exe", ManualName = AppInfo.ManualGerman, ManualEnName = AppInfo.ManualEnglish;

        // Ergebnis bis 1.70: eine gemeinsame Datei (nur noch, wenn ein altes Skript die neue EXE startet oder eine
        // Wiederherstellung eine ältere EXE zurückbringt). Ab 1.71 je Installationsziel und Versuch eine eigene Datei;
        // die Versuchskennung (32 Hex-Zeichen) gibt der Neustart mit --nach-update weiter.
        private static string LogFor(string attemptId) { return Path.Combine(BaseFor(attemptId), "Update-" + TargetId + "-" + attemptId + ".log"); }
        // Startbestätigung für den Neustarthelfer (Prozess-ID des erhöhten Skripts oder „ABBRUCH“), Bereitschaft des
        // Helfers, Empfangsbestätigung und Freigabe für das erhöhte Skript – je Versuch
        private static string StartFileFor(string attemptId) { return Path.Combine(BaseFor(attemptId), TargetId + "-" + attemptId + ".start"); }
        private static string ReadyFileFor(string attemptId) { return Path.Combine(BaseFor(attemptId), TargetId + "-" + attemptId + ".bereit"); }
        private static string ReleaseFileFor(string attemptId) { return Path.Combine(BaseFor(attemptId), TargetId + "-" + attemptId + ".freigabe"); }
        private static string AckFileFor(string attemptId) { return Path.Combine(BaseFor(attemptId), TargetId + "-" + attemptId + ".empfangen"); }

        // --- Vorbereitung mit Administratorrechten (Befund P2 vom 22.12.2026, ab 1.110) ----------------------------
        // Läuft Dock Pilot selbst mit Administratorrechten (nur AlwaysElevated), schreibt es nichts in den Temp-Ordner: Er
        // kann umgeleitet sein. Paket, Manifest, Skript, Steuerdateien und Ergebnis liegen dann in einem eigenen Ordner je
        // Versuch direkt unter %ProgramData%, den nur Administratoren und SYSTEM öffnen können. Niemand mit weniger Rechten
        // kann ihn oder einen Ordner darüber austauschen, deshalb genügen darin gewöhnliche Pfade.
        // Der Name darf nicht mit „DockPilot-Update-“ beginnen: Solche Ordner räumt das Update-Skript auf.

        private static string PrepPrefix { get { return "DockPilot-Vorbereitung-" + TargetId + "-"; } }

        private static string PrepFolder(string attemptId)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), PrepPrefix + attemptId);
        }

        /// <summary>Ordner für Steuerdateien und Ergebnis eines Versuchs: normal der Temp-Ordner, erhöht der geschützte.</summary>
        private static string BaseFor(string attemptId) { return Autostart.IsElevated ? PrepFolder(attemptId) : Folder; }

        /// <summary>Geschützten Ordner dieses Versuchs anlegen, gleich mit den Rechten; ältere als ein Tag vorher entfernen.</summary>
        private static string CreatePrepFolder(string attemptId)
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            try
            {
                foreach (string old in Directory.GetDirectories(root, PrepPrefix + "*"))
                    if (Directory.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) DeletePrepFolder(old);
            }
            catch { }
            SecurityIdentifier admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            SecurityIdentifier system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            DirectorySecurity security = new DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            security.SetOwner(admins);
            foreach (SecurityIdentifier sid in new SecurityIdentifier[] { admins, system })
                security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            string dir = PrepFolder(attemptId);
            if (Directory.Exists(dir) || File.Exists(dir)) throw new IOException(dir);
            Directory.CreateDirectory(dir, security);
            if (!IsProtectedFolder(dir)) throw new IOException(dir);
            return dir;
        }

        /// <summary>Keine Verknüpfung und Besitzer Administratoren oder SYSTEM? (Unter %ProgramData% darf jeder Ordner anlegen.)</summary>
        private static bool IsProtectedFolder(string dir)
        {
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return false;
            SecurityIdentifier owner = (SecurityIdentifier)Directory.GetAccessControl(dir, AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
            return owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || owner.IsWellKnown(WellKnownSidType.LocalSystemSid);
        }

        private static void DeletePrepFolder(string dir)
        {
            try { if (Directory.Exists(dir) && IsProtectedFolder(dir)) Directory.Delete(dir, true); } catch { }
        }

        /// <summary>Startzeit dieser Instanz (UTC-Ticks): Die Skripte erkennen die alte Instanz an Prozess-ID und Startzeit.</summary>
        private static long ProcessStartTicks
        {
            get
            {
                // wie Get-OldStartTicks in den Skripten über GetProcessTimes (ab 1.99), als UTC-Ticks
                try
                {
                    long c, e, k, u;
                    if (GetProcessTimes(Process.GetCurrentProcess().Handle, out c, out e, out k, out u)) return DateTime.FromFileTimeUtc(c).Ticks;
                }
                catch { }
                try { return Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks; } catch { return 0; }
            }
        }

        /// <summary>Gültige Versuchskennung (32 Hex-Zeichen, klein)?</summary>
        public static bool IsAttemptId(string id)
        {
            if (id == null || id.Length != 32) return false;
            try { return Regex.IsMatch(id, "^[0-9a-f]{32}$", RegexOptions.None, RxTimeout); }
            catch (RegexMatchTimeoutException) { return false; }
        }

        /// <summary>
        /// Zeitlimit für Regex-Prüfungen fremder Daten (Manifest, Journal, Befehlszeile, Ausschlussmuster). Eine
        /// Zeitüberschreitung gilt als „nicht eindeutig prüfbar“ und führt zur Ablehnung.
        /// </summary>
        internal static readonly TimeSpan RxTimeout = TimeSpan.FromMilliseconds(250);

        /// <summary>
        /// ZIP herunterladen, Prüfsumme (aus dem signierten Manifest) kontrollieren und das Update-Skript starten (blockierend – im Hintergrund
        /// aufrufen). Das Skript wartet, bis Dock Pilot beendet ist, prüft Signatur und Prüfsumme erneut, ersetzt EXE und
        /// Anleitung atomar (mit Journal und Rücksicherung) und startet Dock Pilot neu. Die Einstellungen bleiben unberührt.
        /// Danach muss sich Dock Pilot beenden. Ohne Schreibrechte im Programmordner läuft das Skript mit Administratorrechten
        /// in einem geschützten Arbeitsordner; den Neustart übernimmt dann ein Helfer mit normalen Rechten.
        /// Vorlage: RDP Pilot 1.57 (Journalformat 2, Ergebnis je Versuch, Ablauf mit Rechteerhöhung), Neustarthelfer und Steuerdateien nach RDP Pilot 1.58.
        /// </summary>
        public static void Install(ReleaseInfo release) { Install(release, false); }

        /// <param name="tray">Einstellungsfenster war zu: nach dem Update nur im Infobereich starten (--nach-update … /tray).</param>
        public static void Install(ReleaseInfo release, bool tray)
        {
            // nur ein Update zur Zeit: von Hand und automatisch teilen sich diese Sperre; sie bleibt nach dem Start
            // des Skripts gesetzt, weil sich Dock Pilot danach beendet
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) throw new Exception(Running);
            bool started = false;
            try
            {
                InstallLocked(release, tray);
                started = true;
            }
            finally
            {
                if (!started)
                {
                    Interlocked.Exchange(ref _busy, 0);
                    Work.Open(); // Update gescheitert: Arbeit ist wieder erlaubt
                }
            }
        }

        /// <summary>Läuft gerade ein Update (in diesem Programm oder als Skript nach einem früheren Start)?</summary>
        public static bool Busy
        {
            get { return _busy != 0 || ScriptRunning(); }
        }

        private static int _busy;
        private static string Running { get { return L.T("Ein Update läuft bereits."); } }

        /// <summary>
        /// Name der Sperre, die Update- und Reparatur-Skript bis zum Ende des Dateiaustauschs bzw. der Rücksicherung
        /// halten: sitzungsübergreifend (Global\) und je Installationsziel. Dock Pilot hält sie selbst nur kurz zum Aufräumen.
        /// </summary>
        private static string LockName
        {
            get { return @"Global\DockPilot-Update-" + TargetId; }
        }

        /// <summary>Kennung des Installationsziels (24 Zeichen der SHA-256 des Programmordners) für Sperre und Arbeitsordner.</summary>
        private static string TargetId
        {
            get
            {
                string dir = Path.GetFullPath(AppInfo.ExeDirectory).TrimEnd('\\').ToUpperInvariant();
                using (SHA256 sha = SHA256.Create())
                    return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(dir))).Replace("-", "").Substring(0, 24);
            }
        }

        private static bool ScriptRunning()
        {
            try
            {
                Mutex m;
                if (!Mutex.TryOpenExisting(LockName, out m)) return false;
                m.Dispose();
                return true;
            }
            catch (UnauthorizedAccessException) { return true; } // vom Skript mit Administratorrechten oder aus einem anderen Konto angelegt
            catch { return false; }
        }

        private static void InstallLocked(ReleaseInfo release, bool tray)
        {
            if (release.Problem != null)
            {
                Exception unsigned = new Exception(release.Problem);
                unsigned.Data["Detail"] = release.ProblemDetail;
                throw unsigned;
            }
            if (string.IsNullOrEmpty(release.ZipUrl) || string.IsNullOrEmpty(release.Sha256) || release.Manifest == null) throw new Exception(NoZip);
            string blocker = InstallBlocker();
            if (blocker != null) throw new Exception(blocker);
            if (ScriptRunning()) throw new Exception(Running);
            PrepareTls();
            if (!Autostart.IsElevated) Directory.CreateDirectory(Folder); // erhöht nie in den Temp-Ordner schreiben
            // Aufräumen nur unter der Sperre des Installationsziels; ist sie belegt, läuft gerade ein Update
            if (!WithTargetLock(CleanupLocked)) throw new Exception(Running);
            if (PendingRestore() != null) throw new Exception(PendingText);
            // eigener Arbeitsordner je Versuch; der Name beginnt mit der Zielkennung, damit die Sperrprüfung nur Ordner
            // dieses Installationsziels betrachtet
            string attemptId = Guid.NewGuid().ToString("N");
            // (erhöht: Unterordner des geschützten Ordners, weil der Neustarthelfer ihn am Ende löscht, das Ergebnis aber bleibt)
            string attempt = Autostart.IsElevated ? Path.Combine(CreatePrepFolder(attemptId), "Paket") : Path.Combine(Folder, TargetId + "-" + attemptId);
            Directory.CreateDirectory(attempt);
            string zip = Path.Combine(attempt, AssetName(release.Version));
            // Download begrenzen: höchstens die von GitHub genannte Größe, in jedem Fall höchstens 64 MB
            long limit = MaxZip;
            if (release.ZipSize > 0)
            {
                if (release.ZipSize > MaxZip) throw new Exception(L.T("Das Update ist ungewöhnlich groß und wird nicht geladen."));
                limit = release.ZipSize;
            }
            DownloadLimited(release.ZipUrl, zip, limit);
            if (release.ZipSize > 0 && new FileInfo(zip).Length != release.ZipSize)
            {
                try { File.Delete(zip); } catch { }
                throw new Exception(L.T("Download unvollständig."));
            }
            string hash = Sha256Of(zip);
            if (!string.Equals(hash, release.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(zip); } catch { }
                Exception bad = new Exception(L.T("Download beschädigt."));
                bad.Data["Detail"] = "Die Prüfsumme (SHA-256) der heruntergeladenen Datei stimmt nicht mit dem signierten Manifest überein.\n" +
                                     "Erwartet: " + release.Sha256 + "\nErhalten: " + hash;
                throw bad;
            }
            // Ab hier wird Dock Pilot gleich beendet: keine neue Arbeit mehr beginnen (Work) und laufende abwarten,
            // bevor das Update-Skript startet (höchstens 2 Minuten; sonst Abbruch ohne Änderung, Sperre wieder offen)
            if (!Work.Close(120000))
            {
                Exception busy = new Exception(L.T("Dock Pilot ist gerade beschäftigt. Bitte das Update später noch einmal starten."));
                busy.Data[PostponedKey] = true; // für InstallSilently: nur verschoben, nicht gescheitert
                throw busy;
            }
            string logFile = LogFor(attemptId);
            string exe = Application.ExecutablePath;
            // Ohne normale Rechte (AlwaysElevated) läuft Dock Pilot schon erhöht: dann immer der geschützte Weg, auch wenn
            // die Schreibprobe gelingt (sonst liefe das Skript erhöht mit Arbeitsordner im Temp-Ordner)
            bool elevated = Autostart.IsElevated || !CanWrite(Path.GetDirectoryName(exe));
            // Erhöht: eigener, nicht vorhersagbarer Arbeitsordner direkt unter ProgramData, den das Skript nur für
            // Administratoren beschreibbar anlegt. Sonst reicht der Arbeitsordner im Temp-Ordner des Benutzers.
            string work = elevated
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DockPilot-Update-" + TargetId + "-" + Guid.NewGuid().ToString("N"))
                : attempt;
            int pid = Process.GetCurrentProcess().Id;
            // Manifest neben das ZIP legen: Das Skript prüft die Signatur selbst und nimmt die Prüfsumme nur daraus
            string manifestFile = Path.Combine(attempt, ManifestName(release.Version));
            File.WriteAllBytes(manifestFile, release.Manifest);
            StringBuilder vars = new StringBuilder();
            vars.Append("$ProcessId = ").Append(pid).Append("\n");
            Var(vars, "Zip", zip);
            vars.Append("$ZipSize = ").Append(new FileInfo(zip).Length).Append("\n");
            Var(vars, "Manifest", manifestFile);
            Var(vars, "Exe", exe);
            Var(vars, "Version", release.Version);
            Var(vars, "Sha256", release.Sha256.ToUpperInvariant());
            Var(vars, "AssetName", AssetName(release.Version));
            Var(vars, "MainKey", MainKey);
            Var(vars, "ReserveKey", ReserveKey);
            Var(vars, "LockName", LockName);
            Var(vars, "TargetId", TargetId);
            Var(vars, "TempRoot", Folder);
            Var(vars, "Log", logFile);
            vars.Append("$LegacyFallback = $false\n");
            Var(vars, "AttemptId", attemptId);
            StartTexts(vars);
            Var(vars, "ReleaseId", attemptId);
            Var(vars, "ReleaseFile", elevated ? ReleaseFileFor(attemptId) : "");
            vars.Append("$ProcessStart = ").Append(ProcessStartTicks).Append("\n");
            Var(vars, "Work", work);
            Var(vars, "ExeName", ExeName);
            Var(vars, "ManualName", ManualName);
            Var(vars, "ManualEnName", ManualEnName);
            vars.Append("$Elevated = $").Append(elevated ? "true" : "false").Append("\n");
            vars.Append("$Tray = $").Append(tray ? "true" : "false").Append("\n");
            // Skript als Datei im Arbeitsordner, auf der Befehlszeile nur Lader, Werte und SHA-256 des Skripts:
            // Der Lader liest die Datei einmal in den Speicher, prüft die Prüfsumme und führt genau diese Bytes aus.
            byte[] body = new UTF8Encoding(false).GetBytes(Compact(InstallScript));
            string scriptFile = Path.Combine(attempt, "Update-Skript.txt");
            File.WriteAllBytes(scriptFile, body);
            string scriptHash;
            using (SHA256 sha = SHA256.Create()) scriptHash = BitConverter.ToString(sha.ComputeHash(body)).Replace("-", "");
            Var(vars, "ScriptFile", scriptFile);
            Var(vars, "ScriptHash", scriptHash);
            ProcessStartInfo start = PowerShell(vars + InstallLoader);
            if (!elevated)
            {
                Process.Start(start);
                return;
            }
            // Programmordner ohne Schreibrechte (z. B. unter Programme): Skript mit Administratorrechten starten.
            // Zuerst den Neustarthelfer (normale Rechte) – scheitert sein Start, wird nichts Erhöhtes gestartet.
            StartElevated(start, pid, attempt, exe, work, attemptId, L.T("Update"), logFile, tray);
        }

        /// <summary>
        /// Ablauf mit Administratorrechten: 1. Neustarthelfer (normale Rechte) starten und auf seine Bereitschaft warten,
        /// 2. erhöhtes Skript starten, 3. dessen Prozess-ID als Startbestätigung für den Helfer schreiben, 4. auf die
        /// Empfangsbestätigung des Helfers warten (bis dahin bleibt der eigene Handle auf den Prozess offen), 5. Freigabe
        /// für genau diesen Versuch schreiben. Das erhöhte Skript ändert erst nach dem Programmende und nur mit Freigabe
        /// etwas; scheitert ein Schritt, fehlt die Freigabe und es bricht ohne Änderung ab.
        /// </summary>
        private static void StartElevated(ProcessStartInfo start, int pid, string attempt, string exe, string work, string attemptId,
                                          string what, string helperLog, bool tray)
        {
            string startFile = StartFileFor(attemptId), readyFile = ReadyFileFor(attemptId);
            string releaseFile = ReleaseFileFor(attemptId), ackFile = AckFileFor(attemptId);
            foreach (string f in new string[] { startFile, readyFile, releaseFile, ackFile }) try { File.Delete(f); } catch { }
            string failed = L.F("{0} nicht gestartet: Der Neustart konnte nicht vorbereitet werden. Es wurde nichts verändert.", what);
            Process helper = StartRestartHelper(pid, attempt, exe, work, attemptId, startFile, readyFile, ackFile, helperLog, tray);
            DateTime until = DateTime.UtcNow.AddSeconds(20);
            while (!File.Exists(readyFile))
            {
                bool exited = true;
                try { exited = helper == null || helper.HasExited; } catch { }
                if (exited || DateTime.UtcNow > until)
                {
                    try { if (!exited) helper.Kill(); } catch { }
                    throw new Exception(failed);
                }
                Thread.Sleep(100);
            }
            start.Verb = "runas";
            Process elevatedProcess;
            try { elevatedProcess = Process.Start(start); }
            catch (System.ComponentModel.Win32Exception ex)
            {
                WriteStartFile(startFile, "ABBRUCH");
                if (ex.NativeErrorCode != 1223) throw;
                Exception declined = new Exception(L.F("{0} abgebrochen (Administratorrechte nicht erteilt).", what));
                declined.Data[AdminDeclinedKey] = true; // für InstallSilently
                throw declined;
            }
            catch { WriteStartFile(startFile, "ABBRUCH"); throw; }
            int id = 0;
            try { if (elevatedProcess != null) id = elevatedProcess.Id; } catch { }
            if (id <= 0 || !WriteStartFile(startFile, id.ToString(CultureInfo.InvariantCulture)))
            {
                WriteStartFile(startFile, "ABBRUCH");
                throw new Exception(failed);
            }
            // Zweite Bestätigung: Der Helfer hat die Prozess-ID empfangen und hält einen Handle darauf. Bis dahin bleibt
            // der Handle in elevatedProcess offen, die Prozess-ID kann also nicht neu vergeben werden.
            until = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                string ack = null;
                try { if (File.Exists(ackFile)) ack = ReadSmall(ackFile); } catch { }
                if (ack == id.ToString(CultureInfo.InvariantCulture)) break;
                bool exited = true;
                try { exited = helper.HasExited; } catch { }
                if (exited || DateTime.UtcNow > until) throw new Exception(failed); // ohne Freigabe: das Skript bricht ohne Änderung ab
                Thread.Sleep(100);
            }
            bool helperGone = true;
            try { helperGone = helper.HasExited; } catch { }
            if (helperGone) throw new Exception(failed);
            // Freigabe zuletzt: fehlt sie, bricht das erhöhte Skript nach dem Programmende ohne Änderung ab
            if (!WriteStartFile(releaseFile, attemptId)) throw new Exception(failed);
            GC.KeepAlive(elevatedProcess);
        }

        private static bool WriteStartFile(string file, string text)
        {
            string tmp = null;
            bool own = false;
            try
            {
                // zufälliger Name mit CreateNew, schließen, dann umbenennen („Eigene Dateien speichern“, Ausnahme Startdatei:
                // der Neustarthelfer liest sie, sobald sie erscheint). Mit Administratorrechten liegt sie im geschützten Ordner (BaseFor).
                tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                byte[] data = new UTF8Encoding(false).GetBytes(text);
                using (FileStream fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    own = true;
                    fs.Write(data, 0, data.Length);
                    fs.Flush(true);
                }
                if (File.Exists(file)) File.Replace(tmp, file, null);
                else File.Move(tmp, file);
                return true;
            }
            catch
            {
                if (own) try { File.Delete(tmp); } catch { }
                return false;
            }
        }

        private static Process StartRestartHelper(int pid, string attempt, string exe, string work, string attemptId,
                                                  string startFile, string readyFile, string ackFile, string log, bool tray)
        {
            StringBuilder r = new StringBuilder();
            r.Append("$ProcessId = ").Append(pid).Append("\n");
            r.Append("$ProcessStart = ").Append(ProcessStartTicks).Append("\n");
            Var(r, "Attempt", attempt);
            Var(r, "Exe", exe);
            Var(r, "Log", log);
            Var(r, "Work", work);
            // Wiederherstellung (attempt leer): die wiederhergestellte EXE kann älter sein; Start-Program prüft ihre Version
            Var(r, "AttemptId", attemptId);
            r.Append("$LegacyFallback = $").Append(string.IsNullOrEmpty(attempt) ? "true" : "false").Append("\n");
            Var(r, "StartFile", startFile);
            Var(r, "ReadyFile", readyFile);
            Var(r, "AckFile", ackFile);
            r.Append("$Tray = $").Append(tray ? "true" : "false").Append("\n");
            // erhöht: Add-Type übersetzt über Dateien im Temp-Ordner, dafür den geschützten Ordner nehmen
            StartTexts(r);
            Var(r, "SafeTemp", Autostart.IsElevated ? BaseFor(attemptId) : "");
            return Process.Start(PowerShell(r + RestartScript));
        }

        // --- Nicht abgeschlossenes Update (Globale Richtlinien, Selbst-Update › Offene Wiederherstellung) ----------

        /// <summary>Merker im Arbeitsordner: Rücksicherung unvollständig (Format 2: „Journalformat 2“ und der Alt-Ordner).</summary>
        private const string PendingMarker = "Wiederherstellung-offen";

        /// <summary>Kurzmeldung für Anwender: Ein Update wurde nicht abgeschlossen (Technisches steht im Fehlerprotokoll).</summary>
        private static string PendingText { get { return L.T("Das letzte Update wurde nicht abgeschlossen."); } }

        /// <summary>
        /// Arbeitsordner eines nicht abgeschlossenen Updates für dieses Installationsziel (null = keiner). Nur lesend:
        /// Aufgeräumt wird ausschließlich in CleanupLocked unter der Sperre des Installationsziels.
        /// </summary>
        private static string PendingRestore()
        {
            try { foreach (string dir in PendingDirs()) return dir; }
            catch { }
            return null;
        }

        /// <summary>Arbeitsordner mit Merker „Wiederherstellung-offen“ für dieses Ziel (Temp-Ordner und ProgramData).</summary>
        private static List<string> PendingDirs()
        {
            List<string> dirs = new List<string>();
            if (Directory.Exists(Folder)) dirs.AddRange(Directory.GetDirectories(Folder, TargetId + "-*"));
            string data = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            dirs.AddRange(Directory.GetDirectories(data, "DockPilot-Update-" + TargetId + "-*"));
            return dirs.FindAll(d => File.Exists(Path.Combine(d, PendingMarker)));
        }

        /// <summary>
        /// Sperre des Installationsziels kurz selbst halten (dieselbe Mutex wie Update- und Reparatur-Skript), damit
        /// Aufräumen und Prüfen nie gleichzeitig mit einem laufenden Update oder einer Wiederherstellung geschehen.
        /// false = gerade gesperrt (ein Skript läuft) – dann nichts tun.
        /// </summary>
        private static bool WithTargetLock(Action action)
        {
            Mutex m;
            try { m = new Mutex(false, LockName); }
            catch (UnauthorizedAccessException) { return false; } // von einem Skript mit Administratorrechten gehalten
            using (m)
            {
                bool have;
                try { have = m.WaitOne(0); }
                catch (AbandonedMutexException) { have = true; }
                if (!have) return false;
                try { action(); }
                finally { m.ReleaseMutex(); }
                return true;
            }
        }

        /// <summary>
        /// Unter der Sperre: Temp-Arbeitsordner, bei denen laut Journal nichts zurückzusetzen ist, still entfernen, und
        /// abgebrochene Versuche (älter als ein Tag) aufräumen. Unter ProgramData wird nie still aufgeräumt: Dock Pilot
        /// aktualisiert nie mit Adminrechten (InstallBlocker greift vorher), offene Ordner dort werden per Rückfrage
        /// wiederhergestellt.
        /// </summary>
        public static void QuietCleanup()
        {
            try { WithTargetLock(CleanupLocked); } catch { }
        }

        private static void CleanupLocked()
        {
            // automatisches Löschen im Temp-Ordner nie mit Administratorrechten und nur auf lokalen Pfaden ohne Umleitung
            // (kein Netzwerk, kein subst, keine Verknüpfung oder Junction im Pfad)
            if (Autostart.IsElevated) return;
            if (!Directory.Exists(Folder) || !SafeIo.IsLocalUnredirected(Folder)) return;
            foreach (string dir in PendingDirs())
            {
                if (!dir.StartsWith(Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                if (!SafeIo.IsLocalUnredirected(dir)) continue;
                if (!NothingToRestore(dir)) continue;
                try
                {
                    Directory.Delete(dir, true);
                    Log.Write("Update", "Nicht abgeschlossenes Update aufgeräumt, es war nichts zurückzusetzen: " + dir);
                }
                catch { }
            }
            CleanOldAttempts();
        }

        /// <summary>„Vorher“-Eintrag im Wiederherstellungsjournal.</summary>
        private sealed class JournalEntry { public string N, Kind, Dst, Hash, Tmp; }

        // Formate des Wiederherstellungsjournals – alle werden ausdrücklich unterschieden, alles andere gilt als
        // unbekannt (Ordner und Sicherungen bleiben erhalten):
        // - Format 2 (ab 1.71): Merker „Journalformat 2“ + Alt-Ordner; Journal mit Formatzeile, „Geplant 1..n“, „Bereit“,
        //   Sicherungen mit SHA-256, „Ersetzt k“ direkt nach „Vorher k“ (Pflicht). Journal entsteht vor dem Merker.
        // - Vorstufe (Stand WindowGrid 1.67, in Dock Pilot nie veröffentlicht): Merker nur Alt-Ordner; Journal mit „Bereit“
        //   (ohne Formatzeile und Plan), Sicherungen mit SHA-256, „Ersetzt“ kann fehlen.
        // - Format 1.69/1.70: Merker nur Alt-Ordner; Journal ohne „Bereit“, Sicherungen ohne Prüfsumme, „Ersetzt“ kann
        //   fehlen. Der Merker entstand vor dem Journal.
        // Fehlt bei einem Merker im alten Aufbau das Journal, ist der Stand ungeklärt.
        private const string JournalFormat = "Journalformat 2";
        private enum MarkerKind { Unknown, Legacy, Format2 }

        /// <summary>Merker lesen: Format 2 = „Journalformat 2“ + Alt-Ordner; alter Aufbau = nur der Alt-Ordner; sonst Unknown.</summary>
        private static MarkerKind ReadMarker(string dir)
        {
            try
            {
                string marker = Path.Combine(dir, PendingMarker);
                // ein Öffnen, Grenze beim Lesen durchgesetzt
                string[] raw = SafeIo.ReadLines(marker, 4096);
                if (raw == null) return MarkerKind.Unknown;
                List<string> lines = new List<string>();
                foreach (string l in raw)
                {
                    string t = l.Trim().TrimStart('\uFEFF');
                    if (t.Length > 0) lines.Add(t);
                }
                string alt = Path.Combine(dir, "Alt");
                if (lines.Count == 2 && lines[0] == JournalFormat && string.Equals(lines[1], alt, StringComparison.OrdinalIgnoreCase)) return MarkerKind.Format2;
                if (lines.Count == 1 && string.Equals(lines[0], alt, StringComparison.OrdinalIgnoreCase)) return MarkerKind.Legacy;
            }
            catch { }
            return MarkerKind.Unknown;
        }

        /// <summary>
        /// Journal streng prüfen – dieselben Regeln wie im Reparatur-Skript. false = Stand ungeklärt (nichts aufräumen,
        /// Wiederherstellung endet mit OFFEN). Bei true enthält entries alle „Vorher“-Einträge in Reihenfolge.
        /// </summary>
        private static bool ReadJournal(string dir, out List<JournalEntry> entries)
        {
            // Zeitüberschreitung beim Regex-Abgleich: nicht eindeutig prüfbar = Stand ungeklärt
            try { return ReadJournalCore(dir, out entries); }
            catch (RegexMatchTimeoutException) { entries = null; return false; }
        }

        private static bool ReadJournalCore(string dir, out List<JournalEntry> entries)
        {
            entries = null;
            string exe = Application.ExecutablePath;
            string manual = Path.Combine(Path.GetDirectoryName(exe), ManualName);
            string manualEn = Path.Combine(Path.GetDirectoryName(exe), ManualEnName);
            Func<string, bool> allowed = d => string.Equals(d, exe, StringComparison.OrdinalIgnoreCase) || string.Equals(d, manual, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d, manualEn, StringComparison.OrdinalIgnoreCase);
            MarkerKind kind = ReadMarker(dir);
            if (kind == MarkerKind.Unknown) return false;
            string journal = Path.Combine(dir, "Wiederherstellung.txt");
            if (!File.Exists(journal)) return false;
            string[] lines = SafeIo.ReadLines(journal, 64 * 1024); // ein Öffnen, Grenze beim Lesen durchgesetzt
            if (lines == null || lines.Length < 2 || !lines[0].StartsWith("Dock Pilot ", StringComparison.Ordinal) ||
                !lines[0].EndsWith(" - Wiederherstellungsjournal", StringComparison.Ordinal)) return false;
            bool format2 = kind == MarkerKind.Format2;
            bool formatReady = !format2 && Array.IndexOf(lines, "Bereit") >= 0;
            bool withHash = format2 || formatReady;
            List<string> planned = new List<string>();
            List<JournalEntry> list = new List<JournalEntry>();
            int i = 1;
            if (format2)
            {
                if (lines[1] != JournalFormat) return false;
                i = 2;
            }
            // Erklärtext bis zur ersten Zeile mit Schlüsselwort
            string first = format2 ? "Geplant " : formatReady ? "Bereit" : "Vorher ";
            while (i < lines.Length && !lines[i].StartsWith(first, StringComparison.Ordinal))
            {
                if (IsJournalKeyword(lines[i])) return false;
                i++;
            }
            if (format2)
            {
                for (; i < lines.Length && lines[i].StartsWith("Geplant ", StringComparison.Ordinal); i++)
                {
                    if (lines[i].Length > 4096) return false;
                    Match g = Regex.Match(lines[i], @"^Geplant (\d+): Ziel: (.+)$", RegexOptions.None, RxTimeout);
                    if (!g.Success || g.Groups[1].Value != (planned.Count + 1).ToString(CultureInfo.InvariantCulture) || !allowed(g.Groups[2].Value)) return false;
                    string p = g.Groups[2].Value;
                    if (planned.Exists(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase))) return false;
                    planned.Add(p);
                }
                if (planned.Count == 0) return false;
            }
            if (withHash)
            {
                if (i >= lines.Length || lines[i] != "Bereit") return false;
                i++;
            }
            bool replacedLast = true;
            for (; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length > 4096) return false; // so lang wird keine gültige Zeile
                Match e = Regex.Match(line, @"^Ersetzt (\d+)$", RegexOptions.None, RxTimeout);
                if (e.Success)
                {
                    if (list.Count == 0 || replacedLast || e.Groups[1].Value != list[list.Count - 1].N) return false;
                    replacedLast = true;
                    continue;
                }
                Match m = withHash
                    ? Regex.Match(line, @"^Vorher (\d+): (Sicherung|Neu) \| Ziel: (.+?)(?: \| Sicherungsdatei: .+? \| SHA256: ([0-9A-F]{64}))? \| Hilfsdatei: (.+)$", RegexOptions.None, RxTimeout)
                    : Regex.Match(line, @"^Vorher (\d+): (Sicherung|Neu) \| Ziel: (.+?)()(?: \| Sicherungsdatei: .+?)? \| Hilfsdatei: (.+)$", RegexOptions.None, RxTimeout);
                if (!m.Success) return false;
                JournalEntry entry = new JournalEntry();
                entry.N = m.Groups[1].Value; entry.Kind = m.Groups[2].Value; entry.Dst = m.Groups[3].Value;
                entry.Hash = m.Groups[4].Value; entry.Tmp = m.Groups[5].Value;
                // fortlaufend ab 1; nur im Format 2 muss die vorige Datei bestätigt sein („Ersetzt“ wird dort mit Abbruch
                // bei Fehler geschrieben, eine fehlende Zeile bedeutet also ein beschädigtes Journal)
                if (entry.N != (list.Count + 1).ToString(CultureInfo.InvariantCulture) || (format2 && list.Count > 0 && !replacedLast) || !allowed(entry.Dst)) return false;
                if (withHash)
                {
                    if (entry.Kind == "Sicherung" && entry.Hash.Length == 0) return false;
                    if (entry.Kind == "Neu" && line.Contains(" | Sicherungsdatei: ")) return false;
                }
                if (format2 && (list.Count >= planned.Count || !string.Equals(planned[list.Count], entry.Dst, StringComparison.OrdinalIgnoreCase))) return false;
                // je Ziel höchstens eine „Vorher“-Zeile; ein doppeltes Ziel macht das Journal widersprüchlich
                if (list.Exists(x => string.Equals(x.Dst, entry.Dst, StringComparison.OrdinalIgnoreCase))) return false;
                list.Add(entry);
                replacedLast = false;
            }
            entries = list;
            return true;
        }

        private static bool IsJournalKeyword(string line)
        {
            return line == "Bereit" || line == JournalFormat || line.StartsWith("Geplant ", StringComparison.Ordinal) ||
                   line.StartsWith("Vorher ", StringComparison.Ordinal) || line.StartsWith("Ersetzt ", StringComparison.Ordinal);
        }

        /// <summary>
        /// true, wenn das Journal die strenge Prüfung besteht und jede eingetragene Datei noch der Sicherung entspricht
        /// bzw. bei „Neu“ nicht vorhanden ist (das Update hat dann nichts verändert). Übrig gebliebene Hilfsdateien werden
        /// erst danach entfernt. Im Zweifel bleibt der Arbeitsordner erhalten.
        /// </summary>
        private static bool NothingToRestore(string dir)
        {
            try
            {
                string target = Path.GetDirectoryName(Application.ExecutablePath);
                List<JournalEntry> entries;
                if (!ReadJournal(dir, out entries)) return false;
                foreach (JournalEntry e in entries)
                {
                    if (e.Kind == "Sicherung")
                    {
                        string bak = Path.Combine(Path.Combine(dir, "Alt"), e.N);
                        // Stromausfall zwischen Kopie und Umbenennen: .teil nur mit Prüfsumme aus dem Journal (unten verglichen)
                        if (!File.Exists(bak) && e.Hash.Length > 0 && File.Exists(bak + ".teil")) bak += ".teil";
                        if (!File.Exists(bak) || !File.Exists(e.Dst)) return false;
                        string hash = Sha256Of(bak);
                        if ((e.Hash.Length > 0 && hash != e.Hash) || hash != Sha256Of(e.Dst)) return false;
                    }
                    else if (File.Exists(e.Dst)) return false;
                }
                foreach (JournalEntry e in entries)
                    // Hilfsdatei nur im Programmordner und mit dem erwarteten Namen entfernen
                    if (string.Equals(Path.GetDirectoryName(e.Tmp), target, StringComparison.OrdinalIgnoreCase) &&
                        Path.GetFileName(e.Tmp).StartsWith("." + Path.GetFileName(e.Dst) + ".update-", StringComparison.OrdinalIgnoreCase))
                        try { if (File.Exists(e.Tmp)) File.Delete(e.Tmp); } catch { }
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Nicht abgeschlossenes Update: nachfragen und die vorherige Version wiederherstellen (Dock Pilot wird dazu
        /// beendet und danach neu gestartet). true = Wiederherstellung läuft, Dock Pilot soll sich beenden.
        /// </summary>
        public static bool OfferRepair(IWin32Window owner, bool tray)
        {
            // im Projektordner (Erstellen.bat neben der EXE) wird nie etwas zurückgesetzt, wie beim Update
            if (InProjectFolder) return false;
            // nie aus einer Instanz mit Administratorrechten (sonst liefe die Reparatur mit geerbten Rechten) – außer auf
            // Systemen ohne normale Rechte; dort nur geschützte Arbeitsordner unter ProgramData (Repair prüft das)
            if (Autostart.IsElevated && !AlwaysElevated)
            {
                MessageBox.Show(owner, L.T("Dock Pilot läuft gerade mit Administratorrechten. Bitte Dock Pilot normal starten und dann aktualisieren."),
                    "Update", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            // erst unter der Sperre aufräumen, was nichts verändert hat; ist sie belegt, läuft gerade ein Update
            if (!WithTargetLock(CleanupLocked))
            {
                MessageBox.Show(owner, Running, "Update", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            string dir = PendingRestore();
            if (dir == null) return false;
            Log.Write("Update", "Nicht abgeschlossenes Update gefunden: " + dir);
            if (ElevatedWithoutHash(dir))
            {
                Log.Write("Update", "Wiederherstellung mit Administratorrechten abgelehnt: Sicherungen ohne Prüfsumme (Format 1.69/1.70).");
                if (MessageBox.Show(owner, WithoutHashText + L.T("\n\nDownload-Seite jetzt öffnen?"),
                    "Update", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    Shell.OpenPath(ReleasesPage, false);
                return false;
            }
            if (MessageBox.Show(owner,
                PendingText + "\n\n" + L.T("Dock Pilot stellt jetzt die vorherige Version wieder her und startet danach neu.\n\nJetzt wiederherstellen?"),
                "Update", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return false;
            try { Repair(dir, tray); return true; }
            catch (Exception ex)
            {
                Log.Write("Update", "Wiederherstellung nicht gestartet: " + ex.Message);
                MessageBox.Show(owner, ex.Message, "Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        /// <summary>
        /// Wiederherstellung mit Administratorrechten (Arbeitsordner unter %ProgramData%) nur mit Prüfsumme je Sicherung
        /// aus dem Journal. Sicherungen im Format 1.69/1.70 haben keine: dann nicht mit Administratorrechten zurücksetzen,
        /// sondern das signierte Paket neu installieren lassen (das Reparatur-Skript prüft das noch einmal selbst).
        /// </summary>
        private static bool ElevatedWithoutHash(string dir)
        {
            string data = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (!string.Equals(Path.GetDirectoryName(dir), data, StringComparison.OrdinalIgnoreCase)) return false;
            List<JournalEntry> entries;
            try { if (!ReadJournal(dir, out entries)) return false; } catch { return false; }
            foreach (JournalEntry e in entries)
                if (e.Kind == "Sicherung" && e.Hash.Length == 0) return true;
            return false;
        }

        private static string WithoutHashText { get { return L.T("Das nicht abgeschlossene Update stammt aus einer älteren Version, deren Sicherungen keine Prüfsumme haben. Mit Administratorrechten wird daraus nichts zurückgesetzt.\n\nBitte Dock Pilot neu herunterladen (signiertes Paket von GitHub) und die Programmdatei ersetzen."); } }

        /// <summary>Kleine Steuerdatei aus dem Temp-Ordner lesen: einmal öffnen, höchstens 257 Bytes, mehr = ungültig (null).</summary>
        private static string ReadSmall(string file)
        {
            using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] buf = new byte[257];
                int n = 0, k;
                while (n < buf.Length && (k = fs.Read(buf, n, buf.Length - n)) > 0) n += k;
                if (n > 256) return null;
                return Encoding.UTF8.GetString(buf, 0, n).Trim().TrimStart('\uFEFF');
            }
        }

        private static void Repair(string dir, bool tray)
        {
            if (InProjectFolder) throw new Exception(L.T("Im Projektordner wird nichts zurückgesetzt."));
            string data = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            bool protectedDir = string.Equals(Path.GetDirectoryName(dir), data, StringComparison.OrdinalIgnoreCase);
            if (Autostart.IsElevated && !(AlwaysElevated && protectedDir))
                throw new Exception(AlwaysElevated
                    ? L.T("Die vorherige Version lässt sich nicht automatisch wiederherstellen. Bitte Dock Pilot neu herunterladen.")
                    : L.T("Dock Pilot läuft gerade mit Administratorrechten."));
            string exe = Application.ExecutablePath;
            bool writable = CanWrite(Path.GetDirectoryName(exe));
            // Sicherungen aus dem Temp-Ordner nie mit Administratorrechten zurückkopieren (jedes Programm des Benutzers
            // könnte sie verändert haben); dort hat das Update ohne Adminrechte gearbeitet, also reichen sie auch jetzt.
            if (!protectedDir && !writable)
                throw new Exception(L.T("Die vorherige Version lässt sich nicht automatisch wiederherstellen. Bitte Dock Pilot neu herunterladen."));
            bool elevated = protectedDir;
            if (elevated && ElevatedWithoutHash(dir)) throw new Exception(WithoutHashText);
            string attemptId = Guid.NewGuid().ToString("N");
            int pid = Process.GetCurrentProcess().Id;
            StringBuilder vars = new StringBuilder();
            vars.Append("$ProcessId = ").Append(pid).Append("\n");
            // Die wiederhergestellte EXE kann älter als 1.71 sein: Start-Program prüft ihre Version. Ab 1.71 mit Kennung
            // und eigener Ergebnisdatei, sonst ohne Kennung; das Ergebnis zeigt dann das Skript selbst an (die gemeinsame
            // Update.log wird nicht mehr beschrieben)
            Var(vars, "AttemptId", attemptId);
            StartTexts(vars);
            vars.Append("$LegacyFallback = $true\n");
            Var(vars, "ReleaseId", attemptId);
            Var(vars, "ReleaseFile", elevated ? ReleaseFileFor(attemptId) : "");
            vars.Append("$ProcessStart = ").Append(ProcessStartTicks).Append("\n");
            Var(vars, "Work", dir);
            Var(vars, "Exe", exe);
            Var(vars, "ManualName", ManualName);
            Var(vars, "ManualEnName", ManualEnName);
            Var(vars, "LockName", LockName);
            Var(vars, "TargetId", TargetId);
            Var(vars, "Log", LogFor(attemptId));
            vars.Append("$Elevated = $").Append(elevated ? "true" : "false").Append("\n");
            vars.Append("$Tray = $").Append(tray ? "true" : "false").Append("\n");
            // Reparatur-Skript als Datei im Temp-Ordner, auf der Befehlszeile nur Lader, Werte und SHA-256 (wie beim
            // Update): Ein Austausch der Datei bleibt wirkungslos, und die Befehlszeile bleibt auch bei langen Pfaden kurz.
            // Mit Administratorrechten im geschützten Ordner statt im Temp-Ordner (Befund P2, ab 1.110).
            if (Autostart.IsElevated) CreatePrepFolder(attemptId); else Directory.CreateDirectory(Folder);
            byte[] body = new UTF8Encoding(false).GetBytes(Compact(RepairScript));
            string scriptFile = Path.Combine(BaseFor(attemptId), "Reparatur-Skript-" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllBytes(scriptFile, body);
            string scriptHash;
            using (SHA256 sha = SHA256.Create()) scriptHash = BitConverter.ToString(sha.ComputeHash(body)).Replace("-", "");
            Var(vars, "ScriptFile", scriptFile);
            Var(vars, "ScriptHash", scriptHash);
            ProcessStartInfo start = PowerShell(vars + RepairLoader);
            if (!elevated)
            {
                Process.Start(start);
                return;
            }
            // Neustart mit normalen Rechten über den Neustarthelfer (liest das Ergebnis aus dem geschützten Ordner)
            StartElevated(start, pid, "", exe, dir, attemptId, L.T("Wiederherstellung"), LogFor(attemptId), tray);
        }

        /// <summary>
        /// Arbeitsordner abgebrochener Versuche (älter als ein Tag) im Temp-Ordner entfernen; Ordner mit offener
        /// Wiederherstellung nie. Dazu Reparatur-Skripte, Start- und Freigabedateien und nicht abgeholte Ergebnisse
        /// dieses Ziels nach einem Tag.
        /// </summary>
        private static void CleanOldAttempts()
        {
            // wie CleanupLocked: nie mit Administratorrechten, nur lokal und ohne Umleitung (Ordner und jeder Unterordner)
            if (Autostart.IsElevated) return;
            try
            {
                if (!Directory.Exists(Folder) || !SafeIo.IsLocalUnredirected(Folder)) return;
                foreach (string dir in Directory.GetDirectories(Folder))
                {
                    DirectoryInfo di = new DirectoryInfo(dir);
                    if (!SafeIo.IsLocalUnredirected(dir)) continue;
                    if (File.Exists(Path.Combine(dir, PendingMarker))) continue; // Wiederherstellung offen: nie automatisch löschen
                    if (di.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)) try { di.Delete(true); } catch { }
                }
                foreach (string pattern in new string[] { "Reparatur-Skript-*.txt", TargetId + "-*.start", TargetId + "-*.bereit",
                    TargetId + "-*.freigabe", TargetId + "-*.empfangen", TargetId + "-*.tmp", "Update-" + TargetId + "-*.log" })
                    foreach (string f in Directory.GetFiles(Folder, pattern))
                        try
                        {
                            if ((File.GetAttributes(f) & FileAttributes.ReparsePoint) != 0) continue;
                            if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-1)) File.Delete(f);
                        }
                        catch { }
            }
            catch { }
        }

        private static string Sha256Of(string file)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(file))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
        }

        /// <summary>PowerShell mit dem Skript als Kommando (-EncodedCommand): Es liegt nirgends als Datei, die man austauschen könnte.</summary>
        private static ProcessStartInfo PowerShell(string script)
        {
            string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string ps = Path.Combine(system, @"WindowsPowerShell\v1.0\powershell.exe");
            // nur der feste Systempfad, kein Suchen über PATH oder den aktuellen Ordner
            if (!File.Exists(ps)) throw new Exception(L.T("Windows PowerShell wurde nicht gefunden."));
            string arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " +
                               Convert.ToBase64String(Encoding.Unicode.GetBytes(Compact(script)));
            if (arguments.Length > 32000) throw new Exception(L.T("Das Update-Skript ist zu lang."));
            ProcessStartInfo start = new ProcessStartInfo(ps, arguments);
            start.UseShellExecute = true;
            start.WindowStyle = ProcessWindowStyle.Hidden;
            start.WorkingDirectory = system;
            return start;
        }

        /// <summary>Kommentarzeilen und Einrückung weglassen: Die Befehlszeile darf höchstens 32767 Zeichen lang sein.</summary>
        private static string Compact(string script)
        {
            StringBuilder compact = new StringBuilder();
            foreach (string raw in script.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                compact.Append(line).Append('\n');
            }
            return compact.ToString();
        }

        /// <summary>Texte für den Fall, dass sich Dock Pilot nach dem Update nicht starten lässt (Start-Program in den Skripten).</summary>
        private static void StartTexts(StringBuilder sb)
        {
            Var(sb, "MsgDone", L.T("Das Update ist installiert."));
            Var(sb, "MsgStart", L.T("Dock Pilot konnte nicht neu starten, vielleicht hat Windows-Sicherheit den Start blockiert. Bitte Dock Pilot von Hand starten."));
        }

        /// <summary>Variable für das Skript als PowerShell-Text in einfachen Anführungszeichen.</summary>
        private static void Var(StringBuilder sb, string name, string value)
        {
            sb.Append('$').Append(name).Append(" = '");
            foreach (char c in value ?? "")
            {
                sb.Append(c);
                // PowerShell nimmt auch typografische einfache Anführungszeichen als Begrenzer: verdoppeln
                if (c == '\'' || c == '\u2018' || c == '\u2019' || c == '\u201A' || c == '\u201B') sb.Append(c);
                if (c == '\n' || c == '\r') throw new Exception(L.T("Ungültiger Pfad für das Update."));
            }
            sb.Append("'\n");
        }

        /// <summary>
        /// Nachfragen, herunterladen und installieren. Im Projektordner oder ohne ZIP öffnet sich stattdessen
        /// die Release-Seite. <paramref name="busy"/> wird während des Downloads mit true/false aufgerufen.
        /// </summary>
        public static void InstallInteractive(IWin32Window owner, Control invoker, Action<bool> busy)
        {
            ReleaseInfo release = Available;
            if (release == null) return;
            if (Busy)
            {
                MessageBox.Show(owner, Running, "Update", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            QuietCleanup();
            string blocker = InstallBlocker();
            if (blocker == PendingText)
            {
                if (OfferRepair(owner, owner == null) && ExitRequested != null) ExitRequested(null, EventArgs.Empty);
                return;
            }
            if (blocker == ElevatedText && !string.IsNullOrEmpty(release.ZipUrl) && !string.IsNullOrEmpty(release.Sha256))
            {
                // nicht mit Administratorrechten aktualisieren, sondern mit normalen Rechten neu starten und dort installieren
                if (MessageBox.Show(owner,
                    L.F("Dock Pilot läuft gerade mit Administratorrechten. Für das Update startet Dock Pilot mit normalen Rechten neu und installiert dann Version {0}.\nDie Einstellungen bleiben erhalten.\n\nJetzt aktualisieren?", AppInfo.ShortVersion(release.Version)),
                    "Update", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                bool postponed;
                if (RestartUnelevated(owner == null, release, out postponed))
                {
                    if (ExitRequested != null) ExitRequested(null, EventArgs.Empty);
                    return;
                }
                // Neustart nicht möglich (z. B. Benutzerkontensteuerung aus): wie bisher auf den normalen Start verweisen
            }
            if (blocker != null || string.IsNullOrEmpty(release.ZipUrl) || string.IsNullOrEmpty(release.Sha256))
            {
                string why = blocker;
                if (why == null && release.Problem != null)
                    why = L.F("Dock Pilot installiert dieses Update nicht: {0}", release.Problem) + "\n\n" +
                          L.T("Dock Pilot installiert nur Updates mit gültiger Signatur des Herausgebers. Technische Einzelheiten stehen im Info-Fenster unter „Details“.");
                if (MessageBox.Show(owner,
                    (why ?? NoZip) + L.T("\n\nRelease-Seite auf GitHub öffnen?"),
                    "Update", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    OpenPage();
                return;
            }
            if (MessageBox.Show(owner,
                L.F("Dock Pilot wird beendet, auf Version {0} aktualisiert und neu gestartet.\nDie Einstellungen bleiben erhalten.\n\nJetzt aktualisieren?", AppInfo.ShortVersion(release.Version)),
                "Update", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            bool tray = owner == null; // ohne sichtbares Einstellungsfenster: nach dem Update nur im Infobereich
            if (busy != null) busy(true);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string error = null;
                try { Install(release, tray); }
                catch (Exception ex)
                {
                    error = ex.Message;
                    string detail = ex.Data["Detail"] as string;
                    if (detail != null) error += "\n\n" + detail;
                }
                try
                {
                    invoker.BeginInvoke((MethodInvoker)delegate
                    {
                        if (busy != null) busy(false);
                        if (error != null)
                        {
                            MessageBox.Show(owner, error, "Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                        if (ExitRequested != null) ExitRequested(null, EventArgs.Empty);
                    });
                }
                catch { }
            });
        }

        // ------------------------------------------------------------------ Automatisch aktualisieren: nicht im Kreis (ab 1.114)
        // Regel vom 30.12.2026 (Vorlage: WindowGrid 1.126): Nach einem gescheiterten Update bis zum nächsten eigenen
        // Programmstart nichts mehr von selbst installieren (BlockAuto), eine Version mit abgelehnten Administratorrechten gar
        // nicht mehr (Settings.UpdateDeclined). „Jetzt aktualisieren“ von Hand geht immer. TrayContext fragt AutoAllowed vor
        // jedem automatischen Update.

        private const string AdminDeclinedKey = "AdminAbgelehnt", PostponedKey = "Verschoben";

        /// <summary>
        /// Ein Update ist gescheitert: bis zum nächsten eigenen Programmstart nichts mehr von selbst installieren, sonst startet
        /// sich das Programm im Kreis neu. Gilt nur für diesen Prozess und nicht für „Jetzt aktualisieren“ von Hand. Nicht
        /// aufrufen, wenn das Update nur verschoben ist, weil das Programm beschäftigt ist.
        /// </summary>
        public static void BlockAuto() { _autoBlocked = true; }

        private static bool _autoBlocked; // nur UI-Thread

        /// <summary>
        /// Das automatische Update ist nur verschoben, weil Dock Pilot beschäftigt ist (im UI-Thread): kein Fehlschlag, keine
        /// Sperre. Der Empfänger versucht es später noch einmal.
        /// </summary>
        public static Action Postponed;

        /// <summary>
        /// Das Update-Skript läuft schon, aber Dock Pilot hat sich nicht beendet, weil es noch beschäftigt war: Das Skript
        /// bricht ohne Änderung ab, danach darf wieder ein Update beginnen (bis dahin sperrt ScriptRunning).
        /// </summary>
        public static void ExitPostponed()
        {
            Interlocked.Exchange(ref _busy, 0);
            Work.Open();
        }

        /// <summary>
        /// Beim automatischen Update wurde die Abfrage nach Administratorrechten abgelehnt (im UI-Thread). Übergibt die Version
        /// dieses Auftrags, Available kann inzwischen eine andere sein. Der Empfänger speichert sie (Settings.UpdateDeclined).
        /// </summary>
        public static Action<string> AdminDeclined;

        /// <summary>
        /// Darf die verfügbare Version von selbst installiert werden? Nein nach einem gescheiterten Update (BlockAuto) und
        /// solange sie nicht neuer ist als die Version, für die der Benutzer die Administratorrechte abgelehnt hat.
        /// </summary>
        public static bool AutoAllowed(Settings s)
        {
            ReleaseInfo r = Available;
            return !_autoBlocked && r != null && !IsDeclined(r.Version, s.UpdateDeclined);
        }

        /// <summary>true, wenn <paramref name="version"/> nicht neuer ist als die abgelehnte (Vergleich Haupt.Neben).</summary>
        internal static bool IsDeclined(string version, string declined)
        {
            Version v, d;
            if (!Version.TryParse(declined, out d)) return false; // nichts abgelehnt
            if (!Version.TryParse(version, out v)) return true;
            return v.Major < d.Major || v.Major == d.Major && v.Minor <= d.Minor;
        }

        /// <summary>
        /// Automatisch aktualisieren: ohne Rückfrage herunterladen und installieren (nur mit ZIP, nicht im Projektordner).
        /// Fehler ohne Meldung: Die Hinweise bleiben, die Kurzmeldung steht mit „Details“ im Info-Fenster. Danach versucht es
        /// dieser Prozess nicht noch einmal von selbst (BlockAuto bzw. AdminDeclined), außer es war nur verschoben (Postponed).
        /// </summary>
        public static void InstallSilently(Control invoker, bool tray) { InstallSilently(invoker, tray, null); }

        /// <param name="failed">Fehler melden (nach „--aktualisieren“ hat der Benutzer das Update ausdrücklich gewollt).</param>
        public static void InstallSilently(Control invoker, bool tray, Action<string> failed)
        {
            ReleaseInfo release = Available;
            if (release == null || !CanInstall() || Busy) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Exception error = null;
                try { Install(release, tray); }
                catch (Exception ex) { error = ex; Log.Write("Update automatisch installieren", ex); }
                try
                {
                    invoker.BeginInvoke((MethodInvoker)delegate
                    {
                        if (error != null)
                        {
                            _installError = (error.Data["Detail"] as string) ?? error.Message;
                            if (error.Data.Contains(PostponedKey)) { if (Postponed != null) Postponed(); }
                            // abgelehnt: genau diese Version merken (hebt sich mit einer neueren oder dem Schalter auf), sonst sperren
                            else if (error.Data.Contains(AdminDeclinedKey) && AdminDeclined != null) AdminDeclined(release.Version);
                            else BlockAuto();
                            if (failed != null) failed(error.Message);
                            return;
                        }
                        if (ExitRequested != null) ExitRequested(null, EventArgs.Empty);
                    });
                }
                catch { }
            });
        }

        public static void OpenPage()
        {
            ReleaseInfo r = Available;
            string page = r != null ? r.PageUrl : null;
            Shell.OpenPath(page != null && page.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? page : ReleasesPage, false);
        }

        /// <summary>
        /// Ergebnis des letzten Updates („OK x“, „FEHLER …“, „ZURUECK …“, „OFFEN …“) nach dem Neustart mit --nach-update.
        /// attemptId: Versuchskennung aus --nach-update (ab 1.71); ohne Kennung die gemeinsame Datei bis 1.70. Nur das
        /// Ergebnis genau dieses Versuchs und dieses Installationsziels wird gelesen (höchstens 16 KB) und danach entfernt.
        /// </summary>
        public static string LastResult(string attemptId)
        {
            string file = IsAttemptId(attemptId) ? LogFor(attemptId) : LogFile;
            bool delete = !Autostart.IsElevated, prep = Autostart.IsElevated && IsAttemptId(attemptId);
            try
            {
                // Update von einer Version bis 1.109: Ergebnis noch im Temp-Ordner; erhöht dort nur lesen
                if (prep && !File.Exists(file)) file = Path.Combine(Folder, Path.GetFileName(file));
                if (!File.Exists(file)) return null;
                string text;
                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length > 16 * 1024) text = "FEHLER Ergebnis des Updates unlesbar (Update.log zu groß).";
                    else text = Encoding.UTF8.GetString(ReadLimited(fs, 16 * 1024)).Trim().TrimStart('\uFEFF');
                }
                if (delete) try { File.Delete(file); } catch { }
                if (prep) DeletePrepFolder(PrepFolder(attemptId));
                return text;
            }
            catch { return null; }
        }

        // Skripte nach RDP Pilot 1.57/1.58 (Journalformat 2, Ergebnis je Versuch, Ablauf mit Rechteerhöhung), nur Namen
        // angepasst. Nur ASCII-Anführungszeichen. InstallLoader/RepairLoader stehen mit den Werten auf der Befehlszeile,
        // lesen $ScriptFile einmal in den Speicher, prüfen die SHA-256 gegen $ScriptHash und führen genau diese Bytes aus.
        // RestartScript: Neustarthelfer mit normalen Rechten für Update und Wiederherstellung mit Administratorrechten.
        private const string InstallLoader = @"
# Startzeit ueber OpenProcess 0x1000 und GetProcessTimes (ab 1.99, globale Vorgabe vom 08.12.2026): Process.StartTime
# braucht vollen Zugriff und scheitert ohne Adminrechte bei einer alten Instanz mit Adminrechten, die dann faelschlich
# als laufend galt. Gehoert die Prozess-ID inzwischen einem anderen Programm, ist die alte Instanz beendet.
# Mit Administratorrechten nicht noetig (Startzeit ist lesbar) und nicht erlaubt: Add-Type uebersetzt ueber Dateien im
# Temp-Ordner des Benutzers, die jedes seiner Programme austauschen koennte (ab 1.110)
function Get-OldStartTicks {
  if ($Elevated) { return $null }
  try {
    if (-not ('DockPilotStartzeit.Zeit' -as [type])) {
      $sz = '[DllImport(""kernel32.dll"")] public static extern IntPtr OpenProcess(int access, bool inherit, int pid); [DllImport(""kernel32.dll"")] public static extern bool CloseHandle(IntPtr handle); [DllImport(""kernel32.dll"")] public static extern bool GetProcessTimes(IntPtr handle, out long creation, out long exit, out long kernel, out long user);'
      Add-Type -MemberDefinition $sz -Name 'Zeit' -Namespace 'DockPilotStartzeit' | Out-Null
    }
    $h = [DockPilotStartzeit.Zeit]::OpenProcess(0x1000, $false, $ProcessId)
    if ($h -eq [IntPtr]::Zero) { return $null }
    try {
      $c = 0L; $e = 0L; $kt = 0L; $u = 0L
      if ([DockPilotStartzeit.Zeit]::GetProcessTimes($h, [ref]$c, [ref]$e, [ref]$kt, [ref]$u)) { return [DateTime]::FromFileTimeUtc($c).Ticks }
      return $null
    } finally { [void][DockPilotStartzeit.Zeit]::CloseHandle($h) }
  } catch { return $null }
}
# alte Instanz an Prozess-ID und Startzeit erkennen (eine wiederverwendete Prozess-ID gilt nicht als alte Instanz);
# Startzeit nicht lesbar = gilt weiter als laufend (vorsichtig)
function Test-OldInstance {
  $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
  if (-not $p) { return $false }
  if ($p.ProcessName -ne [System.IO.Path]::GetFileNameWithoutExtension($Exe)) { return $false }
  if ($ProcessStart -le 0) { return $true }
  $t = Get-OldStartTicks
  if ($t -ne $null) { return ($t -eq $ProcessStart) }
  try { return ($p.StartTime.ToUniversalTime().Ticks -eq $ProcessStart) } catch { return $true }
}
# Steuerdatei aus dem Temp-Ordner (Startdatei, Bestaetigung, Freigabe): einmal oeffnen und aus demselben Stream
# hoechstens 257 Bytes lesen; mehr als 256 Bytes oder nicht lesbar = ungueltig ($null)
function Read-Small([string]$p) {
  try {
    $fs = [System.IO.File]::Open($p, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
      $b = New-Object byte[] 257
      $n = 0
      while ($n -lt 257) { $k = $fs.Read($b, $n, 257 - $n); if ($k -le 0) { break }; $n += $k }
    } finally { $fs.Dispose() }
    if ($n -gt 256) { return $null }
    return [System.Text.Encoding]::ASCII.GetString($b, 0, $n).Trim()
  } catch { return $null }
}
# Ergebnis im Arbeitsordner je Versuch als Letztes atomar veroeffentlichen: erst .teil, dann umbenennen
function Publish-WorkResult([string]$text) {
  $final = Join-Path $Work ('Update-' + $AttemptId + '.log')
  $tmp = $final + '.teil'
  Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
  $text | Out-File -LiteralPath $tmp -Encoding utf8 -ErrorAction Stop
  Move-Item -LiteralPath $tmp -Destination $final -Force -ErrorAction Stop
}
# Ergebnis dieses Versuchs selbst anzeigen (fuer wiederhergestellte Fassungen ohne Versuchskennung): hoechstens 16 KB
# aus der eigenen Ergebnisdatei, ohne die gemeinsame Update.log anzufassen
function Show-Result([bool]$failed) {
  $text = $null
  try {
    $fs = [System.IO.File]::Open($Log, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
      $b = New-Object byte[] 16385
      $n = 0
      while ($n -lt 16385) { $k = $fs.Read($b, $n, 16385 - $n); if ($k -le 0) { break }; $n += $k }
    } finally { $fs.Dispose() }
    if ($n -le 16384) { $text = (New-Object System.Text.UTF8Encoding($false)).GetString($b, 0, $n).TrimStart([char]0xFEFF).Trim() }
  } catch {}
  if (-not $text) { $text = 'OFFEN Ergebnis des Updates unbekannt.' }
  $icon = 'Warning'
  if ($text -match '^OK ') { $icon = 'Information' }
  if ($failed) {
    if ($icon -eq 'Information') { $text = $MsgDone }
    $text += ""`n`n"" + $MsgStart
    $icon = 'Warning'
  }
  $text = $text -replace '^(OK|FEHLER|ZURUECK|OFFEN) ', ''
  try {
    Add-Type -AssemblyName System.Windows.Forms
    [void][System.Windows.Forms.MessageBox]::Show($text, 'Dock Pilot', 'OK', $icon)
  } catch {}
}
# Neustart mit --nach-update und Versuchskennung. Nach einer Wiederherstellung ($LegacyFallback) kann die EXE aelter
# als 1.71 sein und kennt keine Kennung: Dann normal starten und das Ergebnis dieses Versuchs hier anzeigen. Die
# gemeinsame Update.log der aelteren Fassungen wird nicht mehr beschrieben (parallele Versuche ueberschreiben sich nicht).
function Start-Program([bool]$tray) {
  $modern = $true
  if ($LegacyFallback) { try { $modern = ([Version][System.Diagnostics.FileVersionInfo]::GetVersionInfo($Exe).FileVersion) -ge [Version]'1.71' } catch { $modern = $false } }
  $a = @()
  $own = $modern -and $AttemptId
  if ($own) {
    $a = @('--nach-update', $AttemptId)
  }
  if ($tray) { $a += '/tray' }
  $s = @{ FilePath = $Exe; PassThru = $true; ErrorAction = 'Stop' }
  if ($a.Count -gt 0) { $s.ArgumentList = $a }
  # Start gescheitert (z. B. von Windows-Sicherheit blockiert, ab 1.110) oder gleich wieder beendet, ohne das Ergebnis
  # abzuholen: selbst melden, sonst waere Dock Pilot nach dem Update ohne Hinweis weg. Kein weiterer Startversuch.
  $ok = $true
  $p = $null
  try { $p = Start-Process @s } catch { $ok = $false }
  if ($ok -and $own) {
    try {
      if ($p.WaitForExit(5000) -and (Test-Path -LiteralPath $Log) -and -not (Get-Process -Name ([IO.Path]::GetFileNameWithoutExtension($Exe)) -ErrorAction SilentlyContinue)) { $ok = $false }
    } catch {}
  }
  if (-not $own -or -not $ok) { Show-Result (-not $ok) }
}
$ErrorActionPreference = 'Stop'
# geschuetzten Arbeitsordner anlegen: Besitzer Administratoren, schreiben nur SYSTEM und Administratoren, lesen angemeldete Benutzer
function New-WorkFolder {
  $admins = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')
  $system = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-18')
  $users = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-11')
  $root = [Environment]::GetFolderPath('CommonApplicationData')
  if ((Split-Path $Work -Parent) -ne $root -or (Split-Path $Work -Leaf) -notlike ('DockPilot-Update-' + $TargetId + '-*')) { throw 'Unerwarteter Arbeitsordner.' }
  $inherit = [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
  $none = [System.Security.AccessControl.PropagationFlags]::None
  $sec = New-Object System.Security.AccessControl.DirectorySecurity
  $sec.SetAccessRuleProtection($true, $false)
  $sec.SetOwner($admins)
  foreach ($sid in @($admins, $system)) {
    $sec.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($sid, 'FullControl', $inherit, $none, 'Allow')))
  }
  $sec.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($users, 'ReadAndExecute', $inherit, $none, 'Allow')))
  if (Test-Path -LiteralPath $Work) { throw 'Der Arbeitsordner fuer das Update existiert bereits.' }
  [void][System.IO.Directory]::CreateDirectory($Work, $sec)
  $o = (Get-Acl -LiteralPath $Work).GetOwner([System.Security.Principal.SecurityIdentifier])
  if (-not ($o -eq $admins -or $o -eq $system)) { throw 'Der Arbeitsordner fuer das Update ist nicht geschuetzt.' }
}
$code = $null
try {
  # hoechstens 256 KB lesen; waehrend des Lesens darf niemand schreiben (FileShare.Read)
  $fs = [System.IO.File]::Open($ScriptFile, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  try {
    if ($fs.Length -gt 262144) { throw 'Das Update-Skript ist zu gross.' }
    $b = New-Object byte[] ([int]$fs.Length)
    $n = 0
    while ($n -lt $b.Length) { $k = $fs.Read($b, $n, $b.Length - $n); if ($k -le 0) { break }; $n += $k }
    if ($n -ne $b.Length) { throw 'Das Update-Skript ist unvollstaendig.' }
  } finally { $fs.Dispose() }
  $sha = [System.Security.Cryptography.SHA256]::Create()
  $h = [System.BitConverter]::ToString($sha.ComputeHash($b)).Replace('-', '')
  $sha.Dispose()
  if ($h -cne $ScriptHash) { throw 'Das Update-Skript wurde veraendert.' }
  $code = (New-Object System.Text.UTF8Encoding($false, $true)).GetString($b)
} catch {
  # eindeutiger Status: Skript nicht geladen, nichts veraendert (FEHLER = bisherige Version darf wieder starten)
  $msg = 'FEHLER Update-Skript nicht geladen, nichts veraendert: ' + $_.Exception.Message
  if ($Elevated) {
    # Ergebnis nur in den eigenen, geschuetzten Arbeitsordner; den Neustart macht der nicht erhoehte Helfer
    try { New-WorkFolder; Publish-WorkResult $msg } catch {}
  } else {
    try { $msg | Out-File -LiteralPath $Log -Encoding utf8 } catch {}
    $deadline = (Get-Date).AddSeconds(60)
    while ((Test-OldInstance) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
    # nach der Frist erneut pruefen: laeuft die alte Instanz noch, nicht starten (der Start wuerde ohnehin abgefangen)
    if (Test-OldInstance) {
      try { ($msg + ' Dock Pilot wurde nicht neu gestartet, weil die alte Instanz noch laeuft.') | Out-File -LiteralPath $Log -Encoding utf8 } catch {}
    }
    elseif ($Tray) { Start-Program $true }
    else { Start-Program $false }
  }
  exit 1
}
. ([scriptblock]::Create($code))
";

        private const string InstallScript = @"
$ErrorActionPreference = 'Stop'
# Dateien begrenzt lesen bzw. kopieren; waehrenddessen darf niemand schreiben (FileShare.Read). Bei Ueberschreitung Abbruch, Teilkopie weg.
function Read-Limited([string]$path, [long]$max) {
  $fs = [System.IO.File]::Open($path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  try {
    if ($fs.Length -gt $max) { throw ('Die Datei ist zu gross: ' + $path) }
    $buf = New-Object byte[] ([int]$fs.Length)
    $n = 0
    while ($n -lt $buf.Length) { $k = $fs.Read($buf, $n, $buf.Length - $n); if ($k -le 0) { break }; $n += $k }
    if ($n -ne $buf.Length) { throw ('Die Datei ist unvollstaendig: ' + $path) }
    return ,$buf
  } finally { $fs.Dispose() }
}
function Copy-Limited([string]$src, [string]$dst, [long]$max) {
  $in = [System.IO.File]::Open($src, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  $out = $null
  try {
    if ($in.Length -gt $max) { throw ('Die Datei ist zu gross: ' + $src) }
    $out = [System.IO.File]::Open($dst, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
    $buf = New-Object byte[] 65536
    $total = 0
    while (($k = $in.Read($buf, 0, $buf.Length)) -gt 0) {
      $total += $k
      if ($total -gt $max) { throw ('Die Datei ist zu gross: ' + $src) }
      $out.Write($buf, 0, $k)
    }
    $out.Dispose()
    $out = $null
  } catch {
    if ($out) { $out.Dispose(); $out = $null; Remove-Item -LiteralPath $dst -Force -ErrorAction SilentlyContinue }
    throw
  } finally {
    if ($out) { $out.Dispose() }
    $in.Dispose()
  }
}
# ZIP hoechstens so gross wie heruntergeladen und nie ueber 64 MB
$zipMax = [Math]::Min([long]$ZipSize, [long]67108864)
$target = Split-Path $Exe -Parent
$workReady = -not $Elevated
$result = $null
$lock = $null
$haveLock = $false
$noRestart = $false
$archive = $null
$zipStream = $null
try {
  # nur ein Update zur Zeit (Sperre bis zum Ende dieses Skripts)
  $lock = New-Object System.Threading.Mutex($false, $LockName)
  try { $haveLock = $lock.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $haveLock = $true }
  if (-not $haveLock) { throw 'Ein anderes Update laeuft gerade.' }
  # tatsaechliches Token pruefen: erhoeht nur, wenn das Programm es so gestartet hat (geschuetzter Arbeitsordner)
  $isAdmin = (New-Object System.Security.Principal.WindowsPrincipal([System.Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
  if ($isAdmin -and -not $Elevated) { throw 'Das Update laeuft unerwartet mit Administratorrechten.' }
  # erst nach bestaetigtem Ende der alten Instanz Dateien aendern
  $deadline = (Get-Date).AddSeconds(60)
  while (Test-OldInstance) {
    if ((Get-Date) -gt $deadline) { throw 'Dock Pilot wurde nicht beendet.' }
    Start-Sleep -Milliseconds 250
  }
  Start-Sleep -Milliseconds 500
  # erhoeht: nur mit ausdruecklicher Freigabe fuer genau diesen Versuch. Dock Pilot erteilt sie erst, wenn der
  # Neustarthelfer bereit ist und die Startbestaetigung geschrieben wurde; ohne Freigabe nichts veraendern.
  if ($Elevated) {
    $released = $false
    $released = ((Read-Small $ReleaseFile) -ceq $ReleaseId)
    if (-not $released) { throw 'Das Update wurde nicht freigegeben.' }
  }
  if ($Elevated) {
    $admins = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')
    $system = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-18')
    $root = [Environment]::GetFolderPath('CommonApplicationData')
    if ((Split-Path $Work -Parent) -ne $root -or (Split-Path $Work -Leaf) -notlike ('DockPilot-Update-' + $TargetId + '-*')) { throw 'Unerwarteter Arbeitsordner.' }
    # alte Arbeitsordner frueherer Updates entfernen: nur eigene (Besitzer Administratoren), keine Verknuepfungen,
    # und nur nachweislich inaktive: gleiches Ziel (diese Sperre halten wir) oder anderes Ziel ohne gehaltene Sperre
    # und mindestens eine Stunde unveraendert; Ordner ohne Zielkennung (aeltere Versionen) nur nach einer Stunde
    Get-ChildItem -LiteralPath $root -Directory -Filter 'DockPilot-Update-*' -Force -ErrorAction SilentlyContinue | ForEach-Object {
      try {
        if (-not ($_.Attributes -band [System.IO.FileAttributes]::ReparsePoint)) {
          $o = (Get-Acl -LiteralPath $_.FullName).GetOwner([System.Security.Principal.SecurityIdentifier])
          if ($o -eq $admins -or $o -eq $system) {
            $inactive = $false
            if ($_.Name -match '^DockPilot-Update-([0-9A-F]{24})-[0-9a-f]{32}$') {
              if ($Matches[1] -ceq $TargetId) { $inactive = $true }
              else {
                $held = $true
                try { $other = $null; $held = [System.Threading.Mutex]::TryOpenExisting('Global\DockPilot-Update-' + $Matches[1], [ref]$other); if ($other) { $other.Dispose() } } catch { $held = $true }
                $inactive = (-not $held) -and ($_.LastWriteTimeUtc -lt [DateTime]::UtcNow.AddHours(-1))
              }
            } else {
              $inactive = $_.LastWriteTimeUtc -lt [DateTime]::UtcNow.AddHours(-1)
            }
            if (Test-Path -LiteralPath (Join-Path $_.FullName 'Wiederherstellung-offen')) { $inactive = $false }
            if ($inactive) { [System.IO.Directory]::Delete($_.FullName, $true) }
          }
        }
      } catch {}
    }
    # Arbeitsordner gleich mit Rechten anlegen (New-WorkFolder steht im Lader)
    New-WorkFolder
    $workReady = $true
    $zipWork = Join-Path $Work 'Update.zip'
    $manifestWork = Join-Path $Work 'Update.manifest'
    Copy-Limited $Zip $zipWork $zipMax
    Copy-Limited $Manifest $manifestWork 8192
  } else {
    $zipWork = $Zip
    $manifestWork = $Manifest
  }
  # Signatur des Manifests selbst pruefen (eigene Herausgeberpruefung, an der Kopie, die verwendet wird)
  $bytes = Read-Limited $manifestWork 8192
  $marker = [System.Text.Encoding]::ASCII.GetBytes([string][char]10 + 'Signatur=')
  $at = -1
  for ($i = 0; $i -le $bytes.Length - $marker.Length -and $at -lt 0; $i++) {
    $j = 0
    while ($j -lt $marker.Length -and $bytes[$i + $j] -eq $marker[$j]) { $j++ }
    if ($j -eq $marker.Length) { $at = $i }
  }
  if ($at -lt 0) { throw 'Im Manifest fehlt die Signatur.' }
  $signed = New-Object byte[] ($at + 1)
  [System.Array]::Copy($bytes, $signed, $at + 1)
  $sig = [System.Convert]::FromBase64String([System.Text.Encoding]::ASCII.GetString($bytes, $at + $marker.Length, $bytes.Length - $at - $marker.Length).Trim())
  $lines = (New-Object System.Text.UTF8Encoding($false, $true)).GetString($signed).Split([char]10)
  $names = @('Programm', 'Version', 'Datei', 'SHA256', 'Schluessel', 'Erstellt')
  if ($lines.Count -ne 7 -or $lines[6] -ne '') { throw 'Das Manifest hat nicht den erwarteten Aufbau.' }
  $mv = @{}
  for ($i = 0; $i -lt 6; $i++) {
    $p = $names[$i] + '='
    if (-not $lines[$i].StartsWith($p, [System.StringComparison]::Ordinal)) { throw ('Im Manifest fehlt ' + $names[$i] + '.') }
    $mv[$names[$i]] = $lines[$i].Substring($p.Length)
  }
  if ($mv['Schluessel'] -ceq 'Haupt') { $keyXml = $MainKey }
  elseif ($mv['Schluessel'] -ceq 'Reserve') { $keyXml = $ReserveKey }
  else { throw 'Unbekannter Schluessel im Manifest.' }
  $csp = New-Object System.Security.Cryptography.CspParameters -ArgumentList 24
  $rsa = New-Object System.Security.Cryptography.RSACryptoServiceProvider -ArgumentList $csp
  $rsa.PersistKeyInCsp = $false
  $rsa.FromXmlString($keyXml)
  $valid = $rsa.VerifyData($signed, 'SHA256', $sig)
  $rsa.Clear()
  if (-not $valid) { throw 'Die Signatur des Updates ist ungueltig.' }
  if ($mv['Programm'] -cne 'Dock Pilot' -or $mv['Version'] -cne $Version -or $mv['Datei'] -cne $AssetName) { throw 'Das Manifest passt nicht zu diesem Update.' }
  if ($mv['SHA256'] -cnotmatch '^[0-9a-f]{64}$') { throw 'Die Pruefsumme im Manifest ist ungueltig.' }
  $expected = $mv['SHA256'].ToUpperInvariant()
  if ($expected -ne $Sha256) { throw 'Die Pruefsumme im Manifest weicht von der Pruefung im Programm ab.' }
  # ZIP einmal oeffnen (waehrenddessen darf niemand schreiben oder loeschen), Pruefsumme ueber genau diesen Stream
  # berechnen und denselben Stream entpacken; er bleibt bis nach dem Austausch offen
  $zipStream = [System.IO.File]::Open($zipWork, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  if ($zipStream.Length -gt $zipMax) { throw 'Das Update ist zu gross.' }
  $sha = [System.Security.Cryptography.SHA256]::Create()
  $hash = [System.BitConverter]::ToString($sha.ComputeHash($zipStream)).Replace('-', '')
  $sha.Dispose()
  if ($hash -ne $expected) { throw ('Die Pruefsumme des Updates stimmt nicht (erwartet ' + $expected + ', erhalten ' + $hash + ').') }
  $zipStream.Position = 0
  Add-Type -AssemblyName System.IO.Compression
  $archive = New-Object System.IO.Compression.ZipArchive($zipStream, [System.IO.Compression.ZipArchiveMode]::Read, $true)
  # nur bekannte Eintraege (feste Namen im Stammordner), je Datei begrenzt; geschrieben wird direkt aus dem Archiv ins Ziel
  function Find-Entry([string]$name, [long]$max) {
    $hits = @($archive.Entries | Where-Object { $_.FullName -eq $name })
    if ($hits.Count -gt 1) { throw ('Im ZIP steht ' + $name + ' mehrfach.') }
    if ($hits.Count -eq 0) { return $null }
    if ($hits[0].Length -gt $max) { throw ('Im ZIP ist ' + $name + ' zu gross.') }
    return $hits[0]
  }
  # erst vollstaendig in eine Hilfsdatei im Zielordner schreiben, auf den Datentraeger bringen und pruefen,
  # dann das Ziel in einem Schritt ersetzen (File.Replace bzw. File.Move): Das Ziel ist nie halb geschrieben
  function Write-Entry($entry, [string]$dst, [string]$tmp, [long]$max) {
    try {
      $in = $entry.Open()
      try {
        $out = [System.IO.File]::Open($tmp, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        try {
          $buf = New-Object byte[] 65536
          $total = 0
          while (($k = $in.Read($buf, 0, $buf.Length)) -gt 0) {
            $total += $k
            if ($total -gt $max) { throw ('Im ZIP ist ' + $entry.FullName + ' zu gross.') }
            $out.Write($buf, 0, $k)
          }
          $out.Flush($true)
        } finally { $out.Dispose() }
      } finally { $in.Dispose() }
      if ($total -ne $entry.Length) { throw ('Im ZIP ist ' + $entry.FullName + ' unvollstaendig.') }
      if (Test-Path -LiteralPath $dst) { [System.IO.File]::Replace($tmp, $dst, [NullString]::Value) }
      else { [System.IO.File]::Move($tmp, $dst) }
    } catch {
      Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
      throw
    }
  }
  # Ruecksicherung ebenso: Sicherung erst vollstaendig in eine Hilfsdatei im Zielordner, dann das Ziel in einem Schritt ersetzen
  function Restore-File([string]$src, [string]$dst) {
    $tmp = Join-Path (Split-Path $dst -Parent) ('.' + (Split-Path $dst -Leaf) + '.zurueck-' + [Guid]::NewGuid().ToString('N'))
    try {
      $in = [System.IO.File]::Open($src, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
      try {
        $out = [System.IO.File]::Open($tmp, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        try { $in.CopyTo($out); $out.Flush($true) } finally { $out.Dispose() }
        if ((Get-Item -LiteralPath $tmp).Length -ne $in.Length) { throw ('Ruecksicherung von ' + $dst + ' unvollstaendig.') }
      } finally { $in.Dispose() }
      # [NullString]::Value statt $null: PowerShell macht aus $null sonst einen leeren Text (ungueltiger Pfad)
      if (Test-Path -LiteralPath $dst) { [System.IO.File]::Replace($tmp, $dst, [NullString]::Value) }
      else { [System.IO.File]::Move($tmp, $dst) }
    } catch {
      Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
      throw
    }
  }
  $exeEntry = Find-Entry $ExeName 33554432
  if (-not $exeEntry) { throw ('Im ZIP fehlt ' + $ExeName) }
  $pairs = @(,@($exeEntry, $Exe, 33554432))
  $manualEntry = Find-Entry $ManualName 1048576
  if ($manualEntry) { $pairs += ,@($manualEntry, (Join-Path $target $ManualName), 1048576) }
  $manualEnEntry = Find-Entry $ManualEnName 1048576
  if ($manualEnEntry) { $pairs += ,@($manualEnEntry, (Join-Path $target $ManualEnName), 1048576) }
  # unter der Sperre erneut nach offenen Wiederherstellungen fuer dieses Ziel suchen (ein anderer Versuch kann seit
  # der Vorpruefung im Programm abgebrochen sein); Treffer oder fehlgeschlagene Pruefung = nichts austauschen
  $open = $null
  try {
    $roots = @(@($TempRoot, ($TargetId + '-*')), @([Environment]::GetFolderPath('CommonApplicationData'), ('DockPilot-Update-' + $TargetId + '-*')))
    foreach ($r in $roots) {
      if (Test-Path -LiteralPath $r[0]) {
        foreach ($d in @(Get-ChildItem -LiteralPath $r[0] -Directory -Filter $r[1] -Force -ErrorAction Stop)) {
          if ($d.FullName -ne $Work -and (Test-Path -LiteralPath (Join-Path $d.FullName 'Wiederherstellung-offen'))) { $open = $d.FullName }
        }
      }
    }
  } catch { throw ('Offene Wiederherstellungen konnten nicht geprueft werden: ' + $_.Exception.Message) }
  if ($open) { throw ('Eine fruehere Wiederherstellung ist noch offen (' + $open + ').') }
  # Wiederherstellungsdaten dauerhaft schreiben (WriteThrough + Flush auf den Datentraeger), bevor die zugehoerige
  # Programmdatei ausgetauscht wird: Nach einem Stromausfall darf das Journal nie hinter dem Dateistand zurueckliegen.
  function Write-Durable([string]$path, [string[]]$lines, [bool]$append) {
    if ($append) { $mode = [System.IO.FileMode]::Append } else { $mode = [System.IO.FileMode]::CreateNew }
    $fs = New-Object System.IO.FileStream($path, $mode, [System.IO.FileAccess]::Write, [System.IO.FileShare]::Read, 4096, [System.IO.FileOptions]::WriteThrough)
    try {
      $nl = [string][char]13 + [char]10
      $bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes(($lines -join $nl) + $nl)
      $fs.Write($bytes, 0, $bytes.Length)
      $fs.Flush($true)
    } finally { $fs.Dispose() }
  }
  function Copy-Durable([string]$src, [string]$dst) {
    $in = [System.IO.File]::Open($src, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
      $out = New-Object System.IO.FileStream($dst, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None, 81920, [System.IO.FileOptions]::WriteThrough)
      try { $in.CopyTo($out); $out.Flush($true) } finally { $out.Dispose() }
      if ((Get-Item -LiteralPath $dst).Length -ne $in.Length) { throw ('Sicherung von ' + $src + ' unvollstaendig.') }
    } finally { $in.Dispose() }
  }
  # Rueckfallkopien im eigenen Arbeitsordner, nicht neben den Programmdateien
  $alt = Join-Path $Work 'Alt'
  New-Item -ItemType Directory -Path $alt -Force | Out-Null
  # Journal zuerst (Format 2: geplante Dateien, dann ""Bereit""), dann der Status: Ein Status ohne vollstaendiges Journal gilt als beschaedigt.
  # Wiederherstellungsjournal: vor jedem Austausch Zielpfad, Sicherungsdatei und ob das Ziel vorher existierte
  $journal = Join-Path $Work 'Wiederherstellung.txt'
  $plan = @()
  $k = 0
  foreach ($p in $pairs) { $k++; $plan += ('Geplant ' + $k + ': Ziel: ' + $p[1]) }
  $journalHead = @((('Dock Pilot ' + $Version + ' - Wiederherstellungsjournal'), 'Journalformat 2',
    'Jede Zeile ""Vorher"" gilt als moeglicherweise ueberschrieben, auch ohne folgende Zeile ""Ersetzt"" (Abbruch waehrend des Kopierens).',
    'Wiederherstellen fuer jede Zeile ""Vorher"": bei ""Sicherung"" die Sicherungsdatei auf das Ziel zurueckkopieren (sie ist vollstaendig), bei ""Neu"" die Zieldatei loeschen, falls vorhanden.',
    '""Ersetzt n"" bestaetigt nur, dass der Austausch dieser Datei abgeschlossen wurde. Eine uebrig gebliebene ""Hilfsdatei"" kann geloescht werden.',
    '') + $plan + @('Bereit'))
  Write-Durable $journal $journalHead $false
  # Status vor dem ersten Ueberschreiben dauerhaft anlegen: bricht der Austausch ab (auch hart beendet), bleibt der
  # Arbeitsordner geschuetzt und neue Updates gesperrt. Laesst er sich nicht schreiben, wird nichts ausgetauscht.
  $pending = Join-Path $Work 'Wiederherstellung-offen'
  Write-Durable $pending @('Journalformat 2', $alt) $false
  if (-not (Test-Path -LiteralPath $pending)) { throw 'Statusdatei konnte nicht angelegt werden.' }
  $done = @()
  $i = 0
  try {
    foreach ($p in $pairs) {
      $i++
      $bak = Join-Path $alt ([string]$i)
      $tmp = Join-Path (Split-Path $p[1] -Parent) ('.' + (Split-Path $p[1] -Leaf) + '.update-' + [Guid]::NewGuid().ToString('N'))
      $had = Test-Path -LiteralPath $p[1]
      if ($had) {
        # erst vollstaendig unter Hilfsnamen kopieren, dann umbenennen: vorhandene Sicherungsdatei = vollstaendig
        Remove-Item -LiteralPath ($bak + '.teil') -Force -ErrorAction SilentlyContinue
        Copy-Durable $p[1] ($bak + '.teil')
        Move-Item -LiteralPath ($bak + '.teil') -Destination $bak -Force
        $bakHash = (Get-FileHash -LiteralPath $bak -Algorithm SHA256).Hash
        $line = 'Vorher ' + $i + ': Sicherung | Ziel: ' + $p[1] + ' | Sicherungsdatei: ' + $bak + ' | SHA256: ' + $bakHash + ' | Hilfsdatei: ' + $tmp
      } else {
        $line = 'Vorher ' + $i + ': Neu | Ziel: ' + $p[1] + ' | Hilfsdatei: ' + $tmp
      }
      Write-Durable $journal @($line) $true
      $done += ,@($p[1], $bak, $had)
      Write-Entry $p[0] $p[1] $tmp $p[2]
      Write-Durable $journal @('Ersetzt ' + $i) $true
    }
  } catch {
    # jede Datei einzeln zuruecksetzen, Fehler sammeln; bei unvollstaendiger Ruecksicherung Sicherung behalten und nicht neu starten
    $err = $_.Exception.Message
    $failed = @()
    foreach ($d in $done) {
      try {
        if ($d[2]) { Restore-File $d[1] $d[0] }
        else { Remove-Item -LiteralPath $d[0] -Force -ErrorAction Stop }
      } catch { $failed += $d[0] }
    }
    if ($failed.Count -gt 0) {
      # Status bleibt stehen: Arbeitsordner wird nie automatisch bereinigt, neue Updates sind gesperrt
      $noRestart = $true
      throw ('Ruecksicherung unvollstaendig (' + ($failed -join ', ') + '). Die alten Dateien liegen in ' + $alt + ', die Zuordnung steht in ' + $journal + '. Fehler: ' + $err)
    }
    # Ruecksicherung vollstaendig bestaetigt: Status entfernen; klappt das nicht, sicherheitshalber nicht neu starten
    try { if (Test-Path -LiteralPath $pending) { Remove-Item -LiteralPath $pending -Force -ErrorAction Stop } } catch { $noRestart = $true }
    throw
  }
  # Installation vollstaendig: erst Status entfernen, dann die Rueckfallkopien
  try { Remove-Item -LiteralPath $pending -Force -ErrorAction Stop }
  catch { $noRestart = $true; throw ('Update installiert, aber der Status in ' + $Work + ' konnte nicht entfernt werden.') }
  Remove-Item -LiteralPath $alt -Recurse -Force -ErrorAction SilentlyContinue
  $archive.Dispose()
  $zipStream.Dispose()
  Remove-Item -LiteralPath $zipWork -Force -ErrorAction SilentlyContinue
  if ($Elevated) { Remove-Item -LiteralPath $manifestWork -Force -ErrorAction SilentlyContinue }
  $result = 'OK ' + $Version
} catch {
  if ($archive) { try { $archive.Dispose() } catch {} }
  if ($zipStream) { try { $zipStream.Dispose() } catch {} }
  # Abschlussstatus: FEHLER = nichts veraendert bzw. vollstaendig zurueckgesetzt (Neustart erlaubt),
  # OFFEN = Ruecksicherung unvollstaendig (kein Neustart, Sicherung bleibt)
  if ($noRestart) { $result = 'OFFEN ' + $_.Exception.Message } else { $result = 'FEHLER ' + $_.Exception.Message }
}
if ($Elevated) {
  # Ergebnis nur in den eigenen, geschuetzten Arbeitsordner schreiben; Neustart macht der nicht erhoehte Prozess
  if ($workReady) { try { Publish-WorkResult $result } catch {} }
} else {
  try { $result | Out-File -LiteralPath $Log -Encoding utf8 } catch { $noRestart = $true }
  if (-not $noRestart) { Remove-Item -LiteralPath $Work -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($haveLock) { try { $lock.ReleaseMutex() } catch {} }
if (-not $Elevated -and -not $noRestart) {
  # nur starten, wenn die alte Instanz beendet ist (z. B. nicht nach Ablauf der Wartefrist)
  if (Test-OldInstance) {
    try { ($result + ' Dock Pilot wurde nicht neu gestartet, weil die alte Instanz noch laeuft.') | Out-File -LiteralPath $Log -Encoding utf8 } catch {}
  }
  elseif ($Tray) { Start-Program $true }
  else { Start-Program $false }
}
";

        private const string RepairLoader = @"
# Startzeit ueber OpenProcess 0x1000 und GetProcessTimes (ab 1.99, globale Vorgabe vom 08.12.2026): Process.StartTime
# braucht vollen Zugriff und scheitert ohne Adminrechte bei einer alten Instanz mit Adminrechten, die dann faelschlich
# als laufend galt. Gehoert die Prozess-ID inzwischen einem anderen Programm, ist die alte Instanz beendet.
# Mit Administratorrechten nicht noetig (Startzeit ist lesbar) und nicht erlaubt: Add-Type uebersetzt ueber Dateien im
# Temp-Ordner des Benutzers, die jedes seiner Programme austauschen koennte (ab 1.110)
function Get-OldStartTicks {
  if ($Elevated) { return $null }
  try {
    if (-not ('DockPilotStartzeit.Zeit' -as [type])) {
      $sz = '[DllImport(""kernel32.dll"")] public static extern IntPtr OpenProcess(int access, bool inherit, int pid); [DllImport(""kernel32.dll"")] public static extern bool CloseHandle(IntPtr handle); [DllImport(""kernel32.dll"")] public static extern bool GetProcessTimes(IntPtr handle, out long creation, out long exit, out long kernel, out long user);'
      Add-Type -MemberDefinition $sz -Name 'Zeit' -Namespace 'DockPilotStartzeit' | Out-Null
    }
    $h = [DockPilotStartzeit.Zeit]::OpenProcess(0x1000, $false, $ProcessId)
    if ($h -eq [IntPtr]::Zero) { return $null }
    try {
      $c = 0L; $e = 0L; $kt = 0L; $u = 0L
      if ([DockPilotStartzeit.Zeit]::GetProcessTimes($h, [ref]$c, [ref]$e, [ref]$kt, [ref]$u)) { return [DateTime]::FromFileTimeUtc($c).Ticks }
      return $null
    } finally { [void][DockPilotStartzeit.Zeit]::CloseHandle($h) }
  } catch { return $null }
}
# alte Instanz an Prozess-ID und Startzeit erkennen (eine wiederverwendete Prozess-ID gilt nicht als alte Instanz);
# Startzeit nicht lesbar = gilt weiter als laufend (vorsichtig)
function Test-OldInstance {
  $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
  if (-not $p) { return $false }
  if ($p.ProcessName -ne [System.IO.Path]::GetFileNameWithoutExtension($Exe)) { return $false }
  if ($ProcessStart -le 0) { return $true }
  $t = Get-OldStartTicks
  if ($t -ne $null) { return ($t -eq $ProcessStart) }
  try { return ($p.StartTime.ToUniversalTime().Ticks -eq $ProcessStart) } catch { return $true }
}
# Steuerdatei aus dem Temp-Ordner (Startdatei, Bestaetigung, Freigabe): einmal oeffnen und aus demselben Stream
# hoechstens 257 Bytes lesen; mehr als 256 Bytes oder nicht lesbar = ungueltig ($null)
function Read-Small([string]$p) {
  try {
    $fs = [System.IO.File]::Open($p, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
      $b = New-Object byte[] 257
      $n = 0
      while ($n -lt 257) { $k = $fs.Read($b, $n, 257 - $n); if ($k -le 0) { break }; $n += $k }
    } finally { $fs.Dispose() }
    if ($n -gt 256) { return $null }
    return [System.Text.Encoding]::ASCII.GetString($b, 0, $n).Trim()
  } catch { return $null }
}
# Ergebnis im Arbeitsordner je Versuch als Letztes atomar veroeffentlichen: erst .teil, dann umbenennen
function Publish-WorkResult([string]$text) {
  $final = Join-Path $Work ('Update-' + $AttemptId + '.log')
  $tmp = $final + '.teil'
  Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
  $text | Out-File -LiteralPath $tmp -Encoding utf8 -ErrorAction Stop
  Move-Item -LiteralPath $tmp -Destination $final -Force -ErrorAction Stop
}
# Ergebnis dieses Versuchs selbst anzeigen (fuer wiederhergestellte Fassungen ohne Versuchskennung): hoechstens 16 KB
# aus der eigenen Ergebnisdatei, ohne die gemeinsame Update.log anzufassen
function Show-Result([bool]$failed) {
  $text = $null
  try {
    $fs = [System.IO.File]::Open($Log, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
      $b = New-Object byte[] 16385
      $n = 0
      while ($n -lt 16385) { $k = $fs.Read($b, $n, 16385 - $n); if ($k -le 0) { break }; $n += $k }
    } finally { $fs.Dispose() }
    if ($n -le 16384) { $text = (New-Object System.Text.UTF8Encoding($false)).GetString($b, 0, $n).TrimStart([char]0xFEFF).Trim() }
  } catch {}
  if (-not $text) { $text = 'OFFEN Ergebnis des Updates unbekannt.' }
  $icon = 'Warning'
  if ($text -match '^OK ') { $icon = 'Information' }
  if ($failed) {
    if ($icon -eq 'Information') { $text = $MsgDone }
    $text += ""`n`n"" + $MsgStart
    $icon = 'Warning'
  }
  $text = $text -replace '^(OK|FEHLER|ZURUECK|OFFEN) ', ''
  try {
    Add-Type -AssemblyName System.Windows.Forms
    [void][System.Windows.Forms.MessageBox]::Show($text, 'Dock Pilot', 'OK', $icon)
  } catch {}
}
# Neustart mit --nach-update und Versuchskennung. Nach einer Wiederherstellung ($LegacyFallback) kann die EXE aelter
# als 1.71 sein und kennt keine Kennung: Dann normal starten und das Ergebnis dieses Versuchs hier anzeigen. Die
# gemeinsame Update.log der aelteren Fassungen wird nicht mehr beschrieben (parallele Versuche ueberschreiben sich nicht).
function Start-Program([bool]$tray) {
  $modern = $true
  if ($LegacyFallback) { try { $modern = ([Version][System.Diagnostics.FileVersionInfo]::GetVersionInfo($Exe).FileVersion) -ge [Version]'1.71' } catch { $modern = $false } }
  $a = @()
  $own = $modern -and $AttemptId
  if ($own) {
    $a = @('--nach-update', $AttemptId)
  }
  if ($tray) { $a += '/tray' }
  $s = @{ FilePath = $Exe; PassThru = $true; ErrorAction = 'Stop' }
  if ($a.Count -gt 0) { $s.ArgumentList = $a }
  # Start gescheitert (z. B. von Windows-Sicherheit blockiert, ab 1.110) oder gleich wieder beendet, ohne das Ergebnis
  # abzuholen: selbst melden, sonst waere Dock Pilot nach dem Update ohne Hinweis weg. Kein weiterer Startversuch.
  $ok = $true
  $p = $null
  try { $p = Start-Process @s } catch { $ok = $false }
  if ($ok -and $own) {
    try {
      if ($p.WaitForExit(5000) -and (Test-Path -LiteralPath $Log) -and -not (Get-Process -Name ([IO.Path]::GetFileNameWithoutExtension($Exe)) -ErrorAction SilentlyContinue)) { $ok = $false }
    } catch {}
  }
  if (-not $own -or -not $ok) { Show-Result (-not $ok) }
}
$code = $null
try {
  # hoechstens 256 KB lesen; waehrend des Lesens darf niemand schreiben (FileShare.Read)
  $fs = [System.IO.File]::Open($ScriptFile, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  try {
    if ($fs.Length -gt 262144) { throw 'Das Reparatur-Skript ist zu gross.' }
    $b = New-Object byte[] ([int]$fs.Length)
    $n = 0
    while ($n -lt $b.Length) { $k = $fs.Read($b, $n, $b.Length - $n); if ($k -le 0) { break }; $n += $k }
    if ($n -ne $b.Length) { throw 'Das Reparatur-Skript ist unvollstaendig.' }
  } finally { $fs.Dispose() }
  $sha = [System.Security.Cryptography.SHA256]::Create()
  $h = [System.BitConverter]::ToString($sha.ComputeHash($b)).Replace('-', '')
  $sha.Dispose()
  if ($h -cne $ScriptHash) { throw 'Das Reparatur-Skript wurde veraendert.' }
  $code = (New-Object System.Text.UTF8Encoding($false, $true)).GetString($b)
} catch {
  # nichts veraendert. Erhoeht: ohne Ergebnisdatei beenden (Neustarthelfer: Ergebnis unbekannt, kein Neustart).
  # Ohne Adminrechte: FEHLER ins Protokoll und die bisherige Version wieder starten.
  if (-not $Elevated) {
    $msg = 'FEHLER Reparatur-Skript nicht geladen, nichts veraendert: ' + $_.Exception.Message
    try { $msg | Out-File -LiteralPath $Log -Encoding utf8 } catch {}
    $deadline = (Get-Date).AddSeconds(60)
    while ((Test-OldInstance) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
    if (-not (Test-OldInstance)) { Start-Program ([bool]$Tray) }
  }
  exit 1
}
. ([scriptblock]::Create($code))
";

        private const string RepairScript = @"
$ErrorActionPreference = 'Stop'
$result = $null
$noRestart = $false
$haveLock = $false
$lock = $null
$workTrusted = $false
$target = Split-Path $Exe -Parent
# Textdatei mit einem einzigen Oeffnen lesen, Grenze beim Lesen durchgesetzt; $null, wenn groesser als $max Bytes
function Read-LinesLimited([string]$p, [int]$max) {
  $fs = [System.IO.File]::Open($p, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  try {
    $b = New-Object byte[] ($max + 1)
    $n = 0
    while ($n -lt $b.Length) { $k = $fs.Read($b, $n, $b.Length - $n); if ($k -le 0) { break }; $n += $k }
  } finally { $fs.Dispose() }
  if ($n -gt $max) { return $null }
  $r = New-Object System.IO.StreamReader((New-Object System.IO.MemoryStream($b, 0, $n)), [System.Text.Encoding]::UTF8, $true)
  try { $t = $r.ReadToEnd() } finally { $r.Dispose() }
  $l = New-Object System.Collections.Generic.List[string]
  foreach ($x in $t.Split([char]10)) { $l.Add($x.TrimEnd([char]13)) }
  if ($l.Count -gt 0 -and $l[$l.Count - 1].Length -eq 0) { $l.RemoveAt($l.Count - 1) }
  return ,$l.ToArray()
}
try {
  $deadline = (Get-Date).AddSeconds(60)
  while ((Test-OldInstance) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
  if (Test-OldInstance) { throw 'Dock Pilot wurde nicht beendet.' }
  # im Projektordner (Erstellen.bat neben der EXE) nie etwas zuruecksetzen
  if (Test-Path -LiteralPath (Join-Path $target 'Erstellen.bat')) { throw 'Im Projektordner wird nichts zurueckgesetzt.' }
  # tatsaechliches Token pruefen: erhoeht nur, wenn das Programm es so gestartet hat
  $isAdmin = (New-Object System.Security.Principal.WindowsPrincipal([System.Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
  if ($isAdmin -and -not $Elevated) { throw 'Die Wiederherstellung laeuft unerwartet mit Administratorrechten.' }
  # erhoeht: nur mit ausdruecklicher Freigabe fuer genau diesen Versuch. Dock Pilot erteilt sie erst, wenn der
  # Neustarthelfer bereit ist und die Startbestaetigung geschrieben wurde; ohne Freigabe nichts veraendern.
  if ($Elevated) {
    $released = $false
    $released = ((Read-Small $ReleaseFile) -ceq $ReleaseId)
    if (-not $released) { throw 'Die Wiederherstellung wurde nicht freigegeben.' }
  }
  # dieselbe Sperre wie das Update: nie zwei Wiederherstellungen oder Update und Wiederherstellung gleichzeitig
  $lock = New-Object System.Threading.Mutex($false, $LockName)
  try { $haveLock = $lock.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $haveLock = $true }
  if (-not $haveLock) { throw 'Ein anderes Update laeuft gerade.' }
  # unter der Sperre erneut pruefen: Eine andere Wiederherstellung kann inzwischen fertig sein
  if (-not (Test-Path -LiteralPath (Join-Path $Work 'Wiederherstellung-offen'))) { throw 'Es ist keine Wiederherstellung mehr offen.' }
  $item = Get-Item -LiteralPath $Work -Force
  if ($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) { throw 'Unerwarteter Arbeitsordner.' }
  if ($Elevated) {
    $admins = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')
    $system = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-18')
    $root = [Environment]::GetFolderPath('CommonApplicationData')
    if ((Split-Path $Work -Parent) -ne $root -or (Split-Path $Work -Leaf) -notlike ('DockPilot-Update-' + $TargetId + '-*')) { throw 'Unerwarteter Arbeitsordner.' }
    $o = (Get-Acl -LiteralPath $Work).GetOwner([System.Security.Principal.SecurityIdentifier])
    if (-not ($o -eq $admins -or $o -eq $system)) { throw 'Der Arbeitsordner ist nicht geschuetzt.' }
  }
  # Erhoeht: Arbeitsordner, Journal, Ordner Alt und jede Sicherung muessen den Administratoren oder SYSTEM gehoeren,
  # duerfen keine Umleitung sein und duerfen fuer niemand anderen beschreibbar sein (wirksame ACL, ohne reine
  # Vererbungseintraege). Sonst koennte ein Prozess ohne Adminrechte untergeschobene Dateien zuruecksetzen lassen.
  $trusted = @('S-1-5-32-544', 'S-1-5-18', 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464')
  $writeMask = 0x2 -bor 0x4 -bor 0x10 -bor 0x40 -bor 0x100 -bor 0x10000 -bor 0x40000 -bor 0x80000 -bor 0x10000000 -bor 0x40000000
  function Assert-Protected([string]$p) {
    if (-not $Elevated) { return }
    $it = Get-Item -LiteralPath $p -Force
    if ($it.Attributes -band [System.IO.FileAttributes]::ReparsePoint) { throw ('Unerwartete Umleitung: ' + $p) }
    $acl = Get-Acl -LiteralPath $p
    if ($trusted -notcontains $acl.GetOwner([System.Security.Principal.SecurityIdentifier]).Value) { throw ('Nicht geschuetzt (Besitzer): ' + $p) }
    foreach ($rule in $acl.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier])) {
      if ($rule.AccessControlType -ne [System.Security.AccessControl.AccessControlType]::Allow) { continue }
      if ($rule.PropagationFlags -band [System.Security.AccessControl.PropagationFlags]::InheritOnly) { continue }
      if ($trusted -contains $rule.IdentityReference.Value) { continue }
      if (([int64]$rule.FileSystemRights -band $writeMask) -ne 0) { throw ('Nicht geschuetzt (Schreibrecht fuer ' + $rule.IdentityReference.Value + '): ' + $p) }
    }
  }
  Assert-Protected $Work
  function Restore-File([string]$src, [string]$dst) {
    $tmp = Join-Path (Split-Path $dst -Parent) ('.' + (Split-Path $dst -Leaf) + '.zurueck-' + [Guid]::NewGuid().ToString('N'))
    try {
      $in = [System.IO.File]::Open($src, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
      try {
        $out = [System.IO.File]::Open($tmp, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        try { $in.CopyTo($out); $out.Flush($true) } finally { $out.Dispose() }
        if ((Get-Item -LiteralPath $tmp).Length -ne $in.Length) { throw ('Ruecksicherung von ' + $dst + ' unvollstaendig.') }
      } finally { $in.Dispose() }
      if (Test-Path -LiteralPath $dst) { [System.IO.File]::Replace($tmp, $dst, [NullString]::Value) }
      else { [System.IO.File]::Move($tmp, $dst) }
    } catch {
      Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
      throw
    }
  }
  $allowed = @($Exe, (Join-Path $target $ManualName), (Join-Path $target $ManualEnName))
  $journal = Join-Path $Work 'Wiederherstellung.txt'
  # Journal vollstaendig und streng pruefen, bevor irgendetwas zurueckgesetzt wird (dieselben Regeln wie im Programm,
  # ReadMarker/ReadJournal). Passt etwas nicht: Stand ungeklaert, Merker bleibt, kein Neustart (OFFEN).
  # Drei Formate: Format 2 (Merker ""Journalformat 2"" + Alt-Ordner; Formatzeile, ""Geplant 1..n"", ""Bereit"", Hash,
  # ""Ersetzt"" Pflicht), Format Vorstufe 1.71 (Merker nur Alt-Ordner; ""Bereit"", Hash, ""Ersetzt"" optional), Format 1.69/1.70
  # (Merker nur Alt-Ordner; ohne ""Bereit"" und Hash). Unbekannter Merker oder fehlendes Journal: ungeklaert.
  $noRestart = $true
  $markerFile = Join-Path $Work 'Wiederherstellung-offen'
  Assert-Protected $markerFile
  $mraw = Read-LinesLimited $markerFile 4096
  if ($null -eq $mraw) { throw 'Der Status ist zu gross.' }
  $altDir = Join-Path $Work 'Alt'
  $mlines = @($mraw | ForEach-Object { $_.Trim().TrimStart([char]0xFEFF) } | Where-Object { $_.Length -gt 0 })
  if ($mlines.Count -eq 2 -and $mlines[0] -ceq 'Journalformat 2' -and $mlines[1] -eq $altDir) { $format2 = $true }
  elseif ($mlines.Count -eq 1 -and $mlines[0] -eq $altDir) { $format2 = $false }
  else { throw 'Der Status ist nicht lesbar.' }
  $entries = @()
  $keywords = '^(Bereit$|Journalformat 2$|Geplant |Vorher |Ersetzt )'
  if (-not (Test-Path -LiteralPath $journal -PathType Leaf)) { throw 'Das Wiederherstellungsjournal fehlt.' }
  Assert-Protected $journal
  if (Test-Path -LiteralPath $altDir) { Assert-Protected $altDir }
  $workTrusted = $true
  $lines = Read-LinesLimited $journal 65536
  if ($null -eq $lines) { throw 'Das Wiederherstellungsjournal ist zu gross.' }
  if ($lines.Count -lt 2 -or -not $lines[0].StartsWith('Dock Pilot ') -or -not $lines[0].EndsWith(' - Wiederherstellungsjournal')) { throw 'Das Journal ist nicht lesbar.' }
  $format155 = (-not $format2) -and ($lines -ccontains 'Bereit')
  $withHash = $format2 -or $format155
  $planned = @()
  $i = 1
  if ($format2) {
    if ($lines[1] -cne 'Journalformat 2') { throw 'Das Journal ist nicht lesbar.' }
    $i = 2
  }
  if ($format2) { $first = 'Geplant ' } elseif ($format155) { $first = 'Bereit' } else { $first = 'Vorher ' }
  while ($i -lt $lines.Count -and -not $lines[$i].StartsWith($first)) { if ($lines[$i] -cmatch $keywords) { throw 'Das Journal ist nicht lesbar.' }; $i++ }
  if ($format2) {
    while ($i -lt $lines.Count -and $lines[$i].StartsWith('Geplant ')) {
      if ($lines[$i].Length -gt 4096) { throw 'Das Journal ist nicht lesbar.' }
      if ($lines[$i] -cnotmatch '^Geplant (\d+): Ziel: (.+)$') { throw 'Das Journal ist nicht lesbar.' }
      if ($Matches[1] -ne [string]($planned.Count + 1) -or $allowed -notcontains $Matches[2] -or $planned -contains $Matches[2]) { throw 'Unerwarteter Eintrag im Journal.' }
      $planned += $Matches[2]
      $i++
    }
    if ($planned.Count -eq 0) { throw 'Das Journal ist unvollstaendig.' }
  }
  if ($withHash) {
    if ($i -ge $lines.Count -or $lines[$i] -cne 'Bereit') { throw 'Das Journal ist unvollstaendig.' }
    $i++
  }
  $replacedLast = $true
    for (; $i -lt $lines.Count; $i++) {
      $line = $lines[$i]
      # so lang wird keine gueltige Zeile; begrenzt zugleich die Laufzeit der Muster unten
      if ($line.Length -gt 4096) { throw 'Das Journal ist nicht lesbar.' }
      if ($line -cmatch '^Ersetzt (\d+)$') {
        if ($entries.Count -eq 0 -or $replacedLast -or $Matches[1] -ne $entries[$entries.Count - 1].N) { throw 'Das Journal ist nicht lesbar.' }
        $replacedLast = $true
        continue
      }
      if ($withHash) { $ok = $line -cmatch '^Vorher (\d+): (Sicherung|Neu) \| Ziel: (.+?)(?: \| Sicherungsdatei: .+? \| SHA256: ([0-9A-F]{64}))? \| Hilfsdatei: (.+)$' }
      else { $ok = $line -cmatch '^Vorher (\d+): (Sicherung|Neu) \| Ziel: (.+?)()(?: \| Sicherungsdatei: .+?)? \| Hilfsdatei: (.+)$' }
      if (-not $ok) { throw 'Das Journal ist nicht lesbar.' }
      $e = @{ N = $Matches[1]; Kind = $Matches[2]; Dst = $Matches[3]; Hash = [string]$Matches[4]; Tmp = $Matches[5] }
      # mit Administratorrechten nur Sicherungen mit Pruefsumme aus dem Journal (Format 1.69/1.70 hat keine)
      if ($Elevated -and $e.Kind -eq 'Sicherung' -and $e.Hash.Length -eq 0) { throw 'Die Sicherung stammt aus einer aelteren Version ohne Pruefsumme und wird mit Administratorrechten nicht zurueckgesetzt. Bitte Dock Pilot neu herunterladen.' }
      if ($e.N -ne [string]($entries.Count + 1) -or ($format2 -and $entries.Count -gt 0 -and -not $replacedLast) -or $allowed -notcontains $e.Dst) { throw 'Unerwarteter Eintrag im Journal.' }
      if ($format2 -and ($entries.Count -ge $planned.Count -or $planned[$entries.Count] -ne $e.Dst)) { throw 'Unerwarteter Eintrag im Journal.' }
      if ($withHash) {
        if ($e.Kind -eq 'Sicherung' -and $e.Hash.Length -eq 0) { throw 'Das Journal ist nicht lesbar.' }
        if ($e.Kind -eq 'Neu' -and $line.Contains(' | Sicherungsdatei: ')) { throw 'Das Journal ist nicht lesbar.' }
      }
      if ($e.Kind -eq 'Sicherung') {
        $alt = Join-Path $Work 'Alt'
        $e.Bak = Join-Path $alt $e.N
        # Stromausfall zwischen Kopie und Umbenennen: die vollstaendige .teil-Datei nur mit passender Pruefsumme nehmen
        if (-not (Test-Path -LiteralPath $e.Bak -PathType Leaf) -and $e.Hash.Length -gt 0 -and (Test-Path -LiteralPath ($e.Bak + '.teil') -PathType Leaf)) { $e.Bak = $e.Bak + '.teil' }
        if (-not (Test-Path -LiteralPath $e.Bak -PathType Leaf)) { throw ('Sicherung fehlt: ' + $e.Bak) }
        Assert-Protected $alt
        Assert-Protected $e.Bak
        $bakHash = (Get-FileHash -LiteralPath $e.Bak -Algorithm SHA256).Hash
        if ($e.Hash.Length -gt 0 -and $bakHash -ne $e.Hash) { throw ('Sicherung veraendert: ' + $e.Bak) }
        $e.Hash = $bakHash
      }
      foreach ($x in $entries) { if ($x.Dst -eq $e.Dst) { throw 'Das Journal nennt ein Ziel doppelt.' } }
      $entries += ,$e
      $replacedLast = $false
  }
  # ab hier kann schon eine Datei zurueckgesetzt sein: jeder Abbruch ist OFFEN (Merker bleibt, kein Neustart)
  $failed = @()
  foreach ($e in $entries) {
    $kind = $e.Kind; $dst = $e.Dst; $tmp = $e.Tmp
    try {
      if ($kind -eq 'Sicherung') {
        $bak = $e.Bak
        $same = (Test-Path -LiteralPath $dst) -and ((Get-FileHash -LiteralPath $dst -Algorithm SHA256).Hash -eq $e.Hash)
        if (-not $same) { Restore-File $bak $dst }
      } elseif (Test-Path -LiteralPath $dst) {
        Remove-Item -LiteralPath $dst -Force
      }
      if ((Split-Path $tmp -Parent) -eq $target -and (Split-Path $tmp -Leaf) -like ('.' + (Split-Path $dst -Leaf) + '.update-*')) {
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
      }
    } catch { $failed += ($dst + ': ' + $_.Exception.Message) }
  }
  if ($failed.Count -gt 0) { $noRestart = $true; throw ('Wiederherstellung unvollstaendig (' + ($failed -join '; ') + ').') }
  Remove-Item -LiteralPath (Join-Path $Work 'Wiederherstellung-offen') -Force
  # vollstaendig zurueckgesetzt und Merker entfernt: Neustart erlaubt
  $noRestart = $false
  $result = 'ZURUECK Die vorherige Version wurde wiederhergestellt.'
} catch {
  if ($noRestart) { $result = 'OFFEN ' + $_.Exception.Message } else { $result = 'FEHLER ' + $_.Exception.Message }
}
if ($haveLock) { try { $lock.ReleaseMutex() } catch {} }
if ($Elevated) {
  # Ergebnis nur in einen gepruefen Arbeitsordner; sonst ohne Ergebnisdatei beenden (Neustarthelfer: Ergebnis unbekannt,
  # kein Neustart)
  if (-not $workTrusted) { if ($haveLock) { try { $lock.ReleaseMutex() } catch {} }; exit 1 }
  try { Publish-WorkResult $result } catch {}
} else {
  try { $result | Out-File -LiteralPath $Log -Encoding utf8 } catch { $noRestart = $true }
  if ($result.StartsWith('ZURUECK')) { Remove-Item -LiteralPath $Work -Recurse -Force -ErrorAction SilentlyContinue }
  if (-not $noRestart -and -not (Test-OldInstance)) {
    if ($Tray) { Start-Program $true }
    else { Start-Program $false }
  }
}
";

        private const string RestartScript = @"
# Startzeit ueber OpenProcess 0x1000 und GetProcessTimes (ab 1.99, globale Vorgabe vom 08.12.2026): Process.StartTime
# braucht vollen Zugriff und scheitert ohne Adminrechte bei einer alten Instanz mit Adminrechten, die dann faelschlich
# als laufend galt. Gehoert die Prozess-ID inzwischen einem anderen Programm, ist die alte Instanz beendet.
function Get-OldStartTicks {
  try {
    if (-not ('DockPilotStartzeit.Zeit' -as [type])) {
      $sz = '[DllImport(""kernel32.dll"")] public static extern IntPtr OpenProcess(int access, bool inherit, int pid); [DllImport(""kernel32.dll"")] public static extern bool CloseHandle(IntPtr handle); [DllImport(""kernel32.dll"")] public static extern bool GetProcessTimes(IntPtr handle, out long creation, out long exit, out long kernel, out long user);'
      Add-Type -MemberDefinition $sz -Name 'Zeit' -Namespace 'DockPilotStartzeit' | Out-Null
    }
    $h = [DockPilotStartzeit.Zeit]::OpenProcess(0x1000, $false, $ProcessId)
    if ($h -eq [IntPtr]::Zero) { return $null }
    try {
      $c = 0L; $e = 0L; $kt = 0L; $u = 0L
      if ([DockPilotStartzeit.Zeit]::GetProcessTimes($h, [ref]$c, [ref]$e, [ref]$kt, [ref]$u)) { return [DateTime]::FromFileTimeUtc($c).Ticks }
      return $null
    } finally { [void][DockPilotStartzeit.Zeit]::CloseHandle($h) }
  } catch { return $null }
}
# alte Instanz an Prozess-ID und Startzeit erkennen (eine wiederverwendete Prozess-ID gilt nicht als alte Instanz);
# Startzeit nicht lesbar = gilt weiter als laufend (vorsichtig)
function Test-OldInstance {
  $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
  if (-not $p) { return $false }
  if ($p.ProcessName -ne [System.IO.Path]::GetFileNameWithoutExtension($Exe)) { return $false }
  if ($ProcessStart -le 0) { return $true }
  $t = Get-OldStartTicks
  if ($t -ne $null) { return ($t -eq $ProcessStart) }
  try { return ($p.StartTime.ToUniversalTime().Ticks -eq $ProcessStart) } catch { return $true }
}
# Steuerdatei aus dem Temp-Ordner (Startdatei, Bestaetigung, Freigabe): einmal oeffnen und aus demselben Stream
# hoechstens 257 Bytes lesen; mehr als 256 Bytes oder nicht lesbar = ungueltig ($null)
function Read-Small([string]$p) {
  try {
    $fs = [System.IO.File]::Open($p, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
      $b = New-Object byte[] 257
      $n = 0
      while ($n -lt 257) { $k = $fs.Read($b, $n, 257 - $n); if ($k -le 0) { break }; $n += $k }
    } finally { $fs.Dispose() }
    if ($n -gt 256) { return $null }
    return [System.Text.Encoding]::ASCII.GetString($b, 0, $n).Trim()
  } catch { return $null }
}
# Ergebnis im Arbeitsordner je Versuch als Letztes atomar veroeffentlichen: erst .teil, dann umbenennen
function Publish-WorkResult([string]$text) {
  $final = Join-Path $Work ('Update-' + $AttemptId + '.log')
  $tmp = $final + '.teil'
  Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
  $text | Out-File -LiteralPath $tmp -Encoding utf8 -ErrorAction Stop
  Move-Item -LiteralPath $tmp -Destination $final -Force -ErrorAction Stop
}
# Ergebnis dieses Versuchs selbst anzeigen (fuer wiederhergestellte Fassungen ohne Versuchskennung): hoechstens 16 KB
# aus der eigenen Ergebnisdatei, ohne die gemeinsame Update.log anzufassen
function Show-Result([bool]$failed) {
  $text = $null
  try {
    $fs = [System.IO.File]::Open($Log, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
      $b = New-Object byte[] 16385
      $n = 0
      while ($n -lt 16385) { $k = $fs.Read($b, $n, 16385 - $n); if ($k -le 0) { break }; $n += $k }
    } finally { $fs.Dispose() }
    if ($n -le 16384) { $text = (New-Object System.Text.UTF8Encoding($false)).GetString($b, 0, $n).TrimStart([char]0xFEFF).Trim() }
  } catch {}
  if (-not $text) { $text = 'OFFEN Ergebnis des Updates unbekannt.' }
  $icon = 'Warning'
  if ($text -match '^OK ') { $icon = 'Information' }
  if ($failed) {
    if ($icon -eq 'Information') { $text = $MsgDone }
    $text += ""`n`n"" + $MsgStart
    $icon = 'Warning'
  }
  $text = $text -replace '^(OK|FEHLER|ZURUECK|OFFEN) ', ''
  try {
    Add-Type -AssemblyName System.Windows.Forms
    [void][System.Windows.Forms.MessageBox]::Show($text, 'Dock Pilot', 'OK', $icon)
  } catch {}
}
# Neustart mit --nach-update und Versuchskennung. Nach einer Wiederherstellung ($LegacyFallback) kann die EXE aelter
# als 1.71 sein und kennt keine Kennung: Dann normal starten und das Ergebnis dieses Versuchs hier anzeigen. Die
# gemeinsame Update.log der aelteren Fassungen wird nicht mehr beschrieben (parallele Versuche ueberschreiben sich nicht).
function Start-Program([bool]$tray) {
  $modern = $true
  # erhoeht liegt das Ergebnis im geschuetzten Ordner, den erst 1.110 kennt; aeltere Fassungen: hier anzeigen
  $min = '1.71'
  if ($SafeTemp) { $min = '1.110' }
  if ($LegacyFallback) { try { $modern = ([Version][System.Diagnostics.FileVersionInfo]::GetVersionInfo($Exe).FileVersion) -ge [Version]$min } catch { $modern = $false } }
  $a = @()
  $own = $modern -and $AttemptId
  if ($own) {
    $a = @('--nach-update', $AttemptId)
  }
  if ($tray) { $a += '/tray' }
  $s = @{ FilePath = $Exe; PassThru = $true; ErrorAction = 'Stop' }
  if ($a.Count -gt 0) { $s.ArgumentList = $a }
  # Start gescheitert (z. B. von Windows-Sicherheit blockiert, ab 1.110) oder gleich wieder beendet, ohne das Ergebnis
  # abzuholen: selbst melden, sonst waere Dock Pilot nach dem Update ohne Hinweis weg. Kein weiterer Startversuch.
  $ok = $true
  $p = $null
  try { $p = Start-Process @s } catch { $ok = $false }
  if ($ok -and $own) {
    try {
      if ($p.WaitForExit(5000) -and (Test-Path -LiteralPath $Log) -and -not (Get-Process -Name ([IO.Path]::GetFileNameWithoutExtension($Exe)) -ErrorAction SilentlyContinue)) { $ok = $false }
    } catch {}
  }
  if (-not $own -or -not $ok) { Show-Result (-not $ok) }
}
$ErrorActionPreference = 'SilentlyContinue'
# Laeuft der Helfer mit Administratorrechten (keine normalen Rechte auf diesem System), uebersetzt Add-Type im geschuetzten
# Ordner statt im Temp-Ordner. Beide Typen vor dem Neustart laden, dann die Umgebung zuruecksetzen: Dock Pilot erbt sie.
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
if ($SafeTemp) {
  $env:TEMP = $SafeTemp
  $env:TMP = $SafeTemp
  [void](Get-OldStartTicks)
}
# Startbestaetigung abwarten: Dock Pilot schreibt nach dem Start des erhoehten Skripts dessen Prozess-ID in $StartFile
# (oder ABBRUCH). Endet Dock Pilot ohne Bestaetigung bzw. kommt ABBRUCH, wurde nichts Erhoehtes gestartet: beenden.
$Installer = 0
# Bereitschaft melden: erst danach startet Dock Pilot das erhoehte Skript
try { 'bereit' | Out-File -LiteralPath $ReadyFile -Encoding ascii } catch {}
$end = (Get-Date).AddMinutes(15)
while ((Get-Date) -lt $end) {
  if (Test-Path -LiteralPath $StartFile) {
    $s = [string](Read-Small $StartFile)
    Remove-Item -LiteralPath $StartFile -Force
    if ($s.Trim() -match '^[0-9]{1,10}$') { $Installer = [int]$s.Trim() }
    break
  }
  if (-not (Test-OldInstance)) {
    Start-Sleep -Milliseconds 500
    if (-not (Test-Path -LiteralPath $StartFile)) { break }
  } else { Start-Sleep -Milliseconds 250 }
}
if ($Installer -le 0) { exit }
# Handle auf genau diesen Prozess oeffnen (SYNCHRONIZE | QUERY_LIMITED_INFORMATION, auch fuer erhoehte Prozesse
# erlaubt). Dock Pilot haelt seinen eigenen Handle offen, bis diese Bestaetigung da ist: Die Prozess-ID kann bis
# dahin nicht neu vergeben werden, danach haelt dieser Handle den Prozess fest.
$hInst = [IntPtr]::Zero
$k32 = $null
$waitNote = $null
try {
  $sig = '[DllImport(""kernel32.dll"", SetLastError = true)] public static extern IntPtr OpenProcess(int access, bool inherit, int pid); [DllImport(""kernel32.dll"", SetLastError = true)] public static extern uint WaitForSingleObject(IntPtr handle, int ms); [DllImport(""kernel32.dll"")] public static extern bool CloseHandle(IntPtr handle); [DllImport(""kernel32.dll"")] public static extern bool GetProcessTimes(IntPtr handle, out long creation, out long exit, out long kernel, out long user);'
  $k32 = Add-Type -MemberDefinition $sig -Name 'Warten' -Namespace 'DockPilotNeustart' -PassThru
  $hInst = $k32::OpenProcess(0x00101000, $false, $Installer)
  if ($hInst -eq [IntPtr]::Zero) { $waitNote = 'Kein Zugriff auf das Update (Windows-Fehler ' + [System.Runtime.InteropServices.Marshal]::GetLastWin32Error() + '), Rueckfall auf die Prozess-ID.' }
} catch { $waitNote = 'Warten ueber Handle nicht moeglich, Rueckfall auf die Prozess-ID: ' + $_.Exception.Message }
if ($SafeTemp) {
  $env:TEMP = $oldTemp
  $env:TMP = $oldTmp
}
# Startzeit des erhoehten Skripts merken (ueber den Handle bzw. OpenProcess 0x1000), damit im Rueckfall auf die
# Prozess-ID ein Prozess mit anderer Startzeit nicht als das Update gilt
function Get-StartTicks([IntPtr]$h) {
  if ($h -eq [IntPtr]::Zero -or -not $k32) { return $null }
  $c = 0L; $e = 0L; $kt = 0L; $u = 0L
  if ($k32::GetProcessTimes($h, [ref]$c, [ref]$e, [ref]$kt, [ref]$u)) { return $c }
  return $null
}
function Get-InstallerTicks {
  if ($hInst -ne [IntPtr]::Zero) { return (Get-StartTicks $hInst) }
  if (-not $k32) { return $null }
  $hq = $k32::OpenProcess(0x1000, $false, $Installer)
  if ($hq -eq [IntPtr]::Zero) { return $null }
  try { return (Get-StartTicks $hq) } finally { [void]$k32::CloseHandle($hq) }
}
$instTicks = Get-InstallerTicks
# Kein Handle (z. B. UAC mit einem anderen Administratorkonto): Rueckfall auf die Prozess-ID. Bis zur Bestaetigung
# haelt Dock Pilot seinen eigenen Handle offen; die Prozess-ID kann bis dahin nicht neu vergeben werden.
# Empfang bestaetigen: erst danach gibt Dock Pilot das erhoehte Skript frei
try { [string]$Installer | Out-File -LiteralPath $AckFile -Encoding ascii } catch { exit }
# $true = laeuft noch. Liegt das Ergebnis dieses Versuchs vor, ist das Skript fertig (es schreibt es als Letztes).
# WAIT_OBJECT_0 (0) = beendet, WAIT_TIMEOUT (258) = laeuft; WAIT_FAILED: Fehlercode merken und ab dann ueber die
# Prozess-ID pruefen. Im Rueckfall gilt ein Prozess mit anderer Startzeit nicht als das Update.
$workLog = Join-Path $Work ('Update-' + $AttemptId + '.log')
$unclearEnd = $null
# $endConfirmed: Ende des Updates belegt (Ergebnisdatei, Handle signalisiert, kein Prozess mit der ID, andere
# Startzeit). Nur dann darf der Versuchsordner geloescht werden; sonst bleibt er fuer die spaetere Bereinigung.
$endConfirmed = $false
function Test-Installer {
  if (Test-Path -LiteralPath $workLog) { $script:endConfirmed = $true; return $false }
  if ($hInst -ne [IntPtr]::Zero) {
    $r = $k32::WaitForSingleObject($hInst, 0)
    if ($r -eq 0) { $script:endConfirmed = $true; return $false }
    if ($r -eq 258) { return $true }
    $script:waitNote = 'Warten auf das Update fehlgeschlagen (Windows-Fehler ' + [System.Runtime.InteropServices.Marshal]::GetLastWin32Error() + '), Rueckfall auf die Prozess-ID.'
    try { [void]$k32::CloseHandle($hInst) } catch {}
    $script:hInst = [IntPtr]::Zero
  }
  $p = Get-Process -Id $Installer -ErrorAction SilentlyContinue
  if (-not $p) { $script:endConfirmed = $true; return $false }
  # Startzeiten vergleichbar: andere Startzeit = Update beendet, gleiche = laeuft noch. Laesst sich die Startzeit jetzt
  # nicht mehr lesen (auch wenn sie anfangs lesbar war), ist die Identitaet ungeklaert wie ohne Startzeit (ab 1.98,
  # globale Vorgabe vom 07.12.2026; bis 1.97 wartete der Helfer dann bis zu 15 Minuten).
  if ($instTicks -ne $null) {
    $now = Get-InstallerTicks
    if ($now -ne $null) { if ($now -ne $instTicks) { $script:endConfirmed = $true; return $false }; return $true }
  }
  # Identitaet ungeklaert (kein Handle, Startzeiten nicht vergleichbar): Ein Prozess mit dieser ID beweist nichts. Dann zaehlt nur
  # noch die Ergebnisdatei dieses Versuchs (oben); kommt sie nicht innerhalb einer kurzen Frist, endet das Warten,
  # und ohne Ergebnis wird ein unklarer Zustand gemeldet (kein Neustart). Nur wenn gar kein Prozess mit dieser ID
  # mehr laeuft, ist das Update sicher beendet (siehe oben).
  if (-not $waitNote) { $script:waitNote = 'Das Update liess sich nur ueber die Prozess-ID verfolgen.' }
  if ($script:unclearEnd -eq $null) { $script:unclearEnd = (Get-Date).AddMinutes(2) }
  return ((Get-Date) -lt $script:unclearEnd)
}
# Neustart erst nach bestaetigtem Ende des Installers; bei Fristablauf Fehler melden und nicht starten
$end = (Get-Date).AddMinutes(15)
$finished = $false
while ((Get-Date) -lt $end) {
  if (-not (Test-Installer)) { $finished = $true; break }
  Start-Sleep -Milliseconds 500
}
if ($hInst -ne [IntPtr]::Zero) { try { [void]$k32::CloseHandle($hInst) } catch {} }
if (-not $finished) {
  $msg = 'FEHLER Das Update ist nach 15 Minuten nicht fertig geworden. Dock Pilot wurde nicht neu gestartet.'
  if ($waitNote) { $msg += ' ' + $waitNote }
  $msg | Out-File -LiteralPath $Log -Encoding utf8
  exit
}
Start-Sleep -Milliseconds 300
$text = $null
try {
  $fs = [System.IO.File]::Open($workLog, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
  try {
    $b = New-Object byte[] 16385
    $n = 0
    while ($n -lt 16385) { $k = $fs.Read($b, $n, 16385 - $n); if ($k -le 0) { break }; $n += $k }
  } finally { $fs.Dispose() }
  if ($n -le 16384) { $text = (New-Object System.Text.UTF8Encoding($false)).GetString($b, 0, $n).TrimStart([char]0xFEFF) }
} catch {}
if ($text) { $text = $text.Trim() }
# Versuchsordner (Eingabedateien des Updates) nur bei belegtem Ende loeschen: Laeuft das Update moeglicherweise noch,
# bleibt er erhalten und wird spaeter von der Bereinigung entfernt
if ($Attempt -and $endConfirmed) { Remove-Item -LiteralPath $Attempt -Recurse -Force }
# Neustart nur bei eindeutigem Abschluss: installiert (OK) oder nichts veraendert bzw. vollstaendig zurueckgesetzt (FEHLER)
$clear = $text -and ($text -match '^(OK|FEHLER|ZURUECK) ') -and -not (Test-Path -LiteralPath (Join-Path $Work 'Wiederherstellung-offen'))
if (-not $clear) {
  if (-not $text) { $text = 'OFFEN Ergebnis des Updates unbekannt.'; if ($waitNote) { $text += ' ' + $waitNote } }
  ($text + ' Dock Pilot wurde nicht neu gestartet.') | Out-File -LiteralPath $Log -Encoding utf8
  exit
}
$text | Out-File -LiteralPath $Log -Encoding utf8
# alte Instanz muss beendet sein (Ladefehler kommen sehr frueh)
$deadline = (Get-Date).AddSeconds(60)
while ((Test-OldInstance) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
if (Test-OldInstance) {
  ($text + ' Dock Pilot wurde nicht neu gestartet, weil die alte Instanz noch laeuft.') | Out-File -LiteralPath $Log -Encoding utf8
  exit
}
if ($Tray) { Start-Program $true }
else { Start-Program $false }
";
    }

    internal enum UpdateKind { Unknown, Current, Available, Failed, Checking }

    /// <summary>Stand der Update-Prüfung für das Info-Fenster (Vorlage: Wake on LAN).</summary>
    internal sealed class UpdateStatus
    {
        public readonly UpdateKind Kind;
        public readonly string Title, Detail;
        /// <summary>Ausführlicher Text zur zweiten Zeile (hinter „Details“), null = keiner.</summary>
        public string More;
        public UpdateStatus(UpdateKind kind, string title, string detail) { Kind = kind; Title = title; Detail = detail ?? ""; }
    }

    /// <summary>Kleiner JSON-Leser für die Antwort von GitHub (Objekte, Listen, Texte, Zahlen, true/false/null).</summary>
    internal static class MiniJson
    {
        public static object Parse(string json)
        {
            int i = 0;
            object value = Value(json, ref i, 0);
            Skip(json, ref i);
            if (i != json.Length) throw new FormatException("JSON: Zeichen nach dem Ende");
            return value;
        }

        /// <summary>Text eines Feldes oder null.</summary>
        public static string Text(Dictionary<string, object> obj, string key)
        {
            object v;
            return obj != null && obj.TryGetValue(key, out v) ? v as string : null;
        }

        private static void Skip(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
        }

        private static object Value(string s, ref int i, int depth)
        {
            if (depth > 64) throw new FormatException("JSON: zu tief verschachtelt");
            Skip(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON: unerwartetes Ende");
            char c = s[i];
            if (c == '{')
            {
                Dictionary<string, object> obj = new Dictionary<string, object>(StringComparer.Ordinal);
                i++;
                Skip(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return obj; }
                while (true)
                {
                    Skip(s, ref i);
                    if (i >= s.Length || s[i] != '"') throw new FormatException("JSON: Name erwartet");
                    string key = Str(s, ref i);
                    Skip(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException("JSON: Doppelpunkt erwartet");
                    i++;
                    obj[key] = Value(s, ref i, depth + 1);
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return obj; }
                    throw new FormatException("JSON: Komma oder } erwartet");
                }
            }
            if (c == '[')
            {
                List<object> list = new List<object>();
                i++;
                Skip(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return list; }
                while (true)
                {
                    list.Add(Value(s, ref i, depth + 1));
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return list; }
                    throw new FormatException("JSON: Komma oder ] erwartet");
                }
            }
            if (c == '"') return Str(s, ref i);
            if (Word(s, ref i, "true")) return true;
            if (Word(s, ref i, "false")) return false;
            if (Word(s, ref i, "null")) return null;
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (i == start) throw new FormatException("JSON: unbekannter Wert");
            double d;
            if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                throw new FormatException("JSON: ungültige Zahl");
            return d;
        }

        private static bool Word(string s, ref int i, string word)
        {
            if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0) return false;
            i += word.Length;
            return true;
        }

        private static string Str(string s, ref int i)
        {
            i++; // "
            StringBuilder sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("JSON: unvollständiges \\u");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: throw new FormatException("JSON: ungültiges Escape");
                }
            }
            throw new FormatException("JSON: Text nicht abgeschlossen");
        }
    }
}