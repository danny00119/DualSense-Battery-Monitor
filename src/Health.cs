// Drain rate, play time and battery health, worked out from when the battery level changes.
//
// The controller only reports a level from 0 to 10, so the drain rate is measured by timing how long
// each 10% step takes. Reference figures:
//   - A healthy DualSense runs about 6-12 hours per charge (theshortcut.com tests; other sources agree).
//   - The DualSense has a 1560 mAh battery, the DualSense Edge 1050 mAh, so the Edge range is scaled down.
//   - A lithium battery is normally considered worn below 80% of its original capacity (Battery University).
//   - A full charge takes about 3 hours, and Sony says to charge between 10 and 30 C.
using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Win32;

class Alert
{
    public string Title, Text;
    public Alert(string title, string text) { Title = title; Text = text; }
}

enum Health { Learning, Good, BelowNormal, Worn }

class BatteryTracker
{
    public const int StepsForHealth = 5;           // half a battery's worth of measurements
    const double SlowChargeMinutes = 60;           // a 10% step normally takes about 18 minutes
    static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(2);

    readonly string key;
    readonly bool edge;
    readonly List<double> history = new List<double>();   // minutes per 10% step, oldest first, kept between runs
    readonly List<double> session = new List<double>();   // the same, since the last charge or interruption

    int level = -1, faultReadings;
    bool charging, stepStartKnown, slowChargeWarned, fastDrainWarned;
    DateTime last, stepStart;

