using System;
using System.Linq;
using DadPlanner2.Models;
using DadPlanner2.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DadPlanner2.Tests;

[TestClass]
public sealed class EnthusiasmTrackingServiceTests
{
    private readonly EnthusiasmTrackingService _service = new();

    [TestMethod]
    public void Calculate_DefaultPeriodUsesFourteenDayRollingWindow()
    {
        var today = new DateTime(2026, 12, 8);
        var logs = new[]
        {
            Log(today.AddDays(-13), "Normal", 1),
            Log(today.AddDays(-14), "High", 1),
            Log(today, "Low", 2)
        };

        var result = _service.Calculate(logs, EnthusiasmPeriod.Rolling14Days, today, today, 24);

        Assert.AreEqual(1, result.Points.Count);
        Assert.AreEqual(1.7, result.Points[0].Score, 0.0001);
        Assert.AreEqual(14, result.TargetScore, 0.0001);
        Assert.AreEqual("14-Day Enthusiasm", result.Label);
    }

    [TestMethod]
    public void Calculate_DailyModeReturnsPerDayActivityAndExcludesDailyDose()
    {
        var today = new DateTime(2026, 12, 8);
        var logs = new[]
        {
            Log(today, "High", 1),
            Log(today, "Low", 2),
            Log(today, "None", 0, "Daily Dose"),
            Log(today.AddDays(-1), "Normal", 1)
        };

        var result = _service.Calculate(logs, EnthusiasmPeriod.Daily, today, today.AddDays(1), 24);

        Assert.AreEqual(2, result.Points.Count);
        Assert.AreEqual(1.8, result.Points[0].Score, 0.0001);
        Assert.AreEqual(1.0, result.Points[1].Score, 0.0001);
        Assert.AreEqual(1, result.TargetScore, 0.0001);
    }

    [TestMethod]
    public void Calculate_ThirtyDayModeIncludesDayThirtyAndExcludesDayThirtyOne()
    {
        var today = new DateTime(2026, 12, 31);
        var logs = new[]
        {
            Log(today.AddDays(-29), "Normal", 1),
            Log(today.AddDays(-30), "High", 1)
        };

        var result = _service.Calculate(logs, EnthusiasmPeriod.Rolling30Days, today, today, 24);

        Assert.AreEqual(1.0, result.Points.Single().Score, 0.0001);
        Assert.AreEqual(30, result.TargetScore, 0.0001);
    }

    [TestMethod]
    public void Calculate_MonthlyModeGroupsByCalendarMonthIncludingLeapMonthLength()
    {
        var start = new DateTime(2024, 2, 1);
        var end = new DateTime(2024, 3, 31);
        var logs = new[]
        {
            Log(new DateTime(2024, 2, 29), "High", 1),
            Log(new DateTime(2024, 3, 1), "Normal", 1),
            Log(new DateTime(2024, 3, 31), "Low", 1)
        };

        var result = _service.Calculate(logs, EnthusiasmPeriod.CalendarMonth, start, end, 24);

        Assert.AreEqual(2, result.Points.Count);
        Assert.AreEqual(new DateTime(2024, 2, 1), result.Points[0].Date);
        Assert.AreEqual(1.4, result.Points[0].Score, 0.0001);
        Assert.AreEqual(1.3, result.Points[1].Score, 0.0001);
        Assert.AreEqual(31, result.TargetScore, 0.0001);
    }

    [TestMethod]
    public void Calculate_RejectsInvalidMinimumHours()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
            _service.Calculate(Array.Empty<LogRecord>(), EnthusiasmPeriod.Daily,
                new DateTime(2026, 12, 8), new DateTime(2026, 12, 8), 0));
    }

    private static LogRecord Log(DateTime date, string volume, int releases, string mode = "Maintenance") => new()
    {
        Timestamp = new DateTimeOffset(date.Date.AddHours(12), TimeZoneInfo.Local.GetUtcOffset(date.Date.AddHours(12))).ToUnixTimeSeconds(),
        Mode = mode,
        Volume = volume,
        ReleaseCount = releases
    };
}
