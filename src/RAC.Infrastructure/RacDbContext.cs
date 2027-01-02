using Microsoft.EntityFrameworkCore;
using RAC.Domain;

namespace RAC.Infrastructure;

public sealed class RacDbContext(DbContextOptions<RacDbContext> options) : DbContext(options)
{
    public DbSet<BrokerAccountMetadataRecord> BrokerAccountMetadata => Set<BrokerAccountMetadataRecord>();
    public DbSet<BrokerAccountMetadataEvent> BrokerAccountMetadataEvents => Set<BrokerAccountMetadataEvent>();
    public DbSet<Agent> Agents => Set<Agent>();
    public DbSet<Strategy> Strategies => Set<Strategy>();
    public DbSet<TradeOrder> Orders => Set<TradeOrder>();
    public DbSet<TradeExecution> Executions => Set<TradeExecution>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<Contribution> Contributions => Set<Contribution>();
    public DbSet<EquitySnapshot> EquitySnapshots => Set<EquitySnapshot>();
    public DbSet<RiskLock> RiskLocks => Set<RiskLock>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<SimulationCheckpoint> SimulationCheckpoints => Set<SimulationCheckpoint>();
    public DbSet<RacUser> Users => Set<RacUser>();
    public DbSet<RacUserSession> UserSessions => Set<RacUserSession>();
    public DbSet<MarketQuote> MarketQuotes => Set<MarketQuote>();
    public DbSet<MarketCandle> MarketCandles => Set<MarketCandle>();
    public DbSet<SpotPortfolioSnapshot> SpotPortfolioSnapshots => Set<SpotPortfolioSnapshot>();
    public DbSet<SpotPortfolioHolding> SpotPortfolioHoldings => Set<SpotPortfolioHolding>();
    public DbSet<SpotCashFlowNote> SpotCashFlowNotes => Set<SpotCashFlowNote>();
    public DbSet<SpotInvestmentPlan> SpotInvestmentPlans => Set<SpotInvestmentPlan>();
    public DbSet<SpotActivity> SpotActivities => Set<SpotActivity>();

    public DbSet<PaperAccount> PaperAccounts => Set<PaperAccount>();
    public DbSet<PaperPosition> PaperPositions => Set<PaperPosition>();
    public DbSet<PaperFill> PaperFills => Set<PaperFill>();
    public DbSet<PaperAgentCursor> PaperAgentCursors => Set<PaperAgentCursor>();

    public DbSet<PaperMonitorSample> PaperMonitorSamples => Set<PaperMonitorSample>();
    public DbSet<PaperDecisionAudit> PaperDecisionAudits => Set<PaperDecisionAudit>();
    public DbSet<PaperChainDecision> PaperChainDecisions => Set<PaperChainDecision>();
    public DbSet<PaperMonitorAlert> PaperMonitorAlerts => Set<PaperMonitorAlert>();

    public DbSet<TestnetOrderRecord> TestnetOrders => Set<TestnetOrderRecord>();
    public DbSet<TestnetExecutionState> TestnetExecutionStates => Set<TestnetExecutionState>();
    public DbSet<ProductionRiskPolicyRecord> ProductionRiskPolicies => Set<ProductionRiskPolicyRecord>();
    public DbSet<ProductionRiskPolicyAudit> ProductionRiskPolicyAudits => Set<ProductionRiskPolicyAudit>();

    public DbSet<ResearchSourceRecord> ResearchSources => Set<ResearchSourceRecord>();
    public DbSet<ResearchPublicationRecord> ResearchPublications => Set<ResearchPublicationRecord>();
    public DbSet<ResearchExecutionRecord> ResearchExecutionHistory => Set<ResearchExecutionRecord>();
    public DbSet<ResearchSourceReviewRecord> ResearchSourceReviews => Set<ResearchSourceReviewRecord>();

