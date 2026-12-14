using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace HalleyFans;

internal sealed class Dashboard : Form
{
    static readonly Color Background = Color.FromArgb(17, 23, 34), Card = Color.FromArgb(29, 39, 54),
        Muted = Color.FromArgb(173, 190, 210), Mint = Color.FromArgb(87, 226, 192),
        Blue = Color.FromArgb(119, 179, 255), Gold = Color.FromArgb(255, 193, 101);
    readonly Controller control;
    readonly Timer timer = new Timer { Interval = 1500 };
    readonly NotifyIcon tray;
    readonly Icon logo;
    readonly Label temperature, left, right, mode, footer, status, nextLogin;
    readonly ComboBox choices = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly Button apply, auto, fixedButton, curveButton;
    readonly History history = new History();
    readonly Panel editor;
    readonly NumericUpDown[] speeds = new NumericUpDown[2], curve = new NumericUpDown[4];
    readonly bool startup;
    bool useCurve, fault, waiting, filling;
    int[] saved;
    int[] activeCurve;
    int fixedLeft, fixedRight;
    Sample sample;
    DateTime lastApplied;
    public Dashboard(Controller control, bool startup)
    {
        this.control = control;
        this.startup = startup;
        Text = "Halley Fans   ·   HONOR MagicBook 16";
        BackColor = Background; ForeColor = Color.White;
        Font = UiFont(10); AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        ClientSize = new Size(790, 650); StartPosition = FormStartPosition.CenterScreen;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        string logoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "HalleyFans.ico");
        logo = File.Exists(logoPath) ? new Icon(logoPath, 48, 48) : new Icon(Icon, 48, 48);
        LabelAt(this, "Halley Fans", 84, 14, 270, 40, 22, Color.White, true);
        LabelAt(this, "HONOR   /   HYM-WXX     •     EC 2.12", 86, 55, 280, 20, 9, Muted);
        mode = LabelAt(this, "Подключение…", 372, 24, 390, 36, 12, Mint, true);
        mode.TextAlign = ContentAlignment.MiddleRight;
        temperature = Metric(26, "Температура CPU", Gold);
        left = Metric(276, "Вентилятор 1", Mint);
        right = Metric(526, "Вентилятор 2", Blue);
        history.SetBounds(26, 191, 738, 150); Controls.Add(history);
        fixedButton = ActionAt(this, "Вручную", 26, 357, 120, () => SelectEditor(false));
        curveButton = ActionAt(this, "По температуре", 152, 357, 178, () => SelectEditor(true));
        auto = ActionAt(this, "Вернуть автоматику", 520, 357, 244, ReturnAuto);
        auto.ForeColor = Mint;
        editor = Block(26, 404, 738, 119);
        for (int i = 0; i < 2; i++) speeds[i] = Number(18 + i * 180, 13, Controller.Floor(65));
        saved = Profiles.Load();
        waiting = startup && saved != null;
        choices.Items.AddRange(Profiles.Names);
        choices.SetBounds(531,44,187,32);
        for (int i = 0; i < 4; i++)
        {
            curve[i] = Number(18 + i * 125, 13, (saved ?? Profiles.Presets[1])[i]);
            curve[i].ValueChanged += (s,e) => { if (!filling) IdentifyCurve(); };
        }
        IdentifyCurve();
        choices.SelectionChangeCommitted += (s,e) => ChooseProfile();
        SelectEditor(true);
        footer = LabelAt(this, "", 26, 535, 510, 28, 10, Color.White);
        status = LabelAt(this, "", 26, 562, 510, 34, 9, Muted);
        apply = ActionAt(this, "Применить", 558, 540, 206, Apply);
        apply.BackColor = Mint; apply.ForeColor = Background;
        nextLogin = LabelAt(this, "", 26, 603, 320, 30, 10, Mint, true);
        ShowSaved();
        LabelAt(this, "От 80 °C, при сбое или выходе — автоматика HONOR.", 354, 603, 412, 30, 10, Muted);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Открыть Halley Fans", null, (s,e) => Reveal());
        menu.Items.Add("Вернуть автоматику", null, (s,e) => ReturnAuto());
        menu.Items.Add("Выход", null, (s,e) => Close());
        tray = new NotifyIcon { Icon = Icon, Text = "Halley Fans", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (s,e) => Reveal();
        Resize += (s,e) => {
            if (WindowState == FormWindowState.Minimized)
                BeginInvoke(new Action(() => { if (WindowState == FormWindowState.Minimized) Hide(); }));
        };
        timer.Tick += (s,e) => RefreshData();
    }

