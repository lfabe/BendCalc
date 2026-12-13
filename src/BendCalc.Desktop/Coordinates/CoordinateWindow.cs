using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Data;
using BendCalc.Desktop.Presentation;
using BendCalc.Desktop.Profiles;
using BendCalc.Dxf;
using BendCalc.Geometry;
using BendCalc.Infrastructure.Projects;
using BendCalc.Infrastructure.Export;
using BendCalc.Reports.Pdf;
using Microsoft.Win32;

namespace BendCalc.Desktop.Coordinates;

public sealed class CoordinateWindow : Window
{
    private readonly ProjectStore store=new();
    private readonly CoordinateArchive archive=new(Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData),"BendCalc","CoordinateTemplates"));
    private readonly ObservableCollection<StepEdit> steps=[];
    private readonly ObservableCollection<PinEdit> pins=[];
    private readonly ObservableCollection<ParameterEdit> parameters=[];
    private readonly ObservableCollection<BindingEdit> bindings=[];
    private readonly ObservableCollection<OverrideEdit> overrides=[];
    private readonly Dictionary<string,TextBox> inputs=new(StringComparer.Ordinal);
    private readonly DataGrid stepGrid,pinGrid,parameterGrid,bindingGrid,overridesGrid;
    private readonly TextBlock status=new() { TextWrapping=TextWrapping.Wrap,Margin=new(0,8,0,7) };
    private readonly ComboBox section=new() { ItemsSource=Options<SectionKind>(),SelectedValuePath="Value",DisplayMemberPath="Label",MinWidth=120 };
    private readonly ComboBox mirror=new() { ItemsSource=new[]{"Нет","Добавить отражённый обратный обход","Только отразить цепь"},MinWidth=180 };
    private readonly CheckBox reverse=new() { Content="Обратить обход после проверки привязок" };
    private readonly CheckBox close=new() { Content="Замкнутая ось" };
    private readonly TabControl tabs=new();
    private readonly TabItem display=new() { Header="Результат" };
    private readonly Sketch sketch=new() { MinHeight=110,ShowVertices=true,ShowDimensions=false };
    private readonly ListBox results=new();
    private Button? export,pdf,html;
    private CalculationReport? report;
    private GeometryModel? model;
    private CoordinateTemplateSnapshot? exactTemplate;
    private CoordinateArchiveEntry? catalogEntry;
    private ProjectSnapshot? project;
    private string projectPath="", clean="", pinnedDefinitionKey="";
    private Guid draftId=Guid.NewGuid();
    private bool updating;

    internal string CurrentHelp => tabs.SelectedIndex is 2 or 3 ? "templates" : "coordinates";

    public CoordinateWindow()
    {
        HelpContext.SetTopic(this, "coordinates");
        Title="Координаты и шаблоны · BendCalc";
        Width=1120; Height=760; MinWidth=620; MinHeight=405; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        if(TryFindResource("AppWindow") is Style w) Style=w;
        var panel=new DockPanel { Margin=new(16) };
        var heading=new StackPanel();
        heading.Children.Add(new TextBlock { Text="Координаты и шаблоны",FontSize=21,FontWeight=FontWeights.SemiBold });
        heading.Children.Add(new TextBlock { Text="Прямые, дуги, скругления, симметрия и контроль координат. Неопределённый ввод не достраивается автоматически.",TextWrapping=TextWrapping.Wrap,Margin=new(0,4,0,7) });
        heading.Children.Add(Bar(
            Key("Новый пример",LoadExample),Key("Открыть проект…",OpenProject),Key("Сохранить",()=>SaveProject(false)),
            Key("Сохранить копию…",()=>SaveProject(true)),Key("Каталог версий…",OpenTemplate),Key("В каталог: новый / следующая версия",Publish)));
        DockPanel.SetDock(heading,Dock.Top); panel.Children.Add(heading);
        var footer=new StackPanel(); footer.Children.Add(status);
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        export=Key("DXF оси и границ…",Export);
        pdf=Key("PDF…",()=>ExportReport(true));
        html=Key("HTML…",()=>ExportReport(false));
        footer.Children.Add(Bar(Key("Построить по координатам",()=>Compute(false)),
            Key("Рассчитать шаблон с исполнением",()=>Compute(true)),export,pdf,html,
            HelpContext.Guide(), new Button { Content="Закрыть",IsCancel=true,Margin=new(0,0,6,4) }));
        DockPanel.SetDock(footer,Dock.Bottom); panel.Children.Add(footer);
        tabs.Margin=new(0,8,0,0); panel.Children.Add(tabs);

        var baseFields=new StackPanel { Margin=new(12) };
        HelpContext.SetTopic(section, "section");
        Pair(baseFields,"Сечение",section);
        Input(baseFields,"size","Диаметр, ширина или размер под ключ, мм");
        Input(baseFields,"height","Высота прямоугольного сечения, мм");
        Input(baseFields,"orientation","Ориентация некруглого сечения, °");
        Input(baseFields,"x","Начало X, мм"); Input(baseFields,"y","Начало Y, мм");
        Input(baseFields,"heading","Начальная касательная, ° (необязательно)");
        Pair(baseFields,"Симметрия",mirror);
        Input(baseFields,"mx","Точка оси симметрии X, мм"); Input(baseFields,"my","Точка оси симметрии Y, мм");
        Input(baseFields,"mh","Направление оси симметрии, °");
        baseFields.Children.Add(reverse); baseFields.Children.Add(close);
        tabs.Items.Add(Tab("Базы и сечение",new ScrollViewer { Content=baseFields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto }));

        stepGrid=GridFor(steps,"Звенья");
        TextColumn(stepGrid,"ID",nameof(StepEdit.Id)); EnumColumn<CoordinateKind>(stepGrid,"Тип",nameof(StepEdit.Kind));
        TextColumn(stepGrid,"X конца",nameof(StepEdit.X)); TextColumn(stepGrid,"Y конца",nameof(StepEdit.Y));
        TextColumn(stepGrid,"Длина, мм",nameof(StepEdit.Length));TextColumn(stepGrid,"R, мм",nameof(StepEdit.Radius));
        TextColumn(stepGrid,"Поворот, °",nameof(StepEdit.Sweep)); EnumColumn<RadiusBasis>(stepGrid,"База R",nameof(StepEdit.Basis));
        var branchColumn=new DataGridComboBoxColumn { Header="Ветвь дуги",
            ItemsSource=new[]{new Option<ArcBranch?>(null,"Не задана")}.Concat(Enum.GetValues<ArcBranch>().Select(v=>new Option<ArcBranch?>(v,Caption(v)))).ToArray(),
            SelectedValuePath="Value",DisplayMemberPath="Label",
            SelectedValueBinding=new Binding(nameof(StepEdit.Branch)){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged} };
        stepGrid.Columns.Add(branchColumn);
        TextColumn(stepGrid,"Метка",nameof(StepEdit.Label)); Flag(stepGrid,"Учесть",nameof(StepEdit.Included));
        pinGrid=GridFor(pins,"Контрольные привязки");
        TextColumn(pinGrid,"ID звена",nameof(PinEdit.Id)); TextColumn(pinGrid,"X",nameof(PinEdit.X));
        TextColumn(pinGrid,"Y",nameof(PinEdit.Y)); TextColumn(pinGrid,"Касательная, °",nameof(PinEdit.Heading)); Flag(pinGrid,"К началу",nameof(PinEdit.AtStart));
        tabs.Items.Add(Tab("Звенья и привязки",Split(
            Group("Для скругления задайте радиус между двумя прямыми. Перед ним конец прямой означает виртуальную вершину.",stepGrid,
                Commands(steps,stepGrid,()=>new StepEdit { Id=Unique(steps.Select(x=>x.Id),"s") },move:true)),
            Group("Контроль по устойчивому ID. Добавленная зеркальная часть имеет ID mirror/<исходный ID>.",pinGrid,
                Commands(pins,pinGrid,()=>new PinEdit())))));

        parameterGrid=GridFor(parameters,"Параметры шаблона");
        TextColumn(parameterGrid,"Имя",nameof(ParameterEdit.Name)); EnumColumn<CoordinateDimension>(parameterGrid,"Размерность",nameof(ParameterEdit.Dimension));
        TextColumn(parameterGrid,"Выражение",nameof(ParameterEdit.Expression),175); TextColumn(parameterGrid,"Минимум",nameof(ParameterEdit.Min));
        TextColumn(parameterGrid,"Максимум",nameof(ParameterEdit.Max));
        bindingGrid=GridFor(bindings,"Привязки параметров к геометрии");
        TextColumn(bindingGrid,"Имя параметра",nameof(BindingEdit.Name)); EnumColumn<CoordinateField>(bindingGrid,"Поле",nameof(BindingEdit.Field),148);
        TextColumn(bindingGrid,"ID звена (если нужен)",nameof(BindingEdit.Step),150); Flag(bindingGrid,"К началу привязки",nameof(BindingEdit.AtStart));
        overridesGrid=GridFor(overrides,"Переопределения исполнения");
        TextColumn(overridesGrid,"Имя параметра",nameof(OverrideEdit.Name)); TextColumn(overridesGrid,"Выражение",nameof(OverrideEdit.Expression),220);
        var editor=Split(Group("Укажите именованные выражения с единицами: -56 mm, 90 deg, 0.4. Границы углов вводятся в градусах.",parameterGrid,
            Commands(parameters,parameterGrid,()=>new ParameterEdit { Name=Unique(parameters.Select(x=>x.Name),"P") })),
            Group("При публикации исходные значения параметров должны точно соответствовать геометрическому образцу.",bindingGrid,
                Commands(bindings,bindingGrid,()=>new BindingEdit())));
        var templatePage=new DockPanel { Margin=new(10) };
        var title=new StackPanel { Margin=new(0,0,0,7) };
        Input(title,"name","Название сохраняемого шаблона");
        DockPanel.SetDock(title,Dock.Top); templatePage.Children.Add(title); templatePage.Children.Add(editor);
        tabs.Items.Add(Tab("Шаблон",templatePage));
        tabs.Items.Add(Tab("Исполнение",Group("Переопределите выражения выбранных параметров. Остальные значения возьмутся из шаблона.",overridesGrid,
            Commands(overrides,overridesGrid,()=>new OverrideEdit()))));

        var items=new FrameworkElementFactory(typeof(TextBlock));
        items.SetBinding(TextBlock.TextProperty,new Binding());
        items.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);
        results.ItemTemplate=new DataTemplate { VisualTree=items };
        AutomationProperties.SetName(sketch,"Эскиз координатной цепи");
        AutomationProperties.SetName(results,"Диагностика и длины");
        display.Content=Split(sketch,results); tabs.Items.Add(display);
        section.SelectionChanged+=(_,_)=>Invalidate();
        mirror.SelectionChanged+=(_,_)=>Invalidate();
        foreach(var box in new[]{reverse,close}) { box.Checked+=(_,_)=>Invalidate(); box.Unchecked+=(_,_)=>Invalidate(); }

        Content=panel;
        Load(CoordinateWorkspace.Example(),CoordinateWorkspace.ExampleTemplate(Guid.NewGuid()),[]);
        clean=KeyState(); status.Text="Демонстрационная скоба: измените координаты или выражение исполнения.";
    }

    private void Pair(Panel parent,string label,FrameworkElement control)
    {
        var row=new DockPanel { Margin=new(0,2,0,2) };
        var name=new TextBlock { Text=label,Width=235,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,10,0) };
        DockPanel.SetDock(name,Dock.Left); row.Children.Add(name);
        AutomationProperties.SetName(control,label); row.Children.Add(control); parent.Children.Add(row);
    }

    private void Input(Panel parent,string key,string label)
    {
        var b=new TextBox();
        if (key is "size" or "height" or "orientation") HelpContext.SetTopic(b, "section");
        inputs.Add(key,b); Pair(parent,label,b);
        b.TextChanged+=(_,_)=>Invalidate();
    }

    private static Button Key(string title,Action act)
    {
        var b=new Button { Content=title,Margin=new(0,0,6,4),Padding=new(9,4,9,4) };
        b.Click+=(_,_)=>act();
        return b;
    }
    private static WrapPanel Bar(params UIElement[] nodes)
    {
        var b=new WrapPanel(); foreach(var n in nodes)b.Children.Add(n); return b;
    }
    private static TabItem Tab(string title,UIElement body)=>new() { Header=title,Content=body };
    private static Grid Split(UIElement top,UIElement bottom)
    {
        var g=new Grid { Margin=new(5) };
        g.RowDefinitions.Add(new() { Height=new(1,GridUnitType.Star) });
        g.RowDefinitions.Add(new() { Height=new(1,GridUnitType.Star) });
        g.Children.Add(top); Grid.SetRow(bottom,1); g.Children.Add(bottom); return g;
    }
    private static DockPanel Group(string help,FrameworkElement body,UIElement commands)
    {
        var panel=new DockPanel { Margin=new(6) };
        var stack=new StackPanel();
        stack.Children.Add(new TextBlock { Text=help,TextWrapping=TextWrapping.Wrap,Margin=new(0,0,0,4) });
        stack.Children.Add(commands); DockPanel.SetDock(stack,Dock.Top); panel.Children.Add(stack);panel.Children.Add(body);
        return panel;
    }
    private DataGrid GridFor<T>(ObservableCollection<T> data,string title)
    {
        var g=new DataGrid { ItemsSource=data,AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,SelectionMode=DataGridSelectionMode.Single,
            EnableRowVirtualization=true,EnableColumnVirtualization=true };
        AutomationProperties.SetName(g,title);
        g.PreparingCellForEdit+=(_,_)=>Invalidate(); return g;
    }
    private static void TextColumn(DataGrid grid,string header,string path,double width=92)=>grid.Columns.Add(new DataGridTextColumn {
        Header=header,Binding=new Binding(path) { UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged },Width=width });
    private static void EnumColumn<T>(DataGrid grid,string header,string path,double width=112) where T:struct,Enum
        =>grid.Columns.Add(new DataGridComboBoxColumn { Header=header,ItemsSource=Options<T>(),Width=width,
            SelectedValuePath="Value",DisplayMemberPath="Label",
            SelectedValueBinding=new Binding(path){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged} });
    private static void Flag(DataGrid grid,string header,string path)=>grid.Columns.Add(new DataGridCheckBoxColumn { Header=header,
        Binding=new Binding(path){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged} });

    public sealed record Option<T>(T Value,string Label);
    private static Option<T>[] Options<T>() where T:struct,Enum=>Enum.GetValues<T>().Select(v=>new Option<T>(v,Caption(v))).ToArray();
    private static string Caption(object enumValue)=>enumValue switch
    {
        SectionKind.Round=>"Круглое",SectionKind.Rectangle=>"Прямоугольное",SectionKind.Hexagon=>"Шестигранное",
        CoordinateKind.Line=>"Прямая",CoordinateKind.Arc=>"Дуга",CoordinateKind.Fillet=>"Скругление",
        RadiusBasis.Axis=>"Ось",RadiusBasis.Inner=>"Внутренняя",RadiusBasis.Outer=>"Наружная",
        ArcBranch.CounterclockwiseMinor=>"Малая против часовой",ArcBranch.CounterclockwiseMajor=>"Большая против часовой",
        ArcBranch.ClockwiseMinor=>"Малая по часовой",ArcBranch.ClockwiseMajor=>"Большая по часовой",
        CoordinateDimension.Length=>"Длина",CoordinateDimension.Angle=>"Угол",CoordinateDimension.Scalar=>"Число",
        CoordinateField.OriginX=>"Начальная точка X",CoordinateField.OriginY=>"Начальная точка Y",
        CoordinateField.Heading=>"Начальная касательная",CoordinateField.SectionSize=>"Размер сечения",
        CoordinateField.SectionHeight=>"Высота сечения",CoordinateField.SectionOrientation=>"Ориентация сечения",
        CoordinateField.SymmetryX=>"Симметрия X",CoordinateField.SymmetryY=>"Симметрия Y",
        CoordinateField.SymmetryHeading=>"Направление симметрии",
        CoordinateField.EndX=>"Конец X",CoordinateField.EndY=>"Конец Y",CoordinateField.Length=>"Длина прямой",
        CoordinateField.Radius=>"Радиус",CoordinateField.Sweep=>"Поворот",CoordinateField.PinX=>"Привязка X",
        CoordinateField.PinY=>"Привязка Y",CoordinateField.PinHeading=>"Касательная привязки",_=>"Не поддерживается"
    };

    private WrapPanel Commands<T>(ObservableCollection<T> list,DataGrid grid,Func<T> add,bool move=false) where T:class
    {
        var bar=Bar(Key("Добавить",()=>
        {
            if(list.Count>=2048) { status.Text="Лимит 2048 строк в редакторе."; return; }
            var v=add(); list.Add(v); grid.SelectedItem=v;grid.ScrollIntoView(v); Invalidate();
        }),Key("Удалить выбранное",()=>{ if(grid.SelectedItem is T item) { list.Remove(item);Invalidate(); } }));
        void Move(int delta)
        {
            var i=grid.SelectedIndex; if(i<0||i+delta<0||i+delta>=list.Count)return;
            list.Move(i,i+delta); grid.SelectedIndex=i+delta; Invalidate();
        }
        if(move)
        {
            bar.Children.Add(Key("Выше",()=>Move(-1)));
            bar.Children.Add(Key("Ниже",()=>Move(1)));
        }
        return bar;
    }

    private static string Unique(IEnumerable<string> names,string prefix)
    {
        var used=names.ToHashSet(StringComparer.Ordinal);
        for(var i=1;;i++) if(!used.Contains(prefix+i)) return prefix+i;
    }
    private static string ReadNum(double? x)=>x is double d?Numbers.Raw(d):"";
    private static double? Degrees(double? a)=>a.HasValue?double.RadiansToDegrees(a.Value):null;
    private static double? Radians(double? a)=>a.HasValue?double.DegreesToRadians(a.Value):null;
    private static double Num(string? text,string label)=>Numbers.Parse(text)??throw new FormatException("Введите "+label+".");
    private static double? Opt(string? text,string label)=>string.IsNullOrWhiteSpace(text)?null:Num(text,label);

    private CoordinateRequest ReadRequest()
    {
        double Read(string k)=>Num(inputs[k].Text,k);
        double? Maybe(string k)=>Opt(inputs[k].Text,k);
        var dimension=Read("size");
        var profile=section.SelectedValue switch {
            SectionKind.Round=>Section.Round(dimension),
            SectionKind.Rectangle=>Section.Rectangle(dimension,Read("height"),double.DegreesToRadians(Read("orientation"))),
            SectionKind.Hexagon=>Section.Hexagon(dimension,double.DegreesToRadians(Read("orientation"))),
            _=>throw new FormatException("Выберите вид сечения.")
        };
        var symmetry=mirror.SelectedIndex>0?new SymmetryAxis(new(Read("mx"),Read("my")),double.DegreesToRadians(Read("mh")),
            mirror.SelectedIndex==1):null;
        return new(steps.Select(s=>s.Build()).ToArray(),profile,new(Read("x"),Read("y")),Radians(Maybe("heading")),symmetry,
            reverse.IsChecked==true,close.IsChecked==true,pins.Select(p=>p.Build()).ToArray());
    }

    private CoordinateTemplateSnapshot ReadTemplate(CoordinateRequest request,Guid id,int version)=>new(id,version,
        inputs["name"].Text.Trim(),request,parameters.Select(p=>p.Build()).ToArray(),bindings.Select(b=>b.Build()).ToArray());
    private CoordinateRowValue[] ReadOverrides()=>overrides.Select(x=>new CoordinateRowValue(x.Name.Trim(),x.Expression)).ToArray();

    private void Load(CoordinateRequest request,CoordinateTemplateSnapshot? t,IReadOnlyList<CoordinateRowValue> row)
    {
        if(request is null || request.Steps is null||request.Section is null || request.Steps.Any(x=>x is null) ||
           request.Pins?.Any(x=>x is null)==true || t is { Parameters:null } || t is { Bindings:null } ||
           t?.Parameters.Any(x=>x is null)==true || t?.Bindings.Any(x=>x is null)==true || row is null || row.Any(x=>x is null))
            throw new FormatException("Неполное определение координат.");
        updating=true;
        try
        {
            exactTemplate=t;
            draftId=Guid.NewGuid();
            section.SelectedValue=request.Section.Kind;
            inputs["size"].Text=ReadNum(request.Section.Size); inputs["height"].Text=ReadNum(request.Section.Height);
            inputs["orientation"].Text=ReadNum(Degrees(request.Section.OrientationRadians));
            inputs["x"].Text=ReadNum(request.Origin.X); inputs["y"].Text=ReadNum(request.Origin.Y);
            inputs["heading"].Text=ReadNum(Degrees(request.HeadingRadians));
            mirror.SelectedIndex=request.Symmetry is { } axis?(axis.AppendReversed?1:2):0;
            inputs["mx"].Text=ReadNum(request.Symmetry?.Origin.X); inputs["my"].Text=ReadNum(request.Symmetry?.Origin.Y);
            inputs["mh"].Text=ReadNum(Degrees(request.Symmetry?.HeadingRadians));
            reverse.IsChecked=request.Reverse; close.IsChecked=request.Closed;
            inputs["name"].Text=t?.Name??"";
            steps.Clear();
            foreach(var x in request.Steps) steps.Add(new() { Id=x.Id,Kind=x.Kind,X=ReadNum(x.End?.X),Y=ReadNum(x.End?.Y),
                Length=ReadNum(x.LengthMm),Radius=ReadNum(x.RadiusMm),Sweep=ReadNum(Degrees(x.SweepRadians)),
                Basis=x.Basis,Branch=x.Branch,Label=x.Label??"",Included=x.Included });
            pins.Clear();
            foreach(var p in request.Pins??[]) pins.Add(new() { Id=p.Id,X=ReadNum(p.X),Y=ReadNum(p.Y),Heading=ReadNum(Degrees(p.HeadingRadians)),AtStart=p.AtStart });
            parameters.Clear();
            foreach(var p in t?.Parameters??[]) parameters.Add(new() { Name=p.Name,Dimension=p.Dimension,Expression=p.Expression,
                Min=ReadNum(p.Dimension==CoordinateDimension.Angle?Degrees(p.Minimum):p.Minimum),
                Max=ReadNum(p.Dimension==CoordinateDimension.Angle?Degrees(p.Maximum):p.Maximum) });
            bindings.Clear();
            foreach(var b in t?.Bindings??[]) bindings.Add(new() { Name=b.Name,Field=b.Field,Step=b.StepId??"",AtStart=b.AtStart });
            overrides.Clear();
            foreach(var o in row) overrides.Add(new() { Name=o.Name,Expression=o.Expression });
            pinnedDefinitionKey=t is null?"":DefinitionKey();
            ResetDisplay();
        }
        finally { updating=false; }
    }

    private void LoadExample()
    {
        if(!CanLeave()) return;
        Load(CoordinateWorkspace.Example(),CoordinateWorkspace.ExampleTemplate(Guid.NewGuid()),[]);
        catalogEntry=null; project=null; projectPath=""; clean=KeyState();
        status.Text="Демонстрационный координатный пример. В каталоге не сохранён.";
    }

    private void Compute(bool template)
    {
        Commit(); ResetDisplay(); Do(()=>
        {
            var r=ReadRequest();
            var t=template?DefinitionForProject(r):null;
            var rows=template?ReadOverrides():[];
            var calc=t is null?CoordinateSolver.Solve(r):CoordinateWorkspace.Evaluate(t,rows);
            ShowWithReport(new(CoordinateWorkspace.ProjectFormat,t?.Example??r,t,rows,null,false,CoordinateWorkspace.Version),calc);
        });
    }
    private void Show(GeometryOutcome r)
    {
        model=r.Model;
        var drawing=new BendCalc.Desktop.Presentation.Drawing(r.Model,r.Diagnostics.Select(x=>new Notice(x.Code,x.Target,x.Message,x.Hint)).ToArray(),[]);
        sketch.Drawing=drawing; sketch.Fit();
        export!.IsEnabled=r.Model is { IsPartial:false };
        results.ItemsSource=drawing.Diagnostics.Select(x=>x.FullText).Concat(drawing.Terms.Select(x=>x.Title+" · "+x.Value+" · "+x.Coordinates)).ToArray();
        status.Text=model is null?"Расчёт недействителен. См. диагностику.":model.IsPartial
            ?$"Частично: {OutputUnits.Length(model.IncludedLength).Display} включено. Это не длина заготовки."
            :$"Осевая длина {OutputUnits.Length(model.Length).Display}. Припуски не входят.";
        tabs.SelectedItem=display;
    }

    private void ShowWithReport(CoordinateSaved source,GeometryOutcome outcome)
    {
        Show(outcome);
        report=CoordinateReports.Create(source,outcome,DateTimeOffset.Now,typeof(CoordinateWindow).Assembly.GetName().Version?.ToString(3)??"");
        pdf!.IsEnabled=html!.IsEnabled=true;
    }
    private void ResetDisplay()
    {
        model=null;report=null; sketch.Drawing=null;results.ItemsSource=null;
        if(export is not null)export.IsEnabled=false;
        if(pdf is not null)pdf.IsEnabled=false;
        if(html is not null)html.IsEnabled=false;
    }
    private void Invalidate()
    {
        if(updating || (model is null&&results.ItemsSource is null)) return;
        ResetDisplay();status.Text="Данные изменены. Выполните новое построение.";
    }

    private void Publish()
    {
        Commit();
        Do(()=>
        {
            var prior=catalogEntry;
            var id=prior?.Snapshot.Id??Guid.NewGuid();
            var version=prior is null?1:checked(prior.Snapshot.Version+1);
            var draft=ReadTemplate(ReadRequest(),id,version);
            var saved=archive.Publish(draft,prior);
            catalogEntry=saved; exactTemplate=saved.Snapshot; pinnedDefinitionKey=DefinitionKey();
            status.Text=$"Шаблон «{saved.Snapshot.Name}» сохранён в локальном каталоге, версия {version}. Проекты не изменены.";
        });
    }

    private sealed record TemplatePick(Guid Id,int Version,string Title);
    private void OpenTemplate()
    {
        if(!CanLeave())return;
        Do(()=>
        {
            var records=new List<TemplatePick>();
            foreach(var (id,ver) in archive.Index())
            {
                try { records.Add(new(id,ver,$"{archive.Open(id,ver).Snapshot.Name} · v{ver}")); }
                catch(Exception ex) when(ex is IOException or FormatException or UnauthorizedAccessException)
                { records.Add(new(id,ver,$"{id.ToString("N")[..8]} · v{ver} · не читается")); }
            }
            if(records.Count==0) throw new FormatException("Каталог пуст. Сохраните собственный шаблон из вкладки «Шаблон».");
            var selector=new ListBox { ItemsSource=records,DisplayMemberPath=nameof(TemplatePick.Title) };
            var host=new DockPanel { Margin=new(12) };
            var open=new Button { Content="Открыть выбранную версию",IsDefault=true,Margin=new(0,8,0,0) };
            var actions=Bar(HelpContext.Guide(),open);
            DockPanel.SetDock(actions,Dock.Bottom);host.Children.Add(actions);host.Children.Add(selector);
            var dialog=new Window { Title="Каталог шаблонов",Owner=this,Width=550,Height=410,Content=host,
                WindowStartupLocation=WindowStartupLocation.CenterOwner };
            HelpContext.SetTopic(dialog,"templates");
            open.Click+=(_,_)=> { if(selector.SelectedItem is TemplatePick)dialog.DialogResult=true; };
            if(dialog.ShowDialog()!=true || selector.SelectedItem is not TemplatePick p) return;
            var s=archive.Open(p.Id,p.Version);
            var publication=CoordinateWorkspace.Open(s.Snapshot);
            if(publication.Template is not { } exact)
                throw new FormatException(string.Join("\n",publication.Diagnostics.Select(x=>x.Code+" "+x.Message)));
            Load(exact.Snapshot.Example,exact.Snapshot,[]);
            catalogEntry=s;project=null;projectPath=""; clean=KeyState();
            ShowWithReport(new(CoordinateWorkspace.ProjectFormat,exact.Snapshot.Example,exact.Snapshot,[],null,
                exact.Example.IsPartial,CoordinateWorkspace.Version),new(exact.Example,[]));
        });
    }

    private const string Filter="Координатный проект BendCalc (*.coordinate.bcproj)|*.coordinate.bcproj";
    private void OpenProject()
    {
        if(!CanLeave())return;
        var dialog=new OpenFileDialog { Filter=Filter };
        if(dialog.ShowDialog(this)!=true)return;
        Do(()=>
        {
            var envelope=store.Open(dialog.FileName);
            var p=CoordinateWorkspace.ReadProject(envelope.Data);
            if(p.Format!=CoordinateWorkspace.ProjectFormat)throw new FormatException("Это не координатный проект.");
            Load(p.Request,p.Template,p.Overrides);
            clean=KeyState(); projectPath=dialog.FileName; catalogEntry=null;
            project=p.GeometryVersion==CoordinateWorkspace.Version && envelope.SourceSchemaVersion==ProjectStore.CurrentSchemaVersion?envelope:null;
            var compatible=p.GeometryVersion==CoordinateWorkspace.Version;
            if(compatible)
            {
                var r=p.Template is { } t?CoordinateWorkspace.Evaluate(t,p.Overrides):CoordinateSolver.Solve(p.Request);
                var length=SaveLength(r.Model);
                if(p.SavedLength is null || p.SavedLength==length && p.IsPartial==r.Model?.IsPartial) { ShowWithReport(p,r);return; }
            }
            ResetDisplay();tabs.SelectedItem=display;
            var archiveLabel=p.IsPartial?"Архивная длина включённых участков":"Архивная длина оси";
            if(double.TryParse(p.SavedLength,NumberStyles.Float,CultureInfo.InvariantCulture,out var archived)&&double.IsFinite(archived)&&archived>0d)
                results.ItemsSource=new[]{$"{archiveLabel}: {Numbers.Display(archived,6)} мм. Только для сверки; не применяйте для выпуска."};
            status.Text="Версия или сохранённое значение не совпадают. Исходник оставлен без изменений.";
            project=null;
        });
    }

    private void SaveProject(bool forceCopy)
    {
        Commit();
        Do(()=>
        {
            var request=ReadRequest();
            CoordinateTemplateSnapshot? snap=null;
            if(parameters.Count!=0||bindings.Count!=0)
            {
                var checkedTemplate=CoordinateWorkspace.Open(DefinitionForProject(request));
                if(checkedTemplate.Template is not { } t)
                    throw new ArgumentException(string.Join("\n",checkedTemplate.Diagnostics.Select(e=>e.Code+" "+e.Message)));
                snap=t.Snapshot;
            }
            var rows=ReadOverrides();
            if(snap is null && rows.Length!=0)throw new ArgumentException("Переопределения требуют шаблона.");
            var calculated=snap is null?CoordinateSolver.Solve(request):CoordinateWorkspace.Evaluate(snap,rows);
            var saved=new CoordinateSaved(CoordinateWorkspace.ProjectFormat,snap?.Example??request,snap,rows,
                SaveLength(calculated.Model),calculated.Model?.IsPartial==true,CoordinateWorkspace.Version,
                calculated.Model is { } m?OutputUnits.Length(m.IsPartial?m.IncludedLength:m.Length):null);
            var target=projectPath;
            if(forceCopy||project is null||target=="")
            {
                var d=new SaveFileDialog { Filter=Filter,DefaultExt=".coordinate.bcproj",AddExtension=true,OverwritePrompt=false };
                if(d.ShowDialog(this)!=true)return;
                target=d.FileName;forceCopy=true;
            }
            var data=JsonSerializer.SerializeToElement(saved,CoordinateWorkspace.Json);
            project=forceCopy?store.Create(target,Guid.NewGuid(),data):store.Save(target,project!,data);
            projectPath=target;clean=KeyState(); exactTemplate=snap;
            pinnedDefinitionKey=snap is null?"":DefinitionKey();
            draftId=Guid.NewGuid();
            status.Text=$"Ревизия {project.Revision} сохранена: {Path.GetFileName(target)}.";
        });
    }

    private CoordinateTemplateSnapshot DefinitionForProject(CoordinateRequest request)
    {
        if(exactTemplate is { } pinned && DefinitionKey()==pinnedDefinitionKey) return pinned;
        return ReadTemplate(request,draftId,1);
    }

    private static string? SaveLength(GeometryModel? m)=>m is null?null:
        (m.IsPartial?m.IncludedLength:m.Length).ToString("R",CultureInfo.InvariantCulture);

    private void ExportReport(bool toPdf)
    {
        if(report is not { } r)return;
        var d=new SaveFileDialog {
            Filter=toPdf?"PDF (*.pdf)|*.pdf":"HTML (*.html)|*.html",
            DefaultExt=toPdf?".pdf":".html",AddExtension=true,OverwritePrompt=false
        };
        if(d.ShowDialog(this)!=true)return;
        Do(()=>
        {
            if(toPdf)PdfReport.WriteNew(d.FileName,r);else HtmlReport.WriteNew(d.FileName,HtmlReport.Render(r));
            status.Text="Отчёт сохранён. Исходные данные не изменены.";
        });
    }

    private void Export()
    {
        if(model is not { IsPartial:false } current)return;
        var d=new SaveFileDialog { Filter="DXF (*.dxf)|*.dxf",DefaultExt=".dxf",AddExtension=true,OverwritePrompt=false };
        if(d.ShowDialog(this)!=true)return;
        Do(()=>
        {
            var bytes=DxfExchange.Export(current);
            using var f=new FileStream(d.FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            f.Write(bytes);
            status.Text="DXF сохранён. Геометрическая ось, без технологических поправок.";
        });
    }

    private void Commit()
    {
        foreach(var g in new[]{stepGrid,pinGrid,parameterGrid,bindingGrid,overridesGrid})
        { g.CommitEdit(DataGridEditingUnit.Cell,true);g.CommitEdit(DataGridEditingUnit.Row,true); }
    }
    private string DefinitionKey()=>JsonSerializer.Serialize(new { Inputs=inputs.Values.Select(b=>b.Text).ToArray(),
        Section=section.SelectedIndex,Mirror=mirror.SelectedIndex,Reverse=reverse.IsChecked,Close=close.IsChecked,
        Steps=steps,Pins=pins,Parameters=parameters,Bindings=bindings });
    private string KeyState()=>JsonSerializer.Serialize(new { Definition=DefinitionKey(),Overrides=overrides });
    private bool CanLeave()
    {
        Commit();
        return clean==KeyState()||MessageBox.Show(this,"Оставить изменения несохранёнными?","BendCalc",MessageBoxButton.YesNo,
            MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    }
    protected override void OnClosing(CancelEventArgs e) { if(!CanLeave())e.Cancel=true;base.OnClosing(e); }
    private void Do(Action action)
    {
        try { action(); }
        catch(Exception e) when(e is FormatException or ArgumentException or IOException or UnauthorizedAccessException or JsonException or OverflowException or InvalidOperationException)
        { status.Text=e.Message; }
    }

    public sealed class StepEdit
    {
        public string Id{get;set;}=""; public CoordinateKind Kind{get;set;}=CoordinateKind.Line;
        public string X{get;set;}=""; public string Y{get;set;}="";
        public string Length{get;set;}=""; public string Radius{get;set;}="";
        public string Sweep{get;set;}=""; public RadiusBasis Basis{get;set;}=RadiusBasis.Axis;
        public ArcBranch? Branch{get;set;} public string Label{get;set;}=""; public bool Included{get;set;}=true;
        public CoordinateStep Build()
        {
            var x=Opt(X,"X конца "+Id);var y=Opt(Y,"Y конца "+Id);
            if(x.HasValue!=y.HasValue)throw new FormatException($"Задайте обе координаты конца {Id} или оставьте обе пустыми.");
            return new(Id.Trim(),Kind,x is double a&&y is double b?new(a,b):null,Opt(Length,"длину "+Id),
                Opt(Radius,"радиус "+Id),Radians(Opt(Sweep,"поворот "+Id)),Basis,Branch,Label.Trim(),Included);
        }
    }
    public sealed class PinEdit
    {
        public string Id{get;set;}="";public string X{get;set;}="";public string Y{get;set;}="";public string Heading{get;set;}="";
        public bool AtStart{get;set;}
        public CoordinatePin Build()=>new(Id.Trim(),Opt(X,"X привязки"),Opt(Y,"Y привязки"),AtStart,Radians(Opt(Heading,"направление привязки")));
    }
    public sealed class ParameterEdit
    {
        public string Name{get;set;}="";public CoordinateDimension Dimension{get;set;}=CoordinateDimension.Length;
        public string Expression{get;set;}="";public string Min{get;set;}="";public string Max{get;set;}="";
        public CoordinateParameter Build()
        {
            var a=Opt(Min,"минимум "+Name);var b=Opt(Max,"максимум "+Name);
            return new(Name.Trim(),Dimension,Expression,Dimension==CoordinateDimension.Angle?Radians(a):a,Dimension==CoordinateDimension.Angle?Radians(b):b);
        }
    }
    public sealed class BindingEdit
    {
        public string Name{get;set;}="";public CoordinateField Field{get;set;}=CoordinateField.EndY;
        public string Step{get;set;}="";public bool AtStart{get;set;}
        public CoordinateBinding Build()=>new(Name.Trim(),Field,string.IsNullOrWhiteSpace(Step)?null:Step.Trim(),AtStart);
    }
    public sealed class OverrideEdit { public string Name{get;set;}="";public string Expression{get;set;}=""; }
}
