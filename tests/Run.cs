using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Linq;
using Forma;

class Tests
{
    static string root;
    static int checks;
    static void Check(bool test, string message)
    {
        if (!test) throw new Exception("FAIL " + message);
        Console.WriteLine("OK " + message);
        ++checks;
    }

    static string Run(string exe, params string[] args)
    {
        var sb = new StringBuilder();
        Processes.Run(exe,args,root,CancellationToken.None,s=>sb.AppendLine(s));
        return sb.ToString();
    }

    static string Media(string source,string format,int quality,CancellationToken token = default(CancellationToken))
    {
        return new Converter(new Request {Input=source, Destination=root, Format=format, Quality=quality},
            token,(s,n) => Console.WriteLine(s + (n.HasValue ? " " + n.Value : ""))).Convert();
    }

    static string Probe(string file)
    {
        return Run("ffprobe","-v","error","-show_entries","stream=codec_name,width,height,sample_rate,bit_rate:format=duration",
                   "-of","default=nw=1",file).Trim();
    }

    static void ExpectError(string source, string format, string expected)
    {
        try { Media(source,format,192); throw new Exception("Expected error " + expected); }
        catch (MediaError e) { Check(e.Message.Contains(expected),e.Message); }
    }

    // Serve only the generated sample on loopback. No URL from the request is used as a path.
    static void Serve(TcpListener server,byte[] media)
    {
        while (true)
        {
            try
            {
                using (var socket = server.AcceptTcpClient())
                using (var stream = socket.GetStream())
                using (var reader = new StreamReader(stream,Encoding.ASCII))
                {
                    string method = reader.ReadLine();
                    if (method == null) continue;
                    while (!String.IsNullOrEmpty(reader.ReadLine())) {}
                    byte[] header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: video/mp4\r\nConnection: close\r\nContent-Length: " + media.Length + "\r\n\r\n");
                    stream.Write(header,0,header.Length);
                    if (!method.StartsWith("HEAD")) stream.Write(media,0,media.Length);
                }
            }
            catch (IOException) {}
            catch (SocketException) { return; }
            catch (InvalidOperationException) { return; }
        }
    }

    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
#if PORTABLE
        string home=AppDomain.CurrentDomain.BaseDirectory;
        var binary=System.Reflection.Assembly.LoadFrom(Path.Combine(home,"Forma Video Converter Portable.exe"));
        var settings=binary.GetType("Forma.Preferences",true);
        var conf=settings.GetMethod("Load").Invoke(null,null);
        var directory=(string)settings.GetProperty("Folder").GetValue(conf,null);
        var history=(System.Collections.Generic.List<string>)settings.GetProperty("History").GetValue(conf,null);
        Check(directory==Path.Combine(home,"Output"),"portable output");
        Check((string)binary.GetType("Forma.Components",true).GetField("Folder").GetValue(null)==Path.Combine(home,"tools"),"bundled tools");
        if (args.Length==1 && args[0]=="seed") {
            Check(history.Count==0 && !File.Exists(Path.Combine(home,"Data","preferences.json")),"clean package");
            history.Add(Path.Combine(directory,"sample.mp3"));
            settings.GetProperty("Format").SetValue(conf,"mkv",null);
            settings.GetMethod("Save").Invoke(conf,null);
            Check(!File.ReadAllText(Path.Combine(home,"Data","preferences.json")).Contains(":" + @"\\"),"relative settings");
            return 0;
        }
        Check(history.Single()==Path.Combine(directory,"sample.mp3"),"history after relocation");
        Check((string)settings.GetProperty("Format").GetValue(conf,null)=="mkv","saved format after relocation");
        Check(RunVersion(home).StartsWith("deno "),"portable Deno");
#endif
        root = Path.Combine(Path.GetTempPath(),"Forma QA " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string sample = Path.Combine(root,"Тест & видео 100%.mp4");
            Run("ffmpeg","-v","error","-f","lavfi","-i","testsrc2=size=1280x720:rate=24:duration=2",
                "-f","lavfi","-i","sine=frequency=440:sample_rate=48000:duration=2",
                "-c:v","libx264","-preset","ultrafast","-c:a","aac",sample);
            foreach (string fmt in new[] {"mp3","mp4","wav","m4a","flac","mkv"})
            {
                bool movie = fmt == "mp4" || fmt == "mkv";
                string result = Media(sample,fmt,movie ? 480 : (fmt == "wav" || fmt == "flac" ? 44100 : 192));
                string info = Probe(result);
                Console.WriteLine(info);
                string expected = movie ? "h264" : fmt == "wav" ? "pcm_s16le" : fmt == "m4a" ? "aac" : fmt;
                Check(info.Contains("codec_name=" + expected) && info.Contains("duration=2.") &&
                    (movie ? info.Contains("height=480") && info.Contains("codec_name=aac") : !info.Contains("width=")) &&
                    (fmt != "mp3" || info.Contains("bit_rate=192000")),fmt);
                if (fmt=="mp4") Check(result.EndsWith(" (2).mp4") && Probe(sample).Contains("height=720"),"source preserved");
                if (fmt=="mp3") ExpectError(result,"mp4","нет видеодорожки");
            }
            Check(Probe(Media(sample,"mp4",1080)).Contains("height=720"),"no upscaling");
            string portrait = Path.Combine(root,"portrait.avi");
            Run("ffmpeg","-v","error","-f","lavfi","-i","testsrc2=size=576x1024:rate=24:duration=1","-c:v","mpeg4",portrait);
            Check(Probe(Media(portrait,"mp4",480)).Contains("width=480"),"vertical video");
            ExpectError(portrait,"wav","нет звука");
            ExpectError("--version","mp3","ссылку");
            ExpectError("file:///C:/test.mp4","mp3","ссылку");
            var server = new TcpListener(IPAddress.Loopback,0);
            server.Start();
            Task.Run(()=>Serve(server,File.ReadAllBytes(sample)));
            try
            {
                string address="http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port + "/demo.mp4?x=3&y=two";
                foreach (string format in new [] {"mp3","mp4"})
                {
                    string result = Media(address,format,format=="mp3" ? 320 : 720);
                    Check(Probe(result).Contains(format=="mp3" ? "bit_rate=320000" : "codec_name=h264"),"HTTP " + format);
                }
                using (var token = new CancellationTokenSource(250))
                {
                    try { Media(address,"mp3",192,token.Token); throw new Exception("Cancellation failed"); }
                    catch (OperationCanceledException) { Check(true,"cancel"); }
                }
            }
            finally { server.Stop(); }
            Check(!Directory.EnumerateDirectories(root).Any(),"temporary files cleaned");
            Console.WriteLine("Passed " + checks + " checks");
            return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
        finally { Directory.Delete(root,true); }
    }
#if PORTABLE
    static string RunVersion(string home)
    {
        var output=new StringBuilder();
        Processes.Run("deno",new [] {"--version"},home,CancellationToken.None,s=>output.AppendLine(s));
        return output.ToString();
    }
#endif
}
