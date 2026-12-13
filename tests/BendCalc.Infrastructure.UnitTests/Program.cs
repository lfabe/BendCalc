using System.Text.Json.Nodes;
using System.Text.Json;
using BendCalc.Infrastructure.Projects;
using BendCalc.Infrastructure.Export;
using BendCalc.Infrastructure.Profiles;

var folder = Directory.CreateTempSubdirectory("bendcalc-storage-tests-");
try
{
    var store = new ProjectStore();
    var path = Path.Combine(folder.FullName, "скоба.bcproj");
    using var draft = JsonDocument.Parse("""{"dimensions":{"H":"1,","B":"80"},"method":{"id":"sheet-k","version":1}}""");
    var id = Guid.NewGuid();
    var first = store.Create(path, id, draft.RootElement);
    Equal(1L, first.Revision);
    Equal(id, store.Open(path).ProjectId);
    Equal("1,", store.Open(path).Data.GetProperty("dimensions").GetProperty("H").GetString());
    using var newDraft = JsonDocument.Parse("""{"dimensions":{"H":"50","B":"80"}}""");
    var second = store.Save(path, first, newDraft.RootElement);
    Equal(2L, second.Revision);
    Equal(first.Fingerprint, store.ReadBackup(path).Fingerprint);
    Equal(true, store.ReadBackup(path).BackupIdentityVerified);
    Equal("50", store.Open(path).Data.GetProperty("dimensions").GetProperty("H").GetString());
    Throws<ProjectConflictException>(() => store.Save(path, first, draft.RootElement));
    Throws<ProjectConflictException>(() => store.Create(path, Guid.NewGuid(), draft.RootElement));
    Equal(second.Fingerprint, store.Open(path).Fingerprint);
    var foreignPath = Path.Combine(folder.FullName, "foreign.bcproj");
    store.Create(foreignPath, Guid.NewGuid(), draft.RootElement);
    var foreignBackup = File.ReadAllBytes(foreignPath);
    var collision = Path.Combine(folder.FullName, "collision.bcproj");
    File.WriteAllBytes(collision + ".bak", foreignBackup);
    Throws<ProjectConflictException>(() => store.Create(collision, Guid.NewGuid(), draft.RootElement));
    if (!File.ReadAllBytes(collision + ".bak").SequenceEqual(foreignBackup)) throw new Exception("Foreign backup changed during create.");
    File.WriteAllBytes(path + ".bak", foreignBackup);
    Throws<ProjectConflictException>(() => store.Save(path, second, draft.RootElement));
    if (!File.ReadAllBytes(path + ".bak").SequenceEqual(foreignBackup)) throw new Exception("Foreign backup changed during save.");
    var sameIdOtherBranch = Path.Combine(folder.FullName, "fork.bcproj");
    store.Create(sameIdOtherBranch, id, newDraft.RootElement);
    var forkedBytes = File.ReadAllBytes(sameIdOtherBranch);
    File.WriteAllBytes(path + ".bak", forkedBytes);
    Throws<ProjectConflictException>(() => store.Save(path, second, draft.RootElement));
    if (!File.ReadAllBytes(path + ".bak").SequenceEqual(forkedBytes)) throw new Exception("Another branch backup changed.");
    File.Delete(path + ".bak");
    store.Save(path, second, draft.RootElement);
    var dup = Path.Combine(folder.FullName, "dup.bcproj");
    File.WriteAllText(dup, """{"schemaVersion":2,"projectId":"12345678-1234-1234-1234-123456789012","revision":1,"data":{"a":1,"a":2}}""");
    Throws<FormatException>(() => store.Open(dup));
    File.WriteAllText(dup, """{"schemaVersion":999,"projectId":"12345678-1234-1234-1234-123456789012","revision":1,"data":{}}""");
    Throws<UnsupportedProjectVersionException>(() => store.Open(dup));
    const string envelope = """{"schemaVersion":2,"projectId":"12345678-1234-1234-1234-123456789012","revision":1,"data":""";
    foreach (var invalidBody in new[] { """{"a":"\uD800"}}""", """{"a":1e-400}}""", """{"\uD800":1}}""", """{},"unknown":"preserve me"}""" })
    {
        File.WriteAllText(dup, envelope + invalidBody);
        var invalidSource = File.ReadAllBytes(dup);
        Throws<FormatException>(() => store.Open(dup));
        if (!File.ReadAllBytes(dup).SequenceEqual(invalidSource)) throw new Exception("Invalid source changed.");
    }
    var malformedBytes = System.Text.Encoding.UTF8.GetBytes(envelope + "{\"a\":\"")
        .Concat(new byte[] { 0xff }).Concat(System.Text.Encoding.UTF8.GetBytes("\"}}")).ToArray();
    File.WriteAllBytes(dup, malformedBytes);
    Throws<FormatException>(() => store.Open(dup));
    var legacy = Path.Combine(folder.FullName, "legacy.bcproj");
    File.WriteAllText(legacy, """{"schemaVersion":1,"projectId":"12345678-1234-1234-1234-123456789012","revision":3,"draft":{"label":"legacy"}}""");
    var oldBytes = File.ReadAllBytes(legacy);
    var prior = store.Open(legacy);
    Equal(1, prior.SourceSchemaVersion);
    Equal("legacy", prior.Data.GetProperty("label").GetString());
    Throws<UnsupportedProjectVersionException>(() => store.Save(legacy, prior, draft.RootElement));
    var migratedPath = Path.Combine(folder.FullName, "legacy-v2.bcproj");
    var migrated = store.SaveMigratedCopy(migratedPath, prior);
    Equal(2, migrated.SourceSchemaVersion);
    Equal(4L, migrated.Revision);
    Equal(prior.ProjectId, migrated.ProjectId);
    if (!File.ReadAllBytes(legacy).SequenceEqual(oldBytes)) throw new Exception("Legacy source changed.");
    File.WriteAllText(path, "corrupt");
    Throws<FormatException>(() => store.Open(path));
    Equal(second.Fingerprint, store.ReadBackup(path).Fingerprint);
    Equal(false, store.ReadBackup(path).BackupIdentityVerified);
    File.Copy(legacy, migratedPath + ".bak");
    Throws<ProjectConflictException>(() => store.ReadBackup(migratedPath));
    var recoveryPath = Path.Combine(folder.FullName, ".скоба.bcproj.recovery." + Guid.NewGuid().ToString("N") + ".bcproj");
    File.Copy(foreignPath, recoveryPath);
    Equal(recoveryPath, store.ListRecoveryCopies(path).Single());
    Equal(store.Open(foreignPath).Fingerprint, store.Open(recoveryPath).Fingerprint);
    var huge = Path.Combine(folder.FullName, "huge.bcproj");
    using (var f = File.Create(huge)) f.SetLength(ProjectStore.MaxFileBytes + 1L);
    Throws<FormatException>(() => store.Open(huge));
    var csv = CsvExport.Render(["Обозначение", "Длина", "Примечание"], [[
        CsvValue.Text("=1+1"), CsvValue.Number(12.5m), CsvValue.Text("гайка,\"А\"\nстрока")
    ], [
        CsvValue.Text("  @опасно"), CsvValue.Number(-2m), CsvValue.Text("\tформула")
    ]]);
    Equal("Обозначение,Длина,Примечание\r\n'=1+1,12.5,\"гайка,\"\"А\"\"\nстрока\"\r\n'  @опасно,-2,\"'\tформула\"\r\n", csv);
    Throws<ArgumentException>(() => CsvExport.Render(["a", "b"], [[CsvValue.Text("one")]]));
    var localeCsv = CsvExport.Render(["sep=;", "Тип", "Текст"], [[
        CsvValue.Text("\uFEFF\u200B＝1"), CsvValue.Text("А;Б"), CsvValue.Text("＠1")
    ]]);
    Equal("\"'sep=;\",Тип,Текст\r\n'\uFEFF\u200B＝1,\"А;Б\",'＠1\r\n", localeCsv);
    var pathCsv = Path.Combine(folder.FullName, "выгрузка.csv");
    CsvExport.WriteNew(pathCsv, ["Поле"], [[CsvValue.Text("значение")]]);
    Throws<IOException>(() => CsvExport.WriteNew(pathCsv, ["Поле"], [[CsvValue.Text("не перезаписывать")]]));
    Equal("Поле\r\nзначение\r\n", File.ReadAllText(pathCsv));
    var pathXlsx = Path.Combine(folder.FullName, "исполнения.xlsx");
    XlsxExchange.WriteNew(pathXlsx, "Скобы", ["A", "B", "Примечание"], [[
        CsvValue.Text("=1+1"), CsvValue.Number(-12.5m), CsvValue.Text("ось\nР")
    ]]);
    Equal("Скобы", XlsxExchange.ReadSheetNames(pathXlsx).Single());
    var back = XlsxExchange.Read(pathXlsx, "Скобы");
    Equal(2, back.Rows.Count);
    Equal(2, back.Rows[1].RowNumber);
    Equal(XlsxCellKind.Text, back.Rows[1].Cells[0].Kind);
    Equal("=1+1", back.Rows[1].Cells[0].Value);
    Equal(XlsxCellKind.Number, back.Rows[1].Cells[1].Kind);
    Equal("-12.5", back.Rows[1].Cells[1].Value);
    Equal("ось\nР", back.Rows[1].Cells[2].Value);
    Throws<ArgumentException>(() => XlsxExchange.Read(pathXlsx, "не существует"));
    Throws<IOException>(() => XlsxExchange.WriteNew(pathXlsx, "Лист", ["A"], []));
    using (var zip = System.IO.Compression.ZipFile.Open(pathXlsx, System.IO.Compression.ZipArchiveMode.Update))
    {
        zip.GetEntry("xl/worksheets/sheet1.xml")!.Delete();
        using var writer = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open());
        writer.Write("""
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>
            <row r="3"><c r="B3"><f>1+1</f><v>2</v></c><c r="D3" t="b"><v>1</v></c><c r="G3"><v>4</v></c></row>
            </sheetData></worksheet>
            """);
    }
    back = XlsxExchange.Read(pathXlsx, "Скобы");
    Equal(3, back.Rows.Single().RowNumber);
    Equal(2, back.Rows.Single().Cells[0].Column);
    Equal(XlsxCellKind.FormulaOmitted, back.Rows.Single().Cells[0].Kind);
    Equal<string?>(null, back.Rows.Single().Cells[0].Value);
    Equal(XlsxCellKind.Boolean, back.Rows.Single().Cells[1].Kind);
    Equal(7, back.Rows.Single().Cells[2].Column);
    using (var zip = System.IO.Compression.ZipFile.Open(pathXlsx, System.IO.Compression.ZipArchiveMode.Update))
    {
        zip.GetEntry("xl/worksheets/sheet1.xml")!.Delete();
        using var writer = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open());
        writer.Write("""
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>
            <row r="1"><c r="A1"><f t="array" ref="A1:A2">1+1</f><v>2</v></c></row>
            <row r="2"><c r="A2"><v>2</v></c></row>
            </sheetData></worksheet>
            """);
    }
    Throws<FormatException>(() => XlsxExchange.Read(pathXlsx, "Скобы"));
    var xlsxNested = Path.Combine(folder.FullName, "nested.xlsx");
    XlsxExchange.WriteNew(xlsxNested, "A", ["A"], []);
    ReplacePart(xlsxNested, "xl/worksheets/sheet1.xml", """
       <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>
       <row r="1"><c r="A1"><v>12<t>34</t></v></c></row></sheetData></worksheet>
       """);
    Throws<FormatException>(() => XlsxExchange.Read(xlsxNested, "A"));
    var xlsxAlias = Path.Combine(folder.FullName, "alias.xlsx");
    XlsxExchange.WriteNew(xlsxAlias, "A", ["A"], []);
    ReplacePart(xlsxAlias, "xl/workbook.xml", """
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
        <sheets><sheet name="A" sheetId="1" r:id="rId1"/><sheet name="B" sheetId="2" r:id="rId1"/></sheets></workbook>
        """);
    Throws<FormatException>(() => XlsxExchange.Read(xlsxAlias, "B"));
    var xlsxRoot = Path.Combine(folder.FullName, "root.xlsx");
    XlsxExchange.WriteNew(xlsxRoot, "A", ["A"], []);
    ReplacePart(xlsxRoot, "_rels/.rels", """
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
        <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="other.xml"/></Relationships>
        """);
    Throws<FormatException>(() => XlsxExchange.Read(xlsxRoot, "A"));
    var html = HtmlReport.Render(new CalculationReport(
        new ReportIdentity("П<&", "Скоба", "01", "исполнитель", "проверяющий"),
        "Частичный", new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.Zero), "dev",
        new ReportSketch(0, -5, 10, 10, [
            ReportSegment.Line(0,0,10,0),
            ReportSegment.Arc(10,0,5,5,5,5,0,Math.PI/2)
        ]),
        [new("Диаметр","6 мм")], new("Геометрия", "1", "источник", "только ось"),
        [new("L","прямые + дуги")], [new("Осeвая длина","198,84956 мм")],
        [new("BC-009", "<script>alert(1)</script>")]));
    if (html.Contains("<script>", StringComparison.Ordinal) || !html.Contains("&lt;script&gt;", StringComparison.Ordinal) ||
        !html.Contains("A 5 5 0 0 1 5 5", StringComparison.Ordinal) || !html.Contains("2026-12-13", StringComparison.Ordinal))
        throw new Exception("Required report markup or HTML encoding missing.");
    Throws<ArgumentException>(() => ReportSegment.Arc(10,0,5,5,5,0,5,Math.PI/2).EnsureValid());
    var reportPath = Path.Combine(folder.FullName, "отчёт.html");
    HtmlReport.WriteNew(reportPath, html);
    Throws<IOException>(() => HtmlReport.WriteNew(reportPath, html));
    var archive = new ProfileArchive(Path.Combine(folder.FullName, "profiles"));
    var profileId = Guid.NewGuid();
    var scope = new ProfileScope("M", "S", "P", "Станок 1", "Матрица 1", "воздушная", "поперёк");
    var draftProfile = new ProfileDraft("Профиль скобы", "sheet-k", "1", scope, "Исходные замеры",
        DateOnly.FromDateTime(new DateTime(2026, 12, 13)), ProfileEvidence.User, "",
        new Dictionary<string, decimal> { ["K"] = 0.4m }, [new("trial1", 90m, 2m, 96m)]);
    var one = archive.Create(profileId, draftProfile);
    Equal(1, one.Version);
    Equal(0.4m, archive.Open(profileId, 1).Draft.Parameters["K"]);
    var two = archive.Append(profileId, 1, one.Fingerprint, draftProfile with { Parameters = new Dictionary<string, decimal> { ["K"] = 0.41m } });
    Equal(2, two.Version);
    Equal(0.4m, archive.Open(profileId, 1).Draft.Parameters["K"]);
    Equal(0.41m, archive.Open(profileId, 2).Draft.Parameters["K"]);
    Equal(2, archive.Versions(profileId).Count);
    Equal(true, archive.CanApply(one, scope, "sheet-k", "1"));
    Equal(false, archive.CanApply(one, scope with { Tool = "Другая" }, "sheet-k", "1"));
    Equal(false, archive.CanApply(one, scope, "sheet-k", "2"));
    Throws<ProjectConflictException>(() => archive.Append(profileId, 1, one.Fingerprint, draftProfile));
    Throws<ArgumentException>(() => archive.Append(profileId, 2, two.Fingerprint, draftProfile with { Evidence = ProfileEvidence.EnterpriseApproved }));
    Throws<ArgumentException>(() => archive.Append(profileId, 2, two.Fingerprint, draftProfile with { Trials = [new("same", 90m,2m,96m),new("same",90m,2m,95m)] }));
    Throws<ArgumentException>(() => archive.Create(Guid.NewGuid(), draftProfile with {
        Evidence = ProfileEvidence.Experimental, ApprovalReference = "Документ испытаний", Author = "Технолог", Window = new(85m,95m,1.5m,2.5m),
        Trials=[new("sample1",90m,2m,96m),new("sample2",90m,2m,95.9m)]
    }));
    var confirmedDraft = draftProfile with { Evidence=ProfileEvidence.Experimental, ApprovalReference="Протокол 01",
        Author="Технолог", Window=new(85m,95m,1.5m,2.5m), PunchRadiusMm=1.6m, DieOpeningMm=16m,
        Trials=[new("p1",90m,2m,96m,new(50m,50m,2m,true,.01m)),
                new("p2",90m,2m,95.9m,new(50m,50m,2m,true,.01m)),
                new("p3",-90m,2m,96.2m,new(50m,50m,2m,true,.01m))] };
    var confirmedId=Guid.NewGuid();
    archive.Create(confirmedId,confirmedDraft);
    Equal(true,archive.Ids().ToHashSet().SetEquals([profileId,confirmedId]));
    var confirmed=archive.Open(confirmedId,1);
    Equal(96.2m,confirmed.Draft.Trials[2].MeasuredLengthMm);
    Equal(.01m,confirmed.Draft.Trials[2].Geometry!.LengthUncertaintyMm);
    Equal(16m,confirmed.Draft.DieOpeningMm);
    Equal(.1m,ProfileArchive.TrialGroups(confirmed).Single(g=>g.TurnDegrees==90m).SpreadMm);
    Equal(1,ProfileArchive.TrialGroups(confirmed).Single(g=>g.TurnDegrees==-90m).Count);
    Throws<ArgumentException>(()=>archive.Append(confirmedId,1,confirmed.Fingerprint,confirmedDraft));
    Throws<ProjectConflictException>(()=>archive.Append(confirmedId,1,new string('0',64),ProfileArchive.AsUserRevision(confirmed)));
    var downgraded=archive.Append(confirmedId,1,confirmed.Fingerprint,ProfileArchive.AsUserRevision(confirmed));
    Equal(ProfileEvidence.User,downgraded.Draft.Evidence);
    Equal(ProfileEvidence.Experimental,archive.Open(confirmedId,1).Draft.Evidence);
    Equal(ProfileEvidence.Experimental,archive.Append(confirmedId,2,downgraded.Fingerprint,confirmedDraft,reaffirmEvidence:true).Draft.Evidence);
    var storePath=Path.Combine(folder.FullName,"profiles","profile-"+confirmedId.ToString("N")+"-v000001.bcproj");
    var previous=store.Open(storePath);
    var broken=JsonNode.Parse(previous.Data.GetRawText())!.AsObject();
    if(!broken["draft"]!["trials"]![0]!["geometry"]!.AsObject().Remove("insideRadiusMm"))
        throw new Exception("No mandatory radius in saved sample.");
    store.Save(storePath,previous,System.Text.Json.JsonSerializer.SerializeToElement(broken));
    Throws<FormatException>(()=>archive.Open(confirmedId,1));
    var maximum = Enumerable.Range(0,ProfileArchive.MaxTrials).Select(i =>
        confirmedDraft.Trials[0] with { Id = "образец-"+i }).ToArray();
    var many=archive.Create(Guid.NewGuid(),draftProfile with { Trials=maximum });
    Equal(ProfileArchive.MaxTrials,archive.Open(many.Id,1).Draft.Trials.Count);
    Throws<ArgumentException>(()=>archive.Create(Guid.NewGuid(),draftProfile with { Trials=[.. maximum,confirmedDraft.Trials[0]] }));
    Console.WriteLine("PASS: versioning, Russian drafts, CAS conflicts, backup, invalid JSON, size limit and migration.");
}
finally { folder.Delete(recursive: true); }

static void Equal<T>(T a, T b) { if (!EqualityComparer<T>.Default.Equals(a, b)) throw new Exception($"{a} != {b}"); }
static void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}");
}

static void ReplacePart(string path, string part, string contents)
{
    using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Update);
    zip.GetEntry(part)!.Delete();
    using var writer = new StreamWriter(zip.CreateEntry(part).Open());
    writer.Write(contents);
}
