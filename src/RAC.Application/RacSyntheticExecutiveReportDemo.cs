using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;
using Source = RAC.Application.RacSyntheticExecutiveReportReconciliation.SourceRow;

namespace RAC.Application;

/// <summary>The fixed fictional report shown by the read-only portal demonstration.</summary>
public static class RacSyntheticExecutiveReportDemo
{
    public static RacSyntheticExecutiveReportPackage.Export Build()=>
        Preview(new(Cadence.Monthly,2,Enum.GetValues<Category>())).Package;

    /// <summary>Consults explicitly supplied fictional receipt declarations against the selected demo export only.</summary>
    public static RacSyntheticExecutivePackageReceiptReview.Result ReviewDeclaredPackageReceipt(
        RacSyntheticExecutiveReportPreferences.Selection selection,DateTimeOffset asOf,
        RacSyntheticDeliveryReceiptAudit.Expected expected,IReadOnlyList<RacSyntheticDeliveryReceiptAudit.Receipt> receipts)
    {
        var package=Preview(selection).Package;
        return RacSyntheticExecutivePackageReceiptReview.Inspect("SYNTHETIC_ONLY",asOf,"PAPER_DEMO",
            "demo-executive",package.EvidenceSha256,package.Zip,expected,receipts);
    }

    public static RacSyntheticExecutiveReportPreferences.PreviewResult Preview(
        RacSyntheticExecutiveReportPreferences.Selection selection)
    {
        MetricKey[] metrics =
        [
            new(Category.Operations,"demo-count","COUNT"),
            new(Category.Risks,"demo-risk-reviews","COUNT"),
            new(Category.Strategies,"demo-strategy-reviews","COUNT"),
            new(Category.Learning,"demo-learning-hours","HOURS"),
            new(Category.Assets,"demo-assets-reviewed","COUNT"),
            new(Category.Costs,"demo-cost","BRL"),
            new(Category.Distributions,"demo-distributions","BRL"),
            new(Category.Goals,"demo-goals-reviewed","COUNT"),
            new(Category.Taxes,"demo-tax-estimate","BRL")
        ];
        Window january = new(new(2028, 1, 1), new(2028, 2, 1));
        Window february = new(new(2028, 2, 1), new(2028, 3, 1));
        var plan=RacSyntheticExecutiveReportPreferences.Build(selection,new(2028,3,20));
        var request = new RacSyntheticExecutiveReportSeries.Request(
            "SYNTHETIC_ONLY", "PAPER_DEMO", "demo-executive", plan.Calendar.Frequency,
            plan.Calendar.AsOfExclusive,plan.Calendar.Windows.Count,
            metrics.Concat(RacSyntheticIncidentReportSource.Metrics).Concat(RacSyntheticEnergyReportSource.Metrics).Concat(RacSyntheticLearningReportSource.Metrics).Concat(RacSyntheticDepartmentReportSource.Metrics).Concat(RacSyntheticProposalReportSource.Metrics).Concat(RacSyntheticArchiveReportSource.Metrics).Concat(RacSyntheticUniversityCohortReportSource.Metrics).Concat(RacSyntheticBatchQualityReportSource.Metrics).Concat(RacSyntheticTaskQualityReportSource.Metrics).Concat(RacSyntheticEquipmentHistoryReportSource.Metrics).Concat(RacSyntheticDepartmentDeliveryReportSource.Metrics).Where(x=>plan.Categories.Contains(x.Category)).ToArray());

        // Simulated monthly contributions, separate from the declared review totals.
        // Empty arrays represent a known zero in this closed fictional fixture.
        decimal[][] januaryRecords =
        [
            [1m,1m,1m,1m], [1m,1m,1m], [1m,1m], [2m,3m],
            [1m,1m,1m,1m,1m], [80m,43.45m], [5m,10m], [1m,1m], [2m,1m]
        ];
        decimal[][] februaryRecords =
        [
            [], [1m,1m], [1m], [2m,2.5m], [1m,1m,1m],
            [50m,48.76m], [7.5m,5.25m], [1m], [2m,1.25m]
        ];
        decimal[] januaryReview = [4m,3m,2m,5m,5m,123.45m,15m,2m,3m];
        decimal[] februaryReview = [0m,2m,1m,4.5m,3m,98.76m,12.75m,1m,3.25m];
        var primary = new List<Source>();
        var review = new List<Source>();
        AddWindow(january,januaryRecords,januaryReview);
        AddWindow(february,februaryRecords,februaryReview);
        var reconciliation=RacSyntheticExecutiveReportSourceContract.Build(request,RacSyntheticExecutiveReportSourceContract.Version,
            RacSyntheticExecutiveReportSourceContract.Encode(primary),RacSyntheticExecutiveReportSourceContract.Encode(review));
        var missing=plan.Calendar.Windows.Where(w=>w!=january&&w!=february).ToArray();
        var previewMetrics=reconciliation.Accepted.Select(o=>new RacSyntheticExecutiveReportPreferences.PreviewMetric(
            o.Period,o.Metric.Category.ToString(),o.Metric.Name,o.Metric.Unit,o.Value!.Value.ToString("G29",CultureInfo.InvariantCulture),
            o.EvidenceSha256)).ToArray();
        return new(plan.Calendar,plan.Categories,Array.AsReadOnly(missing),reconciliation.Package,Array.AsReadOnly(previewMetrics));

        void AddWindow(Window window, decimal[][] records, decimal[] totals)
        {
            if(!plan.Calendar.Windows.Contains(window))return;
            if(plan.Categories.Contains(Category.Operations))
            {
                // Fictional equipment samples, never retrieved from a machine.
                RacSyntheticEquipmentHistoryReportSource.Sample[] equipmentSamples=window==january
                    ?[new(new(2028,1,1,0,0,0,TimeSpan.Zero),0m,40m,60m),
                      new(new(2028,1,15,0,0,0,TimeSpan.Zero),100m,null,70m),
                      new(new(2028,1,31,0,0,0,TimeSpan.Zero),50m,20m,null)]
                    :[new(new(2028,2,1,0,0,0,TimeSpan.Zero),0m,20m,50m),
                      new(new(2028,2,29,0,0,0,TimeSpan.Zero),null,40m,50m)];
                primary.AddRange(RacSyntheticEquipmentHistoryReportSource.Build(request.Environment,request.Portfolio,window,
                    "demo-equipment-a",equipmentSamples));
                decimal[] declaredEquipment=window==january?[3m,3m,0m,50m,2m,1m,30m,2m,1m,65m]:
                    [2m,1m,1m,0m,2m,0m,30m,2m,0m,50m];
                for(var item=0;item<declaredEquipment.Length;item++)
                {
                    var metric=RacSyntheticEquipmentHistoryReportSource.Metrics[item];var value=declaredEquipment[item];
                    review.Add(new(request.Environment,request.Portfolio,window,metric,value,
                        Digest(new { Fixture="demo-equipment-review",Window=window,Metric=metric,Total=value })));
                }

                // Fictional task records only; no agent or individual evaluation.
                RacSyntheticTaskQualityReportSource.TaskRecord[] workRecords=window==january
                    ?[new("demo-task-a",new(2028,1,1),true,new(0,false)),
                      new("demo-task-b",new(2028,1,15),false,new(100,true)),
                      new("demo-task-c",new(2028,1,31),null,null)]
                    :[new("demo-task-d",new(2028,2,1),false,new(0,false)),
                      new("demo-task-e",new(2028,2,29),false,new(100,false))];
                primary.AddRange(RacSyntheticTaskQualityReportSource.Build(request.Environment,request.Portfolio,window,workRecords));
                decimal[] declaredWork=window==january?[3m,2m,1m,1m,50m,1m,1m,1m]:[2m,2m,0m,0m,0m,2m,0m,0m];
                for(var item=0;item<declaredWork.Length;item++)
                {
                    var metric=RacSyntheticTaskQualityReportSource.Metrics[item];var value=declaredWork[item];
                    review.Add(new(request.Environment,request.Portfolio,window,metric,value,
                        Digest(new { Fixture="demo-task-review",Window=window,Metric=metric,Total=value })));
                }

                // Exact-version fictional JSON, with separate declared lineage/receipt contents.
                // These declarations are not actual retention or quarantine actions.
                var batch=window==january?"synthetic-batch-jan":"synthetic-batch-feb";
                const string batchContract="demo-batch-record";
                var batchVersion=window==january?1:2;
                var label=new RacSyntheticDataContractComparison.Field("demo-label",
                    RacSyntheticDataContractComparison.FieldType.Text,true,false,16);
                var count=new RacSyntheticDataContractComparison.Field("demo-count",
                    RacSyntheticDataContractComparison.FieldType.Integer,false,true,null);
                var note=new RacSyntheticDataContractComparison.Field("demo-note",
                    RacSyntheticDataContractComparison.FieldType.Text,false,true,16);
                var batchRegistry=RacSyntheticDataContractRegistry.Build("SYNTHETIC_ONLY",
                    [new(batchContract,1,[label,count]),new(batchContract,2,[label,count,note])]);
                string ExpectedDigest(string declaredJson)=>RacSyntheticValidatedBatch.CanonicalPayloadDigest(
                    batchRegistry,batchContract,batchVersion,declaredJson);
                RacSyntheticValidatedBatch.InputRow[] batchInput=window==january
                    ?[new(batch,"synthetic-row-a1","synthetic-key-a","""{"demo-label":"alpha","demo-count":0}"""),
                      new(batch,"synthetic-row-a2","synthetic-key-a","""{ "demo-count":0, "demo-label":"alpha" }"""),
                      new(batch,"synthetic-row-b1","synthetic-key-b","""{"demo-label":"beta","demo-count":0}"""),
                      new(batch,"synthetic-row-b2","synthetic-key-b","""{"demo-label":"beta"}""")]
                    :[new(batch,"synthetic-row-a1","synthetic-key-a","""{"demo-label":"alpha","demo-note":"review"}"""),
                      new(batch,"synthetic-row-b1","synthetic-key-b","""{"demo-label":"beta","demo-count":null}""")];
                RacSyntheticBatchQualityReconciliation.AcceptedRow[] accepted=window==january
                    ?[new(batch,"synthetic-key-a",ExpectedDigest("""{"demo-label":"alpha","demo-count":0}"""),
                          ["synthetic-row-a1","synthetic-row-a2"])]
                    :[new(batch,"synthetic-key-a",ExpectedDigest("""{"demo-label":"alpha","demo-note":"review"}"""),
                          ["synthetic-row-a1"]),
                      new(batch,"synthetic-key-b",ExpectedDigest("""{"demo-label":"beta","demo-count":null}"""),
                          ["synthetic-row-b1"])];
                RacSyntheticBatchQualityReconciliation.QuarantineReceipt[] quarantine=window==january
                    ?[new(batch,"synthetic-row-b1","synthetic-key-b",ExpectedDigest("""{"demo-label":"beta","demo-count":0}""")),
                      new(batch,"synthetic-row-b2","synthetic-key-b",ExpectedDigest("""{"demo-label":"beta"}"""))]
                    :[];
                var batchRequest=new RacSyntheticBatchQualityReconciliation.Request(batch,
                    window==january?["synthetic-row-a1","synthetic-row-a2","synthetic-row-b1","synthetic-row-b2"]:["synthetic-row-a1","synthetic-row-b1"],true);
                primary.AddRange(RacSyntheticBatchQualityReportSource.Build(request.Mode,request.Environment,request.Portfolio,window,
                    batchRegistry,batchContract,batchVersion,batchRequest,batchInput,accepted,quarantine));
                decimal[] declaredBatch=window==january?[4m,4m,1m,1m,2m]:[2m,2m,2m,0m,0m];
                for(var item=0;item<declaredBatch.Length;item++)
                {
                    var metric=RacSyntheticBatchQualityReportSource.Metrics[item];var value=declaredBatch[item];
                    review.Add(new(request.Environment,request.Portfolio,window,metric,value,
                        Digest(new { Fixture="demo-batch-review",Window=window,Metric=metric,Total=value })));
                }

                // A closed snapshot of declared fictional documents, not a monthly flow.
                var general=RacSyntheticRetentionCalendar.Category.General;
                var audit=RacSyntheticRetentionCalendar.Category.Audit;
                RacSyntheticArchiveLifecycle.Entry[] entries=
                [
                    new("DEMO-ARCHIVE-A","HISTORICAL",100,general,new(2028,1,1),30,false),
                    new("DEMO-ARCHIVE-B","HISTORICAL",200,audit,new(2028,1,1),30,false),
                    new("DEMO-ARCHIVE-C","QUARANTINE",50,general,new(2028,1,2),null,false),
                    new("DEMO-ARCHIVE-D","SCIENTIFIC",80,general,new(2028,1,1),60,false)
                ];
                if(window==february)
                    entries=[.. entries,new("DEMO-ARCHIVE-E","INSTITUTIONAL",25,general,new(2028,2,1),0,false)];
                primary.AddRange(RacSyntheticArchiveReportSource.Build(request.Environment,request.Portfolio,window,entries));
                decimal[] declared=window==january?[4m,1m,1m,1m,1m]:[5m,2m,1m,1m,1m];
                for(var item=0;item<declared.Length;item++)
                {
                    var metric=RacSyntheticArchiveReportSource.Metrics[item];var value=declared[item];
                    review.Add(new(request.Environment,request.Portfolio,window,metric,value,
                        Digest(new { Fixture="demo-archive-review",Window=window,Metric=metric,Total=value })));
                }
            }
            if(plan.Categories.Contains(Category.Incidents))
            {
                // Every day is explicitly declared; zero-event days are not missing.
                var fixture=Enumerable.Range(0,window.EndExclusive.DayNumber-window.StartInclusive.DayNumber)
                    .Select(day=>new RacSyntheticIncidentReportSource.Day(window.StartInclusive.AddDays(day),
                        window==january&&day==0?[new("DEMO-JAN-A",3600,10800,3600)]:[])).ToArray();
                primary.AddRange(RacSyntheticIncidentReportSource.Build(request.Environment,request.Portfolio,window,fixture));
                decimal[] declared=window==january?[1m,2m,0m,1m,1m]:[0m,0m,0m,0m,0m];
                for(var item=0;item<declared.Length;item++)
                {
                    var metric=RacSyntheticIncidentReportSource.Metrics[item];
                    var value=declared[item];
                    review.Add(new(request.Environment,request.Portfolio,window,metric,value,
                        Digest(new { Fixture="demo-incident-review",Window=window,Metric=metric,Total=value })));
                }
            }
            if(plan.Categories.Contains(Category.Costs))
            {
                // Energy estimates remain separate from the predeclared demo-cost metric.
                var a=new RacCorporateCostAttribution.Recipient("demo-agent-a","demo-model");
                var b=new RacCorporateCostAttribution.Recipient("demo-agent-b","demo-model");
                RacSyntheticEnergyCost.Observation[] inputs=window==january
                    ?[new("demo-energy-a","demo-meter-a",200m,5m,1m,[new(a,1)])]
                    :[new("demo-energy-a","demo-meter-a",250m,4m,.805m,[new(a,1),new(b,1)]),
                      new("demo-energy-b","demo-meter-b",500m,2m,1m,[new(b,1)])];
                primary.AddRange(RacSyntheticEnergyReportSource.Build(request.Environment,request.Portfolio,window,[a,b],inputs));
                decimal[] declared=window==january?[1m,1m,1m,1m,2m]:[2m,1.81m,2m,2m,2m];
                for(var item=0;item<declared.Length;item++)
                {
                    var metric=RacSyntheticEnergyReportSource.Metrics[item];var value=declared[item];
                    review.Add(new(request.Environment,request.Portfolio,window,metric,value,
                        Digest(new { Fixture="demo-energy-review",Window=window,Metric=metric,Total=value })));
                }
            }
            if(plan.Categories.Contains(Category.Learning))
            {
                // Fictional coverage snapshots; these are neither verified practice nor certifications.
                var cutoff=new DateTimeOffset(window.EndExclusive.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc));
                RacSyntheticUniversityCohortReview.Member MemberOf(string id,string role,int? days=null,bool declaredPassed=true)
                {
                    var policy=RacOrganizationTrainingPolicy.Create(id,role);
                    RacOrganizationTrainingPolicy.Observation[] observations=days.HasValue&&policy.RequiredModules.Count>0
                        ?[new(policy.RequiredModules[0],new string('A',64),declaredPassed,cutoff.AddDays(-days.Value),policy.PlanId)]
                        :[];
                    return new(id,role,observations);
                }
                RacSyntheticUniversityCohortReview.Member[] cohort=
                    [MemberOf("demo-cohort-a","MARKET_DISCOVERY",1),
                     MemberOf("demo-cohort-b","CAPITAL_ANALYSIS",window==january?91:1,window==january),
                     MemberOf("demo-cohort-c","UNDECLARED_ROLE")];
                primary.AddRange(RacSyntheticUniversityCohortReportSource.Build(request.Environment,request.Portfolio,window,cohort));
                decimal[] declaredCohort=window==january?[3m,2m,1m,12m,10m,1m,1m,0m]:[3m,2m,1m,12m,10m,1m,0m,1m];
                for(var item=0;item<declaredCohort.Length;item++)
                {
                    var metric=RacSyntheticUniversityCohortReportSource.Metrics[item];var value=declaredCohort[item];
                    review.Add(new(request.Environment,request.Portfolio,window,metric,value,
                        Digest(new { Fixture="demo-cohort-review",Window=window,Metric=metric,Total=value })));
                }
                var date=window.StartInclusive.AddDays(4);
                RacSyntheticWorkRecordReview.Record[] work=window==january
                    ?[new("demo-w1","demo-project","demo-person-a","demo-skill","demo-skill","demo-tool",1,date),
                      new("demo-w2","demo-project","demo-person-b","demo-skill","demo-other","demo-tool",2,date)]
                    :[new("demo-w3","demo-project","demo-person-a","demo-skill",null,"demo-tool",2,date)];
                RacSyntheticLearningReportSource.Document[] docs=window==january
                    ?[new(date,new("demo-d1","demo-topic",1,"demo-a","demo-source-a",true)),
                      new(date,new("demo-d2","demo-topic",1,"demo-b","demo-source-b",false)),
                      new(date,new("demo-d3","demo-topic",2,"demo-c","demo-source-a",false))]
                    :[new(date,new("demo-d4","demo-topic",3,"demo-c","demo-source-a",true)),
                      new(date,new("demo-d5","demo-topic",3,"demo-c","demo-source-b",false))];
                primary.AddRange(RacSyntheticLearningReportSource.Build(request.Environment,request.Portfolio,window,work,docs));
                decimal[] declared=window==january?[2m,1m,1m,0m,2m,3m,1m,0m,1m,1m]:[1m,0m,0m,1m,1m,2m,0m,1m,0m,1m];
                for(var item=0;item<declared.Length;item++)
                {
                    var metric=RacSyntheticLearningReportSource.Metrics[item];var value=declared[item];
                    review.Add(new(request.Environment,request.Portfolio,window,metric,value,
                        Digest(new { Fixture="demo-learning-review",Window=window,Metric=metric,Total=value })));
                }
            }
            if(plan.Categories.Contains(Category.Risks))
            {
                RacSyntheticProposalReview.Proposal[] proposals=window==january
                    ?[new("demo-proposal-a",1000,1500,RacSyntheticProposalReview.RiskLabel.Low,"demo-protocol",.1m,
                          [new("demo-a-observation-1",10m),new("demo-a-observation-2",10.1m)]),
                      new("demo-proposal-b",2000,null,RacSyntheticProposalReview.RiskLabel.Medium,"demo-protocol",.1m,
                          [new("demo-b-observation-1",10m),new("demo-b-observation-2",11m)]),
                      new("demo-proposal-c",3000,4000,RacSyntheticProposalReview.RiskLabel.Unknown,"demo-protocol",.1m,
                          [new("demo-c-observation-1",10m)])]
                    :[new("demo-proposal-d",1000,null,RacSyntheticProposalReview.RiskLabel.High,"demo-protocol",.1m,
                          [new("demo-d-observation-1",5m),new("demo-d-observation-2",5.1m)]),
                      new("demo-proposal-e",2000,3000,RacSyntheticProposalReview.RiskLabel.Low,"demo-protocol",.1m,
                          [new("demo-e-observation-1",5m),new("demo-e-observation-2",5m)])];
                primary.AddRange(RacSyntheticProposalReportSource.Build(request.Environment,request.Portfolio,window,proposals));
                decimal[] declared=window==january?[3m,1m,1m,0m,1m,1m,1m,1m]:[2m,1m,0m,1m,0m,2m,0m,0m];
                for(var item=0;item<declared.Length;item++)
                {
                    var metric=RacSyntheticProposalReportSource.Metrics[item];var value=declared[item];
                    review.Add(new(request.Environment,request.Portfolio,window,metric,value,
                        Digest(new { Fixture="demo-proposal-review",Window=window,Metric=metric,Total=value })));
                }
            }
            if(plan.Categories.Contains(Category.Goals))
            {
                // Separate documentary demand and receipt rosters; no inference or assignment.
                RacSyntheticDepartmentDeliveryReportSource.Demand[] demands=window==january
                    ?[new("demo-department-a","demo-demand-jan-a",new(2027,12,20),2),
                      new("demo-department-b","demo-demand-jan-b",new(2028,1,1),0)]
                    :[new("demo-department-a","demo-demand-feb-a",new(2028,2,1),3),
                      new("demo-department-b","demo-demand-feb-b",new(2028,2,1),0)];
                RacSyntheticDepartmentDeliveryReportSource.Coverage[] coverage=window==january
                    ?[new("demo-department-a","demo-demand-jan-a",["demo-delivery-a1","demo-delivery-a2"]),
                      new("demo-department-b","demo-demand-jan-b",[])]
                    :[new("demo-department-a","demo-demand-feb-a",[]),
                      new("demo-department-b","demo-demand-feb-b",[])];
                RacSyntheticDepartmentDeliveryReportSource.Receipt[] receipts=window==january
                    ?[new("demo-department-a","demo-demand-jan-a","demo-delivery-a1",new(2028,1,1)),
                      new("demo-department-a","demo-demand-jan-a","demo-delivery-a2",new(2028,1,31))]
                    :[];
                primary.AddRange(RacSyntheticDepartmentDeliveryReportSource.Build(request.Environment,request.Portfolio,window,
                    demands,coverage,receipts));
                decimal[] declaredDemand=window==january?[2m,2m,2m,0m,2m]:[2m,3m,2m,0m,0m];
                for(var item=0;item<declaredDemand.Length;item++)
                {
                    var metric=RacSyntheticDepartmentDeliveryReportSource.Metrics[item];var value=declaredDemand[item];
                    review.Add(new(request.Environment,request.Portfolio,window,metric,value,
                        Digest(new { Fixture="demo-demand-review",Window=window,Metric=metric,Total=value })));
                }

                RacSyntheticDepartmentPlanReview.Declaration[] departments=window==january
                    ?[new("demo-a",10000,9000,5,4),new("demo-b",20000,25000,10,12)]
                    :[new("demo-a",10000,10000,5,5),new("demo-b",20000,18000,10,11)];
                primary.AddRange(RacSyntheticDepartmentReportSource.Build(request.Environment,request.Portfolio,window,departments));
                decimal[] declared=window==january?[15m,16m,300m,340m,40m,2m,2m,2m,1m,1m]:
                    [15m,16m,300m,280m,-20m,2m,2m,2m,2m,0m];
                for(var item=0;item<declared.Length;item++)
                {
                    var metric=RacSyntheticDepartmentReportSource.Metrics[item];var value=declared[item];
                    review.Add(new(request.Environment,request.Portfolio,window,metric,value,
                        Digest(new { Fixture="demo-department-review",Window=window,Metric=metric,Total=value })));
                }
            }
            for (var index=0;index<metrics.Length;index++)
            {
                var key=metrics[index];
                if(!plan.Categories.Contains(key.Category))continue;
                var contributions=records[index];
                var total=totals[index];
                primary.Add(new(request.Environment,request.Portfolio,window,key,contributions.Sum(),
                    Digest(new { Fixture="demo-contributions",Window=window,Metric=key,Contributions=contributions })));
                review.Add(new(request.Environment,request.Portfolio,window,key,total,
                    Digest(new { Fixture="demo-review-totals",Window=window,Metric=key,Total=total })));
            }
        }
    }

    private static string Digest<T>(T value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
