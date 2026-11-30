using WowDi.PreciseScheduling;
using WowDi.Research.Sparse;
using static WowDi.IndustrialPlanning.ErpImport;

namespace WowDi.IndustrialPlanning;

public sealed record ScheduleErpManifest(string Schema, string TenantId, string ModelId, string RevisionId,
    string Origin, int HorizonSeconds, int TickSeconds, string Currency, string[] Objectives, CsvTable[] Tables,
    CurrencyConversion[]? CurrencyConversions = null, ErpFileIdentity[]? ExpectedFiles = null, bool? Decompose = null);

public static class ScheduleErpImport
{
    private static readonly Dictionary<string,ErpFields> Fields = new()
    {
        ["machines"] = new("id initialFamily"),
        ["machineWindows"] = new("machine start end"),
        ["workers"] = new("id"),
        ["workerWindows"] = new("worker start end"),
        ["workerSkills"] = new("worker skill"),
        ["jobs"] = new("id family skill release due deadline", "weight kind"),
        ["alternatives"] = new("job machine seconds", "cost currency rateDate emissions qualityLoss"),
        ["predecessors"] = new("job predecessor"),
        ["setups"] = new("machine from to seconds", "cost currency rateDate"),
        ["maintenance"] = new("id machine family skill firstDue intervalSeconds durationSeconds leadSeconds source",
            "effectiveFrom effectiveThrough cost currency rateDate"),
        ["conditionPolicies"] = new("id machine family skill metric unit threshold maximumAgeSeconds maximumGapSeconds forecastSeconds durationSeconds leadSeconds readingSource policySource",
            "effectiveFrom effectiveThrough cost currency rateDate"),
        ["readings"] = new("policy time value unit")
    };

