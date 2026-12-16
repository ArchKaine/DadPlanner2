using System;
using System.IO;
using System.Linq;
using DadPlanner2.Models;
using DadPlanner2.Services;
using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DadPlanner2.Tests;

[TestClass]
public sealed class DatabaseServiceIntegrationTests
{
    private string _testDirectory = null!;

    [TestInitialize]
    public void SetUp()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), $"dadplanner-tests-{Guid.NewGuid():N}");
    }

    [TestCleanup]
    public void TearDown()
    {
        if (Directory.Exists(_testDirectory))
            Directory.Delete(_testDirectory, true);
    }

    [TestMethod]
    public void NewDatabase_CreatesExpectedDefaults()
    {
        var service = new DatabaseService(_testDirectory);

        Assert.AreEqual((24, 72), service.GetThresholdSettings());
        Assert.AreEqual(0L, service.GetAppointment());
        Assert.IsEmpty(service.GetAllLogs());
    }

    [TestMethod]
    public void LegacyRows_DefaultReleaseCountAndUnknownConfidence()
    {
        string databasePath = Path.Combine(_testDirectory, "inventory.db");
        Directory.CreateDirectory(_testDirectory);
        using (var connection = new SqliteConnection($"Data Source={databasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Logs (Id INTEGER PRIMARY KEY AUTOINCREMENT, Timestamp INTEGER); INSERT INTO Logs (Timestamp) VALUES (1000);";
            command.ExecuteNonQuery();
        }

        var service = new DatabaseService(_testDirectory);
        var saved = service.GetAllLogs().Single();

        Assert.AreEqual(1, saved.ReleaseCount);
        Assert.AreEqual(VolumeConfidence.Unknown, saved.VolumeConfidence);
    }

    [TestMethod]
    public void LogRoundTrip_PreservesClinicalFieldsAndPdfMetadata()
    {
        var service = new DatabaseService(_testDirectory);
        var log = new LogRecord
        {
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 60,
            Mode = "Clinical-Lab",
            Volume = "Normal",
            ReleaseCount = 3,
            VolumeConfidence = VolumeConfidence.Observed,
            HeatFlag = 1,
            Supplements = "{\"zinc\":1}",
            ClinicalVol = 2.4,
            Concentration = 42,
            Motility = 61,
            ProgMotility = 48,
            Morphology = 6,
            PhLevel = 7.6
        };

        service.InsertLog(log, "report.pdf", new byte[] { 1, 2, 3 });
        var saved = service.GetAllLogs().Single();

        Assert.AreEqual(log.Mode, saved.Mode);
        Assert.AreEqual(log.ClinicalVol, saved.ClinicalVol);
        Assert.AreEqual(log.Concentration, saved.Concentration);
        Assert.AreEqual(log.ProgMotility, saved.ProgMotility);
        Assert.AreEqual(log.ReleaseCount, saved.ReleaseCount);
        Assert.AreEqual(log.VolumeConfidence, saved.VolumeConfidence);
        Assert.IsTrue(saved.HasPdf);
    }

    [TestMethod]
    public void ReadinessCheckIn_RoundTripsAndRestoresFromEditHistory()
    {
        var service = new DatabaseService(_testDirectory);
        service.InsertLog(new LogRecord
        {
            Timestamp = 2_000,
            Mode = "Daily Dose",
            Volume = "None",
            ReleaseCount = 0,
            ReadinessScore = 4,
            IsPhysicallyReady = true
        });

        var saved = service.GetAllLogs().Single();
        Assert.AreEqual(4, saved.ReadinessScore);
        Assert.AreEqual(true, saved.IsPhysicallyReady);

        saved.ReadinessScore = 2;
        saved.IsPhysicallyReady = false;
        service.UpdateLog(saved);

        var history = service.GetLogEditHistory(saved.Id).Single();
        Assert.AreEqual(4, history.PreviousReadinessScore);
        Assert.AreEqual(true, history.PreviousIsPhysicallyReady);

        var restored = service.RestoreLogFromHistory(history.Id)!;
        Assert.AreEqual(4, restored.ReadinessScore);
        Assert.AreEqual(true, restored.IsPhysicallyReady);
    }

    [TestMethod]
    public void SettingsAndAppointment_RoundTrip()
    {
        var service = new DatabaseService(_testDirectory);
        service.SaveThresholdSettings(18.5, 80.25);
        service.SaveSupplementsState(true, false, true, false, true, 20);
        service.SetAppointment(1_700_000_000);

        Assert.AreEqual((18.5, 80.25), service.GetThresholdSettings());
        Assert.AreEqual((true, false, true, false, true, 20), service.GetSupplementsState());
        Assert.AreEqual(1_700_000_000L, service.GetAppointment());
    }

    [TestMethod]
    public void RestoreEditHistory_RestoresAndCanClearLabPdfSnapshot()
    {
        var service = new DatabaseService(_testDirectory);

        service.InsertLog(
            new LogRecord { Timestamp = 1000, Volume = "Normal", Notes = "Before PDF" },
            "before.pdf",
            new byte[] { 1, 2, 3 });
        var withPdf = service.GetAllLogs().Single();
        withPdf.Volume = "High";
        service.UpdateLog(withPdf);

        var pdfHistory = service.GetLogEditHistory(withPdf.Id).Single();
        Assert.AreEqual("Before PDF", pdfHistory.PreviousNotes);
        Assert.IsTrue(pdfHistory.PreviousHasPdf);
        Assert.AreEqual("before.pdf", pdfHistory.PreviousLabReportFileName);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, pdfHistory.PreviousLabReportBlob);

        var restoredPdf = service.RestoreLogFromHistory(pdfHistory.Id)!;
        service.UpdateLog(restoredPdf, restoredPdf.LabReportFileName, restoredPdf.LabReportBlob, replacePdf: true);
        Assert.IsTrue(service.GetAllLogs().Single().HasPdf);

        service.InsertLog(new LogRecord { Timestamp = 2000, Volume = "Low" });
        var withoutPdf = service.GetAllLogs().Single(log => log.Timestamp == 2000);
        withoutPdf.Notes = "Before attachment";
        service.UpdateLog(withoutPdf);

        var withoutPdfHistory = service.GetLogEditHistory(withoutPdf.Id).Single();
        Assert.IsFalse(withoutPdfHistory.PreviousHasPdf);

        service.UpdateLog(withoutPdf, "added.pdf", new byte[] { 9 });
        Assert.IsTrue(service.GetAllLogs().Single(log => log.Id == withoutPdf.Id).HasPdf);

        var restoredClear = service.RestoreLogFromHistory(withoutPdfHistory.Id)!;
        service.UpdateLog(restoredClear, restoredClear.LabReportFileName, restoredClear.LabReportBlob, replacePdf: true);
        Assert.IsFalse(service.GetAllLogs().Single(log => log.Id == withoutPdf.Id).HasPdf);
    }

    [TestMethod]
    public void TestMode_SeedsMultiReleaseSessionsWithConfidenceValues()
    {
        var service = new DatabaseService(_testDirectory);
        service.ToggleTestMode();

        var logs = service.GetAllLogs();

        Assert.IsTrue(logs.Count >= 300);
        Assert.IsTrue(logs.Any(log => log.ReleaseCount > 1));
        Assert.IsTrue(logs.Any(log => log.ReleaseCount > 1 && log.VolumeConfidence == VolumeConfidence.Estimated));
        Assert.IsTrue(logs.Any(log => log.ReleaseCount > 1 && log.VolumeConfidence == VolumeConfidence.Unknown));
        Assert.IsTrue(logs.Any(log => log.ReleaseCount == 1 && log.VolumeConfidence == VolumeConfidence.Observed));
        Assert.IsTrue(logs.Any(log => log.HeatFlag >= 2));
    }

    [TestMethod]
    public void TestMode_PreservesProductionEditHistoryWhenDisabled()
    {
        var service = new DatabaseService(_testDirectory);
        service.InsertLog(new LogRecord { Timestamp = 1000, Volume = "Normal" });
        var productionLog = service.GetAllLogs().Single();
        productionLog.Volume = "High";
        service.UpdateLog(productionLog);

        service.ToggleTestMode();
        Assert.IsEmpty(service.GetLogEditHistory(productionLog.Id));

        service.ToggleTestMode();
        CollectionAssert.AreEqual(
            new[] { "volume from Normal to High" },
            service.GetLogEditHistory(productionLog.Id).Select(history => history.Summary).ToArray());

        productionLog.ReleaseCount = 3;
        productionLog.VolumeConfidence = VolumeConfidence.Estimated;
        service.UpdateLog(productionLog);

        CollectionAssert.AreEqual(
            new[] { "release count from 1 to 3; confidence from Unknown to Estimated", "volume from Normal to High" },
            service.GetLogEditHistory(productionLog.Id).Select(history => history.Summary).ToArray());
    }

    [TestMethod]
    public void ExecuteAutoBackup_CreatesReadableBackupAndRetainsTen()
    {
        var service = new DatabaseService(_testDirectory);
        service.InsertLog(new LogRecord { Timestamp = 1000, Volume = "Normal" });
        string backupDirectory = Path.Combine(_testDirectory, "backups");

        for (int i = 0; i < 11; i++)
        {
            service.MarkDirty();
            service.ExecuteAutoBackup(backupDirectory);
            File.SetLastWriteTimeUtc(
                Directory.GetFiles(backupDirectory, "inventory-*.db").OrderByDescending(File.GetLastWriteTimeUtc).First(),
                DateTime.UtcNow.AddMinutes(-i));
        }

        Assert.AreEqual(10, Directory.GetFiles(backupDirectory, "inventory-*.db").Length);
        Assert.IsNotNull(service.GetLatestBackup(backupDirectory));
    }

    [TestMethod]
    public void RestoreBackup_CreatesPreRestoreSafetySnapshot()
    {
        var service = new DatabaseService(_testDirectory);
        service.InsertLog(new LogRecord { Timestamp = 1000, Volume = "Normal" });
        string backupDirectory = Path.Combine(_testDirectory, "backups");
        service.MarkDirty();
        service.ExecuteAutoBackup(backupDirectory);
        string backupPath = service.GetLatestBackup(backupDirectory)!;

        service.RestoreBackup(backupPath);

        Assert.IsTrue(Directory.GetFiles(_testDirectory, "inventory.db.pre-restore-*.db").Length == 1);
    }

    [TestMethod]
    public void RestoreBackup_RejectsCorruptBackup()
    {
        var service = new DatabaseService(_testDirectory);
        string corruptPath = Path.Combine(_testDirectory, "corrupt.db");
        File.WriteAllText(corruptPath, "not a sqlite database");

        Assert.ThrowsException<SqliteException>(() => service.RestoreBackup(corruptPath));
    }

    [TestMethod]
    public void ExportData_WritesJsonAndCsvRecords()
    {
        var service = new DatabaseService(_testDirectory);
        service.InsertLog(new LogRecord
        {
            Timestamp = 1000,
            Mode = "Playtime",
            Volume = "High",
            ReleaseCount = 2,
            VolumeConfidence = VolumeConfidence.Estimated,
            Supplements = "{\"zinc\":1}"
        });
        string exportDirectory = Path.Combine(_testDirectory, "exports");

        var exports = service.ExportData(exportDirectory);

        StringAssert.Contains(File.ReadAllText(exports.JsonPath), "\"Mode\": \"Playtime\"");
        StringAssert.Contains(File.ReadAllText(exports.JsonPath), "\"VolumeConfidence\": \"Estimated\"");
        StringAssert.Contains(File.ReadAllText(exports.CsvPath), "\"Playtime\"");
        StringAssert.Contains(File.ReadAllText(exports.CsvPath), "ReleaseCount,VolumeConfidence");
        StringAssert.Contains(File.ReadAllText(exports.CsvPath), "2,\"Estimated\"");
        StringAssert.Contains(File.ReadAllText(exports.CsvPath), "\"{\"\"zinc\"\":1}\"");
        Assert.IsNotNull(exports.AnalysisJsonPath);
        Assert.IsNotNull(exports.AnalysisCsvPath);
        Assert.IsTrue(File.Exists(exports.AnalysisJsonPath));
        Assert.IsTrue(File.Exists(exports.AnalysisCsvPath));
        StringAssert.Contains(File.ReadAllText(exports.AnalysisCsvPath), "Supplement,WindowDays,TargetTimestamp");
        Assert.IsTrue(File.Exists(exports.HistoryJsonPath));
        Assert.IsTrue(File.Exists(exports.HistoryCsvPath));
        StringAssert.Contains(File.ReadAllText(exports.HistoryCsvPath), "Id,LogId,EditedAt,Date,Summary");
    }

    [TestMethod]
    public void ExportData_IncludesNotesAndEditHistorySnapshotsInCsv()
    {
        var service = new DatabaseService(_testDirectory);
        service.InsertLog(new LogRecord
        {
            Timestamp = 1000,
            Volume = "Normal",
            Notes = "note, with \"quotes\"\nand newline",
            ReadinessScore = 4,
            IsPhysicallyReady = true
        });
        var log = service.GetAllLogs().Single();
        log.Volume = "High";
        log.Notes = "updated notes";
        service.UpdateLog(log);

        string exportDirectory = Path.Combine(_testDirectory, "exports");
        var exports = service.ExportData(exportDirectory);
        string csv = File.ReadAllText(exports.CsvPath);
        string historyCsv = File.ReadAllText(exports.HistoryCsvPath);
        string historyJson = File.ReadAllText(exports.HistoryJsonPath);

        StringAssert.Contains(csv, "Notes,HasPdf,ReadinessScore,IsPhysicallyReady");
        StringAssert.Contains(csv, "\"updated notes\"");
        StringAssert.Contains(historyCsv, "PreviousNotes,PreviousReadinessScore,PreviousIsPhysicallyReady,PreviousLabReportFileName,PreviousHasPdf");
        StringAssert.Contains(historyCsv, "\"note, with \"\"quotes\"\"\nand newline\"");
        StringAssert.Contains(historyCsv, ",4,True,");
        StringAssert.Contains(historyJson, "\"PreviousNotes\"");
    }

    [TestMethod]
    public void ExportData_CsvEscapesCommasQuotesAndNewlines()
    {
        var service = new DatabaseService(_testDirectory);
        service.InsertLog(new LogRecord
        {
            Timestamp = 1000,
            Mode = "Clinical, \"Lab\"\nReview",
            Volume = "Normal",
            Supplements = "{\"note\":\"dose, daily\"}"
        });
        string exportDirectory = Path.Combine(_testDirectory, "exports");

        var exports = service.ExportData(exportDirectory);
        string csv = File.ReadAllText(exports.CsvPath);

        StringAssert.Contains(csv, "\"Clinical, \"\"Lab\"\"\nReview\"");
        StringAssert.Contains(csv, "\"{\"\"note\"\":\"\"dose, daily\"\"}\"");
    }
}