    public void Run(System.Threading.EventWaitHandle show)
    {
        timer.Tick += (s,e) => { if (show.WaitOne(0)) Reveal(); };
        // Application.Run(form) would show the window even on a tray-only launch.
        FormClosed += (s,e) => Application.ExitThread();
        _ = Handle;
        if (!startup) Show();
        RefreshData();
        timer.Start();
        if (startup && saved == null)
            tray.ShowBalloonTip(6000,"Halley Fans","Нет корректной кривой. Выбери профиль в окне программы.",ToolTipIcon.Warning);
        Application.Run();
    }
    void Reveal() { Show(); WindowState=FormWindowState.Normal; Activate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.DrawIconUnstretched(logo, new Rectangle(26, 22, 48, 48));
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        timer.Stop();
        try { control.Stop(); }
        catch (Exception ex) { Failure(ex); }
        tray.Visible = false; tray.ContextMenuStrip.Dispose(); tray.Dispose(); timer.Dispose();
        Icon.Dispose();
        logo.Dispose();
        base.OnFormClosing(e);
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x218 && m.WParam.ToInt64() == 4 && (control.Active || waiting)) ReturnAuto(); // PBT_APMSUSPEND
        base.WndProc(ref m);
    }
    Panel Block(int x,int y,int w,int h)
    {
        var p = new Panel { BackColor = Card }; p.SetBounds(x,y,w,h); Controls.Add(p); return p;
    }
    static Font UiFont(float points,bool bold=false) => new Font("Segoe UI",points*96/72,bold ? FontStyle.Bold : FontStyle.Regular,GraphicsUnit.Pixel);
    static Label LabelAt(Control p,string text,int x,int y,int w,int h,float size,Color color,bool bold=false)
    {
        var l = new Label { Text = text, ForeColor = color, Font = UiFont(size,bold), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        l.SetBounds(x,y,w,h); p.Controls.Add(l); return l;
    }
    static Button ActionAt(Control p,string text,int x,int y,int w,Action click)
    {
        var b = new Button { Text = text, BackColor = Card, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0; b.SetBounds(x,y,w,36); b.Click += (s,e) => click(); p.Controls.Add(b); return b;
    }
    Label Metric(int x,string title,Color color)
    {
        var p = Block(x,91,238,88); LabelAt(p,title,15,8,215,24,10,Muted);
        return LabelAt(p,"—",13,31,219,48,20,color,true);
    }
    static NumericUpDown Number(int x,int y,int value)
    {
        var n = new NumericUpDown { Minimum=2200, Maximum=4400, Increment=100, Value=value, BackColor=Background, ForeColor=Color.White, Font=UiFont(13), BorderStyle=BorderStyle.FixedSingle };
        n.SetBounds(x,y+30,106,34); return n;
    }
    static int Round(NumericUpDown n) => (int)Math.Round(n.Value/100, MidpointRounding.AwayFromZero)*100;
    void ShowSaved() => nextLogin.Text = "При входе: " + (saved == null ? "автоматика HONOR" : Profiles.Name(saved));
    void IdentifyCurve() => choices.SelectedIndex = Profiles.Index(curve.Select(Round).ToArray());
    void SaveProfile(int[] points)
    {
        if (saved != null && saved.SequenceEqual(points)) return;
        Profiles.Save(points);
        saved=points;
        ShowSaved();
    }
    void ChooseProfile()
    {
        if (choices.SelectedIndex == Profiles.Presets.Length) { IdentifyCurve(); curve[0].Focus(); return; }
        var points = Profiles.Presets[choices.SelectedIndex];
        filling=true;
        for(int i=0;i<curve.Length;i++) curve[i].Value=points[i];
        filling=false;
        try { SaveProfile(points); }
        catch (IOException ex) { Failure(ex); }
        catch (UnauthorizedAccessException ex) { Failure(ex); }
    }
    void SelectEditor(bool byTemp)
    {
        useCurve = byTemp;
        fixedButton.BackColor = byTemp ? Card : Color.FromArgb(39,93,92);
        curveButton.BackColor = byTemp ? Color.FromArgb(39,93,92) : Card;
        foreach (var n in speeds.Concat(curve)) editor.Controls.Remove(n);
        editor.Controls.Remove(choices);
        while (editor.Controls.Count > 0) editor.Controls[0].Dispose();
        if (byTemp)
        {
            for (int i=0;i<4;i++)
            {
                LabelAt(editor,(45+10*i)+" °C",curve[i].Left,10,110,25,10,Muted);
                editor.Controls.Add(curve[i]);
            }
            editor.Controls.Add(choices);
            LabelAt(editor,"Профиль",531,10,187,25,10,Muted);
            LabelAt(editor,"Общая кривая, об/мин. Чтобы изменить обороты сейчас, нажми «Применить».",17,80,700,26,10,Muted);
        }
        else
        {
            for (int i=0;i<2;i++)
            {
                LabelAt(editor,"Вентилятор "+(i+1),speeds[i].Left,10,158,25,10,Muted);
                editor.Controls.Add(speeds[i]);
            }
            LabelAt(editor,"2 200 – 4 400 об/мин",390,20,320,31,13,Color.White,true);
            LabelAt(editor,"Шаг 100 об/мин. Остановка отключена.",390,51,336,30,10,Muted);
            LabelAt(editor,"Задай скорость каждого вентилятора.",17,80,366,26,10,Muted);
        }
    }

    void Apply()
    {
        int[] points = useCurve ? curve.Select(Round).ToArray() : null;
        if (points != null && !Profiles.Valid(points)) { MessageBox.Show(this,"С ростом температуры обороты не должны снижаться.","Halley Fans"); return; }
        if (!control.Active && MessageBox.Show(this,"При управлении из программы заводская кривая не действует. При зависании Windows возврат не гарантирован. Включить?", "Управление вентиляторами", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
        try
        {
            waiting=false;
            sample=control.Read();
            fixedLeft=Round(speeds[0]); fixedRight=Round(speeds[1]);
            ActivateProfile(points);
            if (points!=null) SaveProfile(points);
            fault=false; RefreshData();
        }
        catch (Exception ex) { Failure(ex); }
    }
    void ActivateProfile(int[] points)
    {
        activeCurve=points;
        int a=points==null ? fixedLeft : Controller.Target(points,sample.Temperature);
        int b=points==null ? fixedRight : a;
        if (control.Active) control.Update(sample,a,b); else control.Start(a,b);
        lastApplied=DateTime.UtcNow;
    }
    void ReturnAuto()
    {
        waiting=false;
        try { control.Recover(); fault=false; RefreshData(); }
        catch (Exception ex) { Failure(ex); }
    }
    void Failure(Exception ex)
    {
        bool atLogin=waiting;
        waiting=false;
        string error=ex.Message;
        bool wasActive=control.Active;
        try { control.Stop(); }
        catch (Exception reset) { error="Не подтверждена автоматика! Перезагрузи ноутбук. "+reset.Message; }
        mode.Text=control.Active ? "Проверь охлаждение!" : "Управление отключено";
        status.ForeColor=Gold; status.Text=error; fault=true; apply.Enabled=false;
        footer.Text=control.Active ? "Обороты могут оставаться фиксированными!" : "Нет активной команды программы";
        if (wasActive || atLogin) { if (wasActive) Reveal(); tray.ShowBalloonTip(8000,"Halley Fans",error,ToolTipIcon.Warning); }
    }
    void RefreshData()
    {
        try
        {
            sample=control.Read(); int t=sample.Temperature;
            bool ready=t>=15 && t<Controller.Hot && sample.Left>=1000 && sample.Right>=1000;
            if (waiting && (sample.Flags!=0 || t<15 || t>=Controller.Hot))
                throw new IOException("Автозапуск отменён: проверь температуру и режим контроллера.");
            if (waiting && ready)
            {
                ActivateProfile(saved);
                waiting=false;
            }
            else if (control.Active)
            {
                if (fault) { control.Stop(); return; }
                int a=activeCurve==null ? fixedLeft : Controller.Target(activeCurve,t);
                int b=activeCurve==null ? fixedRight : a;
                if ((DateTime.UtcNow-lastApplied).TotalSeconds>12 && (Math.Abs(sample.Left-control.Left)>500 || Math.Abs(sample.Right-control.Right)>500))
                    throw new IOException("Обороты не следуют заданию. Возврат автоматики.");
                int prevA=control.Left, prevB=control.Right;
                control.Update(sample,a,b);
                if (prevA!=control.Left || prevB!=control.Right) lastApplied=DateTime.UtcNow;
            }
            temperature.Text=$"{t} °C"; left.Text=$"{sample.Left} об/мин"; right.Text=$"{sample.Right} об/мин";
            mode.Text = control.Active ? (activeCurve==null ? "Ручной режим" : "По температуре · "+Profiles.Name(activeCurve)) : waiting ? "Ожидание вентиляторов" : sample.Flags==0 ? "Автоматика HONOR" : "Внешнее управление";
            footer.Text=control.Active ? $"Задано: {control.Left} / {control.Right} об/мин" : "Программа не меняет обороты";
            tray.Text=$"{mode.Text} · {t} °C · {sample.Left}/{sample.Right}";
            if(!fault) { status.ForeColor=Muted; status.Text=$"При {t} °C минимум для обоих режимов — {Controller.Floor(t)} об/мин"; }
            apply.Enabled=(sample.Flags==0 || control.Active) && ready;
            auto.Enabled=sample.Flags!=0 || control.Active || waiting;
            if (!apply.Enabled && !fault && !control.Active) status.Text="Нужны автоматика, оба вентилятора в работе и 15–79 °C.";
            history.Add(sample);
        }
        catch(Exception ex) { temperature.Text=left.Text=right.Text="—"; Failure(ex); }
    }

    sealed class History : Control
    {
        const int Count=81;
        readonly Sample[] data = new Sample[Count];
        int total;
        public History() { DoubleBuffered=true; BackColor=Card; }
        public void Add(Sample s) { data[total++%Count]=s; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
            TextRenderer.DrawText(g,"Последние 2 минуты",Font,new Point(13,8),Muted);
            TextRenderer.DrawText(g,"CPU, °C",Font,new Point(420,8),Gold);
            TextRenderer.DrawText(g,"№ 1, об/мин",Font,new Point(506,8),Mint);
            TextRenderer.DrawText(g,"№ 2, об/мин",Font,new Point(621,8),Blue);
            using var grid=new Pen(Color.FromArgb(49,64,83));
            for(int i=0;i<=2;i++)
            {
                int y=42+i*45;
                g.DrawLine(grid,48,y,677,y);
                TextRenderer.DrawText(g,(100-i*50).ToString(),Font,new Point(8,y-10),Muted);
                TextRenderer.DrawText(g,(5000-i*2500).ToString(),Font,new Point(682,y-10),Muted);
            }
            void Line(Color color,Func<Sample,double> f)
            {
                using var pen=new Pen(color,2);
                PointF prev=default;
                int start=Math.Max(0,total-Count);
                for(int i=start;i<total;i++)
                {
                    var p=new PointF(677-(total-1-i)*629f/(Count-1),132-(float)Math.Min(1,f(data[i%Count]))*90);
                    if(i!=start)g.DrawLine(pen,prev,p);
                    prev=p;
                }
                if(total>0)g.DrawEllipse(pen,prev.X-2,prev.Y-2,4,4);
            }
            Line(Gold,s=>s.Temperature/100d); Line(Mint,s=>s.Left/5000d); Line(Blue,s=>s.Right/5000d);
        }
    }
}
