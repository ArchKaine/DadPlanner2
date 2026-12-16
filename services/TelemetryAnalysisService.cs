using System;
using System.Collections.Generic;
using System.Linq;
using DadPlanner2.Models;

namespace DadPlanner2.Services
{
    public enum TelemetryPhase
    {
        None,
        Recharging,       // 0h to MinHours: Count/volume rebounding
        PeakWindow,       // MinHours to MaxHours: Optimal motility, minimal DNA fragmentation
        ExtendedStorage,  // MaxHours to 120h: High count, but ROS/aging starts creeping up
        ViabilityFading   // > 120h: Elevated DFI, senescence; clearance recommended
    }

    public class RecoveryMetrics
    {
        public bool HasRelease { get; set; }
        public double CurrentHours { get; set; }
        public double? AverageGapHours { get; set; }
        public double? MaximumGapHours { get; set; }
        public TelemetryPhase Phase { get; set; }
        public string PhaseLabel { get; set; } = "";
        public string PhaseColorHex { get; set; } = "#888888";
        public double ViabilityPercentage { get; set; } = 1.0;
        public double ProgressToPeak { get; set; }
    }

    public sealed class RecoveryCalibration
    {
        public bool IsValid { get; init; }
        public int SuccessfulSampleCount { get; init; }
        public double FloorHours { get; init; }
        public double CeilingHours { get; init; }
    }

    public sealed class DualTrackTelemetry
    {
        public bool HasReadinessEstimate { get; init; }
        public double EstimatedReadyHours { get; init; }
        public double HoursSinceLastRelease { get; init; }
        public double RemainingRecoveryHours { get; init; }
        public bool IsPhysicallyReady { get; init; }
        public string ReadinessSource { get; init; } = "Unavailable";
        public int? LatestReadinessScore { get; init; }
        public long? LatestCheckInTimestamp { get; init; }
        public bool? LatestReportedReadiness { get; init; }
        public bool HasRecentCheckIn { get; init; }
        public int? RecentReadinessScore { get; init; }
        public bool? RecentReportedReadiness { get; init; }
        public int ReadinessSampleCount { get; init; }
        public bool HasBehavioralData { get; init; }
        public double TypicalCadenceHours { get; init; }
        public double CadenceSpreadHours { get; init; }
        public double VoluntaryReserveHours { get; init; }
        public double ReleasesPerWeek30d { get; init; }
    }

    public class ThermalShadowDetails
    {
        public bool IsActive { get; set; }
        public int HeatLevel { get; set; }
        public int DaysElapsed { get; set; }
        public int DaysRemaining { get; set; }
        public double ProgressPercent { get; set; }
        public string StageName { get; set; } = "";
        public string StageDescription { get; set; } = "";
        public DateTime ClearsAt { get; set; }
    }

    public class ClinicalCompliance
    {
        public bool HasAppointment { get; set; }
        public double HoursUntilAppointment { get; set; }
        public double ProjectedAbstinenceHoursAtAppointment { get; set; }
        public bool IsWithinWhoWindow { get; set; }
        public string ComplianceMessage { get; set; } = "";
        public string ComplianceColorHex { get; set; } = "#0277bd";
        public int BlackoutStage { get; set; } // 0 = Advance Notice, 1 = Extended Yield Gate, 2 = Optimal Turnover Window, 3 = Hard Lockout
        public string BlackoutStageName { get; set; } = "";
    }

    public class TelemetryAnalysisService
    {
        public const int ThermalShadowDays = 74;
        private const int MinimumCalibrationSamples = 3;

