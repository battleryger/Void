using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace VoidApp
{
    // Gets new versions from the project's GitHub releases. Runs only when you press the button and sends nothing about your PC.
    static class Updater
    {
        const string Api = "https://api.github.com/repos/battleryger/Void/releases/latest", Prefix = "https://github.com/battleryger/Void/releases/download/";
        public class Release { public Version Version; public string Url, Sha; }
        public static Version Current { get { return Assembly.GetExecutingAssembly().GetName().Version; } }
        static string Me { get { return Assembly.GetExecutingAssembly().Location; } }

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            var w = new WebClient(); w.Headers["User-Agent"] = "Void-updater"; return w;
        }
        // Returns null when there is nothing newer.
        public static Release Check()
        {
            string j;
            try { using (WebClient w = Client()) j = Encoding.UTF8.GetString(w.DownloadData(Api)); }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.NotFound) throw new Exception("No release has been published on GitHub yet.");
                throw new Exception("Couldn't reach GitHub. Check your internet connection and try again.");
            }
            Match tag = Regex.Match(j, "\"tag_name\"\\s*:\\s*\"[vV]?(\\d+(?:\\.\\d+){1,3})\"");
            if (!tag.Success) throw new Exception("The latest release's tag isn't a version number like v1.2.0.");
            var rel = new Release(); rel.Version = Full(new Version(tag.Groups[1].Value)); if (rel.Version <= Current) return null;
            Match url = Regex.Match(j, "\"browser_download_url\"\\s*:\\s*\"(" + Regex.Escape(Prefix) + "[^\"\\\\]*/Void\\.exe)\"");
            if (!url.Success) throw new Exception("Version " + rel.Version.ToString(3) + " is out, but its release has no Void.exe attached.");
            rel.Url = url.Groups[1].Value;
            // The checksum of this file sits just before its download address.
            MatchCollection d = Regex.Matches(j.Substring(0, url.Index), "\"digest\"\\s*:\\s*\"sha256:([0-9a-fA-F]{64})\""); int name = j.LastIndexOf("\"name\"", url.Index);
            if (d.Count > 0 && d[d.Count - 1].Index > name) rel.Sha = d[d.Count - 1].Groups[1].Value;
            return rel;
        }
        static Version Full(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision)); }

        // Downloads, checks and swaps in the new version. The running copy is only renamed, so a failure can be rolled back.
        public static void Install(Release r)
        {
            string fresh = Me + ".new", old = Me + ".old"; byte[] data;
            using (WebClient w = Client()) data = w.DownloadData(r.Url);
            if (r.Sha != null) using (SHA256 s = SHA256.Create()) if (!string.Equals(BitConverter.ToString(s.ComputeHash(data)).Replace("-", ""), r.Sha, StringComparison.OrdinalIgnoreCase)) throw new Exception("The download was damaged, so nothing was changed. Try again.");
            File.WriteAllBytes(fresh, data);
            try
            {
                AssemblyName n; try { n = AssemblyName.GetAssemblyName(fresh); } catch { throw new Exception("The file on GitHub isn't a working copy of Void, so nothing was changed."); }
                if (n.Name != "Void") throw new Exception("The file on GitHub isn't Void, so nothing was changed.");
                if (n.Version != r.Version) throw new Exception("The release is tagged " + r.Version.ToString(3) + " but its Void.exe is version " + n.Version.ToString(3) + ". Nothing was changed.");
                if (File.Exists(old)) File.Delete(old); File.Move(Me, old);
                try { File.Move(fresh, Me); } catch { File.Move(old, Me); throw; }
            }
            finally { if (File.Exists(fresh)) File.Delete(fresh); }
            if (File.Exists(Integration.Installed) && !string.Equals(Me, Integration.Installed, StringComparison.OrdinalIgnoreCase)) File.Copy(Me, Integration.Installed, true);
        }
        public static void Relaunch() { Process.Start(new ProcessStartInfo(Me, "--after " + Process.GetCurrentProcess().Id) { UseShellExecute = true }); }
        // First thing the new version does: wait for the old one to close, then clear it away.
        public static bool Finish(string[] args)
        {
            int i = Array.IndexOf(args, "--after"), pid; if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out pid)) return false;
            try { using (Process p = Process.GetProcessById(pid)) p.WaitForExit(15000); } catch { }
            for (int n = 0; n < 10; n++) try { if (File.Exists(Me + ".old")) File.Delete(Me + ".old"); break; } catch { System.Threading.Thread.Sleep(300); }
            return true;
        }
    }
}
