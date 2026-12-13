using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BendCalc.Calculations;
using BendCalc.Infrastructure.Profiles;
using static BendCalc.Desktop.Profiles.ProfileCalibration;

namespace BendCalc.Desktop.Profiles;

public partial class ProfileWindow : Window
{
    private readonly ProfileArchive archive;
    private readonly ObservableCollection<TrialEdit> samples = [];
    private readonly Dictionary<string, Field> fields;
    private ProfileRevision? selected;
    private string original = "";

    public ProfileWindow() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BendCalc","Profiles")) { }

    public ProfileWindow(string archiveFolder)
    {
        archive=new(archiveFolder);
        fields = new Dictionary<string, Field>(StringComparer.Ordinal);
        foreach (var (key, label) in new (string, string)[]
        {
            ("title","Название профиля"), ("method","Код методики"), ("version","Версия методики"),
            ("material","Материал"), ("state","Состояние поставки"), ("section","Сечение и размер"),
            ("orientation","Ориентация"), ("machine","Станок"), ("tool","Инструмент"), ("process","Технология"),
            ("punch","Радиус пуансона, мм"), ("opening","Раскрытие матрицы, мм"),
            ("source","Источник"), ("author","Автор"), ("date","Дата (ГГГГ-ММ-ДД)"),
            ("minAngle","Мин. модуль поворота, °"), ("maxAngle","Макс. модуль поворота, °"),
            ("minThickness","Мин. толщина, мм"), ("maxThickness","Макс. толщина, мм"),
            ("parameters","Коэффициенты и припуски: код=число; …"), ("approval","Основание подтверждения")
        }) fields.Add(key,new Field(label));
        InitializeComponent();
        Fields.ItemsSource = fields.Values;
        Trials.ItemsSource = samples;
        NewDraft();
        Reload();
    }

    private void NewClick(object sender,RoutedEventArgs e)
    {
        if(ConfirmDiscard()) NewDraft();
    }