        public RecoveryCalibration CalculateRecoveryCalibration(IEnumerable<LogRecord> logs)
        {
            ArgumentNullException.ThrowIfNull(logs);

            var logList = logs.ToList();
            var releaseLogs = logList
                .Where(l => l.Mode != "Daily Dose" && l.Volume != "None" && l.Volume != "N/A")
                .OrderBy(l => l.Timestamp)
                .ToList();
            var successfulGaps = new List<double>();
            var observedGaps = new List<double>();

            for (int i = 1; i < releaseLogs.Count; i++)
            {
                var previous = releaseLogs[i - 1];
                var current = releaseLogs[i];
                double gapHours = (current.Timestamp - previous.Timestamp) / 3600.0;
                if (gapHours <= 0 ||
                    !IsUncompromisedRelease(previous, logList) ||
                    !IsUncompromisedRelease(current, logList))
                {
                    continue;
                }

                observedGaps.Add(gapHours);
                if ((current.Mode == "Maintenance" || current.Mode == "Clinical-Lab") &&
                    current.VolumeConfidence == VolumeConfidence.Observed &&
                    (current.Volume == "Normal" || current.Volume == "High"))
                {
                    successfulGaps.Add(gapHours);
                }
            }

            if (successfulGaps.Count < MinimumCalibrationSamples)
            {
                return new RecoveryCalibration { SuccessfulSampleCount = successfulGaps.Count };
            }

            double floorHours = Percentile(successfulGaps, 0.25);
            double ceilingHours = Percentile(observedGaps, 0.90);
            if (ceilingHours <= floorHours)
            {
                return new RecoveryCalibration { SuccessfulSampleCount = successfulGaps.Count };
            }

            return new RecoveryCalibration
            {
                IsValid = true,
                SuccessfulSampleCount = successfulGaps.Count,
                FloorHours = floorHours,
                CeilingHours = ceilingHours
            };
        }

        private static bool IsUncompromisedRelease(LogRecord log, IReadOnlyCollection<LogRecord> logs)
        {
            long shadowWindow = log.Timestamp - (ThermalShadowDays * 24L * 3600L);
            return !logs.Any(candidate =>
                candidate.Timestamp >= shadowWindow &&
                candidate.Timestamp < log.Timestamp &&
                candidate.HeatFlag >= 2);
        }

        private static double Percentile(IEnumerable<double> values, double percentile)
        {
            var sorted = values.OrderBy(value => value).ToList();
            double position = (sorted.Count - 1) * percentile;
            int lowerIndex = (int)Math.Floor(position);
            int upperIndex = (int)Math.Ceiling(position);
            double fraction = position - lowerIndex;
            return sorted[lowerIndex] + ((sorted[upperIndex] - sorted[lowerIndex]) * fraction);
        }