    public BatteryTracker(string key, bool edge)
    {
        this.key = key;
        this.edge = edge;
        foreach (string part in Settings.LoadSteps(key).Split(','))
        {
            double minutes;
            if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out minutes) && minutes > 0) history.Add(minutes);
        }
    }

    public double MinHours { get { return edge ? 4 : 6; } }
    public double MaxHours { get { return edge ? 8 : 12; } }
    public int MeasuredSteps { get { return history.Count; } }

    public void ClearHistory()
    {
        history.Clear();
        session.Clear();
        stepStartKnown = false;
        Settings.SaveSteps(key, "");
    }

    public void Update(BatteryInfo c, DateTime now, List<Alert> alerts)
    {
        // A fault has to show up twice in a row, so a glitch while plugging in is ignored.
        if (c.Fault != null)
        {
            if (++faultReadings == 2) alerts.Add(new Alert("Controller charging problem", c.Fault));
            return;
        }
        faultReadings = 0;
        if (c.Percent < 0) return;

        // After a gap the controller may have been off, or used on a console, so timing starts again.
        if (level < 0 || now - last > MaxGap || c.Charging != charging)
        {
            level = c.Level;
            charging = c.Charging;
            stepStart = now;
            stepStartKnown = slowChargeWarned = fastDrainWarned = false;
            session.Clear();
        }
        last = now;
        if (charging) UpdateCharging(c, now, alerts);
        else UpdateDraining(c, now, alerts);
    }

    void UpdateCharging(BatteryInfo c, DateTime now, List<Alert> alerts)
    {
        if (c.Level != level) { level = c.Level; stepStart = now; slowChargeWarned = false; }
        // The last part of a charge is always slow, so only levels below 80% count.
        if (!slowChargeWarned && level < 8 && (now - stepStart).TotalMinutes > SlowChargeMinutes)
        {
            slowChargeWarned = true;
            alerts.Add(new Alert("Controller is charging slowly", "No 10% gain in an hour. Try another cable or USB port."));
        }
    }

    void UpdateDraining(BatteryInfo c, DateTime now, List<Alert> alerts)
    {
        int drop = level - c.Level;
        if (drop == 0 || drop == -1) return;   // the level can bounce up one step when the load gets lighter
        if (drop == 1 && stepStartKnown)
        {
            double minutes = (now - stepStart).TotalMinutes;
            session.Add(minutes);
            history.Add(minutes);
            if (history.Count > 20) history.RemoveAt(0);
            Settings.SaveSteps(key, string.Join(",", history.ConvertAll(m => m.ToString("0.0", CultureInfo.InvariantCulture)).ToArray()));
        }
        else if (drop >= 2)
        {
            alerts.Add(new Alert("Sudden battery drop", "Fell about " + drop * 10 + "% at once. This can mean a worn battery."));
        }
        level = c.Level;
        stepStart = now;
        stepStartKnown = drop > 0;

        double worn = MinHours * 0.8;
        if (GetHealth() == Health.Worn)
        {
            if ((now - Settings.LoadHealthAlert(key)).TotalDays >= 7)
            {
                Settings.SaveHealthAlert(key, now);
                alerts.Add(new Alert("Controller battery looks worn", string.Format("A full charge lasts about {0}. Normal is {1}-{2} h.", Hours(FullHours), MinHours, MaxHours)));
            }
        }
        else if (!fastDrainWarned && session.Count >= 2 && 100 / Rate > 0 && 100 / Rate < worn)
        {
            fastDrainWarned = true;
            alerts.Add(new Alert("Battery is draining fast", string.Format("{0:0}% per hour. Normal is about {1:0}-{2:0}% per hour.", Rate, 100 / MaxHours, 100 / MinHours)));
        }
    }

    static double Average(List<double> steps, int count)
    {
        int n = Math.Min(count, steps.Count);
        double total = 0;
        for (int i = steps.Count - n; i < steps.Count; i++) total += steps[i];
        return total / n;
    }

    public bool MeasuredNow { get { return session.Count > 0; } }

    // Percent per hour: the last few steps of this session, else what was learned earlier, else 0 (unknown).
    public double Rate
    {
        get
        {
            if (session.Count > 0) return 600 / Average(session, 3);
            if (history.Count > 0) return 600 / Average(history, 10);
            return 0;
        }
    }

    // Until one step has been timed, assume the middle of the normal range.
    double RateOrTypical { get { return Rate > 0 ? Rate : 100 / ((MinHours + MaxHours) / 2); } }

    public double FullHours { get { return history.Count == 0 ? 0 : Average(history, 20) * 10 / 60; } }

    public Health GetHealth()
    {
        if (history.Count < StepsForHealth) return Health.Learning;
        // Under 80% of even the heavy-use figure can't be explained by demanding games alone.
        if (FullHours < MinHours * 0.8) return Health.Worn;
        return FullHours < MinHours ? Health.BelowNormal : Health.Good;
    }

    // True while the charge is counted down within a step, instead of being the middle of the step.
    bool Estimating { get { return stepStartKnown && !charging && level >= 0 && level < 10; } }

    // Best guess of the charge left, for the play time. Once a step has been seen to start, it counts down within that step.
    double Charge(DateTime now)
    {
        if (level >= 10) return 100;
        if (!Estimating) return level * 10 + 5;
        double used = RateOrTypical * (now - stepStart).TotalHours;
        return level * 10 + 10 - Math.Min(used, 10);
    }

    public string PlayTime(DateTime now)
    {
        if (level < 0) return "Unknown";
        return Hours(Charge(now) / RateOrTypical);
    }

    public string DrainRate
    {
        get
        {
            if (Rate <= 0) return charging ? "Measured on battery" : "Measuring...";
            return Rate.ToString("0.0", CultureInfo.InvariantCulture) + " %/hr" + (MeasuredNow ? "" : " (earlier)");
        }
    }

    public string HealthText
    {
        get
        {
            switch (GetHealth())
            {
                case Health.Good: return "Good";
                case Health.BelowNormal: return "Below normal";
                case Health.Worn: return "Worn";
                default: return "Learning (" + history.Count + " of " + StepsForHealth + ")";
            }
        }
    }

    public string HealthNote
    {
        get
        {
            if (GetHealth() == Health.Learning) return "Needs " + StepsForHealth + " timed 10% drops on battery";
            return string.Format("Full charge lasts {0}, normal is {1}-{2} h", Hours(FullHours), MinHours, MaxHours);
        }
    }

    public static string Hours(double hours)
    {
        int minutes = Math.Max(5, (int)Math.Round(hours * 12) * 5);   // to the nearest 5 minutes
        if (minutes < 60) return minutes + " min";
        return minutes / 60 + " h" + (minutes % 60 == 0 ? "" : " " + minutes % 60 + " min");
    }
}