    private void NewDraft()
    {
        selected=null;
        foreach(var field in fields.Values) field.Value="";
        Set("method",CalculationMethods.SheetInverse.Id);
        Set("version",CalculationMethods.SheetInverse.Version);
        Set("date",DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));
        Evidence.SelectedIndex=1;
        Interpolation.SelectedIndex=0;
        Reaffirm.IsChecked=false;
        samples.Clear();
        Readings.ItemsSource=null;
        Status.Text="Новый профиль. Параметры и первичные измерения сохраняются только по кнопке.";
        original=Snapshot();
        RefreshFields();
    }

    private void AddSample(object sender,RoutedEventArgs e)
    {
        if(samples.Count>=ProfileArchive.MaxTrials) { Status.Text=$"Допускается до {ProfileArchive.MaxTrials} образцов."; return; }
        var used = samples.Select(x=>x.Id).ToHashSet(StringComparer.Ordinal);
        var number=samples.Count+1;
        while(used.Contains($"Образец {number}")) number++;
        var row=new TrialEdit { Id=$"Образец {number}" };
        samples.Add(row);
        Trials.SelectedItem=row;
        Trials.ScrollIntoView(row);
        Readings.ItemsSource=null;
    }

    private void RemoveSample(object sender,RoutedEventArgs e)
    {
        if(Trials.SelectedItem is not TrialEdit row) return;
        samples.Remove(row);
        Readings.ItemsSource=null;
    }

    private void OpenKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter) { LoadClick(sender,e); e.Handled=true; }
    }

    private void LoadClick(object sender,RoutedEventArgs e)
    {
        if(Versions.SelectedItem is not VersionEntry entry || !ConfirmDiscard()) return;
        Do(()=>
        {
            selected=archive.Open(entry.Id,entry.Version);
            LoadFields(selected.Draft);
            RefreshFields();
            Status.Text=$"Открыта версия {selected.Version}. Сохранение создаст новую версию, не меняя эту."
                + (selected.Draft.Evidence is ProfileEvidence.Experimental or ProfileEvidence.EnterpriseApproved
                    ? " Подтверждение не перенесено: статус черновика пользовательский." : "");
            original=Snapshot();
            Readings.ItemsSource=null;
        });
    }

    private void SaveClick(object sender,RoutedEventArgs e) => Do(()=>
    {
        CommitTrials();
        var draft=BuildDraft();
        if(draft.Evidence is ProfileEvidence.Experimental or ProfileEvidence.EnterpriseApproved)
        {
            if(Reaffirm.IsChecked!=true)
                throw new ArgumentException("Явно подтвердите статус этой версии либо выберите пользовательский.");
            if(draft.Trials.Any(t=>Evaluate(t).Outcome.Value is null))
                throw new ArgumentException("Есть замеры, которые не прошли проверку расчётной модели.");
        }
        selected=selected is null ? archive.Create(Guid.NewGuid(),draft)
            : archive.Append(selected.Id,selected.Version,selected.Fingerprint,draft,Reaffirm.IsChecked==true);
        LoadFields(selected.Draft);
        RefreshFields();
        original=Snapshot();
        Reload();
        Status.Text=$"Версия {selected.Version} сохранена. Проекты и прежние версии не изменены.";
    });

    private void PreviewClick(object sender,RoutedEventArgs e) => Do(()=>
    {
        CommitTrials();
        Readings.ItemsSource=null;
        if(samples.Count==0) { Status.Text="Добавьте образец на вкладке «Замеры»."; return; }
        var notes=new List<string>();
        var validSamples=new List<ProfileTrial>();
        foreach(var row in samples)
        {
            try
            {
                var trial=row.Build();
                var reading=Evaluate(trial);
                if(reading.Outcome.Value is not null) validSamples.Add(trial);
                notes.Add(reading.Sample+": "+reading.Verdict);
            }
            catch(FormatException ex) { notes.Add(row.Id+": "+ex.Message); }
        }
        foreach(var group in validSamples.GroupBy(t=>(t.TurnDegrees,t.ThicknessMm,t.Geometry!.OutsideAMm,
                    t.Geometry.OutsideBMm,t.Geometry.InsideRadiusMm)).Where(g=>g.Count()>1))
            notes.Add($"Сопоставимые образцы: {group.Count()} шт., поворот {Raw(group.Key.TurnDegrees)}°, t = {Raw(group.Key.ThicknessMm)} мм; разброс исходной длины {Raw(group.Max(t=>t.MeasuredLengthMm)-group.Min(t=>t.MeasuredLengthMm))} мм.");
        Readings.ItemsSource=notes;
        Status.Text=$"Образцов с расчётным результатом: {validSamples.Count} из {samples.Count}. Результат не подтверждает производственный профиль.";
    });

    private ProfileDraft BuildDraft()
    {
        string Get(string key)=>fields[key].Value.Trim();
        if(!DateOnly.TryParseExact(Get("date"),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))
            throw new FormatException("Введите дату в формате ГГГГ-ММ-ДД.");
        var keys=new[]{"minAngle","maxAngle","minThickness","maxThickness"};
        var limits=keys.Select(k=>Optional(Get(k),fields[k].Label)).ToArray();
        if(limits.Any(x=>x.HasValue)&&limits.Any(x=>!x.HasValue))
            throw new FormatException("Для области применимости задайте все четыре границы.");
        BendCalc.Infrastructure.Profiles.ProfileWindow? window=limits.All(x=>x.HasValue)
            ?new(limits[0]!.Value,limits[1]!.Value,limits[2]!.Value,limits[3]!.Value):null;
        var parameters=new Dictionary<string,decimal>(StringComparer.Ordinal);
        foreach(var expr in Get("parameters").Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
        {
            var pair=expr.Split('=',StringSplitOptions.TrimEntries);
            if(pair.Length!=2 || pair[0].Length==0 || !parameters.TryAdd(pair[0],Parse(pair[1],pair[0])))
                throw new FormatException("Параметры задаются как код=число; коды должны быть разными.");
        }
        return new(Get("title"),Get("method"),Get("version"),new(Get("material"),Get("state"),Get("section"),
            Get("machine"),Get("tool"),Get("process"),Get("orientation")),Get("source"),date,
            (ProfileEvidence)Evidence.SelectedIndex,Get("approval"),parameters,samples.Select(t=>t.Build()).ToArray(),
            window,Get("author"),(ProfileInterpolation)Interpolation.SelectedIndex,
            Optional(Get("punch"),fields["punch"].Label),Optional(Get("opening"),fields["opening"].Label));
    }

    private void LoadFields(ProfileDraft value)
    {
        Set("title",value.Title); Set("method",value.MethodId); Set("version",value.MethodVersion);
        Set("material",value.Scope.Material); Set("state",value.Scope.State); Set("section",value.Scope.Section);
        Set("orientation",value.Scope.Orientation); Set("machine",value.Scope.Machine); Set("tool",value.Scope.Tool);
        Set("process",value.Scope.Technology); Set("punch",Raw(value.PunchRadiusMm)); Set("opening",Raw(value.DieOpeningMm));
        Set("source",value.Source); Set("author",value.Author);
        Set("date",value.RecordedOn.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));
        Set("minAngle",Raw(value.Window?.MinTurnDegrees)); Set("maxAngle",Raw(value.Window?.MaxTurnDegrees));
        Set("minThickness",Raw(value.Window?.MinThicknessMm)); Set("maxThickness",Raw(value.Window?.MaxThicknessMm));
        Set("parameters",string.Join("; ",value.Parameters.Select(p=>p.Key+"="+Raw(p.Value))));
        var confirmed=value.Evidence is ProfileEvidence.Experimental or ProfileEvidence.EnterpriseApproved;
        Set("approval",confirmed?"":value.ApprovalReference);
        Evidence.SelectedIndex=(int)(confirmed?ProfileEvidence.User:value.Evidence);
        Interpolation.SelectedIndex=(int)value.Interpolation;
        Reaffirm.IsChecked=false;
        samples.Clear();
        foreach(var trial in value.Trials)
            samples.Add(new() { Id=trial.Id,Turn=Raw(trial.TurnDegrees),Thickness=Raw(trial.ThicknessMm),
                A=Raw(trial.Geometry?.OutsideAMm),B=Raw(trial.Geometry?.OutsideBMm),Radius=Raw(trial.Geometry?.InsideRadiusMm),
                Length=Raw(trial.MeasuredLengthMm),Uncertainty=Raw(trial.Geometry?.LengthUncertaintyMm),
                Pure=trial.Geometry?.ExcludesAllowances==true });
    }

    private void Reload()
    {
        Do(()=>
        {
            var list=new List<VersionEntry>();
            foreach(var id in archive.Ids())
                foreach(var version in archive.Versions(id).Reverse())
                {
                    var label=shortId(id);
                    try { label=archive.Open(id,version).Draft.Title; }
                    catch(Exception ex) when(ex is IOException or FormatException or UnauthorizedAccessException)
                    { label+=" · не читается"; }
                    list.Add(new(id,version,$"{label} · v{version}"));
                }
            Versions.ItemsSource=list;
        });
        static string shortId(Guid id)=>id.ToString("N")[..8];
    }

    private void InvalidatePreview(object sender, DataGridPreparingCellForEditEventArgs e)
    {
        if(Readings.ItemsSource is null) return;
        Readings.ItemsSource=null;
        Status.Text="Замеры редактируются. Для новых значений повторите расчёт образцов.";
    }
    private void CommitTrials() { Trials.CommitEdit(DataGridEditingUnit.Cell,true); Trials.CommitEdit(DataGridEditingUnit.Row,true); }
    private void Set(string key,string value)=>fields[key].Value=value;
    private void RefreshFields() { Fields.ItemsSource=null; Fields.ItemsSource=fields.Values; }
    private static string Raw(decimal? number)=>number?.ToString(CultureInfo.GetCultureInfo("ru-RU"))??"";
    private string Snapshot()=>JsonSerializer.Serialize(new { Fields=fields.Values.Select(x=>x.Value).ToArray(),
        Trials=samples, Evidence=Evidence.SelectedIndex, Interpolation=Interpolation.SelectedIndex, Reaffirm=Reaffirm.IsChecked });
    private bool ConfirmDiscard()
    {
        CommitTrials();
        return original==Snapshot() || MessageBox.Show(this,"Оставить изменения этой версии несохранёнными?",
            "BendCalc",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        if(!ConfirmDiscard()) e.Cancel=true;
        base.OnClosing(e);
    }
    private void Do(Action action)
    {
        try { action(); }
        catch(Exception ex) when(ex is FormatException or ArgumentException or IOException or UnauthorizedAccessException)
        { Status.Text=ex.Message; }
    }

    public sealed class Field(string label) { public string Label { get; }=label; public string Value { get; set; }=""; }
    private sealed record VersionEntry(Guid Id,int Version,string Name);
    public sealed class TrialEdit
    {
        public string Id { get; set; }="";
        public string Turn { get; set; }="";
        public string Thickness { get; set; }="";
        public string A { get; set; }="";
        public string B { get; set; }="";
        public string Radius { get; set; }="";
        public string Length { get; set; }="";
        public string Uncertainty { get; set; }="";
        public bool Pure { get; set; }
        public ProfileTrial Build()
        {
            var hasGeometry=Pure || new[]{A,B,Radius,Uncertainty}.Any(s=>!string.IsNullOrWhiteSpace(s));
            return new(Id.Trim(),Parse(Turn,"угол"),Parse(Thickness,"толщина"),Parse(Length,"длина до гиба"),
                hasGeometry?new(Parse(A,"полка A"),Parse(B,"полка B"),Parse(Radius,"внутренний радиус"),Pure,
                    Optional(Uncertainty,"погрешность длины")):null);
        }
    }
}