        public DualTrackTelemetry AnalyzeDualTrack(IEnumerable<LogRecord> logs, long currentTimestamp)
        {
            ArgumentNullException.ThrowIfNull(logs);

            var allLogs = logs
                .Where(log => log.Timestamp <= currentTimestamp)
                .OrderByDescending(log => log.Timestamp)
                .ToList();
            var releaseLogs = allLogs
                .Where(log => log.Mode != "Daily Dose" && log.Volume != "None" && log.Volume != "N/A")
                .ToList();
            var checkIns = allLogs
                .Where(log => log.ReadinessScore.HasValue || log.IsPhysicallyReady.HasValue)
                .ToList();

            if (releaseLogs.Count == 0)
            {
                var latestCheckInWithoutRelease = checkIns.FirstOrDefault(log => log.Timestamp <= currentTimestamp);
                bool hasRecentCheckIn = latestCheckInWithoutRelease != null &&
                                        currentTimestamp - latestCheckInWithoutRelease.Timestamp <= 24 * 3600;
                return new DualTrackTelemetry
                {
                    LatestReadinessScore = latestCheckInWithoutRelease?.ReadinessScore,
                    LatestCheckInTimestamp = latestCheckInWithoutRelease?.Timestamp,
                    LatestReportedReadiness = GetReportedReadiness(latestCheckInWithoutRelease),
                    HasRecentCheckIn = hasRecentCheckIn,
                    RecentReadinessScore = hasRecentCheckIn ? latestCheckInWithoutRelease?.ReadinessScore : null,
                    RecentReportedReadiness = hasRecentCheckIn ? GetReportedReadiness(latestCheckInWithoutRelease) : null
                };
            }

            var lastRelease = releaseLogs[0];
            double elapsedHours = Math.Max(0.0, (currentTimestamp - lastRelease.Timestamp) / 3600.0);
            var orderedReleases = releaseLogs.OrderBy(log => log.Timestamp).ToList();
            var provenReboundGaps = new List<double>();
            for (int i = 0; i < orderedReleases.Count; i++)
            {
                var previousRelease = orderedReleases[i];
                var nextRelease = i + 1 < orderedReleases.Count ? orderedReleases[i + 1] : null;
                var intervalEnd = nextRelease?.Timestamp ?? currentTimestamp;
                if (!IsUncompromisedRelease(previousRelease, allLogs))
                    continue;

                var readyCheckIn = checkIns
                    .Where(log => log.Timestamp > previousRelease.Timestamp &&
                                  log.Timestamp <= intervalEnd &&
                                  IsReportedReady(log))
                    .OrderBy(log => log.Timestamp)
                    .FirstOrDefault();
                if (readyCheckIn != null)
                {
                    double checkInGapHours = (readyCheckIn.Timestamp - previousRelease.Timestamp) / 3600.0;
                    if (checkInGapHours <= 72.0)
                        provenReboundGaps.Add(checkInGapHours);
                }
                else if (nextRelease != null &&
                         (nextRelease.Timestamp - previousRelease.Timestamp) / 3600.0 <= 72.0 &&
                         IsUncompromisedRelease(nextRelease, allLogs) &&
                         (nextRelease.Mode == "Maintenance" || nextRelease.Mode == "Clinical-Lab") &&
                         nextRelease.VolumeConfidence == VolumeConfidence.Observed &&
                         (nextRelease.Volume == "Normal" || nextRelease.Volume == "High"))
                {
                    provenReboundGaps.Add((nextRelease.Timestamp - previousRelease.Timestamp) / 3600.0);
                }
            }

            int readinessSamples = provenReboundGaps.Count;
            double? readinessFloor = readinessSamples >= MinimumCalibrationSamples
                ? Percentile(provenReboundGaps, 0.25)
                : null;

            var latestCheckIn = checkIns.FirstOrDefault(log =>
                log.Timestamp > lastRelease.Timestamp &&
                log.Timestamp <= currentTimestamp &&
                currentTimestamp - log.Timestamp <= 24 * 3600);

            var latestRecordedCheckIn = checkIns.FirstOrDefault();
            bool? recentReportedReadiness = GetReportedReadiness(latestCheckIn);
            bool hasEstimate = readinessFloor.HasValue;
            bool estimatedReady = hasEstimate && elapsedHours >= readinessFloor!.Value;
            bool currentReady = recentReportedReadiness ?? estimatedReady;
            string source = recentReportedReadiness.HasValue
                ? "Self-reported check-in"
                : hasEstimate ? "Observed rebound estimate" : "Unavailable";

            var recentGaps = new List<double>();
            for (int i = 0; i < Math.Min(15, releaseLogs.Count) - 1; i++)
            {
                double gap = (releaseLogs[i].Timestamp - releaseLogs[i + 1].Timestamp) / 3600.0;
                if (gap > 0)
                    recentGaps.Add(gap);
            }

            bool hasBehavioralData = recentGaps.Count > 0;
            double cadence = 0;
            double spread = 0;
            if (hasBehavioralData)
            {
                cadence = Median(recentGaps);
                spread = Median(recentGaps.Select(gap => Math.Abs(gap - cadence)));
            }

            return new DualTrackTelemetry
            {
                HasReadinessEstimate = hasEstimate,
                EstimatedReadyHours = readinessFloor ?? 0,
                HoursSinceLastRelease = elapsedHours,
                RemainingRecoveryHours = recentReportedReadiness == true
                    ? 0
                    : hasEstimate ? Math.Max(0, readinessFloor!.Value - elapsedHours) : 0,
                IsPhysicallyReady = currentReady,
                ReadinessSource = source,
                LatestReadinessScore = latestRecordedCheckIn?.ReadinessScore,
                LatestCheckInTimestamp = latestRecordedCheckIn?.Timestamp,
                LatestReportedReadiness = GetReportedReadiness(latestRecordedCheckIn),
                HasRecentCheckIn = latestCheckIn != null,
                RecentReadinessScore = latestCheckIn?.ReadinessScore,
                RecentReportedReadiness = recentReportedReadiness,
                ReadinessSampleCount = readinessSamples,
                HasBehavioralData = hasBehavioralData,
                TypicalCadenceHours = cadence,
                CadenceSpreadHours = spread,
                VoluntaryReserveHours = hasEstimate && hasBehavioralData
                    ? Math.Max(0, cadence - readinessFloor!.Value)
                    : 0,
                ReleasesPerWeek30d = CalculateFrequencyPerWeek(releaseLogs, currentTimestamp)
            };
        }

