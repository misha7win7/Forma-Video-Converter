using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace Forma
{
    internal sealed class MediaError : Exception
    {
        public MediaError(string message) : base(message) {}
    }

    // Keep the downloader and all of its children in one cancellable Windows job.
    internal sealed class ChildJob : IDisposable
    {
        [DllImport("kernel32.dll")] static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int type, IntPtr info, uint size);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        IntPtr handle;
        public ChildJob()
        {
            handle = CreateJobObject(IntPtr.Zero, null);
            if (handle == IntPtr.Zero) return;
            // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, x64, LimitFlags = KILL_ON_JOB_CLOSE
            byte[] data = new byte[144];
            data[17] = 0x20;
            var ptr = Marshal.AllocHGlobal(data.Length);
            try
            {
                Marshal.Copy(data, 0, ptr, data.Length);
                if (!SetInformationJobObject(handle, 9, ptr, (uint)data.Length)) Dispose();
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }
        public bool Attach(Process process)
        {
            return handle != IntPtr.Zero && AssignProcessToJobObject(handle, process.Handle);
        }
        public void Dispose()
        {
            var h = Interlocked.Exchange(ref handle, IntPtr.Zero);
            if (h != IntPtr.Zero) CloseHandle(h);
        }
    }

    internal static class Processes
    {
        // Windows CommandLineToArgvW escaping. No command interpreter is involved.
        public static string Quote(string arg)
        {
            return "\"" + Regex.Replace(arg, "(\\\\*)(\"|$)", m =>
                new string('\\', m.Groups[1].Length * 2) + (m.Groups[2].Value == "\"" ? "\\\"" : "")) + "\"";
        }

        public static void Run(string program, IEnumerable<string> arguments, string work,
            CancellationToken token, Action<string> read)
        {
            string binary = Path.Combine(Components.Folder, program + ".exe");
            if (!File.Exists(binary)) throw new MediaError("Не найден " + program + ". Проверьте компоненты приложения.");
            token.ThrowIfCancellationRequested();
            using (var job = new ChildJob())
            using (var process = new Process())
            {
                var info = new ProcessStartInfo(binary, string.Join(" ", arguments.Select(Quote))) {
                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = work,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                };
                info.EnvironmentVariables["DENO_NO_UPDATE_CHECK"] = "1";
                info.EnvironmentVariables["PYTHONUTF8"] = "1";
                if (Components.Portable && program=="yt-dlp")
                {
                    // This private job directory is removed on success, failure and cancellation.
                    info.EnvironmentVariables["DENO_DIR"] = Path.Combine(work,"deno-cache");
                    info.EnvironmentVariables["TEMP"] = work;
                    info.EnvironmentVariables["TMP"] = work;
                    info.EnvironmentVariables["XDG_CACHE_HOME"] = work;
                }
                process.StartInfo = info;
                var errors = new StringBuilder();
                process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) {
                    if (e.Data == null) return;
                    if (errors.Length > 12000) errors.Remove(0, errors.Length - 6000);
                    errors.AppendLine(e.Data);
                };
                process.Start();
                bool attached = job.Attach(process);
                using (token.Register(delegate {
                    if (attached) job.Dispose();
                    else try { process.Kill(); } catch { }
                }))
                {
                    process.BeginErrorReadLine();
                    string line;
                    while ((line = process.StandardOutput.ReadLine()) != null) read(line);
                    process.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    if (process.ExitCode != 0) throw new MediaError(Explain(program, errors.ToString()));
                }
            }
        }

        static string Explain(string name, string message)
        {
            string log = message.ToLowerInvariant();
            if (log.Contains("no space left") || log.Contains("disk full")) return "Недостаточно места в папке сохранения.";
            if (log.Contains("permission denied") || log.Contains("access is denied")) return "Нет доступа к файлу. Проверьте папку сохранения.";
            if (name == "yt-dlp")
            {
                if (log.Contains("unsupported url") || log.Contains("not a valid url")) return "Сайт не поддерживается. Укажите прямую ссылку на видео или выберите файл.";
                if (log.Contains("sign in") || log.Contains("login") || log.Contains("private video") || log.Contains("cookies") || log.Contains("age-restricted"))
                    return "Сайт требует вход или подтверждение. Выберите доступное публичное видео.";
                if (log.Contains("drm")) return "Этот материал защищён от скачивания.";
                if (log.Contains("unavailable") || log.Contains("404")) return "Видео недоступно. Проверьте ссылку.";
                if (log.Contains("403") || log.Contains("429")) return "Сайт отклонил загрузку. Попробуйте позже или выберите файл с компьютера.";
                if (log.Contains("requested format")) return "Нет подходящего потока. Попробуйте другой формат или разрешение.";
                if (log.Contains("timed out") || log.Contains("connection") || log.Contains("resolve") || log.Contains("getaddrinfo"))
                    return "Не удаётся подключиться к сайту. Проверьте интернет и повторите попытку.";
                return "Не удалось загрузить видео. Проверьте ссылку и доступность ролика.";
            }
            if (name == "ffprobe" || log.Contains("invalid data")) return "Не удалось прочитать файл. Проверьте, что это видео или аудио.";
            return "Не удалось преобразовать файл. Проверьте исходное видео и свободное место.";
        }
    }

    internal sealed class Request
    {
        public string Input, Format, Destination;
        public int Quality;
        public bool IsVideo { get { return Format == "mp4" || Format == "mkv"; } }
        public bool Online;

        public static string Normalize(string input, out bool online)
        {
            input = (input ?? "").Trim().Trim('"');
            online = false;
            if (input.Length == 0) throw new MediaError("Вставьте ссылку или выберите файл с компьютера.");
            if (Regex.IsMatch(input, @"^[A-Za-z]:[\\/]"))
            {
                if (!File.Exists(input)) throw new MediaError("Файл не найден. Выберите его заново.");
                return Path.GetFullPath(input);
            }
            if (Regex.IsMatch(input, @"^(?:[\w-]+\.)+[\w-]{2,}(?:/|$)", RegexOptions.IgnoreCase)) input = "https://" + input;
            Uri url;
            if (input.Length > 12000 || input.Any(char.IsControl) ||
                !Uri.TryCreate(input, UriKind.Absolute, out url) || String.IsNullOrEmpty(url.Host) ||
                (url.Scheme != "https" && url.Scheme != "http") || url.UserInfo.Length != 0)
                throw new MediaError("Проверьте ссылку. Она должна начинаться с https:// или http://");
            online = true;
            return url.AbsoluteUri;
        }
    }

    internal class Converter
    {
        readonly Request r;
        readonly CancellationToken token;
        readonly Action<string,double?> report;
        string work, title;
        double duration;
        bool video, audio, copyVideo, copyAudio;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public Converter(Request request, CancellationToken cancellation, Action<string,double?> progress)
        {
            r = request;
            token = cancellation;
            report = progress;
        }

        public string Convert()
        {
            r.Input = Request.Normalize(r.Input, out r.Online);
            if (!new [] {"mp3","mp4","wav","m4a","flac","mkv"}.Contains(r.Format)) throw new MediaError("Выберите формат.");
            if (!Directory.Exists(r.Destination)) throw new MediaError("Папка сохранения недоступна. Выберите другую.");
            work = Path.Combine(r.Destination, ".forma-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(work);
            try
            {
                string input = r.Online ? Download() : r.Input;
                if (string.IsNullOrWhiteSpace(title)) title = Path.GetFileNameWithoutExtension(input);
                report("Проверяю дорожки", null);
                Probe(input);
                string temp = Path.Combine(work, "result." + r.Format);
                Encode(input, temp);
                token.ThrowIfCancellationRequested();
                if (!File.Exists(temp) || new FileInfo(temp).Length == 0) throw new MediaError("Не удалось создать файл.");
                return Save(temp);
            }
            finally
            {
                try { Directory.Delete(work, true); } catch (IOException) {} catch (UnauthorizedAccessException) {}
            }
        }

        string Download()
        {
            report("Получаю данные о видео", null);
            string file = null;
            var json = new JavaScriptSerializer();
            string selector = r.IsVideo ? "bv*+ba/b" : "ba/b";
            var args = new List<string> {
                "--ignore-config", "--no-plugin-dirs", "--no-playlist", "--playlist-items","1",
                "--no-simulate", "--no-mtime", "--match-filters", "!is_live", "--encoding","utf-8",
                "--socket-timeout","20", "--retries","2", "--extractor-retries","2",
                "--js-runtimes", "deno:" + Path.Combine(Components.Folder, "deno.exe"),
                "--ffmpeg-location", Components.Folder, "--windows-filenames", "--newline",
                "--progress", "--progress-delta","0.35", "--color","never",
                "--progress-template","download:PROG %(progress._percent_str)s",
                "--print","before_dl:NAME %(title)j", "--print","after_move:FILE %(filepath)j",
                "-o","media.%(ext)s", "-f",selector
            };
            if (Components.Portable) args.Add("--no-cache-dir");
            if (r.IsVideo)
            {
                args.AddRange(new[] {"--merge-output-format","mkv","-S",
                    (r.Quality > 0 ? "res:" + r.Quality : "res") + ",vcodec:h264,acodec:aac"});
            }
            args.Add("--");
            args.Add(r.Input);
            Processes.Run("yt-dlp", args, work, token, line => {
                if (line.StartsWith("NAME ")) {
                    title = json.Deserialize<string>(line.Substring(5));
                    report("Загружаю файл", null);
                }
                if (line.StartsWith("FILE ")) file = json.Deserialize<string>(line.Substring(5));
                if (line.StartsWith("PROG "))
                {
                    double pct;
                    report(r.IsVideo ? "Загружаю видео и звук" : "Загружаю звук",
                        double.TryParse(line.Substring(5).Trim().TrimEnd('%'), NumberStyles.Float, Inv, out pct) ? (double?)pct : null);
                }
            });
            if (file == null) throw new MediaError("Нужна ссылка на один доступный ролик. Прямые эфиры не поддерживаются.");
            string full = Path.GetFullPath(Path.Combine(work, file));
            if (!string.Equals(Path.GetDirectoryName(full), work, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                throw new MediaError("Не удалось найти загруженный файл.");
            return full;
        }

        void Probe(string input)
        {
            var output = new StringBuilder();
            Processes.Run("ffprobe", new[] {"-v","error","-protocol_whitelist","file,pipe",
                "-show_entries","format=duration:stream=codec_type,codec_name,pix_fmt,width,height:stream_disposition=attached_pic",
                "-of","json",input}, work, token, line => output.AppendLine(line));
            var result = new JavaScriptSerializer().Deserialize<ProbeResult>(output.ToString());
            if (result.format != null) double.TryParse(result.format.duration, NumberStyles.Float, Inv, out duration);
            foreach (var s in result.streams ?? new MediaStream[0])
            {
                if (!video && s.codec_type == "video" && (s.disposition == null || s.disposition.attached_pic == 0))
                {
                    video = true;
                    copyVideo = s.codec_name == "h264" && s.pix_fmt == "yuv420p" &&
                        (r.Quality == 0 || Math.Min(s.width,s.height) <= r.Quality);
                }
                if (!audio && s.codec_type == "audio")
                {
                    audio = true;
                    copyAudio = s.codec_name == "aac";
                }
            }
            if (r.IsVideo && !video) throw new MediaError("В файле нет видеодорожки. Выберите аудиоформат.");
            if (!r.IsVideo && !audio) throw new MediaError("В этом видео нет звука. Выберите MP4 или MKV.");
        }

        public class ProbeResult { public MediaStream[] streams {get;set;} public Info format {get;set;} }
        public class Info { public string duration {get;set;} }
        public class Flags { public int attached_pic {get;set;} }
        public class MediaStream
        {
            public string codec_type {get;set;}
            public string codec_name {get;set;}
            public string pix_fmt {get;set;}
            public int width {get;set;}
            public int height {get;set;}
            public Flags disposition {get;set;}
        }

        void Encode(string input, string temp)
        {
            var args = new List<string> {"-nostdin", "-hide_banner", "-loglevel","error", "-n",
                "-progress","pipe:1", "-nostats", "-protocol_whitelist","file,pipe","-i",input, "-sn", "-dn","-map_chapters","-1"};
            if (r.IsVideo)
            {
                args.AddRange(new[] {"-map","0:V:0", "-map","0:a:0?"});
                if (copyVideo) args.AddRange(new[] {"-c:v","copy"});
                else
                {
                    // Constrain the short edge, including portrait videos. Never enlarge the source.
                    string edge = r.Quality == 0 ? "min(iw,ih)" : "min(min(iw,ih)," + r.Quality + ")";
                    string filter = "scale=w='if(lte(iw,ih),max(2,trunc(" + edge +
                        "/2)*2),-2)':h='if(gt(iw,ih),max(2,trunc(" + edge + "/2)*2),-2)'";
                    args.AddRange(new[] {"-vf",filter, "-c:v","libx264","-pix_fmt","yuv420p",
                        "-preset","veryfast","-crf","20", "-threads","6"});
                }
                args.AddRange(copyAudio ? new[] {"-c:a","copy"} : new[] {"-c:a","aac","-b:a","192k"});
            }
            else
            {
                args.AddRange(new[] {"-vn","-map","0:a:0"});
                if (r.Format == "mp3" || r.Format == "m4a")
                {
                    args.AddRange(new[] {"-c:a", r.Format == "mp3" ? "libmp3lame" : "aac",
                        "-b:a",r.Quality + "k","-ac","2"});
                    if (r.Format == "mp3") args.AddRange(new[] {"-ar","44100"});
                }
                else
                {
                    args.AddRange(new[] {"-c:a",r.Format == "wav" ? "pcm_s16le" : "flac"});
                    if (r.Quality > 0) args.AddRange(new[] {"-ar", r.Quality.ToString(Inv)});
                    if (r.Format == "wav") args.AddRange(new[] {"-rf64","auto"});
                }
            }
            if (r.Format == "mp4" || r.Format == "m4a") args.AddRange(new[] {"-movflags","+faststart"});
            args.Add(temp);
            string status = (r.IsVideo && copyVideo ? "Сохраняю " : "Конвертирую в ") + r.Format.ToUpperInvariant();
            report(status, null);
            Processes.Run("ffmpeg", args, work, token, line => {
                double us;
                if (duration > 0 && line.StartsWith("out_time_us=") &&
                    double.TryParse(line.Substring(12), NumberStyles.Float, Inv, out us))
                    report(status, Math.Min(99.9, Math.Max(0, us / (duration * 10000))));
            });
        }

        string Save(string temp)
        {
            string stem = new string(title.Normalize().Select(c =>
                Path.GetInvalidFileNameChars().Contains(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format ? '_' : c).ToArray());
            stem = Regex.Replace(stem, @"\s+", " ").Trim(' ','.');
            if (string.IsNullOrWhiteSpace(stem)) stem = "Forma";
            if (Regex.IsMatch(stem, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\.|$)", RegexOptions.IgnoreCase)) stem = "_" + stem;
            int max = Math.Min(135, 235 - r.Destination.Length);
            if (max < 8) throw new MediaError("Путь к папке слишком длинный. Выберите другую папку.");
            if (stem.Length > max) stem = stem.Substring(0, max - (char.IsHighSurrogate(stem[max-1]) ? 1 : 0)).TrimEnd(' ','.');
            for (int i=1; i<=9999; ++i)
            {
                string dest = Path.Combine(r.Destination, stem + (i == 1 ? "" : " (" + i + ")") + "." + r.Format);
                try { File.Move(temp, dest); return dest; }
                catch (IOException) { if (!File.Exists(dest) && !Directory.Exists(dest)) throw; }
            }
            throw new MediaError("Слишком много одинаковых имён. Выберите другую папку.");
        }
    }
}
