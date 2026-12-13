using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using BendCalc.Calculations;
using BendCalc.Desktop.Presentation;
using BendCalc.Desktop.Profiles;
using BendCalc.Infrastructure.Export;
using BendCalc.Infrastructure.Profiles;
using BendCalc.Infrastructure.Projects;
using BendCalc.Reports.Pdf;
using Microsoft.Win32;

namespace BendCalc.Desktop.Sheet;

public partial class SheetWindow : Window
{
    private readonly ProjectStore store=new();
    private readonly ProfileArchive profiles=new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BendCalc","Profiles"));
    private readonly ObservableCollection<SheetLegEdit> legs=[];
    private readonly ObservableCollection<SheetFoldEdit> folds=[];
    private readonly Dictionary<string,EditField> fields=new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions json=SheetWorkspace.Json;
    private const string ProjectFilter="Листовой проект BendCalc (*.sheet.bcproj)|*.sheet.bcproj";
    private string preset="L", original="", file="";
    private bool demonstration=true, suspended, dirtyResult;
    private ProjectSnapshot? revision;
    private CalculationReport? report;
    private CalculationReport? historicalSnapshot;
    private string recipeVersion=SheetWorkspace.RecipeVersion;
    private SheetStripResult? result;
    private static readonly string AppVersion=typeof(SheetWindow).Assembly.GetName().Version?.ToString(3)??"неизвестно";

    public SheetWindow()
    {
        foreach(var (key,label) in new (string,string)[]{
            ("thickness","Толщина листа, мм"),("width","Ширина, мм (необязательно)"),
            ("material","Материал или код записи"),("state","Состояние"),("section","Сечение"),("orientation","Ориентация"),
            ("machine","Станок"),("tool","Инструмент"),("process","Технология"),
            ("source","Источник K, BA или BD"),("author","Автор данных"),("date","Дата данных (ГГГГ-ММ-ДД)"),
            ("manualId","Код данных"),("manualVersion","Версия данных"),
            ("density","Собственная плотность, кг/м³ (необязательно)"),("densitySource","Источник плотности"),
            ("designation","Обозначение детали"),("name","Наименование"),("variant","Исполнение"),
            ("prepared","Автор расчёта"),("reviewer","Проверяющий")
        }) fields.Add(key,new(label));
        InitializeComponent();
        Preset.ItemsSource=SheetWorkspace.Presets;
        Preset.SelectedIndex=0;
        BasisColumn.ItemsSource=SheetWorkspace.Bases;
        QuantityColumn.ItemsSource=SheetWorkspace.Quantities;
        Legs.ItemsSource=legs;
        Folds.ItemsSource=folds;
        Load(SheetWorkspace.Example("L"));
        original=DraftKey();
        Status.Text="Демонстрационный пример. Для применения своих данных выберите «Свой расчёт».";
    }

    private SheetDraft ReadDraft()
    {
        string Get(string key)=>fields[key].Value.Trim();
        return new(preset,demonstration,Get("thickness"),Get("width"),new(Get("material"),Get("state"),Get("section"),
            Get("orientation"),Get("machine"),Get("tool"),Get("process")),Get("source"),Get("author"),Get("date"),
            Get("manualId"),Get("manualVersion"),Get("density"),Get("densitySource"),
            new(Get("designation"),Get("name"),Get("variant"),Get("prepared"),Get("reviewer")),legs.ToArray(),folds.ToArray());
    }

    private void Load(SheetDraft a)
    {
        if(a is null || a.Context is null || a.Identity is null || a.Legs is null || a.Folds is null ||
           a.Folds.Count is <1 or >200 || a.Legs.Count!=a.Folds.Count+1 ||
           a.Legs.Any(l=>l is null) || a.Folds.Any(f=>f is null) ||
           a.Folds.Any(f=>f.SavedTable is { } t && (t.Profile is null || t.ProfileId is null || t.ProfileVersion is null)))
            throw new FormatException("Некорректный состав листового проекта.");
        suspended=true;
        try
        {
            preset=a.Preset; demonstration=a.IsDemonstration;
            Preset.SelectedItem=SheetWorkspace.Presets.Contains(preset)?preset:null;
            void Set(string key,string? value)=>fields[key].Value=value??"";
            Set("thickness",a.Thickness);Set("width",a.Width);Set("material",a.Context.Material);
            Set("state",a.Context.MaterialState);Set("section",a.Context.Section);Set("orientation",a.Context.Orientation);
            Set("machine",a.Context.Machine);Set("tool",a.Context.Tool);Set("process",a.Context.Process);
            Set("source",a.Source);Set("author",a.Author);Set("date",a.Date);Set("manualId",a.ProfileId);Set("manualVersion",a.ProfileVersion);
            Set("density",a.Density);Set("densitySource",a.DensitySource);Set("designation",a.Identity.Designation);
            Set("name",a.Identity.PartName);Set("variant",a.Identity.Variant);Set("prepared",a.Identity.Author);Set("reviewer",a.Identity.Reviewer);
            Fields.ItemsSource=null;
            Fields.ItemsSource=fields.Values;
            legs.Clear(); foreach(var l in a.Legs) legs.Add(l);
            folds.Clear(); foreach(var f in a.Folds) folds.Add(f);
            Clear();
        }
        finally { suspended=false; }
    }