        private static bool IsReportedReady(LogRecord log) =>
            log.IsPhysicallyReady == true || (log.ReadinessScore ?? 0) >= 4;

        private static bool? GetReportedReadiness(LogRecord? log)
        {
            if (log == null)
                return null;
            if (log.IsPhysicallyReady.HasValue)
                return log.IsPhysicallyReady.Value;
            if (log.ReadinessScore >= 4)
                return true;
            if (log.ReadinessScore <= 2)
                return false;
            return null;
        }

        private static double Median(IEnumerable<double> values)
        {
            var sorted = values.OrderBy(value => value).ToList();
            if (sorted.Count == 0)
                return 0;
            int middle = sorted.Count / 2;
            return sorted.Count % 2 == 0
                ? (sorted[middle - 1] + sorted[middle]) / 2.0
                : sorted[middle];
        }

        public RecoveryMetrics CalculateRecoveryMetrics(
            IEnumerable<LogRecord> logs,
            long currentTimestamp,
            double minHours = 24.0,
            double maxHours = 72.0,
            double userVolumeCapacity = 30.0) // <--- Added Biometric Parameter
        {
            var releaseLogs = logs
                .Where(l => l.Volume != "None" && l.Volume != "N/A")
                .OrderByDescending(l => l.Timestamp)
                .ToList();

            if (releaseLogs.Count == 0)
            {
                return new RecoveryMetrics { HasRelease = false };
            }

            var latest = releaseLogs[0];
            double elapsedHours = Math.Max(0.0, (currentTimestamp - latest.Timestamp) / 3600.0);

            double? avgGap = null;
            double? maxGap = null;
            if (releaseLogs.Count >= 2)
            {
                var gaps = new List<double>();
                for (int i = 0; i < releaseLogs.Count - 1; i++)
                {
                    double gap = (releaseLogs[i].Timestamp - releaseLogs[i + 1].Timestamp) / 3600.0;
                    if (gap > 0) gaps.Add(gap);
                }
                if (gaps.Count > 0)
                {
                    avgGap = gaps.Average();
                    maxGap = gaps.Max();
                }
            }

            var metrics = new RecoveryMetrics
            {
                HasRelease = true,
                CurrentHours = elapsedHours,
                AverageGapHours = avgGap,
                MaximumGapHours = maxGap
            };

            // --- BIOMETRIC SCALING ENGINE ---
            // Baseline 120h fade start for a standard 30mL total volume
            // Scale up by 3 hours for every mL of capacity over 30mL.
            double volumeBonusHours = Math.Max(0, (userVolumeCapacity - 30.0) * 3.0);
            double fadeStartHours = 120.0 + volumeBonusHours;
            // --------------------------------

            const double dynamicFloor = 0.55;

            if (elapsedHours < minHours)
            {
                metrics.Phase = TelemetryPhase.Recharging;
                metrics.PhaseLabel = "RECHARGING (REBOUND)";
                metrics.PhaseColorHex = "#007acc";
                metrics.ProgressToPeak = Math.Clamp(elapsedHours / Math.Max(1.0, minHours), 0.0, 1.0);
                metrics.ViabilityPercentage = 0.85 + (0.15 * metrics.ProgressToPeak);
            }
            else if (elapsedHours <= maxHours)
            {
                metrics.Phase = TelemetryPhase.PeakWindow;
                metrics.PhaseLabel = "OPTIMAL VIABILITY (PEAK)";
                metrics.PhaseColorHex = "#4caf50";
                metrics.ProgressToPeak = 1.0;
                metrics.ViabilityPercentage = 1.0;
            }
            else if (elapsedHours <= fadeStartHours)
            {
                metrics.Phase = TelemetryPhase.ExtendedStorage;
                metrics.PhaseLabel = "EXTENDED RESERVE";
                metrics.PhaseColorHex = "#ff9800";
                metrics.ProgressToPeak = 1.0;
                metrics.ViabilityPercentage = 1.0;
            }
            else
            {
                metrics.Phase = TelemetryPhase.ViabilityFading;
                metrics.PhaseLabel = "VIABILITY (FADING)";
                metrics.PhaseColorHex = "#e53935";
                metrics.ProgressToPeak = 1.0;

                double hoursOver = elapsedHours - fadeStartHours;
                double decay = (1.0 - dynamicFloor) / (1.0 + Math.Exp(-0.04 * (hoursOver - 36.0)));
                metrics.ViabilityPercentage = Math.Max(dynamicFloor, 1.0 - decay);
            }

            return metrics;
        }

