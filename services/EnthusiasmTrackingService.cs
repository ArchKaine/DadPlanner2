using System;
using System.Collections.Generic;
using System.Linq;
using DadPlanner2.Models;

namespace DadPlanner2.Services;

public enum EnthusiasmPeriod
{
    Rolling14Days = 0,
    Daily = 1,
    Rolling30Days = 2,
    CalendarMonth = 3
}

public sealed record EnthusiasmPoint(DateTime Date, double Score);

public sealed record EnthusiasmBreakdown(
    EnthusiasmPeriod Period,
    IReadOnlyList<EnthusiasmPoint> Points,
    double TargetScore,
    string Label);

public sealed class EnthusiasmTrackingService
{
    public double ScoreSession(LogRecord log)
    {
        ArgumentNullException.ThrowIfNull(log);

        double fluidScore = log.Volume switch
        {
            "High" => 1.0,
            "Normal" => 0.6,
            "Low" => 0.3,
            _ => 0.0
        };

        return fluidScore + (Math.Max(0, log.ReleaseCount) * 0.4);
    }

    public EnthusiasmBreakdown Calculate(
        IEnumerable<LogRecord> logs,
        EnthusiasmPeriod period,
        DateTime startDate,
        DateTime endDate,
        double minHours)
    {
        ArgumentNullException.ThrowIfNull(logs);
        if (!Enum.IsDefined(period))
            throw new ArgumentOutOfRangeException(nameof(period));
        if (!double.IsFinite(minHours) || minHours <= 0)
            throw new ArgumentOutOfRangeException(nameof(minHours));

        startDate = startDate.Date;
        endDate = endDate.Date;
        if (endDate < startDate)
            throw new ArgumentException("End date must not precede start date.", nameof(endDate));

        var scoresByDate = logs
            .Where(log => log.Mode != "Daily Dose")
            .GroupBy(log => DateTimeOffset.FromUnixTimeSeconds(log.Timestamp).ToLocalTime().Date)
            .ToDictionary(group => group.Key, group => group.Sum(ScoreSession));

        var points = new List<EnthusiasmPoint>();

        if (period == EnthusiasmPeriod.CalendarMonth)
        {
            var month = new DateTime(startDate.Year, startDate.Month, 1);
            var lastMonth = new DateTime(endDate.Year, endDate.Month, 1);

            for (; month <= lastMonth; month = month.AddMonths(1))
            {
                var monthEnd = month.AddMonths(1);
                double score = scoresByDate
                    .Where(entry => entry.Key >= month && entry.Key < monthEnd)
                    .Sum(entry => entry.Value);

                points.Add(new EnthusiasmPoint(month, score));
            }
        }
        else
        {
            int windowDays = period switch
            {
                EnthusiasmPeriod.Rolling14Days => 14,
                EnthusiasmPeriod.Rolling30Days => 30,
                _ => 1
            };

            for (var date = startDate; date <= endDate; date = date.AddDays(1))
            {
                double score = 0;
                for (int offset = 0; offset < windowDays; offset++)
                {
                    if (scoresByDate.TryGetValue(date.AddDays(-offset), out double dailyScore))
                        score += dailyScore;
                }

                points.Add(new EnthusiasmPoint(date, score));
            }
        }

        int targetDays = period switch
        {
            EnthusiasmPeriod.Rolling14Days => 14,
            EnthusiasmPeriod.Rolling30Days => 30,
            EnthusiasmPeriod.CalendarMonth => DateTime.DaysInMonth(endDate.Year, endDate.Month),
            _ => 1
        };

        string label = period switch
        {
            EnthusiasmPeriod.Daily => "Daily Activity",
            EnthusiasmPeriod.Rolling30Days => "30-Day Activity",
            EnthusiasmPeriod.CalendarMonth => "Monthly Activity",
            _ => "14-Day Enthusiasm"
        };

        return new EnthusiasmBreakdown(
            period,
            points,
            targetDays * 24.0 / minHours,
            label);
    }
}