    private void ExampleClick(object sender,RoutedEventArgs e)
    {
        if(Preset.SelectedItem is not string p || !CanLeave()) return;
        Load(SheetWorkspace.Example(p)); file=""; revision=null; original=DraftKey();
        Status.Text="Демонстрационный пример загружен. Табличных поправок производителя нет.";
    }

    private void OwnClick(object sender,RoutedEventArgs e)
    {
        if(!CanLeave()) return;
        var a=SheetWorkspace.Example(Preset.SelectedItem as string??"L");
        foreach(var l in a.Legs) l.Length="";
        foreach(var f in a.Folds) { f.Radius=""; f.Turn=""; f.Value=""; }
        Load(a with {
            IsDemonstration=false, Thickness="",Width="",Context=new("","","","","","",""),Source="",Author="",
            Date=DateTime.Today.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),
            ProfileId="",ProfileVersion="",Identity=new("","","","","") });
        file=""; revision=null; original=DraftKey();
        Status.Text="Новый собственный расчёт. Укажите базы, условия гиба и источник параметров.";
    }

    private void OpenClick(object sender,RoutedEventArgs e)
    {
        if(!CanLeave()) return;
        var dialog=new OpenFileDialog { Title="Открыть листовой проект",Filter=ProjectFilter };
        if(dialog.ShowDialog(this)!=true) return;
        Do(()=>
        {
            var snap=store.Open(dialog.FileName);
            var doc=SheetWorkspace.ReadDocument(snap.Data);
            Load(doc.Draft);
            revision=snap; file=dialog.FileName; original=DraftKey();
            var same=doc.RecipeVersion==SheetWorkspace.RecipeVersion;
            if(doc.Snapshot is { } stored)
            {
                historicalSnapshot=stored;
                report=stored with { Status="Архив сохранённого листового расчёта: "+stored.Status };
                dirtyResult=false;
                ShowReport(report);
                Pages.SelectedItem=ResultPage;
            }
            recipeVersion=doc.RecipeVersion;
            Status.Text=same?"Проект открыт. Архив доступен; для актуального DXF посчитайте заново."
                :"Версия методики отличается. Архив не заменяется молча; новый расчёт сохраняйте копией.";
            if(!same || snap.SourceSchemaVersion!=ProjectStore.CurrentSchemaVersion) revision=null;
        });
    }

    private void SaveClick(object sender,RoutedEventArgs e)=>Save(false);
    private void CopyClick(object sender,RoutedEventArgs e)=>Save(true);
    private void Save(bool copy)
    {
        Commit();
        var path=file;
        if(copy || revision is null || path=="")
        {
            var dialog=new SaveFileDialog { Title="Сохранить листовой проект в новый файл",Filter=ProjectFilter,
                AddExtension=true,DefaultExt=".sheet.bcproj",OverwritePrompt=false };
            if(dialog.ShowDialog(this)!=true) return;
            path=dialog.FileName;
            copy=true;
        }
        Do(()=>
        {
            if(copy && File.Exists(path)) throw new IOException("Выберите новый файл. Существующий проект не изменён.");
            var a=ReadDraft();
            var data=JsonSerializer.SerializeToElement(new SheetDocument(SheetWorkspace.FileFormat,
                recipeVersion,a,dirtyResult?null:historicalSnapshot??report),json);
            revision=copy?store.Create(path,Guid.NewGuid(),data):store.Save(path,revision!,data);
            file=path; original=DraftKey();
            Status.Text=$"Сохранена ревизия {revision.Revision}: {Path.GetFileName(path)}.";
        });
    }

    private void AddClick(object sender,RoutedEventArgs e)
    {
        Commit();
        if(folds.Count>=200) { Status.Text="В одном проекте допускается до 200 гибов."; return; }
        var used=folds.Select(f=>f.Id).Concat(legs.Select(l=>l.Id)).ToHashSet(StringComparer.Ordinal);
        string Id(string prefix,int i) { while(used.Contains(prefix+i)) i++; return prefix+i; }
        var f=new SheetFoldEdit { Id=Id("B",folds.Count+1) };
        folds.Add(f); legs.Add(new() { Id=Id("A",legs.Count+1) });
        Folds.SelectedItem=f; Folds.ScrollIntoView(f);
        Invalidate();
    }
    private void RemoveClick(object sender,RoutedEventArgs e)
    {
        Commit();
        if(folds.Count<=1) { Status.Text="Сохраните хотя бы один гиб."; return; }
        if(MessageBox.Show(this,"Убрать последнюю строку гиба и соответствующую полку?","BendCalc",
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
        folds.RemoveAt(folds.Count-1); legs.RemoveAt(legs.Count-1);
        Invalidate();
    }

    private sealed record PickItem(Guid Id,int Version,string Fingerprint,string Name);
    private void TableClick(object sender,RoutedEventArgs e)
    {
        Commit();
        if(Folds.SelectedItem is not SheetFoldEdit fold) { Status.Text="Выберите строку гиба."; return; }
        Do(()=>
        {
            var d=ReadDraft();
            var t=ProfileCalibration.Parse(d.Thickness,"толщина");
            var ri=ProfileCalibration.Parse(fold.Radius,"радиус выбранного гиба");
            var turn=ProfileCalibration.Parse(fold.Turn,"угол выбранного гиба");
            var quantity=SheetWorkspace.Which(fold.Quantity);
            var opts=new List<PickItem>();
            foreach(var id in profiles.Ids())
                foreach(var ver in profiles.Versions(id))
                {
                    try
                    {
                        var p=profiles.Open(id,ver);
                        if(p.Draft.MethodId==CalculationMethods.SheetInverse.Id)
                            opts.Add(new(id,ver,p.Fingerprint,$"{p.Draft.Title} · v{ver} · {p.Draft.Scope.Tool}"));
                    }
                    catch(Exception ex) when(ex is IOException or FormatException or UnauthorizedAccessException) { }
                }
            if(opts.Count==0)
                throw new FormatException("Нет сохранённых калибровочных профилей. Создайте профиль с первичными замерами в окне «Профили».");
            var list=new ListBox { ItemsSource=opts,DisplayMemberPath=nameof(PickItem.Name),MinHeight=190 };
            var dock=new DockPanel { Margin=new(12) };
            var help=new TextBlock { TextWrapping=TextWrapping.Wrap,Text="Выберите точную версию. Производная таблица не наследует утверждение источника.",Margin=new(0,0,0,8) };
            var ok=new Button { Content="Применить эту версию",IsDefault=true,Margin=new(0,7,0,0) };
            var actions=new WrapPanel();
            actions.Children.Add(HelpContext.Guide());
            actions.Children.Add(ok);
            DockPanel.SetDock(help,Dock.Top); DockPanel.SetDock(actions,Dock.Bottom);
            dock.Children.Add(help); dock.Children.Add(actions); dock.Children.Add(list);
            var picker=new Window { Title="Таблица калибровки",Owner=this,Width=600,Height=330,MinWidth=420,MinHeight=250,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=dock };
            HelpContext.SetTopic(picker,"profiles");
            ok.Click+=(_,_)=> { if(list.SelectedItem is PickItem) picker.DialogResult=true; };
            if(picker.ShowDialog()!=true || list.SelectedItem is not PickItem x) return;
            fold.SavedTable=ProfileCalibration.BuildTable(profiles,x.Id,x.Version,x.Fingerprint,
                SheetWorkspace.FoldContext(d.Context,fold),t,ri,Math.Sign(turn),quantity);
            Folds.Items.Refresh();
            Invalidate();
            Status.Text=$"Гиб {fold.Id}: зафиксирован снимок таблицы из версии {x.Version}. Пересчитайте развёртку.";
        });
    }

    private void ClearTableClick(object sender,RoutedEventArgs e)
    {
        Commit();
        if(Folds.SelectedItem is not SheetFoldEdit fold || fold.SavedTable is null) return;
        fold.SavedTable=null;
        Folds.Items.Refresh(); Invalidate();
    }

    private void CalculateClick(object sender,RoutedEventArgs e)
    {
        Commit(); Clear();
        Do(()=>
        {
            var draft=ReadDraft();
            SheetStripInput input;
            try { input=SheetWorkspace.Prepare(draft); }
            catch(Exception e) when(e is ArgumentException or FormatException)
            {
                report=SheetWorkspace.InvalidDraftReport(draft,e.Message,DateTimeOffset.Now,AppVersion);
                dirtyResult=false;
                ShowReport(report);
                Pages.SelectedItem=ResultPage;
                Status.Text=e.Message;
                return;
            }
            var calculation=SheetStrip.Calculate(input);
            result=calculation.Value;
            report=SheetWorkspace.Report(draft,input,calculation,DateTimeOffset.Now,AppVersion);
            dirtyResult=false;
            ShowReport(report);
            Formed.Drawing=result is { } r ? new BendCalc.Desktop.Presentation.Drawing(r.Formed,[],[]) : null;
            Formed.Fit();
            Strip.Result=result;
            Pages.SelectedItem=ResultPage;
            Status.Text=report.Status;
        });
    }

    private void DxfClick(object sender,RoutedEventArgs e)
    {
        if(dirtyResult || result is not { } current) return;
        if(SheetWorkspace.IsDemonstration(ReadDraft(),current) &&
            MessageBox.Show(this,"В расчёте есть демонстрационные данные. Сохранить DXF только для проверки?",
                "BendCalc",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
        Export("Развёртка DXF (*.dxf)|*.dxf",".dxf",p=>
        {
            var bytes=SheetWorkspace.FlatDxf(current);
            using var stream=new FileStream(p,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            stream.Write(bytes);
        });
    }
    private void PdfClick(object sender,RoutedEventArgs e)
    {
        if(!dirtyResult && report is { } r) Export("PDF (*.pdf)|*.pdf",".pdf",p=>PdfReport.WriteNew(p,r));
    }
    private void HtmlClick(object sender,RoutedEventArgs e)
    {
        if(!dirtyResult && report is { } r) Export("HTML (*.html)|*.html",".html",p=>HtmlReport.WriteNew(p,HtmlReport.Render(r)));
    }

    private void Export(string filter,string ext,Action<string> write)
    {
        var dialog=new SaveFileDialog { Filter=filter,DefaultExt=ext,AddExtension=true,OverwritePrompt=false };
        if(dialog.ShowDialog(this)!=true) return;
        Do(()=>{ write(dialog.FileName); Status.Text="Экспорт сохранён: "+Path.GetFileName(dialog.FileName)+". Исходные данные не изменены."; });
    }

    private void ShowReport(CalculationReport r)
    {
        Values.ItemsSource=r.Results.Concat(r.Mass).Concat(r.Breakdown).Concat(r.Diagnostics)
            .Select(x=>x.Name+": "+x.Value).ToArray();
        DxfButton.IsEnabled=result?.WidthMm is >0;
        PdfButton.IsEnabled=HtmlButton.IsEnabled=true;
    }

    private void InputChanged(object sender,TextChangedEventArgs e) { if(!suspended) Invalidate(); }
    private void GridEditing(object sender,DataGridPreparingCellForEditEventArgs e)=>Invalidate();
    private void Clear()
    {
        report=null; historicalSnapshot=null; recipeVersion=SheetWorkspace.RecipeVersion;
        result=null; dirtyResult=true; Formed.Drawing=null; Strip.Result=null;
        Values.ItemsSource=null; DxfButton.IsEnabled=PdfButton.IsEnabled=HtmlButton.IsEnabled=false;
    }
    private void Invalidate()
    {
        if(report is null && result is null) return;
        Clear();
        Status.Text="Входные данные изменены. Актуальная развёртка ещё не посчитана.";
    }
    private void Commit()
    {
        foreach(var grid in new[]{Legs,Folds})
        { grid.CommitEdit(DataGridEditingUnit.Cell,true); grid.CommitEdit(DataGridEditingUnit.Row,true); }
    }
    private string DraftKey()=>JsonSerializer.Serialize(ReadDraft(),json);
    private bool CanLeave()
    {
        Commit();
        return DraftKey()==original || MessageBox.Show(this,"Оставить изменения несохранёнными?","BendCalc",
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    }
    protected override void OnClosing(CancelEventArgs e) { if(!CanLeave()) e.Cancel=true; base.OnClosing(e); }
    private void Do(Action action)
    {
        try { action(); }
        catch(Exception ex) when(ex is FormatException or ArgumentException or IOException or UnauthorizedAccessException or JsonException)
        { Status.Text=ex.Message; }
    }
    public sealed class EditField(string label) { public string Label { get; }=label; public string Value { get; set; }=""; }
}
