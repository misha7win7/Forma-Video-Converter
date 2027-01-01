using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

#if PORTABLE
[assembly: AssemblyTitle("Forma Video Converter Portable")]
#else
[assembly: AssemblyTitle("Forma Video Converter")]
#endif
[assembly: AssemblyProduct("Forma Video Converter")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace Forma
{
    internal sealed class Preferences
    {
        static readonly string FileName = Path.Combine(Components.Root,"preferences.json");
        public string Folder {get;set;}
        public string Format {get;set;}
        public Dictionary<string,int> Qualities {get;set;}
        public List<string> History {get;set;}

        public static Preferences Load()
        {
            Preferences p = null;
            try { p = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(FileName)); }
            catch (Exception) {}
            if (p==null) p=new Preferences();
            p.Folder=Components.ExpandPath(p.Folder);
            if (!Directory.Exists(p.Folder)) p.Folder=Components.Portable ? Components.Output : Folders.Downloads();
            if (p.Qualities==null) p.Qualities = new Dictionary<string,int>();
            if (p.History==null) p.History=new List<string>();
            p.History=p.History.Select(Components.ExpandPath).Where(s=>!string.IsNullOrWhiteSpace(s) && s.Length>3 && s[1]==':').Take(20).ToList();
            return p;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Components.Root);
                var stored = new Preferences { Folder=Components.PackPath(Folder), Format=Format,
                    Qualities=Qualities, History=History.Select(Components.PackPath).ToList() };
                File.WriteAllText(FileName,new JavaScriptSerializer().Serialize(stored),Encoding.UTF8);
            }
            catch (IOException) {} catch (UnauthorizedAccessException) {}
        }
    }

    internal sealed class App
    {
        readonly Window win;
        readonly Preferences prefs = Preferences.Load();
        readonly TextBox source;
        readonly ComboBox quality;
        readonly Dictionary<string,RadioButton> buttons = new Dictionary<string,RadioButton>();
        readonly string downloads = Components.Portable ? Components.Output : Folders.Downloads();
        CancellationTokenSource job;
        bool closing, selecting;
        string result;
        int[] values;
        readonly Geometry linkPicture;

        [STAThread]
        public static void Main()
        {
            var application = new Application();
            try
            {
                if (Components.Portable)
                {
                    try {
                        Directory.CreateDirectory(Components.Root);
                        Directory.CreateDirectory(Components.Output);
                        string check=Path.Combine(Components.Root,Guid.NewGuid().ToString("N")+".tmp");
                        using (File.Create(check,4096,FileOptions.DeleteOnClose)) {}
                    }
                    catch (Exception) {
                        MessageBox.Show("Распакуйте архив целиком в папку, где разрешена запись, и запустите программу снова.",
                            "Forma Video Converter Portable",MessageBoxButton.OK,MessageBoxImage.Warning);
                        return;
                    }
                }
                var app = new App();
                application.Run(app.win);
            }
            catch (Exception ex)
            {
                try { Directory.CreateDirectory(Components.Root); File.WriteAllText(Path.Combine(Components.Root,"startup.log"),ex.ToString()); } catch {}
                MessageBox.Show("Не удалось запустить Forma.\n" + ex.GetBaseException().Message, "Forma", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        T Find<T>(string name) where T:class { return (T)win.FindName(name); }
        Button Btn(string name) { return Find<Button>(name); }
        TextBlock Text(string name) { return Find<TextBlock>(name); }
        void Show(string name, bool on) { Find<UIElement>(name).Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        bool OpenHistory { get { return Find<Border>("Overlay").Visibility == Visibility.Visible; } }

        public App()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                win=(Window)XamlReader.Load(stream);
            if (Components.Portable) {
                win.Title += " Portable";
                Show("PortableBadge",true);
            }
            win.Height=Math.Min(win.Height,SystemParameters.WorkArea.Height-12);
            win.Width=Math.Min(win.Width,SystemParameters.WorkArea.Width-12);
            win.Icon=Art.Logo();
            Find<Image>("Logo").Source=Art.Logo();
            Find<Image>("Wave").Source=Art.Wave();
            source=Find<TextBox>("Source");
            linkPicture=Find<System.Windows.Shapes.Path>("SourceIcon").Data;
            quality=Find<ComboBox>("Quality");

            Btn("Min").Click += delegate { win.WindowState=WindowState.Minimized; };
            Btn("Max").Click += delegate { win.WindowState=win.WindowState==WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; };
            Btn("Exit").Click += delegate { win.Close(); };
            win.StateChanged += delegate {
                bool full=win.WindowState==WindowState.Maximized;
                Find<Grid>("Frame").Margin=new Thickness(full ? 8 : 0);
                Btn("Max").Content=full ? "\uE923" : "\uE922";
                Btn("Max").ToolTip=full ? "Восстановить" : "Развернуть";
            };
            win.Closing += delegate(object sender,System.ComponentModel.CancelEventArgs args) {
                if (job!=null) {
                    args.Cancel=true;
                    closing=true;
                    Cancel();
                } else prefs.Save();
            };

            Btn("History").Click += delegate { History(!OpenHistory); };
            Btn("Back").Click += delegate { History(false); };
            Btn("Forget").Click += delegate { prefs.History.Clear(); prefs.Save(); History(true); };
            Btn("Reset").Click += delegate { source.Clear(); Idle(); source.Focus(); };
            Btn("Start").Click += delegate { Start(); };
            Btn("Stop").Click += delegate { Cancel(); };
            Btn("ShowResult").Click += delegate { Reveal(result); };
            Btn("Clear").Click += delegate { source.Clear(); source.Focus(); };
            Btn("Paste").Click += delegate { Paste(); };
            Btn("Pick").Click += delegate { ChooseSource(); };
            Btn("Destination").Click += delegate {
                try {
                    string path=Folders.Pick(win,prefs.Folder);
                    if (path!=null) { prefs.Folder=path; UpdateFolder(); Idle(); prefs.Save(); }
                }
                catch (Exception) { Message("Не удалось открыть список папок."); }
            };

            source.TextChanged += delegate {
                bool empty=string.IsNullOrEmpty(source.Text);
                Show("Hint",empty);
                Show("Clear",!empty);
                bool local = source.Text.Length>2 && source.Text[1]==':';
                var icon=Find<System.Windows.Shapes.Path>("SourceIcon");
                icon.Data=local ? Geometry.Parse("M3,2 H15 L21,8 V21 H3 Z M15,2 V8 H21") : linkPicture;
                source.ToolTip=local ? source.Text : null;
                if (job==null) Idle();
            };
            win.PreviewKeyDown += OnKey;
            win.PreviewDragOver += delegate(object sender, DragEventArgs e) {
                bool accept = job==null && !OpenHistory && (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText));
                e.Effects=accept ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled=true;
            };
            win.PreviewDrop += delegate(object sender, DragEventArgs e) {
                if (job!=null || OpenHistory) return;
                e.Handled = true;
                var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths!=null) {
                    if (paths.Length==1 && File.Exists(paths[0])) Input(paths[0]);
                    else Message("Перетащите один файл с видео или звуком.");
                }
                else if (e.Data.GetDataPresent(DataFormats.UnicodeText)) Input((string)e.Data.GetData(DataFormats.UnicodeText));
            };
            quality.SelectionChanged += delegate {
                if (!selecting && quality.SelectedIndex>=0) {
                    prefs.Qualities[prefs.Format]=values[quality.SelectedIndex]; Idle();
                }
            };
            AddFormat("mp3","#B399FF","M2,11 V17 M8,6 V22 M14,1 V27 M20,8 V20 M26,11 V17","Аудио MP3");
            AddFormat("mp4","#65B7FF","M5,3 H23 Q27,3 27,7 V21 Q27,25 23,25 H5 Q1,25 1,21 V7 Q1,3 5,3 Z M11,9 L19,14 11,19 Z","Видео H.264 со звуком AAC");
            AddFormat("wav","#54D7C6","M1,14 H5 L8,6 12,24 16,3 20,19 23,14 H27","Аудио PCM, 16 бит");
            AddFormat("m4a","#F596C5","M10,21 V7 L25,3 V18 M10,11 L25,7 M10,21 A4.5,3.8 0 1 1 1,21 A4.5,3.8 0 1 1 10,21 M25,18 A4.5,3.8 0 1 1 16,18 A4.5,3.8 0 1 1 25,18","Аудио AAC");
            AddFormat("flac","#FFBC73","M2,24 V17 M8,24 V10 M14,24 V3 M20,24 V8 M26,24 V14","Аудио со сжатием без потерь");
            AddFormat("mkv","#8B9BFF","M5,3 H23 Q26,3 26,6 V22 Q26,25 23,25 H5 Q2,25 2,22 V6 Q2,3 5,3 Z M8,3 V25 M20,3 V25 M2,10 H8 M2,18 H8 M20,10 H26 M20,18 H26","Видео в контейнере Matroska");
            buttons[buttons.ContainsKey(prefs.Format ?? "") ? prefs.Format : "mp3"].IsChecked=true;
            UpdateFolder();
            win.Loaded += delegate { source.Focus(); };
        }

        void UpdateFolder()
        {
            Text("Folder").Text=Components.Portable ? Components.PackPath(prefs.Folder) :
                (prefs.Folder==downloads && Path.GetFileName(downloads).Equals("Downloads",StringComparison.OrdinalIgnoreCase) ?
                "Загрузки" : prefs.Folder);
            Btn("Destination").ToolTip=prefs.Folder;
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (quality.IsDropDownOpen) return;
            if (e.Key==Key.Escape) {
                if (OpenHistory) History(false);
                else if (job!=null) Cancel();
                else if (result!=null) Idle();
                e.Handled=true;
            }
            if (job!=null || OpenHistory) return;
            if (Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.O) { ChooseSource(); e.Handled=true; }
            if (Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.V && !source.IsKeyboardFocused) { Paste(); e.Handled=true; }
            if (e.Key==Key.Enter && source.IsKeyboardFocused) { Start(); e.Handled=true; }
        }

        void Input(string value)
        {
            source.Text=value.Trim().Trim('"');
            source.Focus();
            source.CaretIndex=source.Text.Length;
        }

        void Paste()
        {
            try {
                if (Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList().Count==1) Input(Clipboard.GetFileDropList()[0]);
                else if (Clipboard.ContainsText()) Input(Clipboard.GetText());
                else Message("Скопируйте ссылку на ролик и нажмите «Вставить».");
            }
            catch (Exception) { Message("Не удалось прочитать буфер обмена. Попробуйте ещё раз."); }
        }

        void ChooseSource()
        {
            var picker=new OpenFileDialog {
                Title="Выберите видео или аудио", CheckFileExists=true, Multiselect=false,
                Filter="Видео и аудио|*.mp4;*.mov;*.m4v;*.webm;*.avi;*.mkv;*.ts;*.mts;*.3gp;*.flv;*.wmv;*.mpg;*.mpeg;*.mp3;*.m4a;*.ogg;*.opus;*.aac;*.flac;*.wav;*.wma;*.aiff;*.mka|Все файлы|*.*"
            };
            if (picker.ShowDialog(win)==true) Input(picker.FileName);
        }

        void AddFormat(string format,string color,string path,string tip)
        {
            var panel=new StackPanel();
            var badge=new System.Windows.Shapes.Path {
                Data=Geometry.Parse(path), Stroke=Art.Ink(color), StrokeThickness=2.4,
                StrokeLineJoin=PenLineJoin.Round, StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round,
                Width=29, Height=29, HorizontalAlignment=HorizontalAlignment.Center, Margin=new Thickness(0,0,0,9)
            };
            panel.Children.Add(badge);
            panel.Children.Add(new TextBlock {Text=format.ToUpperInvariant(), FontWeight=FontWeights.SemiBold,
                FontSize=16, HorizontalAlignment=HorizontalAlignment.Center});
            var radio=new RadioButton { GroupName="Formats", Content=panel, ToolTip=tip };
            AutomationProperties.SetName(radio,format.ToUpperInvariant());
            radio.Checked += delegate { SelectFormat(format); };
            buttons.Add(format, radio);
            Find<System.Windows.Controls.Primitives.UniformGrid>("Formats").Children.Add(radio);
        }

        void SelectFormat(string format)
        {
            prefs.Format=format;
            selecting=true;
            quality.Items.Clear();
            if (format=="mp4" || format=="mkv") {
                Text("QualityLabel").Text="Разрешение";
                values=new[] {0,2160,1440,1080,720,480,360};
                foreach (var value in values) quality.Items.Add(value==0 ? "Исходное" : "До " + value + "p" + (value==2160 ? "  ·  4K" : ""));
                quality.ToolTip="Разрешение по короткой стороне. Видео меньшего размера не увеличивается.";
            } else if (format=="wav" || format=="flac") {
                Text("QualityLabel").Text="Частота дискретизации";
                values=new[] {0,44100,48000};
                foreach (var text in new[] {"Как в оригинале","44,1 кГц","48 кГц"}) quality.Items.Add(text);
                quality.ToolTip=null;
            } else {
                Text("QualityLabel").Text="Битрейт";
                values=new[] {128,192,256,320};
                foreach (var value in values) quality.Items.Add(value+" кбит/с");
                quality.ToolTip="Чем выше битрейт, тем больше файл.";
            }
            int saved;
            if (!prefs.Qualities.TryGetValue(format,out saved)) saved=(format=="mp3" || format=="m4a") ? 192 : 1080;
            quality.SelectedIndex=Math.Max(0,Array.IndexOf(values,saved));
            Text("StartLabel").Text="Конвертировать в "+format.ToUpperInvariant();
            selecting=false;
            Idle();
        }

        void Message(string text)
        {
            Text("Notice").Text=text;
            Show("Notice",true);
            Find<ScrollViewer>("Viewport").ScrollToBottom();
        }
        void Idle()
        {
            result=null;
            Show("Notice",false);
            Show("Start",true);
            Show("Busy",false);
            Show("Done",false);
        }

        void Report(string stage,double? percentage)
        {
            Text("Stage").Text=stage+"…";
            Text("Percent").Text=percentage.HasValue ? Math.Round(percentage.Value)+" %" : "";
            var bar=Find<Border>("Fill");
            var pulse=Find<TranslateTransform>("Pulse");
            double width=Find<Border>("Track").ActualWidth;
            if (percentage.HasValue)
            {
                pulse.BeginAnimation(TranslateTransform.XProperty,null);
                bar.Width=Math.Max(3,width*Math.Min(100,Math.Max(0,percentage.Value))/100);
            }
            else
            {
                bar.Width=Math.Max(72,width*.26);
                pulse.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(-bar.Width,width,TimeSpan.FromSeconds(1.35)) {
                    RepeatBehavior=RepeatBehavior.Forever
                });
            }
        }

        void Cancel()
        {
            Btn("Stop").IsEnabled=false;
            Text("Stage").Text="Отменяю…";
            job.Cancel();
        }

        async void Start()
        {
            if (job!=null || OpenHistory) return;
            var request=new Request { Destination=prefs.Folder, Format=prefs.Format, Quality=values[quality.SelectedIndex] };
            try { request.Input=Request.Normalize(source.Text,out request.Online); }
            catch (MediaError e) { Message(e.Message); source.Focus(); return; }
            if (Components.Needed(request.Online) &&
                MessageBox.Show(win,Components.Portable ? "В папке tools не хватает компонентов. Восстановить их с GitHub рядом с программой?" :
                    "Для этой операции нужны дополнительные компоненты. Загрузить их с GitHub в профиль Windows?",
                    "Компоненты Forma",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
            var pending=new CancellationTokenSource();
            job=pending;
            Idle();
            Show("Start",false);
            Show("Busy",true);
            Btn("Stop").IsEnabled=true;
            Find<StackPanel>("Controls").IsEnabled=false;
            Find<StackPanel>("Controls").Opacity=0.7;
            win.UpdateLayout();
            Report("Подготовка",null);
            prefs.Save();
            Action<string,double?> progress=(stage,percent) => win.Dispatcher.BeginInvoke(new Action(delegate {
                if (job==pending && !pending.IsCancellationRequested) Report(stage,percent);
            }));
            string error=null;
            try
            {
                result=await Task.Run(delegate {
                    Components.Ensure(request.Online,pending.Token,progress);
                    return new Converter(request,pending.Token,progress).Convert();
                });
            }
            catch (OperationCanceledException) {}
            catch (MediaError ex) { error=ex.Message; }
            catch (UnauthorizedAccessException) { error="Нет доступа к папке. Выберите другую папку сохранения."; }
            catch (PathTooLongException) { error="Путь слишком длинный. Выберите папку с более коротким путём."; }
            catch (IOException) { error="Ошибка чтения или записи. Проверьте папку и свободное место на диске."; }
            catch (Exception) { error="Не удалось обработать файл. Проверьте источник и повторите попытку."; }
            finally
            {
                if (pending.IsCancellationRequested) error=null;
                job=null;
                pending.Dispose();
                Find<TranslateTransform>("Pulse").BeginAnimation(TranslateTransform.XProperty,null);
                Find<StackPanel>("Controls").IsEnabled=true;
                Find<StackPanel>("Controls").Opacity=1;
                Show("Busy",false);
                if (result!=null)
                {
                    Text("ResultFile").Text=Path.GetFileName(result);
                    Text("ResultFile").ToolTip=result;
                    Show("Done",true);
                    prefs.History.Remove(result);
                    prefs.History.Insert(0,result);
                    prefs.History=prefs.History.Take(20).ToList();
                    prefs.Save();
                    if (OpenHistory) History(true);
                }
                else
                {
                    Idle();
                    if (error!=null) Message(error);
                }
                if (closing) win.Close();
            }
        }

        void Reveal(string path)
        {
            try
            {
                if (File.Exists(path)) {
                    Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
                        "/select,"+Processes.Quote(path)) { UseShellExecute=false });
                    return;
                }
            } catch (Exception) {}
            MessageBox.Show(win,"Не удалось показать файл. Возможно, он был перемещён или удалён.","Forma",MessageBoxButton.OK,MessageBoxImage.Information);
        }

        void History(bool open)
        {
            Show("Overlay",open);
            Find<ScrollViewer>("Viewport").IsEnabled=!open;
            if (!open) { if (job==null) source.Focus(); else Btn("Stop").Focus(); return; }
            Btn("Back").Focus();
            var recent=Find<StackPanel>("Recent");
            recent.Children.Clear();
            Show("Empty",prefs.History.Count==0);
            Show("RecentActions",prefs.History.Count>0);
            foreach (string file in prefs.History)
            {
                var item=new DockPanel();
                var action=new TextBlock {Text="В папку  ↗", Foreground=Art.Ink("#BFAEFF"), VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(14,0,0,0)};
                DockPanel.SetDock(action,Dock.Right);
                item.Children.Add(action);
                item.Children.Add(new TextBlock {Text=Path.GetFileName(file),TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
                var row=new Button { Content=item, Background=Art.Ink("#242533"), Height=52, HorizontalContentAlignment=HorizontalAlignment.Stretch, ToolTip=file, Margin=new Thickness(0,4,5,4) };
                row.Click += delegate { Reveal(file); };
                recent.Children.Add(row);
            }
        }
    }
}
