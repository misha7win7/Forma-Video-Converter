using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

namespace Forma
{
    internal static class Components
    {
        public static readonly string Home = AppDomain.CurrentDomain.BaseDirectory;
#if PORTABLE
        public static readonly bool Portable = true;
        public static readonly string Root = Path.Combine(Home, "Data");
        public static readonly string Folder = Path.Combine(Home, "tools");
#else
        public static readonly bool Portable = false;
        public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FormaVideo");
        public static readonly string Folder = Path.Combine(Root, "tools");
#endif
        public static readonly string Output = Path.Combine(Home, "Output");

        // Paths inside the package stay valid when the USB drive letter changes.
        public static string PackPath(string path)
        {
            if (!Portable || String.IsNullOrEmpty(path)) return path;
            if (path.Equals(Home.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)) return @".\";
            return path.StartsWith(Home,StringComparison.OrdinalIgnoreCase) ? @".\" + path.Substring(Home.Length) : path;
        }

        public static string ExpandPath(string path)
        {
            if (!Portable || String.IsNullOrEmpty(path) || !path.StartsWith(@".\")) return path;
            try {
                string full = Path.GetFullPath(Path.Combine(Home,path));
                return full.StartsWith(Home,StringComparison.OrdinalIgnoreCase) ? full : null;
            } catch (Exception) { return null; }
        }

        static bool Missing(string file) { return !File.Exists(Path.Combine(Folder, file)); }

#if PREPARE
        public static void Main()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Ensure(true, CancellationToken.None, (name,p) => { if (!p.HasValue) Console.WriteLine(name); });
        }
#endif

        public static bool Needed(bool online)
        {
            return Missing("ffprobe.exe") || Missing("ffmpeg.exe") ||
                (online && (Missing("yt-dlp.exe") || Missing("deno.exe")));
        }

        // A copy of the exe on a different PC can also install the pinned components.
        public static void Ensure(bool online, CancellationToken token, Action<string,double?> progress)
        {
            Directory.CreateDirectory(Folder);
            if (Missing("ffmpeg.exe") || Missing("ffprobe.exe"))
                Fetch("FFmpeg", "https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip",
                    "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd", token, progress, "ffmpeg.exe", "ffprobe.exe", "LICENSE");
            if (online && Missing("yt-dlp.exe"))
                Fetch("yt-dlp", "https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp.exe",
                    "4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6", token, progress, "yt-dlp.exe");
            if (online && Missing("deno.exe"))
                Fetch("Deno", "https://github.com/denoland/deno/releases/download/v2.9.10/deno-x86_64-pc-windows-msvc.zip",
                    "a450f28de01bcad49005eb4a1963883e871c19a0a1f642292882e5d079f3482d", token, progress, "deno.exe");
        }

        static void Fetch(string name, string url, string hash, CancellationToken token,
                          Action<string,double?> progress, params string[] files)
        {
            string status = "Загружаю компонент " + name;
            progress(status, null);
            string staging = Path.Combine(Folder, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                string download = Path.Combine(staging, "package");
                var request = (HttpWebRequest)WebRequest.Create(url);
                request.UserAgent = "Forma/1.0";
                request.Timeout = 90000;
                request.ReadWriteTimeout = 90000;
                using (token.Register(request.Abort))
                using (var response = request.GetResponse())
                using (var src = response.GetResponseStream())
                using (var dst = File.Create(download))
                {
                    byte[] data = new byte[131072];
                    int n;
                    long next = 0;
                    while ((n = src.Read(data, 0, data.Length)) != 0)
                    {
                        token.ThrowIfCancellationRequested();
                        dst.Write(data, 0, n);
                        if (response.ContentLength > 0 && dst.Length >= next) {
                            progress(status, 100.0 * dst.Length / response.ContentLength);
                            next = dst.Length + 524288;
                        }
                    }
                }
                using (var sha = SHA256.Create())
                using (var package = File.OpenRead(download))
                {
                    if (BitConverter.ToString(sha.ComputeHash(package)).Replace("-", "").ToLowerInvariant() != hash)
                        throw new MediaError("Не удалось проверить компонент " + name + ". Повторите попытку.");
                }
                token.ThrowIfCancellationRequested();
                if (url.EndsWith(".zip"))
                {
                    using (var package = ZipFile.OpenRead(download))
                    foreach (var entry in package.Entries)
                        if (Array.IndexOf(files,entry.Name) >= 0)
                            entry.ExtractToFile(Path.Combine(staging,entry.Name));
                }
                else File.Move(download, Path.Combine(staging,files[0]));
                foreach (string file in files)
                {
                    string tmp = Path.Combine(staging,file);
                    if (File.Exists(tmp) && Missing(file)) File.Move(tmp,Path.Combine(Folder,file));
                }
            }
            catch (WebException) {
                token.ThrowIfCancellationRequested();
                throw new MediaError("Не удалось получить " + name + " с GitHub. Проверьте подключение к интернету.");
            }
            finally { try { Directory.Delete(staging,true); } catch (IOException) {} catch (UnauthorizedAccessException) {} }
        }
    }
}