        public ThermalShadowDetails GetThermalShadowDetails(IEnumerable<LogRecord> logs, long currentTimestamp)
        {
            var logList = logs.ToList();
            var heatLogs = logList
                .Where(l => l.HeatFlag >= 2)
                .OrderByDescending(l => l.Timestamp)
                .ToList();

            if (heatLogs.Count == 0) return new ThermalShadowDetails { IsActive = false };

            var latestHeat = heatLogs[0];
            long windowSeconds = (long)ThermalShadowDays * 86400;
            long elapsedSeconds = currentTimestamp - latestHeat.Timestamp;

            if (elapsedSeconds < 0 || elapsedSeconds > windowSeconds)
            {
                return new ThermalShadowDetails { IsActive = false };
            }

            long heatTimestamp = latestHeat.Timestamp;
            bool hasPassingLab = logList.Any(l =>
                l.Mode == "Clinical-Lab" &&
                l.Timestamp > heatTimestamp &&
                l.Concentration >= 15 &&
                l.Motility >= 40);

            if (hasPassingLab)
            {
                return new ThermalShadowDetails { IsActive = false };
            }

            int daysElapsed = (int)(elapsedSeconds / 86400);
            int daysRemaining = ThermalShadowDays - daysElapsed;
            double progress = Math.Clamp((daysElapsed / (double)ThermalShadowDays) * 100.0, 0.0, 100.0);
            var clearsAt = DateTimeOffset.FromUnixTimeSeconds(latestHeat.Timestamp + windowSeconds).ToLocalTime().DateTime;

            string stageName;
            string stageDesc;

            if (daysElapsed <= 14)
            {
                stageName = "Stage 1: Epididymal Transit";
                stageDesc = "Motility & vitality temporarily impacted; damaged cells clearing transit.";
            }
            else if (daysElapsed <= 45)
            {
                stageName = "Stage 2: Spermiogenesis Transition";
                stageDesc = "Maturing spermatids affected; morphology variations peak in this window.";
            }
            else
            {
                stageName = "Stage 3: Meiotic Regeneration";
                stageDesc = "Early cell division recovering; fresh, undamaged cohort emerging.";
            }

            return new ThermalShadowDetails
            {
                IsActive = true,
                HeatLevel = latestHeat.HeatFlag,
                DaysElapsed = daysElapsed,
                DaysRemaining = daysRemaining,
                ProgressPercent = Math.Round(progress, 1),
                StageName = stageName,
                StageDescription = stageDesc,
                ClearsAt = clearsAt
            };
        }

        public bool HasActiveThermalShadow(IEnumerable<LogRecord> logs, long now, out LogRecord? latestHeat)
        {
            var logList = logs.ToList();
            var heatLogs = logList.Where(l => l.HeatFlag >= 2).OrderByDescending(l => l.Timestamp).ToList();
            if (heatLogs.Count > 0 && (now - heatLogs[0].Timestamp) <= (ThermalShadowDays * 86400))
            {
                var candidateHeat = heatLogs[0];
                bool hasPassingLab = logList.Any(l =>
                    l.Mode == "Clinical-Lab" &&
                    l.Timestamp > candidateHeat.Timestamp &&
                    l.Concentration >= 15 &&
                    l.Motility >= 40);

                if (hasPassingLab)
                {
                    latestHeat = null;
                    return false;
                }
                latestHeat = candidateHeat;
                return true;
            }
            latestHeat = null;
            return false;
        }

        private int GetTadalafilDose(string supps)
        {
            if (string.IsNullOrEmpty(supps)) return 0;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(supps);
                if (doc.RootElement.TryGetProperty("tadalafil", out var tProp)) return tProp.GetInt32();
            }
            catch
            {
                if (supps.Contains("\"tadalafil\":1")) return 10; // Legacy format fallback
            }
            return 0;
        }