    public static byte[] Import(string manifestPath, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var bytes = StudyWire.ReadFile(manifestPath);
        var manifest = StudyWire.Decode<ScheduleErpManifest>(bytes);
        Admission.Require(manifest.Schema == "wowdi.schedule-erp/1" && manifest.HorizonSeconds is >= 1 and <= 86400 &&
            manifest.TickSeconds is >= 1 and <= 3600 && manifest.Objectives is { Length: > 0 and <= 5 }, "Invalid ERP schedule manifest.");
        var origin = ErpRow.Timestamp(manifest.Origin);
        var firstDay = DateOnly.FromDateTime(origin.UtcDateTime);
        var lastDay = DateOnly.FromDateTime(origin.AddSeconds(manifest.HorizonSeconds).AddTicks(-1).UtcDateTime);
        var source = new ErpTableSource(manifestPath, true, true, token);
        var conversions = new ErpConversions(null, manifest.CurrencyConversions, manifest.Currency);
        var machines = new Dictionary<string,Machine>();
        var workers = new Dictionary<string,Worker>();
        var jobs = new Dictionary<string,Job>();
        var policies = new Dictionary<string,ConditionPolicy>();
        var maintenance = new List<MaintenancePolicy>();
        var setups = new List<Setup>();
        var machineWindows = new Dictionary<string,List<Window>>();
        var workerWindows = new Dictionary<string,List<Window>>();
        var skills = new Dictionary<string,List<string>>();
        var alternatives = new Dictionary<string,List<Alternative>>();
        var predecessors = new Dictionary<string,List<string>>();
        var readings = new Dictionary<string,List<(SensorReading Reading,string Unit)>>();

        source.Read(manifest.Tables, Fields, (kind, row) =>
        {
            string T(string key) => row.Text(key);
            int I(string key) => row.Int(key);
            int At(string key) => row.SecondsFrom(key, origin);
            long Measure(string key) => manifest.Objectives.Contains(key) || row.Mapped(key) ? row.Whole(row.Number(key), key) : 0;
            long Cost()
            {
                if (!manifest.Objectives.Contains("cash") && !row.Mapped("cost"))
                {
                    Admission.Require(!row.Mapped("currency") && !row.Mapped("rateDate"), "Currency and rate date require a cost field.");
                    return 0;
                }
                string currency = row.Mapped("currency") ? T("currency") : manifest.Currency;
                DateOnly? rateDay = row.Mapped("rateDate") ? row.Date("rateDate") : null;
                return row.Whole(conversions.Money(row.Number("cost"), currency, rateDay), "cost");
            }
            void PolicyDates()
            {
                var from = row.OptionalDate("effectiveFrom");
                var through = row.OptionalDate("effectiveThrough");
                Admission.Require((from is null || from <= firstDay) && (through is null || through >= lastDay),
                    "Maintenance policy does not cover the complete UTC scheduling horizon.");
            }
            switch (kind)
            {
                case "machines":
                    var machine = new Machine(T("id"), T("initialFamily"), []);
                    Admission.Require(machines.TryAdd(machine.Id, machine), "Duplicate machine.");
                    break;
                case "machineWindows":
                    Append(machineWindows, T("machine"), new Window(At("start"), At("end")));
                    break;
                case "workers":
                    var worker = new Worker(T("id"), [], []);
                    Admission.Require(workers.TryAdd(worker.Id, worker), "Duplicate worker.");
                    break;
                case "workerWindows":
                    Append(workerWindows, T("worker"), new Window(At("start"), At("end")));
                    break;
                case "workerSkills":
                    Append(skills, T("worker"), T("skill"));
                    break;
                case "jobs":
                    var job = new Job(T("id"), T("family"), T("skill"), At("release"), At("due"), At("deadline"), [], [],
                        row.Mapped("weight") ? I("weight") : 1, row.Mapped("kind") ? T("kind") : "production");
                    Admission.Require(jobs.TryAdd(job.Id, job), "Duplicate job.");
                    break;
                case "alternatives":
                    Append(alternatives, T("job"), new Alternative(T("machine"), I("seconds"), Cost(), Measure("emissions"), Measure("qualityLoss")));
                    break;
                case "predecessors":
                    Append(predecessors, T("job"), T("predecessor"));
                    break;
                case "setups":
                    setups.Add(new(T("machine"), T("from"), T("to"), I("seconds"), Cost()));
                    break;
                case "maintenance":
                    PolicyDates();
                    maintenance.Add(new(T("id"), T("machine"), T("family"), T("skill"), At("firstDue"),
                        I("intervalSeconds"), I("durationSeconds"), I("leadSeconds"), T("source"), Cost()));
                    break;
                case "conditionPolicies":
                    PolicyDates();
                    var policy = new ConditionPolicy(T("id"), T("machine"), T("family"), T("skill"), T("metric"), T("unit"),
                        row.Number("threshold"), [], I("maximumAgeSeconds"), I("maximumGapSeconds"), I("forecastSeconds"),
                        I("durationSeconds"), I("leadSeconds"), T("readingSource"), T("policySource"), Cost());
                    Admission.Require(policies.TryAdd(policy.Id, policy), "Duplicate condition policy.");
                    break;
                case "readings":
                    Append(readings, T("policy"), (new SensorReading(At("time"), row.Number("value")), T("unit")));
                    break;
            }
        });
        Admission.Require(machineWindows.Keys.All(machines.ContainsKey) && workerWindows.Keys.Concat(skills.Keys).All(workers.ContainsKey)
            && alternatives.Keys.Concat(predecessors.Keys).All(jobs.ContainsKey) && readings.Keys.All(policies.ContainsKey),
            "Schedule ERP child row references an unknown parent.");

        ConditionPolicy AttachReadings(ConditionPolicy policy)
        {
            var history = readings.GetValueOrDefault(policy.Id) ?? [];
            Admission.Require(history.All(r => r.Unit == policy.Unit), "Sensor reading unit differs from condition policy " + policy.Id + ".");
            return policy with { Readings = history.Select(r => r.Reading).OrderBy(r => r.OffsetSeconds).ToArray() };
        }
        var normalized = new ScheduleSource("wowdi.precise-scheduling/1", manifest.TenantId, manifest.ModelId, manifest.RevisionId,
            origin, manifest.HorizonSeconds, manifest.TickSeconds, manifest.Currency,
            machines.Values.Select(m => m with { Available = machineWindows.GetValueOrDefault(m.Id)?.ToArray() ?? [] }).ToArray(),
            workers.Values.Select(w => w with { Skills = skills.GetValueOrDefault(w.Id)?.ToArray() ?? [], Available = workerWindows.GetValueOrDefault(w.Id)?.ToArray() ?? [] }).ToArray(),
            setups.ToArray(), jobs.Values.Select(j => j with { Alternatives = alternatives.GetValueOrDefault(j.Id)?.ToArray() ?? [],
                Predecessors = predecessors.GetValueOrDefault(j.Id)?.ToArray() ?? [] }).ToArray(), manifest.Objectives,
            maintenance.Count == 0 ? null : maintenance.ToArray(), policies.Count == 0 ? null : policies.Values.Select(AttachReadings).ToArray(),
            manifest.Decompose, source.Origin("wowdi.schedule-erp/import-1", bytes, manifest.ExpectedFiles, currencies:manifest.CurrencyConversions));
        var result = StudyWire.Encode(normalized);
        AdmittedSchedule.Read(result);
        token.ThrowIfCancellationRequested();
        return result;
    }
}
