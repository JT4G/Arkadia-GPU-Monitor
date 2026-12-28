using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Arkadia GPU Monitor")]
[assembly: AssemblyProduct("Arkadia GPU Monitor")]
[assembly: AssemblyCompany("Arkadia | JT4G")]
[assembly: AssemblyVersion("1.0.1.0")]
[assembly: AssemblyFileVersion("1.0.1.0")]

namespace Arkadia.GpuMonitor
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if(args.Contains("--self-test"))return SelfTest.Run();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MonitorForm(args.Contains("--demo")));
            return 0;
        }
    }

    internal static class Palette
    {
        internal static readonly Color Bg=Color.FromArgb(16,26,39), Panel=Color.FromArgb(23,35,51), Border=Color.FromArgb(43,59,77),
            Text=Color.FromArgb(232,239,248), Muted=Color.FromArgb(152,169,190), Accent=Color.FromArgb(105,217,213), Ice=Color.FromArgb(179,241,235),
            Blue=Color.FromArgb(112,168,255), Warning=Color.FromArgb(247,187,91), Red=Color.FromArgb(255,127,137);
    }

    internal static class Brand
    {
        internal static Bitmap LoadCrest()
        {
            using (Stream stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Arkadia.Crest.png"))
            {
                if(stream==null)throw new InvalidOperationException("Official Arkadia crest resource was not embedded.");
                using (Image original=Image.FromStream(stream,true,true)) return new Bitmap(original);
            }
        }
    }

    // Keep native close/minimise/maximise, resize and accessibility behaviour.
    // Windows 11 supports an explicit caption colour independently of system theme.
    internal static class NativeChrome
    {
        [DllImport("dwmapi.dll", ExactSpelling=true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
        private static void Set(IntPtr hwnd,int attribute,int value)
        {
            DwmSetWindowAttribute(hwnd,attribute,ref value,sizeof(int));
        }
        private static int ColorRef(Color c){return c.R|(c.G<<8)|(c.B<<16);}
        internal static void Apply(IntPtr hwnd)
        {
            try
            {
                int enabled=1;
                if(DwmSetWindowAttribute(hwnd,20,ref enabled,sizeof(int))!=0)
                    DwmSetWindowAttribute(hwnd,19,ref enabled,sizeof(int));
                if(!SystemInformation.HighContrast)
                {
                    Set(hwnd,34,ColorRef(Palette.Border)); // DWMWA_BORDER_COLOR
                    Set(hwnd,35,ColorRef(Palette.Bg));     // DWMWA_CAPTION_COLOR
                    Set(hwnd,36,ColorRef(Palette.Ice));    // DWMWA_TEXT_COLOR
                }
            }
            catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
        }
    }

    internal sealed class Trend : Control
    {
        internal Sample[] Data=new Sample[0];
        internal string MetricKey;
        internal string Heading, Unit;
        internal Color Series;
        internal Trend(string key,string title,string unit,Color color)
        {
            MetricKey=key; Heading=title; Unit=unit; Series=color;
            BackColor=Palette.Panel; ForeColor=Palette.Text;
            SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            int w=Width,h=Height;
            if(w<120||h<65)return;
            using(var text=new SolidBrush(Palette.Text))
            using(var muted=new SolidBrush(Palette.Muted))
            using(var accent=new SolidBrush(Series))
            using(var bold=new Font("Segoe UI",10,FontStyle.Bold))
            using(var f=new Font("Segoe UI",8))
            using(var border=new Pen(Palette.Border))
            using(var pen=new Pen(Series,2))
            {
                g.DrawRectangle(border,0,0,w-1,h-1);
                g.DrawString(Heading,bold,text,12,9);
                var values=Data.Select(s=>s.Get(MetricKey)).ToArray();
                var valid=values.Where(v=>v.HasValue).Select(v=>v.Value).ToArray();
                if(valid.Length==0){g.DrawString("No samples yet",f,muted,12,36);return;}
                string current=values.Last().HasValue?Util.F(values.Last(),"0.#")+" "+Unit:"N/A";
                var size=g.MeasureString(current,bold);
                g.DrawString(current,bold,accent,w-size.Width-12,9);
                float left=53,right=w-14,top=42,bottom=h-24;
                if(bottom<=top)return;
                double lo=valid.Min(),hi=valid.Max();
                if(MetricKey=="GPUUtilPercent"){lo=0;hi=100;}
                else if(MetricKey=="TemperatureC"){lo=Math.Max(0,Math.Floor((lo-4)/10)*10);hi=Math.Ceiling((hi+4)/10)*10;}
                else {double padding=Math.Max((hi-lo)*.10,MetricKey=="PowerW"?10:30);lo=Math.Max(0,lo-padding);hi+=padding;}
                if(hi<=lo)hi=lo+1;
                for(int i=0;i<=2;i++)
                {
                    float y=top+(bottom-top)*i/2;
                    g.DrawLine(border,left,y,right,y);
                    g.DrawString((hi-(hi-lo)*i/2).ToString("0",Util.Inv),f,muted,8,y-7);
                }
                PointF? last=null;
                for(int i=0;i<values.Length;i++)
                {
                    if(!values[i].HasValue){last=null;continue;}
                    float x=left+(right-left)*(values.Length<=1?1:(float)i/(values.Length-1));
                    float y=bottom-(bottom-top)*(float)((values[i].Value-lo)/(hi-lo));
                    PointF p=new PointF(x,y);
                    if(last.HasValue)g.DrawLine(pen,last.Value,p);else g.FillEllipse(accent,x-2,y-2,4,4);
                    last=p;
                }
                string period=Data.Length>1?(Data.Last().Time-Data.First().Time).TotalSeconds.ToString("0",Util.Inv)+" s window":"Latest sample";
                g.DrawString(period,f,muted,left,h-19);
            }
        }
    }

    internal sealed class MonitorForm : Form
    {
        private readonly bool demo;
        private readonly ComboBox gpu=new ComboBox(), label=new ComboBox(), interval=new ComboBox();
        private readonly TextBox folder=new TextBox();
        private readonly Button start=new Button(),stop=new Button(),browse=new Button(),open=new Button(),refresh=new Button();
        private readonly Label status=new Label(), hardware=new Label(), elapsed=new Label(), sampleCount=new Label(), eventCount=new Label(),
            eventStatus=new Label(), voltageStatus=new Label(), reasonStatus=new Label(), fileStatus=new Label();
        private readonly DataGridView table=new DataGridView();
        private readonly Trend clockChart=new Trend("GraphicsClockMHz","Core clock","MHz",Palette.Blue),
            powerChart=new Trend("PowerW","GPU power","W",Palette.Accent),loadChart=new Trend("GPUUtilPercent","GPU utilisation","%",Palette.Warning);
        private readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        private Session session;
        private Task task;
        private string exe;
        private bool discovering, closeWhenDone;
        private DateTime lastPaintTime=DateTime.MinValue;
        private bool doneShown;
        private bool Running { get { return task!=null && !task.IsCompleted; } }
        internal MonitorForm(bool isDemo)
        {
            demo=isDemo;
            Text="Arkadia GPU Monitor v1.0.1"+(demo?" — SIMULATED DEMO":"");
            StartPosition=FormStartPosition.CenterScreen;
            ClientSize=new Size(1160,960);
            MinimumSize=new Size(940,720);
            var workArea=Screen.PrimaryScreen.WorkingArea;
            ClientSize=new Size(Math.Min(1160,Math.Max(940,workArea.Width-50)),Math.Min(960,Math.Max(690,workArea.Height-90)));
            BackColor=Palette.Bg;ForeColor=Palette.Text;
            Font=new Font("Segoe UI",9);
            AutoScaleMode=AutoScaleMode.Dpi;
            try{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);}catch{}

            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=7,Padding=new Padding(18),BackColor=Palette.Bg};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,64));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,85));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,50));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,88));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,145));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,52));
            Controls.Add(layout);

            var head=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=2,Margin=Padding.Empty,BackColor=Palette.Bg};
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,66));head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,70));head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,30));
            head.RowStyles.Add(new RowStyle(SizeType.Absolute,35));head.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var crest=new PictureBox{Image=Brand.LoadCrest(),SizeMode=PictureBoxSizeMode.Zoom,Dock=DockStyle.Fill,
                Margin=new Padding(0,0,10,6),AccessibleName="Official Arkadia crest",BackColor=Palette.Bg};
            head.Controls.Add(crest,0,0);head.SetRowSpan(crest,2);
            FormClosed+=(sender,args)=>{if(crest.Image!=null)crest.Image.Dispose();};
            var name=LabelOf("ARKADIA  /  GPU MONITOR",17,FontStyle.Bold,Palette.Ice);name.Dock=DockStyle.Fill;
            var sub=LabelOf("Session telemetry  •  v1.0.1  •  Read-only",9,FontStyle.Regular,Palette.Muted);sub.Dock=DockStyle.Fill;
            StyleLabel(status,12,FontStyle.Bold,Palette.Accent);status.Text=demo?"SIMULATED DEMO":"DETECTING GPU…";status.TextAlign=ContentAlignment.MiddleRight;status.Dock=DockStyle.Fill;
            var version=LabelOf("Created by JT4G",9,FontStyle.Regular,Palette.Muted);version.Dock=DockStyle.Fill;version.TextAlign=ContentAlignment.MiddleRight;
            head.Controls.Add(name,1,0);head.Controls.Add(status,2,0);head.Controls.Add(sub,1,1);head.Controls.Add(version,2,1);layout.Controls.Add(head,0,0);

            var inputs=new TableLayoutPanel{Dock=DockStyle.Fill,BackColor=Palette.Panel,Padding=new Padding(12,7,12,7),Margin=new Padding(0,0,0,9),ColumnCount=4,RowCount=2};
            inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,43));inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,30));
            inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,16));inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,11));
            inputs.RowStyles.Add(new RowStyle(SizeType.Absolute,21));inputs.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            inputs.Controls.Add(LabelOf("GPU",9,FontStyle.Bold,Palette.Muted),0,0);
            inputs.Controls.Add(LabelOf("SESSION LABEL",9,FontStyle.Bold,Palette.Muted),1,0);
            inputs.Controls.Add(LabelOf("SAMPLE INTERVAL",9,FontStyle.Bold,Palette.Muted),2,0);
            foreach(ComboBox c in new[]{gpu,label,interval}){c.Dock=DockStyle.Fill;c.BackColor=Palette.Bg;c.ForeColor=Palette.Text;c.FlatStyle=FlatStyle.Flat;c.Margin=new Padding(0,3,10,4);}
            gpu.DropDownStyle=ComboBoxStyle.DropDownList;
            label.DropDownStyle=ComboBoxStyle.DropDown;label.Items.AddRange(new object[]{"Stock - Gaming","Stock - Video Playback","Stock - Desktop","Undervolt - Gaming","Undervolt - Video Playback","Power Limit Test","Custom"});label.SelectedIndex=0;
            interval.DropDownStyle=ComboBoxStyle.DropDownList;interval.Items.AddRange(new object[]{"250 ms","500 ms","1000 ms","2000 ms"});interval.SelectedIndex=2;
            StyleButton(refresh,"Refresh",false);refresh.Click+=(s,e)=>Discover();
            inputs.Controls.Add(gpu,0,1);inputs.Controls.Add(label,1,1);inputs.Controls.Add(interval,2,1);inputs.Controls.Add(refresh,3,1);
            layout.Controls.Add(inputs,0,1);

            var path=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=1,Margin=new Padding(0,0,0,8)};
            path.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,66));path.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));path.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,96));path.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,120));
            var pathLabel=LabelOf("Save to",9,FontStyle.Bold,Palette.Muted);pathLabel.Dock=DockStyle.Fill;path.Controls.Add(pathLabel,0,0);
            folder.Dock=DockStyle.Fill;folder.BackColor=Palette.Panel;folder.ForeColor=Palette.Text;folder.BorderStyle=BorderStyle.FixedSingle;folder.Margin=new Padding(0,7,8,0);folder.Text=DefaultRoot();
            path.Controls.Add(folder,1,0);StyleButton(browse,"Browse…",false);StyleButton(open,"Open folder",false);path.Controls.Add(browse,2,0);path.Controls.Add(open,3,0);
            browse.Click+=(s,e)=>{using(var d=new FolderBrowserDialog()){d.Description="Choose where to save GPU monitoring sessions";if(Directory.Exists(folder.Text))d.SelectedPath=folder.Text;if(d.ShowDialog(this)==DialogResult.OK)folder.Text=d.SelectedPath;}};
            open.Click+=(s,e)=>OpenFolder();
            layout.Controls.Add(path,0,2);

            var stats=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=5,RowCount=1,Margin=new Padding(0,0,0,9)};
            for(int i=0;i<5;i++)stats.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,20));
            stats.Controls.Add(Pill("DURATION",elapsed),0,0);stats.Controls.Add(Pill("SAMPLES / HIGH LOAD",sampleCount),1,0);stats.Controls.Add(Pill("SYSTEM EVENTS",eventCount),2,0);
            StyleButton(start,"START RECORDING",true);StyleButton(stop,"STOP & SAVE",false);start.Margin=new Padding(4,7,4,7);stop.Margin=new Padding(4,7,0,7);
            stats.Controls.Add(start,3,0);stats.Controls.Add(stop,4,0);start.Click+=(s,e)=>StartSession();stop.Click+=(s,e)=>StopSession();
            layout.Controls.Add(stats,0,3);

            var middle=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Margin=Padding.Empty};
            middle.RowStyles.Add(new RowStyle(SizeType.Absolute,29));middle.RowStyles.Add(new RowStyle(SizeType.Percent,100));middle.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
            StyleLabel(hardware,10,FontStyle.Bold,Palette.Text);hardware.Dock=DockStyle.Fill;hardware.Text="Finding installed NVIDIA GPU…";middle.Controls.Add(hardware,0,0);
            ConfigureTable();middle.Controls.Add(table,0,1);
            var info=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=2,ColumnCount=1,Margin=Padding.Empty};info.RowStyles.Add(new RowStyle(SizeType.Percent,50));info.RowStyles.Add(new RowStyle(SizeType.Percent,50));
            StyleLabel(voltageStatus,9,FontStyle.Regular,Palette.Muted);voltageStatus.Dock=DockStyle.Fill;voltageStatus.Text="Voltage: waiting for telemetry";
            StyleLabel(reasonStatus,9,FontStyle.Regular,Palette.Muted);reasonStatus.Dock=DockStyle.Fill;reasonStatus.Text="Clock limiting reasons: —";
            info.Controls.Add(voltageStatus,0,0);info.Controls.Add(reasonStatus,0,1);middle.Controls.Add(info,0,2);layout.Controls.Add(middle,0,4);

            var charts=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=new Padding(0,0,0,6)};
            for(int i=0;i<3;i++)charts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
            foreach(Trend c in new[]{clockChart,powerChart,loadChart}){c.Dock=DockStyle.Fill;c.Margin=new Padding(0,0,6,0);}
            loadChart.Margin=Padding.Empty;charts.Controls.Add(clockChart,0,0);charts.Controls.Add(powerChart,1,0);charts.Controls.Add(loadChart,2,0);layout.Controls.Add(charts,0,5);

            var footer=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Margin=Padding.Empty};
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,110));
            footer.RowStyles.Add(new RowStyle(SizeType.Percent,50));footer.RowStyles.Add(new RowStyle(SizeType.Percent,50));
            StyleLabel(eventStatus,9,FontStyle.Regular,Palette.Muted);eventStatus.Dock=DockStyle.Fill;eventStatus.Text="System event log will be checked during recording.";
            StyleLabel(fileStatus,9,FontStyle.Regular,Palette.Muted);fileStatus.Dock=DockStyle.Fill;fileStatus.Text="CSV and summary saved locally. High load = GPU ≥ 90%.";
            footer.Controls.Add(eventStatus,0,0);footer.Controls.Add(fileStatus,0,1);
            var site=new LinkLabel {Text="jt4g.com",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleRight,LinkColor=Palette.Accent,ActiveLinkColor=Palette.Text,VisitedLinkColor=Palette.Accent};
            site.LinkClicked+=(s,e)=>{try{Process.Start(new ProcessStartInfo("https://jt4g.com"){UseShellExecute=true});}catch{}};
            footer.Controls.Add(site,1,0);footer.SetRowSpan(site,2);layout.Controls.Add(footer,0,6);

            gpu.SelectedIndexChanged+=(s,e)=>UpdateDevice();
            timer.Interval=500;timer.Tick+=(s,e)=>UpdateUi();timer.Start();
            Shown+=(s,e)=>{NativeChrome.Apply(Handle);Discover();};
            FormClosing+=(s,e)=>{if(Running){e.Cancel=true;closeWhenDone=true;StopSession();}};
            UpdateControls();
            elapsed.Text="00:00:00";sampleCount.Text="0 / 0";eventCount.Text="—";
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeChrome.Apply(Handle);
        }

        private static string DefaultRoot()
        {
            if(Directory.Exists(@"G:\"))return @"G:\Logs\GPU";
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"Arkadia","GPU Logs");
        }
        private static Label LabelOf(string text,float size,FontStyle style,Color color)
        {
            var l=new Label();StyleLabel(l,size,style,color);l.Text=text;return l;
        }
        private static void StyleLabel(Label l,float size,FontStyle style,Color color)
        {l.AutoSize=false;l.AutoEllipsis=true;l.ForeColor=color;l.Font=new Font("Segoe UI",size,style);l.TextAlign=ContentAlignment.MiddleLeft;l.Margin=Padding.Empty;}
        private static void StyleButton(Button b,string text,bool primary)
        {
            b.Text=text;b.Dock=DockStyle.Fill;b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=primary?Palette.Accent:Palette.Border;
            b.BackColor=primary?Palette.Accent:Palette.Panel;b.ForeColor=primary?Palette.Bg:Palette.Text;
            b.Font=new Font("Segoe UI",9,FontStyle.Bold);b.Margin=new Padding(3,2,3,2);b.Cursor=Cursors.Hand;
        }
        private static Control Pill(string name,Label value)
        {
            var p=new TableLayoutPanel{BackColor=Palette.Panel,Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(12,6,8,8),Margin=new Padding(0,0,8,0)};
            p.RowStyles.Add(new RowStyle(SizeType.Absolute,22));p.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var l=LabelOf(name,8,FontStyle.Bold,Palette.Muted);l.Dock=DockStyle.Fill;
            StyleLabel(value,16,FontStyle.Bold,Palette.Text);value.Dock=DockStyle.Fill;
            p.Controls.Add(l,0,0);p.Controls.Add(value,0,1);return p;
        }
        private void ConfigureTable()
        {
            table.Dock=DockStyle.Fill;table.BackgroundColor=Palette.Panel;table.BorderStyle=BorderStyle.None;table.GridColor=Palette.Border;
            table.ReadOnly=true;table.AllowUserToAddRows=false;table.AllowUserToDeleteRows=false;table.AllowUserToResizeRows=false;
            table.RowHeadersVisible=false;table.MultiSelect=false;table.SelectionMode=DataGridViewSelectionMode.FullRowSelect;table.EnableHeadersVisualStyles=false;
            table.ColumnHeadersHeight=28;table.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            table.ColumnHeadersDefaultCellStyle.BackColor=Palette.Border;table.ColumnHeadersDefaultCellStyle.ForeColor=Palette.Text;
            table.DefaultCellStyle.BackColor=Palette.Panel;table.DefaultCellStyle.ForeColor=Palette.Text;
            table.DefaultCellStyle.SelectionBackColor=Palette.Border;table.DefaultCellStyle.SelectionForeColor=Palette.Text;
            table.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(25,34,48);
            table.RowTemplate.Height=24;table.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
            table.Columns.Add("Metric","Metric");table.Columns.Add("Live","Live");table.Columns.Add("Minimum","Min");table.Columns.Add("Average","Avg");table.Columns.Add("Maximum","Max");table.Columns.Add("High","High-load avg");table.Columns.Add("HighMax","High-load max");
            foreach(DataGridViewColumn c in table.Columns){c.SortMode=DataGridViewColumnSortMode.NotSortable;c.FillWeight=c.Index==0?184:100;if(c.Index>0)c.DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;}
            foreach(var m in Sample.Metrics)table.Rows.Add(m.Display+" ("+m.Unit+")","—","—","—","—","—","—");
            table.ClearSelection();
        }
        private async void Discover()
        {
            if(discovering||Running)return;
            discovering=true;status.Text="DETECTING…";gpu.Items.Clear();UpdateControls();
            try
            {
                List<Device> found;
                if(demo) found=new List<Device>{new Device{Index="0",Name="Simulated RTX 5080",Uuid="DEMO",Driver="SIMULATED",Bus="SIMULATED",DeviceId=""}};
                else found=await Task.Run(()=>{exe=Smi.Find();return Smi.Discover(exe);});
                if(IsDisposed)return;
                foreach(var d in found)gpu.Items.Add(d);
                gpu.SelectedIndex=0;status.Text=demo?"DEMO READY":"READY";status.ForeColor=Palette.Accent;
            }
            catch(Exception e){status.Text="GPU UNAVAILABLE";status.ForeColor=Palette.Red;hardware.Text=Util.Flatten(e.Message);fileStatus.Text="Check the NVIDIA driver and click Refresh.";}
            finally{discovering=false;if(!IsDisposed)UpdateControls();}
        }
        private void UpdateDevice()
        {
            var d=gpu.SelectedItem as Device;if(d!=null)hardware.Text=d.Name+"   |   Driver "+d.Driver+"   |   "+d.Bus;
        }
        private void UpdateControls()
        {
            bool busy=Running;
            start.Enabled=!busy&&!discovering&&gpu.SelectedItem!=null;
            stop.Enabled=busy&&session!=null&&!session.Cancel.IsCancellationRequested;
            refresh.Enabled=!busy&&!discovering;gpu.Enabled=!busy&&!discovering;
            label.Enabled=interval.Enabled=folder.Enabled=browse.Enabled=!busy;
        }
        private void StartSession()
        {
            if(Running||gpu.SelectedItem==null)return;
            try
            {
                string root=folder.Text.Trim().Trim('"');
                if(String.IsNullOrWhiteSpace(root)||!Path.IsPathRooted(root))throw new ArgumentException("Select an absolute log folder.");
                Directory.CreateDirectory(root);
                int ms=Int32.Parse(interval.Text.Split(' ')[0],Util.Inv);
                string text=label.Text.Trim();if(text.Length==0)text="Unlabelled";
                if(text.Length>100)text=text.Substring(0,100);
                session=new Session((Device)gpu.SelectedItem,text,root,ms,exe,demo,gpu.Items.Count==1);
                doneShown=false;lastPaintTime=DateTime.MinValue;
                clockChart.Data=powerChart.Data=loadChart.Data=new Sample[0];
                clockChart.Invalidate();powerChart.Invalidate();loadChart.Invalidate();
                task=Task.Run((Action)session.Run);
                status.Text=demo?"DEMO RECORDING":"RECORDING";status.ForeColor=Palette.Accent;
                fileStatus.Text=session.Folder;
                UpdateControls();UpdateUi();
            }
            catch(Exception e){MessageBox.Show(this,e.Message,"Unable to start",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        }
        private void StopSession()
        {
            if(session==null||!Running)return;
            session.Cancel.Cancel();status.Text="SAVING…";status.ForeColor=Palette.Warning;UpdateControls();
        }
        private void OpenFolder()
        {
            try
            {
                string path=session!=null&&Directory.Exists(session.Folder)?session.Folder:folder.Text.Trim().Trim('"');
                if(!Path.IsPathRooted(path))throw new ArgumentException("Select an absolute folder.");
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
            }
            catch(Exception e){MessageBox.Show(this,e.Message,"Open folder",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        private void UpdateUi()
        {
            if(session==null)return;
            bool active=Running;
            lock(session.Gate)
            {
                DateTime end=session.Ended==DateTime.MinValue?DateTime.Now:session.Ended;
                TimeSpan duration=end-session.Started;elapsed.Text=((int)duration.TotalHours).ToString("00")+":"+duration.Minutes.ToString("00")+":"+duration.Seconds.ToString("00");
                sampleCount.Text=session.Samples+" / "+session.HighSamples;
                eventCount.Text=session.Demo?"DEMO":session.EventStatus.StartsWith("Event log unavailable")?"N/A":session.EventStatus.StartsWith("System log checked")?session.Events.ToString(Util.Inv):"—";
                eventStatus.Text=session.EventStatus;eventStatus.ForeColor=session.EventStatus.StartsWith("Event log unavailable")?Palette.Warning:Palette.Muted;
                var cur=session.Current;
                for(int i=0;i<Sample.Metrics.Length;i++)
                {
                    var m=Sample.Metrics[i];var a=session.All[m.Key];var h=session.High[m.Key];
                    var cells=table.Rows[i].Cells;double? live=cur==null?null:cur.Get(m.Key);
                    cells[1].Value=live.HasValue?Util.F(live,"0.#"):"—";
                    cells[2].Value=a.ShowMin();cells[3].Value=a.ShowMean();cells[4].Value=a.ShowMax();cells[5].Value=h.ShowMean();cells[6].Value=h.ShowMax();
                    cells[1].Style.ForeColor=live.HasValue?Palette.Accent:Palette.Muted;
                }
                if(cur==null){voltageStatus.Text="Voltage: waiting for samples";reasonStatus.Text="Clock limiting reasons: —";}
                else
                {
                    voltageStatus.Text="Voltage: "+(String.IsNullOrEmpty(cur.VoltageSource)?"unavailable (enable GPU voltage monitoring in Afterburner)":cur.VoltageSource)
                        +"   |   P-state: "+cur.PState+"   |   Effective clock: "+(String.IsNullOrEmpty(cur.EffectiveSource)?"unavailable":cur.EffectiveSource);
                    var r=cur.Reasons.Where(kv=>kv.Value=="Active").Select(kv=>kv.Key.Replace('_',' ')).ToArray();
                    reasonStatus.Text="Active clock limit: "+(r.Length>0?String.Join(", ",r):cur.Reasons.Values.Any(v=>v=="Not Active")?"None reported":"Unavailable");
                }
                if(lastPaintTime!=session.LastSample)
                {
                    var series=session.History.ToArray();clockChart.Data=powerChart.Data=loadChart.Data=series;
                    clockChart.Invalidate();powerChart.Invalidate();loadChart.Invalidate();lastPaintTime=session.LastSample;
                }
                if(active&&!session.Cancel.IsCancellationRequested)
                {
                    bool stale=session.Samples>0&&(DateTime.Now-session.LastSample).TotalSeconds>Math.Max(5,session.Interval*4/1000.0);
                    status.Text=stale?"TELEMETRY STALLED":demo?"DEMO RECORDING":session.Samples==0?"CONNECTING…":"RECORDING";
                    status.ForeColor=stale?Palette.Warning:Palette.Accent;
                }
                if(!active&&!doneShown)
                {
                    doneShown=true;status.Text=session.State=="Error"?"SESSION ERROR":demo?"DEMO SAVED":"SESSION SAVED";
                    status.ForeColor=session.State=="Error"?Palette.Red:Palette.Accent;
                    fileStatus.Text=session.State=="Error"?session.Failure:session.Folder;
                    // Tooltip-independent error visibility.
                    if(session.State=="Error"&&!closeWhenDone)BeginInvoke(new Action(()=>MessageBox.Show(this,session.Failure,"Monitoring session ended",MessageBoxButtons.OK,MessageBoxIcon.Warning)));
                }
            }
            UpdateControls();
            if(closeWhenDone&&!active){timer.Stop();Close();}
        }
    }

    internal static class SelfTest
    {
        private static void Require(bool yes,string message){if(!yes)throw new Exception(message);}
        internal static int Run()
        {
            string output=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"self-test.txt");
            try
            {
                using(var crest=Brand.LoadCrest())Require(crest.Width==128&&crest.Height==128,"Embedded official crest");
                foreach(var x in new[]{"abc","two,words","quote\"here",""})Require(Util.ParseCsv(Util.Csv(new[]{x}))[0]==x,"CSV round-trip");
                var a=new Stats();a.Add(3000);a.Add(null);a.Add(2900);
                Require(a.Count==2&&a.Min==2900&&a.Max==3000&&a.Mean==2950,"Statistics and missing values");
                var fields=new List<string>{"timestamp","uuid","pstate","utilization.gpu","clocks.current.graphics","power.draw","voltage.gpu","clocks_event_reasons.sw_power_cap"};
                var d=new Device{Uuid="GPU-1",Name="Test",Driver="test",Bus="test",Index="0"};
                var s=Sample.Parse(fields,"2026/01/01 00:00:00.000,GPU-1,P0,98,2890,285.5,1000,Active",d);
                Require(s!=null&&s.High&&s.Get("GraphicsClockMHz")==2890&&s.Get("VoltageMV")==1000&&s.Reasons["sw_power_cap"]=="Active","Telemetry parsing");
                var missing=Sample.Parse(fields,"2026/01/01 00:00:00.000,GPU-1,P8,N/A,315,35,N/A,Not Active",d);
                Require(!missing.High&&!missing.Get("VoltageMV").HasValue,"N/A handling");
                Require(Sample.Parse(fields,"garbage",d)==null,"Reject incomplete rows");
                Require(Sample.Parse(fields,"2026/01/01 00:00:00.000,GPU-2,P0,98,2890,285.5,1000,Active",d)==null,"Reject wrong UUID");
                Require(Util.SafeName("Stock - Gaming / 1")=="Stock-Gaming-1","Safe folder names — repeated separators");
                Require(Util.SafeName("../Stock -- Gaming")=="Stock-Gaming","Safe folder names — path separators");
                Require(Util.SafeName("///")=="Session","Safe folder names — empty label");
                string tmp=Path.Combine(Path.GetTempPath(),"Arkadia-GPU-Monitor-test-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmp);
                try
                {
                    var session=new Session(d,"SelfTest",tmp,250,null,true,true);
                    var task=Task.Run((Action)session.Run);
                    var watch=Stopwatch.StartNew();
                    while(watch.ElapsedMilliseconds<6000&&!task.IsCompleted)
                    {
                        bool enough;lock(session.Gate)enough=session.Samples>=2;
                        if(enough)break;
                        System.Threading.Thread.Sleep(50);
                    }
                    session.Cancel.Cancel();
                    Require(task.Wait(10000),"Demo stop timeout");
                    Require(session.State=="Stopped"&&session.Samples>0&&session.HighSamples>0,"Demo session state");
                    Require(File.ReadAllLines(Path.Combine(session.Folder,"telemetry.csv")).Length==session.Samples+1,"CSV sample count");
                    Require(File.Exists(Path.Combine(session.Folder,"summary.txt"))&&File.Exists(Path.Combine(session.Folder,"events.csv")),"Session output files");
                }
                finally{try{Directory.Delete(tmp,true);}catch{}}
                File.WriteAllText(output,"PASS: Official crest, CSV, missing values, statistics, telemetry parsing, GPU identity, demo start/stop and output files.\r\n");
                return 0;
            }
            catch(Exception e){File.WriteAllText(output,"FAIL: "+e+"\r\n");return 1;}
        }
    }
}