        // Preserves the exact original signature so existing callers never break
        public PredictionMetrics PredictNextEvent(List<LogRecord> logs)
            => PredictNextEvent((IEnumerable<LogRecord>)logs, DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        public PredictionMetrics PredictNextEvent(
            IEnumerable<LogRecord> logs,
            long currentTimestamp)
        {
            if (logs == null) return new PredictionMetrics { IsValid = false };

            // Filter to uncompromised yield events
            var validLogs = logs
                .Where(l => l.Mode != "Daily Dose" && l.Volume != "None" && l.Volume != "N/A")
                .OrderByDescending(l => l.Timestamp)
                .Take(15) // Take up to 15 recent events for a more stable, outlier-resistant sample
                .ToList();

            if (validLogs.Count < 2) return new PredictionMetrics { IsValid = false };

            // 1. Extract positive time deltas (in hours) between consecutive events
            var rawGaps = new List<double>();
            for (int i = 0; i < validLogs.Count - 1; i++)
            {
                double gap = (validLogs[i].Timestamp - validLogs[i + 1].Timestamp) / 3600.0;
                if (gap > 0) rawGaps.Add(gap);
            }

            if (rawGaps.Count == 0) return new PredictionMetrics { IsValid = false };

            // 2. Dampen extreme upper outliers relative to the median gap so occasional
            // multi-day lulls don't distort the baseline, while still adapting upward
            // smoothly if longer intervals become the norm.
            var sorted = rawGaps.OrderBy(g => g).ToList();
            double medianGap = sorted.Count % 2 == 1
                ? sorted[sorted.Count / 2]
                : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) * 0.5;

            double outlierThreshold = Math.Max(medianGap * 1.75, 24.0);
            var adaptedGaps = rawGaps.Select(g =>
            {
                if (g <= outlierThreshold) return g;
                return outlierThreshold + (g - outlierThreshold) * 0.35;
            }).ToList();

            // 3. Calculate Linear Weighted Moving Average (LWMA) over adapted gaps
            double weightedSum = 0;
            double weightTotal = 0;
            int weight = adaptedGaps.Count;

            foreach (var gap in adaptedGaps)
            {
                weightedSum += gap * weight;
                weightTotal += weight;
                weight--; // Older gaps get progressively less weight
            }

            double baseAdaptiveGap = weightedSum / weightTotal;

            double adaptedMean = adaptedGaps.Average();
            double stdDev = Math.Sqrt(adaptedGaps.Sum(g => Math.Pow(g - adaptedMean, 2)) / adaptedGaps.Count);

            // 4. Apply Physiological & Pharmacological Modifiers based on the LAST event
            var lastEvent = validLogs.First();
            double modifier = 1.0;

            // Yield Exhaustion Modifier (Includes allowance for fluid-less sessions)
            if (lastEvent.Volume == "High") modifier += 0.12;
            else if (lastEvent.Volume == "Low") modifier -= 0.10;
            else if (lastEvent.Volume == "None" || lastEvent.Volume == "N/A") modifier -= 0.15;

            // Multi-Release Exhaustion Modifier (+10% per extra release)
            if (lastEvent.ReleaseCount > 1)
            {
                modifier += (lastEvent.ReleaseCount - 1) * 0.10;
            }

            // Tadalafil Pharmacological Modifier (Dose-Aware, evaluated at currentTimestamp)
            double hoursSinceLastEvent = Math.Max(0.0, (currentTimestamp - lastEvent.Timestamp) / 3600.0);
            int tadDose = GetTadalafilDose(lastEvent.Supplements);

            if (tadDose > 0 && hoursSinceLastEvent < 48.0)
            {
                // Scalable reduction: 5mg = 5%, 10mg = 15%, 20mg = 25%
                double reduction = tadDose <= 5 ? 0.05 : tadDose >= 20 ? 0.25 : 0.15;
                modifier -= reduction;
            }

            double finalPredictedGap = Math.Max(6.0, baseAdaptiveGap * modifier);
            long expectedTargetTs = lastEvent.Timestamp + (long)(finalPredictedGap * 3600.0);

            return new PredictionMetrics
            {
                IsValid = true,
                MeanGapHours = finalPredictedGap,
                StdDevHours = stdDev,
                ExpectedTargetTimestamp = expectedTargetTs,
                WindowStartTimestamp = expectedTargetTs - (long)(stdDev * 3600.0),
                WindowEndTimestamp = expectedTargetTs + (long)(stdDev * 3600.0)
            };
        }