    public DbSet<ResearchKnowledgeRecord> ResearchKnowledge => Set<ResearchKnowledgeRecord>();
    public DbSet<ResearchLicenseRecord> ResearchLicenses => Set<ResearchLicenseRecord>();
    public DbSet<ResearchStrategyCatalogRecord> ResearchStrategyCatalogs => Set<ResearchStrategyCatalogRecord>();
    public DbSet<RacAgentMessageRecord> AgentMessages => Set<RacAgentMessageRecord>();
    public DbSet<RacAgentTaskRecord> AgentTasks => Set<RacAgentTaskRecord>();
    internal DbSet<RacTaskLifecycleEventRecord> TaskLifecycleEvents => Set<RacTaskLifecycleEventRecord>();
    public DbSet<DanielDiscoveryRecord> DanielDiscoveries => Set<DanielDiscoveryRecord>();
    public DbSet<RacAnaAdvisoryRecord> AnaAdvisories => Set<RacAnaAdvisoryRecord>();
    public DbSet<ResearchQuantitativeExecutionRecord> ResearchQuantitativeExecutions => Set<ResearchQuantitativeExecutionRecord>();
    public DbSet<ResearchExecutionManifestRecord> ResearchExecutionManifests => Set<ResearchExecutionManifestRecord>();
    public DbSet<IndependentResearchFreezeRecord> IndependentResearchFreezes => Set<IndependentResearchFreezeRecord>();
    public DbSet<IndependentResearchEvidenceRecord> IndependentResearchEvidence => Set<IndependentResearchEvidenceRecord>();
    public DbSet<RacCollectiveMemoryReviewRecord> CollectiveMemoryReviews => Set<RacCollectiveMemoryReviewRecord>();
    public DbSet<RacImprovementDecisionRecord> ImprovementDecisions => Set<RacImprovementDecisionRecord>();
    public DbSet<RacImprovementTransitionRequestRecord> ImprovementTransitionRequests => Set<RacImprovementTransitionRequestRecord>();
    public DbSet<RacImprovementTransitionAttestationRecord> ImprovementTransitionAttestations => Set<RacImprovementTransitionAttestationRecord>();
    public DbSet<RacImprovementEvidenceIntegrityRecord> ImprovementEvidenceIntegrity => Set<RacImprovementEvidenceIntegrityRecord>();
    public DbSet<RacHumanScientificDecisionRecord> HumanScientificDecisions => Set<RacHumanScientificDecisionRecord>();
    public DbSet<RacIndependentReviewerDeclarationRecord> IndependentReviewerDeclarations => Set<RacIndependentReviewerDeclarationRecord>();
    public DbSet<RacScientificAssessmentRecord> ScientificAssessments => Set<RacScientificAssessmentRecord>();
    public DbSet<RacCollectiveMemoryRecord> CollectiveMemory => Set<RacCollectiveMemoryRecord>();
    public DbSet<RacOrganizationHumanApprovalRecord> OrganizationHumanApprovals => Set<RacOrganizationHumanApprovalRecord>();
    public DbSet<RacOrganizationTrainingAssessmentRecord> OrganizationTrainingAssessments => Set<RacOrganizationTrainingAssessmentRecord>();
    public DbSet<RacOrganizationMember> OrganizationMembers => Set<RacOrganizationMember>();
    public DbSet<RacOrganizationDepartment> OrganizationDepartments => Set<RacOrganizationDepartment>();
    internal DbSet<RacBrainDepartmentGraphReceiptRecord> BrainDepartmentGraphReceipts => Set<RacBrainDepartmentGraphReceiptRecord>();
    internal DbSet<RacBrainLessonReferenceNominationRecord> BrainLessonReferenceNominations => Set<RacBrainLessonReferenceNominationRecord>();
    public DbSet<RacOrganizationDepartmentAssignment> OrganizationDepartmentAssignments => Set<RacOrganizationDepartmentAssignment>();
    public DbSet<RacOrganizationDepartmentEvent> OrganizationDepartmentEvents => Set<RacOrganizationDepartmentEvent>();
    public DbSet<RacOrganizationComputeReservation> OrganizationComputeReservations => Set<RacOrganizationComputeReservation>();
    public DbSet<RacOrganizationEvaluationPolicyChange> OrganizationEvaluationPolicyChanges => Set<RacOrganizationEvaluationPolicyChange>();
    public DbSet<RacOrganizationEvaluationPolicy> OrganizationEvaluationPolicies => Set<RacOrganizationEvaluationPolicy>();
    public DbSet<RacOrganizationDemandEvaluation> OrganizationDemandEvaluations => Set<RacOrganizationDemandEvaluation>();
    public DbSet<RacOrganizationDemandEvaluationEvidence> OrganizationDemandEvaluationEvidence => Set<RacOrganizationDemandEvaluationEvidence>();
    public DbSet<RacOrganizationLeadershipDemandEvidence> OrganizationLeadershipDemandEvidence => Set<RacOrganizationLeadershipDemandEvidence>();
    public DbSet<RacOrganizationLeadershipProposalEvidence> OrganizationLeadershipProposalEvidence => Set<RacOrganizationLeadershipProposalEvidence>();
    public DbSet<RacOrganizationComputeBudgetChange> OrganizationComputeBudgetChanges => Set<RacOrganizationComputeBudgetChange>();
    public DbSet<RacOrganizationComputeBudget> OrganizationComputeBudgets => Set<RacOrganizationComputeBudget>();
    public DbSet<RacOrganizationLifecycle> OrganizationLifecycle => Set<RacOrganizationLifecycle>();
    public DbSet<RacAgentCredential> AgentCredentials => Set<RacAgentCredential>();
    private void GuardResearchFreezes()
    {
        if(ChangeTracker.Entries<IndependentResearchFreezeRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Frozen research configurations cannot be modified or deleted.");
    }
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardResearchFreezes();
        if(ChangeTracker.Entries<RacTaskLifecycleEventRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Task lifecycle history is append-only.");
        if(ChangeTracker.Entries<BrokerAccountMetadataEvent>().Any(x=>x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Broker metadata audit is database-generated and append-only.");
        if(ChangeTracker.Entries<BrokerAccountMetadataRecord>().Any(x=>x.State==EntityState.Deleted))
            throw new InvalidOperationException("Broker metadata history cannot be deleted.");
        if(ChangeTracker.Entries<RacOrganizationTrainingAssessmentRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Training assessment declarations are append-only.");
        if(ChangeTracker.Entries<RacOrganizationDepartmentEvent>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Department history is append-only.");
        if(ChangeTracker.Entries<RacOrganizationLeadershipDemandEvidence>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Leadership demand evidence is append-only.");
        if(ChangeTracker.Entries<RacOrganizationLeadershipProposalEvidence>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Leadership proposal evidence is append-only.");
        if(ChangeTracker.Entries<RacOrganizationHumanApprovalRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Organization human approval declarations are append-only.");
        if(ChangeTracker.Entries<RacImprovementDecisionRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Improvement decisions are append-only.");
        if(ChangeTracker.Entries<RacImprovementTransitionRequestRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Improvement transition requests are append-only.");
        if(ChangeTracker.Entries<RacImprovementTransitionAttestationRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Improvement attestations are append-only.");
        if(ChangeTracker.Entries<RacImprovementEvidenceIntegrityRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Improvement integrity receipts are append-only.");
        if(ChangeTracker.Entries<IndependentResearchEvidenceRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Independent evidence is append-only.");
        if(ChangeTracker.Entries<RacHumanScientificDecisionRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Human scientific decisions are append-only.");
        if(ChangeTracker.Entries<RacBrainLessonReferenceNominationRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Brain lesson reference nominations are append-only.");
        if(ChangeTracker.Entries<RacIndependentReviewerDeclarationRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Independent reviewer declarations are append-only.");
        if(ChangeTracker.Entries<RacScientificAssessmentRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Scientific assessment audit is append-only.");
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,CancellationToken cancellationToken=default)
    {
        GuardResearchFreezes();
        if(ChangeTracker.Entries<RacTaskLifecycleEventRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Task lifecycle history is append-only.");
        if(ChangeTracker.Entries<BrokerAccountMetadataEvent>().Any(x=>x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Broker metadata audit is database-generated and append-only.");
        if(ChangeTracker.Entries<BrokerAccountMetadataRecord>().Any(x=>x.State==EntityState.Deleted))
            throw new InvalidOperationException("Broker metadata history cannot be deleted.");
        if(ChangeTracker.Entries<RacOrganizationTrainingAssessmentRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Training assessment declarations are append-only.");
        if(ChangeTracker.Entries<RacOrganizationDepartmentEvent>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Department history is append-only.");
        if(ChangeTracker.Entries<RacOrganizationLeadershipDemandEvidence>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Leadership demand evidence is append-only.");
        if(ChangeTracker.Entries<RacOrganizationLeadershipProposalEvidence>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Leadership proposal evidence is append-only.");
        if(ChangeTracker.Entries<RacOrganizationHumanApprovalRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Organization human approval declarations are append-only.");
        if(ChangeTracker.Entries<RacImprovementDecisionRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Improvement decisions are append-only.");
        if(ChangeTracker.Entries<RacImprovementTransitionRequestRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Improvement transition requests are append-only.");
        if(ChangeTracker.Entries<RacImprovementTransitionAttestationRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Improvement attestations are append-only.");
        if(ChangeTracker.Entries<RacImprovementEvidenceIntegrityRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Improvement integrity receipts are append-only.");
        if(ChangeTracker.Entries<IndependentResearchEvidenceRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Independent evidence is append-only.");
        if(ChangeTracker.Entries<RacHumanScientificDecisionRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Human scientific decisions are append-only.");
        if(ChangeTracker.Entries<RacBrainLessonReferenceNominationRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Brain lesson reference nominations are append-only.");
        if(ChangeTracker.Entries<RacIndependentReviewerDeclarationRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Independent reviewer declarations are append-only.");
        if(ChangeTracker.Entries<RacScientificAssessmentRecord>().Any(x=>x.State is EntityState.Modified or EntityState.Deleted)) throw new InvalidOperationException("Scientific assessment audit is append-only.");
        return base.SaveChangesAsync(acceptAllChangesOnSuccess,cancellationToken);
    }
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema("rac");
        BrokerAccountMetadataModel.Configure(model);
        RacAgentEventOutboxCheckpointModel.Configure(model);
        RacTaskLifecycleEventModel.Configure(model);
        RacLocalChecklistJobModel.Configure(model);
        RacLocalModelDraftModel.Configure(model);
        RacKnowledgeAclModel.Configure(model);
        RacInstrumentArchiveModel.Configure(model);
        model.Entity<RacImprovementEvidenceIntegrityRecord>(e =>
        {
            e.ToTable("ImprovementEvidenceIntegrity", t =>
            {
                t.HasTrigger("TR_ImprovementEvidenceIntegrity_AppendOnly");
                t.HasCheckConstraint("CK_ImprovementEvidenceIntegrity_Result", "[Result] = 'HASH_MATCH_ONLY'");
                t.HasCheckConstraint("CK_ImprovementEvidenceIntegrity_Role", "[CheckerRole] IN ('Administrator','RiskReviewer')");
                t.HasCheckConstraint("CK_ImprovementEvidenceIntegrity_Size", "[ByteCount] BETWEEN 1 AND 1048576");
            });
            e.HasKey(x => x.Id);
            e.HasOne<RacImprovementTransitionAttestationRecord>()
                .WithMany().HasForeignKey(x => x.AttestationId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ProposalId).HasMaxLength(10).IsRequired();
            e.Property(x => x.ProposalDigest).HasColumnType("char(64)").IsRequired();
            e.Property(x => x.CheckerRole).HasMaxLength(32).IsRequired();
            e.Property(x => x.DeclaredSha256).HasColumnType("char(64)").IsRequired();
            e.Property(x => x.CalculatedSha256).HasColumnType("char(64)").IsRequired();
            e.Property(x => x.Result).HasMaxLength(24).IsRequired();
            e.HasIndex(x => x.AttestationId).IsUnique();
            e.HasIndex(x => new { x.ProposalId, x.CheckedUtc });
        });
        model.Entity<RacImprovementTransitionAttestationRecord>(e =>
        {
            e.ToTable("ImprovementTransitionAttestations", t =>
            {
                t.HasTrigger("TR_ImprovementTransitionAttestations_AppendOnly");
                t.HasCheckConstraint("CK_ImprovementTransitionAttestations_Kind", "[Kind] IN ('OWNER_EVIDENCE','INDEPENDENT_EVIDENCE')");
                t.HasCheckConstraint("CK_ImprovementTransitionAttestations_Role", "[ActorRole] IN ('Administrator','RiskReviewer')");
                t.HasCheckConstraint("CK_ImprovementTransitionAttestations_Status", "[VerificationStatus] = 'DECLARED_UNVERIFIED'");
                t.HasCheckConstraint("CK_ImprovementTransitionAttestations_Justification", "LEN([Justification]) BETWEEN 20 AND 2000");
            });
            e.HasKey(x => x.Id);
            e.HasOne<RacImprovementTransitionRequestRecord>()
                .WithMany().HasForeignKey(x => x.TransitionRequestId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ProposalId).HasMaxLength(10).IsRequired();
            e.Property(x => x.ProposalDigest).HasColumnType("char(64)").IsRequired();
            e.Property(x => x.Kind).HasMaxLength(32).IsRequired();
            e.Property(x => x.ActorRole).HasMaxLength(32).IsRequired();
            e.Property(x => x.EvidenceReference).HasMaxLength(240).IsRequired();
            e.Property(x => x.EvidenceSha256).HasColumnType("char(64)").IsRequired();
            e.Property(x => x.Justification).HasMaxLength(2000).IsRequired();
            e.Property(x => x.VerificationStatus).HasMaxLength(32).IsRequired();
            e.HasIndex(x => new { x.TransitionRequestId, x.Kind, x.ActorId }).IsUnique();
            e.HasIndex(x => new { x.ProposalId, x.RecordedUtc });
        });
        model.Entity<RacImprovementTransitionRequestRecord>(e =>
        {
            e.ToTable("ImprovementTransitionRequests", t =>
            {
                t.HasTrigger("TR_ImprovementTransitionRequests_AppendOnly");
                t.HasCheckConstraint("CK_ImprovementTransitionRequests_Role", "[RequesterRole] IN ('Administrator','RiskReviewer')");
                t.HasCheckConstraint("CK_ImprovementTransitionRequests_Justification", "LEN([Justification]) BETWEEN 20 AND 2000");
                t.HasCheckConstraint("CK_ImprovementTransitionRequests_Status", "[FromStatus] IN ('PROPOSTA','TRIAGEM','APROVADA','PLANEJADA','EM_EXECUCAO','HOMOLOGADA','REJEITADA','ADIADA','APOSENTADA') AND [ToStatus] IN ('PROPOSTA','TRIAGEM','APROVADA','PLANEJADA','EM_EXECUCAO','HOMOLOGADA','REJEITADA','ADIADA','APOSENTADA') AND [FromStatus] <> [ToStatus]");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.ProposalId).HasMaxLength(10).IsRequired();
            e.Property(x => x.ProposalDigest).HasColumnType("char(64)").IsRequired();
            e.Property(x => x.FromStatus).HasMaxLength(20).IsRequired();
            e.Property(x => x.ToStatus).HasMaxLength(20).IsRequired();
            e.Property(x => x.RequesterRole).HasMaxLength(32).IsRequired();
            e.Property(x => x.Justification).HasMaxLength(2000).IsRequired();
            e.HasIndex(x => new { x.ProposalId, x.ProposalDigest, x.ToStatus, x.RequesterId }).IsUnique();
            e.HasIndex(x => new { x.ProposalId, x.RequestedUtc });
        });
        model.Entity<RacImprovementDecisionRecord>(e =>
        {
            e.ToTable("ImprovementDecisions", t =>
            {
                t.HasTrigger("TR_ImprovementDecisions_AppendOnly");
                t.HasCheckConstraint("CK_ImprovementDecisions_Decision", "[Decision] IN ('APROVAR','REJEITAR')");
                t.HasCheckConstraint("CK_ImprovementDecisions_Role", "[ReviewerRole] IN ('Administrator','RiskReviewer')");
                t.HasCheckConstraint("CK_ImprovementDecisions_Justification", "LEN([Justification]) BETWEEN 20 AND 2000");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.ProposalId).HasMaxLength(10).IsRequired();
            e.Property(x => x.ProposalDigest).HasColumnType("char(64)").IsRequired();
            e.Property(x => x.ReviewerRole).HasMaxLength(32).IsRequired();
            e.Property(x => x.Decision).HasMaxLength(16).IsRequired();
            e.Property(x => x.Justification).HasMaxLength(2000).IsRequired();
            e.HasIndex(x => new { x.ProposalId, x.ProposalDigest, x.ReviewerId }).IsUnique();
            e.HasIndex(x => new { x.ProposalId, x.RecordedUtc });
        });
        model.Entity<RacCollectiveMemoryReviewRecord>(e=>{
            e.ToTable("CollectiveMemoryReviews",t=>{t.HasTrigger("TR_CollectiveMemoryReviews_AppendOnly"); t.HasCheckConstraint("CK_CollectiveMemoryReviews_Reviewer","[ReviewerId] IN ('ana','rebeca','carlos')");});
            e.HasKey(x=>new {x.MemoryId,x.ReviewerId});
            e.Property(x=>x.ReviewerId).HasMaxLength(80);
            e.Property(x=>x.EvidenceId).HasMaxLength(128).IsRequired();
            e.HasOne<RacCollectiveMemoryRecord>().WithMany().HasForeignKey(x=>x.MemoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RacOrganizationMember>().WithMany().HasForeignKey(x=>x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RacHumanScientificDecisionRecord>(e=>{
            e.ToTable("HumanScientificDecisions",t=>{t.HasTrigger("TR_HumanScientificDecisions_AppendOnly");t.HasCheckConstraint("CK_HumanScientificDecisions_Decision","[Decision] IN ('ACCEPT_FOR_FURTHER_REVIEW','REJECT')");});
            e.HasKey(x=>x.Id);
            e.Property(x=>x.EvidenceId).HasMaxLength(128).IsRequired();
            e.Property(x=>x.PacketDigest).HasColumnType("char(64)").IsRequired();
            e.Property(x=>x.HumanReviewerId).HasMaxLength(128).IsRequired();
            e.Property(x=>x.Decision).HasMaxLength(32).IsRequired();
            e.Property(x=>x.Justification).HasMaxLength(4000).IsRequired();
            e.HasIndex(x=>new {x.MemoryId,x.RecordedUtc});
            e.HasIndex(x=>new {x.MemoryId,x.PacketDigest,x.HumanReviewerId}).IsUnique();
            e.HasOne<RacCollectiveMemoryRecord>().WithMany().HasForeignKey(x=>x.MemoryId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RacIndependentReviewerDeclarationRecord>(e=>{
            e.ToTable("IndependentReviewerDeclarations",t=>{t.HasTrigger("TR_IndependentReviewerDeclarations_AppendOnly");t.HasCheckConstraint("CK_IndependentReviewerDeclarations_Status","[ScreeningStatus] IN ('DECLARED_UNVERIFIED','SCREENING_BLOCKED')");});
            e.HasKey(x=>x.Id);
            e.Property(x=>x.SubmittedBy).HasMaxLength(80).IsRequired();
            e.Property(x=>x.EvidenceId).HasMaxLength(128).IsRequired();
            e.Property(x=>x.SourceSha256).HasColumnType("char(64)").IsRequired();
            e.Property(x=>x.ScreeningStatus).HasMaxLength(32).IsRequired();
            e.Property(x=>x.DeclarationJson).HasMaxLength(8000).IsRequired();
            e.Property(x=>x.ReasonsJson).HasMaxLength(1000).IsRequired();
            e.HasIndex(x=>new {x.MemoryId,x.RecordedUtc});
            e.HasOne<RacCollectiveMemoryRecord>().WithMany().HasForeignKey(x=>x.MemoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RacOrganizationMember>().WithMany().HasForeignKey(x=>x.SubmittedBy).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RacScientificAssessmentRecord>(e=>{
            e.ToTable("ScientificAssessments",t=>{t.HasTrigger("TR_ScientificAssessments_AppendOnly"); t.HasCheckConstraint("CK_ScientificAssessments_Status","[AssessmentStatus] IN ('INCOMPLETE','DOCUMENTED_UNVERIFIED')");});
            e.HasKey(x=>x.Id);
            e.Property(x=>x.ReviewerId).HasMaxLength(80).IsRequired();
            e.Property(x=>x.EvidenceId).HasMaxLength(128).IsRequired();
            e.Property(x=>x.SourceSha256).HasColumnType("char(64)").IsRequired();
            e.Property(x=>x.AssessmentStatus).HasMaxLength(32).IsRequired();
            e.Property(x=>x.AssessmentJson).IsRequired();
            e.HasIndex(x=>new {x.MemoryId,x.RecordedUtc});
            e.HasIndex(x=>new {x.ReviewerId,x.RecordedUtc});
            e.HasOne<RacCollectiveMemoryRecord>().WithMany().HasForeignKey(x=>x.MemoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RacOrganizationMember>().WithMany().HasForeignKey(x=>x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
        });        model.Entity<RacCollectiveMemoryRecord>(e=>{
            e.ToTable("CollectiveMemory",t=>t.HasCheckConstraint("CK_CollectiveMemory_Source","([KnowledgeId] IS NOT NULL AND [ExecutionId] IS NULL) OR ([KnowledgeId] IS NULL AND [ExecutionId] IS NOT NULL)"));
            e.HasKey(x=>x.Id);
            e.Property(x=>x.RegisteredBy).HasMaxLength(80).IsRequired();
            e.Property(x=>x.ExecutionId).HasMaxLength(64);
            e.HasOne<RacOrganizationMember>().WithMany().HasForeignKey(x=>x.RegisteredBy).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ResearchKnowledgeRecord>().WithMany().HasForeignKey(x=>x.KnowledgeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ResearchQuantitativeExecutionRecord>().WithMany().HasForeignKey(x=>x.ExecutionId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x=>x.KnowledgeId).IsUnique().HasFilter("[KnowledgeId] IS NOT NULL");
            e.HasIndex(x=>x.ExecutionId).IsUnique().HasFilter("[ExecutionId] IS NOT NULL");
        });
        model.Entity<RacOrganizationHumanApprovalRecord>(e=>{
            e.ToTable("OrganizationHumanApprovals",t=>{
                t.HasTrigger("TR_OrganizationHumanApprovals_AppendOnly");
                t.HasCheckConstraint("CK_OrganizationHumanApprovals_Role","[DeclaredRole] IN ('OWNER','RESEARCH','RISK')");
                t.HasCheckConstraint("CK_OrganizationHumanApprovals_Status","[VerificationStatus] = 'DECLARED_UNVERIFIED'");
                t.HasCheckConstraint("CK_OrganizationHumanApprovals_Proposal","[ProposalId] LIKE 'virtual-%'");
                t.HasCheckConstraint("CK_OrganizationHumanApprovals_Evidence","LEN(LTRIM(RTRIM([EvidenceReference]))) > 0");
            });
            e.HasKey(x=>x.Id);
            e.Property(x=>x.ProposalId).HasMaxLength(80).IsRequired();
            e.Property(x=>x.ProposalSha256).HasColumnType("char(64)").IsRequired();
            e.Property(x=>x.DeclaredRole).HasMaxLength(16).IsRequired();
            e.Property(x=>x.EvidenceReference).HasMaxLength(128).IsRequired();
            e.Property(x=>x.VerificationStatus).HasMaxLength(32).IsRequired();
            e.HasIndex(x=>new {x.ProposalId,x.DeclaredRole,x.SubmittedById}).IsUnique();
            e.HasIndex(x=>new {x.ProposalId,x.RecordedUtc});
            e.HasOne<RacUser>().WithMany().HasForeignKey(x=>x.SubmittedById).OnDelete(DeleteBehavior.Restrict);
        });        model.Entity<RacOrganizationEvaluationPolicyChange>(e=>{
            e.ToTable("OrganizationEvaluationPolicyChanges",t=>{
                t.HasTrigger("TR_OrganizationEvaluationPolicyChanges_AppendOnly");
                t.HasCheckConstraint("CK_OrganizationEvaluationPolicyChanges_Valid","[IntervalSeconds] BETWEEN 60 AND 2592000 AND [RequiredGaps] BETWEEN 2 AND 1000");
            });
            e.HasKey(x=>x.Id);
        });
        model.Entity<RacOrganizationEvaluationPolicy>(e=>{
            e.ToTable("OrganizationEvaluationPolicies",t=>{
                t.HasCheckConstraint("CK_OrganizationEvaluationPolicies_Valid","[Id] = 1 AND [IntervalSeconds] BETWEEN 60 AND 2592000 AND [RequiredGaps] BETWEEN 2 AND 1000");
            });
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Id).ValueGeneratedNever();
        });
        model.Entity<RacOrganizationDemandEvaluation>(e=>{
            e.ToTable("OrganizationDemandEvaluations");
            e.HasKey(x=>x.Id);
            e.HasIndex(x=>x.RecordedUtc).IsUnique();
        });
        model.Entity<RacOrganizationDemandEvaluationEvidence>(e=>{
            e.ToTable("OrganizationDemandEvaluationEvidence",t=>{
                t.HasTrigger("TR_OrganizationDemandEvaluationEvidence_AppendOnly");
                t.HasCheckConstraint("CK_OrganizationDemandEvaluationEvidence_Valid",
                    "[EvaluationId] <> '00000000-0000-0000-0000-000000000000' AND [CapacityPerSpecialist] > 0 AND [PolicyRecordedUtc] <= [RecordedUtc] AND DATALENGTH([GapsJson]) BETWEEN 4 AND 131072 AND DATALENGTH([EvidenceSha256]) = 64 AND [EvidenceSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'");
            });
            e.HasKey(x=>x.EvaluationId);
            e.Property(x=>x.EvaluationId).ValueGeneratedNever();
            e.Property(x=>x.GapsJson).HasColumnType("nvarchar(max)").IsRequired();
            e.Property(x=>x.EvidenceSha256).HasMaxLength(64).IsUnicode(false).IsRequired();
            e.HasOne<RacOrganizationDemandEvaluation>().WithMany().HasForeignKey(x=>x.EvaluationId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RacOrganizationComputeBudgetChange>(e=>{
            e.ToTable("OrganizationComputeBudgetChanges",t=>{
                t.HasTrigger("TR_OrganizationComputeBudgetChanges_AppendOnly");
                t.HasCheckConstraint("CK_OrganizationComputeBudgetChanges_Units","[ApprovedUnits] >= 0 AND ([PreviousUnits] IS NULL OR [PreviousUnits] >= 0)");
            });
            e.HasKey(x=>x.Id);
        });
        model.Entity<RacOrganizationComputeBudget>(e=>{
            e.ToTable("OrganizationComputeBudgets",t=>{
                t.HasCheckConstraint("CK_OrganizationComputeBudgets_Id","[Id] = 1");
                t.HasCheckConstraint("CK_OrganizationComputeBudgets_Units","[ApprovedUnits] >= 0");
            });
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Id).ValueGeneratedNever();
        });
        model.Entity<RacOrganizationComputeReservation>(e=>{
            e.ToTable("OrganizationComputeReservations",t=>t.HasCheckConstraint("CK_OrganizationComputeReservations_Units","[Units] > 0"));
            e.HasKey(x=>x.MemberId);
            e.Property(x=>x.MemberId).HasMaxLength(80);
            e.HasOne<RacOrganizationMember>().WithMany().HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RacOrganizationLeadershipDemandEvidence>(e=>{
            e.ToTable("OrganizationLeadershipDemandEvidence",t=>t.HasTrigger("TR_OrganizationLeadershipDemandEvidence_AppendOnly"));
            e.HasKey(x=>x.EvidenceSha256);
            e.Property(x=>x.EvidenceSha256).HasMaxLength(64).IsUnicode(false);
            e.Property(x=>x.EvidenceJson).IsRequired();
            e.HasIndex(x=>x.RecordedUtc);
        });
        model.Entity<RacOrganizationLeadershipProposalEvidence>(e=>{
            e.ToTable("OrganizationLeadershipProposalEvidence",t=>{
                t.HasTrigger("TR_OrganizationLeadershipProposalEvidence_AppendOnly");
                t.HasCheckConstraint("CK_OrganizationLeadershipProposalEvidence_State","[State] COLLATE Latin1_General_100_BIN2 = 'PENDING_HOMOLOGATION' AND DATALENGTH([State]) = 20");
                t.HasCheckConstraint("CK_OrganizationLeadershipProposalEvidence_Hash","DATALENGTH([ProposalSha256]) = 64 AND [ProposalSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%' AND DATALENGTH([DemandEvidenceSha256]) = 64 AND [DemandEvidenceSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'");
                t.HasCheckConstraint("CK_OrganizationLeadershipProposalEvidence_Json","ISJSON([EvidenceJson]) = 1");
            });
            e.HasKey(x=>x.ProposalSha256);
            e.Property(x=>x.ProposalSha256).HasMaxLength(64).IsUnicode(false);
            e.Property(x=>x.DemandEvidenceSha256).HasMaxLength(64).IsUnicode(false).IsRequired();
            e.Property(x=>x.ProposedMemberId).HasMaxLength(80).IsRequired();
            e.Property(x=>x.State).HasMaxLength(32).IsUnicode(false).IsRequired();
            e.Property(x=>x.EvidenceJson).IsRequired();
            e.HasOne<RacOrganizationLeadershipDemandEvidence>().WithMany()
                .HasForeignKey(x=>x.DemandEvidenceSha256).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x=>new{x.ProposedMemberId,x.RecordedUtc});
        });
        model.Entity<RacBrainLessonReferenceNominationRecord>(e=>{
            e.ToTable("BrainLessonReferenceNominations",t=>{
                t.HasTrigger("TR_BrainLessonReferenceNominations_AppendOnly");
                t.HasCheckConstraint("CK_BrainLessonReferenceNominations_Packet","DATALENGTH([PacketDigest]) = 64 AND [PacketDigest] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'");
                t.HasCheckConstraint("CK_BrainLessonReferenceNominations_Metadata","DATALENGTH([SourceMetadataSha256]) = 64 AND [SourceMetadataSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'");
                t.HasCheckConstraint("CK_BrainLessonReferenceNominations_UTC","DATEPART(TZOFFSET, [NominatedUtc]) = 0");
            });
            e.HasKey(x=>x.DecisionId);
            e.HasIndex(x=>x.MemoryId).IsUnique();
            e.Property(x=>x.PacketDigest).HasMaxLength(64).IsUnicode(false).IsRequired();
            e.Property(x=>x.SourceMetadataSha256).HasMaxLength(64).IsUnicode(false).IsRequired();
            e.HasOne<RacHumanScientificDecisionRecord>().WithMany().HasForeignKey(x=>x.DecisionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RacCollectiveMemoryRecord>().WithMany().HasForeignKey(x=>x.MemoryId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RacBrainDepartmentGraphReceiptRecord>(e=>{
            e.ToTable("BrainDepartmentGraphReceipts",t=>{
                t.HasCheckConstraint("CK_BrainDepartmentGraphReceipts_Digest","DATALENGTH([OriginSha256]) = 64 AND [OriginSha256] COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9A-F]%'");
                t.HasCheckConstraint("CK_BrainDepartmentGraphReceipts_Count","[MemberCount] BETWEEN 0 AND 500");
                t.HasCheckConstraint("CK_BrainDepartmentGraphReceipts_UTC","DATEPART(TZOFFSET, [ObservedUtc]) = 0");
            });
            e.HasKey(x=>x.DepartmentId);
            e.Property(x=>x.DepartmentId).HasMaxLength(80);
            e.Property(x=>x.OriginSha256).HasMaxLength(64).IsUnicode(false).IsRequired();
            e.HasOne<RacOrganizationDepartment>().WithMany().HasForeignKey(x=>x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RacOrganizationDepartment>(e=>{
            e.ToTable("OrganizationDepartments");
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Id).HasMaxLength(80);
            e.Property(x=>x.Name).HasMaxLength(100).IsRequired();
            e.Property(x=>x.RolesJson).IsRequired();
        });
        model.Entity<RacOrganizationDepartmentAssignment>(e=>{
            e.ToTable("OrganizationDepartmentAssignments");
            e.HasKey(x=>x.MemberId);
            e.Property(x=>x.MemberId).HasMaxLength(80);
            e.Property(x=>x.DepartmentId).HasMaxLength(80).IsRequired();
            e.HasOne<RacOrganizationMember>().WithMany().HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RacOrganizationDepartment>().WithMany().HasForeignKey(x=>x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RacOrganizationDepartmentEvent>(e=>{
            e.ToTable("OrganizationDepartmentEvents",t=>t.HasTrigger("TR_OrganizationDepartmentEvents_AppendOnly"));
            e.HasKey(x=>x.Id);
            e.Property(x=>x.DepartmentId).HasMaxLength(80).IsRequired();
            e.Property(x=>x.Kind).HasMaxLength(32).IsRequired();
            e.Property(x=>x.EvidenceJson).IsRequired();
            e.HasOne<RacOrganizationDepartment>().WithMany().HasForeignKey(x=>x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x=>new{x.DepartmentId,x.RecordedUtc});
        });
        model.Entity<RacOrganizationTrainingAssessmentRecord>(e=>{
            e.ToTable("OrganizationTrainingAssessments",t=>{
                t.HasTrigger("TR_OrganizationTrainingAssessments_AppendOnly");
                t.HasCheckConstraint("CK_OrganizationTrainingAssessments_Verification","[VerificationStatus] = 'DECLARED_UNVERIFIED'");
            });
            e.HasKey(x=>x.AssessmentSha256);
            e.Property(x=>x.AssessmentSha256).HasMaxLength(64).IsUnicode(false);
            e.Property(x=>x.MemberId).HasMaxLength(80).IsRequired();
            e.Property(x=>x.PlanId).HasMaxLength(64).IsUnicode(false).IsRequired();
            e.Property(x=>x.AssessmentStatus).HasMaxLength(40).IsRequired();
            e.Property(x=>x.VerificationStatus).HasMaxLength(32).IsRequired();
            e.Property(x=>x.EvidenceJson).IsRequired();
            e.HasOne<RacOrganizationMember>().WithMany().HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RacUser>().WithMany().HasForeignKey(x=>x.SubmittedById).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x=>new{x.MemberId,x.RecordedUtc});
        });
        model.Entity<RacOrganizationMember>(e=>{
            e.ToTable("OrganizationMembers");
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Id).HasMaxLength(80);
            e.Property(x=>x.Name).HasMaxLength(100).IsRequired();
            e.Property(x=>x.Role).HasMaxLength(80).IsRequired();
            e.Property(x=>x.Asset).HasMaxLength(20);
            e.Property(x=>x.ReportsTo).HasMaxLength(80);
            e.Property(x=>x.State).HasMaxLength(32).IsRequired();
            e.Property(x=>x.Version).IsRowVersion();
            e.HasOne<RacOrganizationMember>().WithMany().HasForeignKey(x=>x.ReportsTo).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RacAgentCredential>(e=>{
            e.ToTable("AgentCredentials");
            e.HasKey(x=>x.Id);
            e.Property(x=>x.AgentId).HasMaxLength(80).IsRequired();
            e.Property(x=>x.SecretHash).HasColumnType("binary(32)").IsRequired();
            e.HasOne<RacOrganizationMember>().WithMany().HasForeignKey(x=>x.AgentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x=>x.AgentId).IsUnique().HasFilter("[RevokedUtc] IS NULL");
            e.HasIndex(x=>x.ExpiresUtc);
        });
        model.Entity<RacOrganizationLifecycle>(e=>{
            e.ToTable("OrganizationLifecycle",t=>t.HasTrigger("TR_OrganizationLifecycle_AppendOnly"));
            e.HasKey(x=>x.Id);
            e.Property(x=>x.MemberId).HasMaxLength(80).IsRequired();
            e.Property(x=>x.State).HasMaxLength(32).IsRequired();
            e.Property(x=>x.Reason).HasMaxLength(200).IsRequired();
            e.HasOne<RacOrganizationMember>().WithMany().HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<IndependentResearchEvidenceRecord>(e=>{
            e.ToTable("IndependentResearchEvidence",t=>t.HasTrigger("TR_IndependentResearchEvidence_AppendOnly"));
            e.HasKey(x=>x.ExecutionId);
            e.Property(x=>x.ExecutionId).HasMaxLength(64);
            e.Property(x=>x.FreezeId).HasMaxLength(64).IsRequired();
            e.Property(x=>x.SourceSha256).HasMaxLength(64).IsRequired();
            e.Property(x=>x.Digest).HasMaxLength(64).IsRequired();
            e.Property(x=>x.EvidenceJson).IsRequired();
            e.HasIndex(x=>new {x.FreezeId,x.Month}).IsUnique();
            e.HasOne<IndependentResearchFreezeRecord>().WithMany().HasForeignKey(x=>x.FreezeId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<IndependentResearchFreezeRecord>(e=>{
            e.ToTable("IndependentResearchFreezes",t=>t.HasTrigger("TR_IndependentResearchFreezes_AppendOnly"));
            e.HasKey(x=>x.FreezeId);
            e.Property(x=>x.FreezeId).HasMaxLength(64);
            e.Property(x=>x.ConfigurationId).HasMaxLength(64).IsRequired();
            e.Property(x=>x.ManifestId).HasMaxLength(64).IsRequired();
            e.Property(x=>x.EngineVersion).HasMaxLength(64).IsRequired();
            e.Property(x=>x.Symbol).HasMaxLength(40).IsRequired();
            e.Property(x=>x.ParametersJson).IsRequired();
            e.Property(x=>x.WindowVersion).HasMaxLength(2).IsRequired().HasDefaultValue("V1");
            e.HasIndex(x=>new {x.ConfigurationId,x.WindowVersion}).IsUnique();
            e.HasOne<ResearchExecutionManifestRecord>().WithMany().HasForeignKey(x=>x.ManifestId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ResearchExecutionManifestRecord>(e=>{
            e.HasKey(x=>x.ManifestId);
            e.Property(x=>x.ManifestId).HasMaxLength(64);
            e.Property(x=>x.EngineVersion).HasMaxLength(64).IsRequired();
            e.Property(x=>x.EvidenceJson).IsRequired();
            e.HasIndex(x=>new {x.EngineVersion,x.RecordedUtc});
        });
        model.Entity<ResearchQuantitativeExecutionRecord>(e=>{
            e.HasKey(x=>x.ExecutionId);
            e.Property(x=>x.ExecutionId).HasMaxLength(64);
            e.Property(x=>x.ConfigurationId).HasMaxLength(64).IsRequired();
            e.Property(x=>x.SourceSha256).HasMaxLength(64).IsRequired();
            e.Property(x=>x.Symbol).HasMaxLength(40).IsRequired();
            e.Property(x=>x.EngineVersion).HasMaxLength(64).IsRequired();
            e.Property(x=>x.ParametersJson).IsRequired();
            e.Property(x=>x.ResultJson).IsRequired();
            e.HasIndex(x=>new {x.ConfigurationId,x.Month});
        });
        model.Entity<RacAnaAdvisoryRecord>(e =>
        {
            e.HasKey(x => x.Fingerprint);
            e.Property(x => x.Fingerprint).HasMaxLength(64);
            e.Property(x => x.Status).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.CreatedUtc);
        });
        model.Entity<DanielDiscoveryRecord>(e =>
        {
            e.HasKey(x => x.TaskId);
            e.Property(x => x.CandidatesJson).IsRequired();
            e.HasIndex(x => x.ObservedUtc);
        });
        model.Entity<RacAgentTaskRecord>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Leader).HasMaxLength(64).IsRequired();
            e.Property(x => x.Specialist).HasMaxLength(64).IsRequired();
            e.Property(x => x.Description).HasMaxLength(4096).IsRequired();
            e.Property(x => x.Status).HasMaxLength(32).IsRequired();
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => new { x.Specialist, x.Status, x.UpdatedUtc });
            e.HasIndex(x => new { x.Status, x.LeaseUntilUtc });
        });
        model.Entity<RacAgentMessageRecord>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Sender).HasMaxLength(64).IsRequired();
            e.Property(x => x.Recipient).HasMaxLength(64).IsRequired();
            e.Property(x => x.Kind).HasMaxLength(32).IsRequired();
            e.Property(x => x.Content).HasMaxLength(4096).IsRequired();
            e.HasIndex(x => x.CorrelationId);
            e.HasIndex(x => new { x.Recipient, x.CreatedUtc });
        });
        model.Entity<ResearchStrategyCatalogRecord>(e=>{
            e.HasKey(x=>x.ContentSha256);
            e.Property(x=>x.ContentSha256).HasMaxLength(64);
            e.Property(x=>x.SourceSha256).HasMaxLength(64).IsRequired();
            e.Property(x=>x.Version).HasMaxLength(64).IsRequired();
            e.Property(x=>x.CatalogJson).IsRequired();
            e.HasIndex(x=>x.SourceSha256);
        });
        model.Entity<ResearchLicenseRecord>(e=>{
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Doi).HasMaxLength(255).IsRequired();
            e.Property(x=>x.Url).HasMaxLength(2048).IsRequired();
            e.Property(x=>x.ContentVersion).HasMaxLength(100).IsRequired();
            e.Property(x=>x.EvidenceHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x=>new{x.Doi,x.EvidenceHash}).IsUnique();
            e.HasOne<ResearchPublicationRecord>().WithMany().HasForeignKey(x=>x.Doi).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ResearchKnowledgeRecord>(e=>{
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Doi).HasMaxLength(255).IsRequired();
            e.Property(x=>x.Category).HasMaxLength(30).IsRequired();
            e.Property(x=>x.Term).HasMaxLength(100).IsRequired();
            e.Property(x=>x.Evidence).HasMaxLength(1000).IsRequired();
            e.Property(x=>x.EvidenceLevel).HasMaxLength(30).IsRequired();
            e.Property(x=>x.ExtractorVersion).HasMaxLength(16).IsRequired();
            e.HasIndex(x=>new{x.Doi,x.Category,x.Term,x.ExtractorVersion}).IsUnique();
            e.HasOne<ResearchPublicationRecord>().WithMany().HasForeignKey(x=>x.Doi).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ResearchExecutionRecord>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Topic).HasMaxLength(200).IsRequired();
            e.Property(x => x.Status).HasMaxLength(30).IsRequired();
            e.Property(x => x.ErrorCategory).HasMaxLength(100);
            e.HasIndex(x => new { x.Topic, x.StartedUtc });
        });
        model.Entity<ResearchPublicationRecord>(e =>
        {
            e.HasKey(x => x.Doi);
            e.Property(x => x.Doi).HasMaxLength(255);
            e.Property(x => x.Title).HasMaxLength(1000).IsRequired();
            e.Property(x => x.AuthorsJson).IsRequired();
        });
        model.Entity<ResearchSourceReviewRecord>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Host).HasMaxLength(253).IsRequired();
            e.Property(x => x.EvidenceJson).HasMaxLength(4000).IsRequired();
            e.Property(x => x.Status).HasMaxLength(40).IsRequired();
            e.Property(x => x.RubricVersion).HasMaxLength(16).IsRequired();
            e.HasIndex(x => new { x.Host, x.ReviewedUtc });
            e.HasOne<ResearchSourceRecord>().WithMany().HasForeignKey(x => x.Host).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ResearchSourceRecord>(e =>
        {
            e.HasKey(x => x.Host);
            e.Property(x => x.Host).HasMaxLength(253);
            e.Property(x => x.EvidenceUrl).IsRequired().HasMaxLength(2048);
            e.Property(x => x.DiscoveredFrom).IsRequired().HasMaxLength(100);
        });
        model.Entity<ProductionRiskPolicyRecord>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Version).IsUnique();
            e.Property(x => x.LimitsJson).IsRequired().HasMaxLength(2000);
            e.Property(x => x.LimitsSha256).IsRequired().HasMaxLength(64);
            e.Property(x => x.Status).IsRequired().HasMaxLength(32);
            e.Property(x => x.ProposedBy).IsRequired().HasMaxLength(128);
            e.Property(x => x.ReviewedBy).HasMaxLength(128);
            e.Property(x => x.ReviewReason).HasMaxLength(500);
            e.Property(x => x.RowVersion).IsRowVersion();
        });
        model.Entity<ProductionRiskPolicyAudit>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Action).IsRequired().HasMaxLength(40);
            e.Property(x => x.Actor).IsRequired().HasMaxLength(128);
            e.Property(x => x.Reason).IsRequired().HasMaxLength(500);
            e.Property(x => x.LimitsSha256).IsRequired().HasMaxLength(64);
            e.HasIndex(x => new { x.PolicyId, x.CreatedUtc });
        });
        model.Entity<TestnetExecutionState>(e =>
        {
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Id).ValueGeneratedNever();
            e.Property(x=>x.RowVersion).IsRowVersion();
            e.Property(x=>x.LockReason).IsRequired().HasMaxLength(500);
        });
        model.Entity<TestnetOrderRecord>(e =>
        {
            e.HasKey(x=>x.Id);
            e.Property(x=>x.Symbol).IsRequired().HasMaxLength(24);
            e.Property(x=>x.Side).IsRequired().HasMaxLength(8);
            e.Property(x=>x.ClientOrderId).IsRequired().HasMaxLength(36);
            e.Property(x=>x.Status).IsRequired().HasMaxLength(32);
            e.Property(x=>x.Note).IsRequired().HasMaxLength(500);
            e.Property(x=>x.ExchangeOrderId).HasMaxLength(40);
            e.Property(x=>x.Quantity).HasPrecision(28,12);
            e.Property(x=>x.ExecutedQuantity).HasPrecision(28,12);
            e.Property(x=>x.CumulativeQuoteQuantity).HasPrecision(28,12);
            e.Property(x=>x.RowVersion).IsRowVersion();
            e.HasIndex(x=>x.PaperFillId).IsUnique();
            e.HasIndex(x=>x.ClientOrderId).IsUnique();
        });
        model.Entity<PaperMonitorSample>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.RecordedUtc);
            foreach (var property in new[] { nameof(PaperMonitorSample.EquityBrl),
                nameof(PaperMonitorSample.CashBrl), nameof(PaperMonitorSample.ExposureBrl),
                nameof(PaperMonitorSample.TotalContributionsBrl),
                nameof(PaperMonitorSample.DrawdownPercent) })
                e.Property<decimal>(property).HasPrecision(28, 12);
        });
        model.Entity<PaperDecisionAudit>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Symbol).HasMaxLength(24).IsRequired();
            e.Property(x => x.Signal).HasMaxLength(40).IsRequired();
            e.Property(x => x.Outcome).HasMaxLength(40).IsRequired();
            e.Property(x => x.Actor).HasMaxLength(24).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(250).IsRequired();
            e.HasIndex(x => new { x.Symbol, x.CandleClosedUtc }).IsUnique();
            e.HasIndex(x => x.RecordedUtc);
        });
        model.Entity<PaperChainDecision>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Symbol).HasMaxLength(24).IsRequired();
            e.Property(x => x.FirstBlockedBy).HasMaxLength(40);
            e.Property(x => x.FirstBlockReason).HasMaxLength(250);
            e.Property(x => x.ResultsJson).IsRequired();
            e.HasIndex(x => new { x.Symbol, x.CandleClosedUtc }).IsUnique();
            e.HasIndex(x => x.RecordedUtc);
        });
        model.Entity<PaperMonitorAlert>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(80).IsRequired();
            e.Property(x => x.Severity).HasMaxLength(20).IsRequired();
            e.Property(x => x.Message).HasMaxLength(350).IsRequired();
            e.HasIndex(x => new { x.Code, x.ResolvedUtc });
            e.HasIndex(x => x.OpenedUtc);
        });
        model.Entity<PaperAccount>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.RowVersion).IsRowVersion();
            e.Property(x => x.RiskReason).HasMaxLength(500).IsRequired();
            foreach (var property in new[] { nameof(PaperAccount.CashBrl),
                nameof(PaperAccount.TotalContributionsBrl), nameof(PaperAccount.PeakEquityBrl),
                nameof(PaperAccount.DailyStartEquityBrl), nameof(PaperAccount.LastEquityBrl) })
                e.Property<decimal>(property).HasPrecision(28, 12);
        });
        model.Entity<PaperPosition>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Symbol).HasMaxLength(24).IsRequired();
            e.HasIndex(x => x.Symbol).IsUnique();
            foreach (var property in new[] { nameof(PaperPosition.Quantity),
                nameof(PaperPosition.EntryPriceBrl), nameof(PaperPosition.StopPriceBrl),
                nameof(PaperPosition.EntryFeeBrl), nameof(PaperPosition.LastPriceBrl) })
                e.Property<decimal>(property).HasPrecision(28, 12);
        });
        model.Entity<PaperFill>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Symbol).HasMaxLength(24).IsRequired();
            e.Property(x => x.Side).HasMaxLength(8).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(40).IsRequired();
            e.HasIndex(x => x.ExecutedUtc);
            e.HasIndex(x => new { x.Symbol, x.Side, x.SignalClosedUtc }).IsUnique();
            foreach (var property in new[] { nameof(PaperFill.Quantity),
                nameof(PaperFill.PriceBrl), nameof(PaperFill.FeeBrl) })
                e.Property<decimal>(property).HasPrecision(28, 12);
            e.Property(x => x.RealizedPnlBrl).HasPrecision(28, 12);
        });
        model.Entity<PaperAgentCursor>(e =>
        {
            e.HasKey(x => x.Symbol);
            e.Property(x => x.Symbol).HasMaxLength(24).IsRequired();
            e.Property(x => x.LastSignal).HasMaxLength(40).IsRequired();
            e.Property(x => x.Status).HasMaxLength(24).IsRequired();
            e.Property(x => x.Note).HasMaxLength(250).IsRequired();
        });
        model.Entity<SpotActivity>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasMaxLength(12).IsRequired();
            e.Property(x => x.ReferenceId).HasMaxLength(128).IsRequired();
            e.Property(x => x.Symbol).HasMaxLength(24).IsRequired();
            e.Property(x => x.Asset).HasMaxLength(24).IsRequired();
            e.Property(x => x.Side).HasMaxLength(8).IsRequired();
            e.Property(x => x.Status).HasMaxLength(40).IsRequired();
            e.Property(x => x.FeeAsset).HasMaxLength(24).IsRequired();
            e.Property(x => x.Quantity).HasPrecision(28, 12);
            e.Property(x => x.Price).HasPrecision(28, 12);
            e.Property(x => x.QuoteQuantity).HasPrecision(28, 12);
            e.Property(x => x.Fee).HasPrecision(28, 12);
            e.HasIndex(x => new { x.OwnerUserId, x.Kind, x.Symbol, x.ReferenceId }).IsUnique();
            e.HasIndex(x => new { x.OwnerUserId, x.OccurredUtc });
        });
        model.Entity<SpotPortfolioSnapshot>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.OwnerUserId, x.WalletObservedUtc });
            e.Property(x => x.UsdtBrlRate).HasPrecision(28, 12);
            e.Property(x => x.ValuedSubsetBrl).HasPrecision(28, 12);
            e.Property(x => x.TotalEstimatedBrl).HasPrecision(28, 12);
            e.HasMany(x => x.Holdings).WithOne(x => x.Snapshot)
                .HasForeignKey(x => x.SnapshotId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<SpotPortfolioHolding>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Asset).HasMaxLength(24).IsRequired();
            e.Property(x => x.PriceSource).HasMaxLength(40).IsRequired();
            e.Property(x => x.Free).HasPrecision(28, 12);
            e.Property(x => x.Locked).HasPrecision(28, 12);
            e.Property(x => x.UnitPriceBrl).HasPrecision(28, 12);
            e.Property(x => x.EstimatedValueBrl).HasPrecision(28, 12);
            e.HasIndex(x => new { x.SnapshotId, x.Asset }).IsUnique();
        });
        model.Entity<SpotCashFlowNote>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.OwnerUserId, x.OccurredOn });
            e.Property(x => x.Kind).HasMaxLength(20).IsRequired();
            e.Property(x => x.AmountBrl).HasPrecision(19, 4);
            e.Property(x => x.Description).HasMaxLength(240).IsRequired();
        });
        model.Entity<SpotInvestmentPlan>(e =>
        {
            e.HasKey(x => x.OwnerUserId);
            e.Property(x => x.MonthlyContributionBrl).HasPrecision(19, 4);
            e.Property(x => x.ReinvestRealizedProfitPercent).HasPrecision(7, 2);
        });
        model.Entity<MarketQuote>(e =>
        {
            e.HasKey(x => x.Symbol);
            e.Property(x => x.Symbol).HasMaxLength(24).IsRequired();
            e.Property(x => x.Source).HasMaxLength(40).IsRequired();
            e.Property(x => x.PriceUsdt).HasPrecision(28, 12);
            e.HasIndex(x => x.ObservedUtc);
        });
        model.Entity<MarketCandle>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Symbol).HasMaxLength(24).IsRequired();
            e.Property(x => x.Interval).HasMaxLength(5).IsRequired();
            e.Property(x => x.Source).HasMaxLength(40).IsRequired();
            e.Property(x => x.Open).HasPrecision(28, 12);
            e.Property(x => x.High).HasPrecision(28, 12);
            e.Property(x => x.Low).HasPrecision(28, 12);
            e.Property(x => x.Close).HasPrecision(28, 12);
            e.Property(x => x.Volume).HasPrecision(28, 12);
            e.Property(x => x.QuoteVolume).HasPrecision(28, 12);
            e.HasIndex(x => new { x.Symbol, x.Interval, x.OpenUtc }).IsUnique();
            e.HasIndex(x => x.CloseUtc);
        });
        model.Entity<RacUser>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.UserName).HasMaxLength(80).IsRequired();
            e.Property(x => x.NormalizedUserName).HasMaxLength(80).IsRequired();
            e.HasIndex(x => x.NormalizedUserName).IsUnique();
            e.Property(x => x.PasswordHash).HasMaxLength(512).IsRequired();
            e.Property(x => x.Role).HasMaxLength(30).IsRequired();
        });
        model.Entity<RacUserSession>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne<RacUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.UserId, x.ExpiresUtc });
        });
        model.Entity<Agent>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.Property(x => x.Role).HasMaxLength(80).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
        });
        model.Entity<Strategy>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.Version).HasMaxLength(40).IsRequired();
            e.HasIndex(x => new { x.Name, x.Version }).IsUnique();
        });
        model.Entity<TradeOrder>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.ClientOrderId).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.ClientOrderId).IsUnique();
            e.Property(x => x.Symbol).HasMaxLength(24).IsRequired();
            e.Property(x => x.Side).HasMaxLength(8).IsRequired();
            e.Property(x => x.Quantity).HasPrecision(28, 12);
            e.Property(x => x.Price).HasPrecision(28, 12);
            e.HasIndex(x => x.CreatedUtc);
        });
        model.Entity<TradeExecution>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne(x => x.Order).WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(28, 12);
            e.Property(x => x.Price).HasPrecision(28, 12);
            e.Property(x => x.Fee).HasPrecision(28, 12);
        });
        model.Entity<Position>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Symbol).HasMaxLength(24).IsRequired();
            e.Property(x => x.SimulationKey).HasMaxLength(100);
            e.HasIndex(x => x.SimulationKey).IsUnique();
            e.Property(x => x.Quantity).HasPrecision(28, 12);
            e.Property(x => x.AverageEntry).HasPrecision(28, 12);
            e.Property(x => x.StopPrice).HasPrecision(28, 12);
            e.HasIndex(x => new { x.Symbol, x.IsOpen });
        });
        model.Entity<Contribution>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.AmountBrl).HasPrecision(19, 4);
        });
        model.Entity<EquitySnapshot>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.EquityBrl).HasPrecision(19, 4);
            e.Property(x => x.TotalContributionsBrl).HasPrecision(19, 4);
            e.Property(x => x.DrawdownPercent).HasPrecision(9, 4);
            e.HasIndex(x => x.RecordedUtc);
        });
        model.Entity<RiskLock>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            e.HasIndex(x => x.Active);
        });
        model.Entity<SimulationCheckpoint>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.StateJson).HasColumnType("nvarchar(max)").IsRequired();
            e.Property(x => x.RowVersion).IsRowVersion();
        });
        model.Entity<AuditEvent>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.EventType).HasMaxLength(100).IsRequired();
            e.Property(x => x.Description).HasMaxLength(4000).IsRequired();
            e.HasIndex(x => x.CreatedUtc);
        });
    }
}
