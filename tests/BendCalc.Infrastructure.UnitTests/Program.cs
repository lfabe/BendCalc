using System.Text.Json;
using BendCalc.Infrastructure.Projects;
using BendCalc.Infrastructure.Export;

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
    var pathCsv = Path.Combine(folder.FullName, "выгрузка.csv");
    CsvExport.WriteNew(pathCsv, ["Поле"], [[CsvValue.Text("значение")]]);
    Throws<IOException>(() => CsvExport.WriteNew(pathCsv, ["Поле"], [[CsvValue.Text("не перезаписывать")]]));
    Equal("Поле\r\nзначение\r\n", File.ReadAllText(pathCsv));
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