        public ClinicalCompliance CheckClinicalCompliance(long appointmentTimestamp, long lastReleaseTimestamp, long nowTimestamp)
        {
            if (appointmentTimestamp <= nowTimestamp) return new ClinicalCompliance { HasAppointment = false };

            double hoursUntilAppt = (appointmentTimestamp - nowTimestamp) / 3600.0;
            double projectedAbstinence = (appointmentTimestamp - lastReleaseTimestamp) / 3600.0;

            bool isIdeal = projectedAbstinence >= 48.0 && projectedAbstinence <= 72.0;
            bool isAcceptable = projectedAbstinence >= 48.0 && projectedAbstinence <= 168.0;

            int stage;
            string stageName;
            string color;
            string msg;

            if (hoursUntilAppt <= 48.0)
            {
                stage = 3;
                stageName = "Stage 3: Hard Lockout";
                color = "#e53935";

                if (projectedAbstinence < 48.0)
                {
                    msg = $"{stageName} ACTIVE. Warning: Only ~{projectedAbstinence:F0}h abstinence projected (<48h WHO minimum). Count may read artificially low.";
                }
                else
                {
                    msg = $"{stageName} ACTIVE. Zero release permitted. Projected abstinence: ~{projectedAbstinence:F0}h (WHO Gold Standard: 48–72h).";
                    if (isIdeal) color = "#4caf50";
                }
            }
            else if (hoursUntilAppt <= 72.0)
            {
                stage = 2;
                stageName = "Stage 2: Optimal Turnover Window";
                color = "#4caf50";
                msg = $"{stageName}. Recommended final clearance session to target ~48–72h Gold Standard on test day.";
            }
            else if (hoursUntilAppt <= 120.0)
            {
                stage = 1;
                stageName = "Stage 1: Extended Yield Gate";
                color = "#ff9800";
                msg = $"{stageName}. Voluntary lock path: yields higher total volume (~72–120h), but progressive motility will slowly plateau.";
            }
            else
            {
                stage = 0;
                stageName = "Advance Notice";
                color = "#0277bd";
                double days = Math.Round(hoursUntilAppt / 24.0, 1);
                msg = $"Scheduled in {days} days. Staged blackout begins at T-Minus 5 days.";
            }

            return new ClinicalCompliance
            {
                HasAppointment = true,
                HoursUntilAppointment = hoursUntilAppt,
                ProjectedAbstinenceHoursAtAppointment = projectedAbstinence,
                IsWithinWhoWindow = isIdeal || isAcceptable,
                BlackoutStage = stage,
                BlackoutStageName = stageName,
                ComplianceMessage = msg,
                ComplianceColorHex = color
            };
        }

        public double GetDynamicViabilityFloor(IEnumerable<LogRecord> logs, double fadeStartHours) => 0.55;

        public double CalculateFrequencyPerWeek(IEnumerable<LogRecord> logs, long now)
        {
            long thirtyDaysInSeconds = 2592000;
            long cutoff = now - thirtyDaysInSeconds;
            var recent = logs.Where(l => l.Timestamp >= cutoff && l.Volume != "None" && l.Volume != "N/A").ToList();
            int totalReleases = recent.Sum(l => l.ReleaseCount);
            return (totalReleases / 30.0) * 7.0;
        }

        public string EstimateVolume(
            IEnumerable<LogRecord> logs,
            long timestamp,
            double minHours,
            double maxHours,
            Func<long, string, int, bool> getSupplementSaturation)
        {
            var prev = logs.Where(l => l.Timestamp < timestamp && l.Volume != "None" && l.Volume != "N/A")
                   .OrderByDescending(l => l.Timestamp)
                   .FirstOrDefault();
            if (prev == null) return "Normal";

            double gap = (timestamp - prev.Timestamp) / 3600.0;
            if (gap < minHours)
            {
                bool zincSaturated = getSupplementSaturation(timestamp, "zinc", 30);
                return zincSaturated ? "Normal" : "Low";
            }
            if (gap >= maxHours) return "High";
            return "Normal";
        }
    }
}
