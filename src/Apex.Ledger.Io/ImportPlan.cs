using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Io;

/// <summary>
/// The resolved, pre-validated import plan produced by <see cref="CompanyImportService"/>'s pre-flight pass. It
/// holds the DTO-id → target-name mapping decisions per master kind and, at <see cref="Execute"/> time, creates the
/// masters through the domain services (in dependency order) and posts the vouchers through
/// <see cref="LedgerService"/>. All FK translation is by name (the domain's own lookup key), so a fresh
/// differently-Guid'd company reconciles to the paisa (PR-4).
/// </summary>
internal sealed class ImportPlan
{
    private readonly CanonicalModel _model;
    private readonly DuplicatePolicy _policy;

    // DTO-id → { target name, duplicate? } per master kind (filled by the planner).
    public Dictionary<Guid, MasterTarget> GroupTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> LedgerTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> VoucherTypeTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> UnitTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> StockGroupTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> StockCategoryTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> GodownTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> StockItemTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> CostCategoryTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> CostCentreTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> CurrencyTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> BudgetTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> ScenarioTargets { get; } = new();
    // Payroll masters (Phase 8 slice 1).
    public Dictionary<Guid, MasterTarget> EmployeeCategoryTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> EmployeeGroupTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> PayrollUnitTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> AttendanceTypeTargets { get; } = new();
    public Dictionary<Guid, MasterTarget> EmployeeTargets { get; } = new();
    // Pay heads (Phase 8 slice 2). Salary structures have no natural name key → they are always re-created (no dedup).
    public Dictionary<Guid, MasterTarget> PayHeadTargets { get; } = new();

    public ImportPlan(CanonicalModel model, DuplicatePolicy policy)
    {
        _model = model;
        _policy = policy;
    }

    // ---- reference resolvability (used by the pre-flight, no mutation) ----

    public bool CanResolveGroup(Guid id, Company t) =>
        GroupTargets.ContainsKey(id) || t.FindGroup(id) is not null;
    /// <summary>
    /// v70 (census 2.9, IV-328): <c>true</c> when a budget's <c>UnderId</c> is a pre-v70 GROUP id — not a budget in
    /// the document or the target, but a group either resolves. Such a parent imports as <b>Primary</b>, the same
    /// treatment <c>Schema.MigrateV69ToV70</c> gives a stored legacy group id, rather than refusing the whole import.
    /// </summary>
    public bool IsLegacyGroupBudgetParent(Guid id, Company t) =>
        !BudgetTargets.ContainsKey(id) && t.FindBudget(id) is null && CanResolveGroup(id, t);
    public bool CanResolveLedger(Guid id, Company t) =>
        LedgerTargets.ContainsKey(id) || t.FindLedger(id) is not null;
    public bool CanResolveVoucherType(Guid id, Company t) =>
        VoucherTypeTargets.ContainsKey(id) || t.FindVoucherType(id) is not null;
    public bool CanResolveUnit(Guid id, Company t) =>
        UnitTargets.ContainsKey(id) || t.FindUnit(id) is not null;
    public bool CanResolveStockGroup(Guid id, Company t) =>
        StockGroupTargets.ContainsKey(id) || t.FindStockGroup(id) is not null;
    public bool CanResolveStockCategory(Guid id, Company t) =>
        StockCategoryTargets.ContainsKey(id) || t.FindStockCategory(id) is not null;
    public bool CanResolveGodown(Guid id, Company t) =>
        GodownTargets.ContainsKey(id) || t.FindGodown(id) is not null;
    public bool CanResolveStockItem(Guid id, Company t) =>
        StockItemTargets.ContainsKey(id) || t.FindStockItem(id) is not null;
    public bool CanResolveCostCategory(Guid id, Company t) =>
        CostCategoryTargets.ContainsKey(id) || t.FindCostCategory(id) is not null;
    public bool CanResolveCostCentre(Guid id, Company t) =>
        CostCentreTargets.ContainsKey(id) || t.FindCostCentre(id) is not null;
    public bool CanResolveCurrency(Guid id, Company t) =>
        CurrencyTargets.ContainsKey(id) || t.FindCurrency(id) is not null;
    public bool CanResolveEmployeeCategory(Guid id, Company t) =>
        EmployeeCategoryTargets.ContainsKey(id) || t.FindEmployeeCategory(id) is not null;
    public bool CanResolveEmployeeGroup(Guid id, Company t) =>
        EmployeeGroupTargets.ContainsKey(id) || t.FindEmployeeGroup(id) is not null;
    public bool CanResolvePayrollUnit(Guid id, Company t) =>
        PayrollUnitTargets.ContainsKey(id) || t.FindPayrollUnit(id) is not null;
    public bool CanResolveAttendanceType(Guid id, Company t) =>
        AttendanceTypeTargets.ContainsKey(id) || t.FindAttendanceType(id) is not null;
    public bool CanResolveEmployee(Guid id, Company t) =>
        EmployeeTargets.ContainsKey(id) || t.FindEmployee(id) is not null;
    public bool CanResolvePayHead(Guid id, Company t) =>
        PayHeadTargets.ContainsKey(id) || t.FindPayHead(id) is not null;

    // ---- execute: create masters (engine-routed) then post vouchers (engine-routed) ----

    /// <summary>
    /// Creates the masters and posts the vouchers on <paramref name="t"/> through the domain services, recording
    /// every mutation in <paramref name="journal"/> for rollback. Returns (created, reused, posted) counts. Throws
    /// on any engine rejection — the caller rolls the journal back.
    /// </summary>
    public (int Created, int Reused, int Posted) Execute(Company t, ApplyJournal journal)
    {
        var created = 0;
        var reused = 0;

        // Live DTO-id → target-domain-id maps, filled as each master is created / resolved.
        var groupId = new Dictionary<Guid, Guid>();
        var ledgerId = new Dictionary<Guid, Guid>();
        var voucherTypeId = new Dictionary<Guid, Guid>();
        var unitId = new Dictionary<Guid, Guid>();
        var stockGroupId = new Dictionary<Guid, Guid>();
        var stockCategoryId = new Dictionary<Guid, Guid>();
        var godownId = new Dictionary<Guid, Guid>();
        var stockItemId = new Dictionary<Guid, Guid>();
        var costCategoryId = new Dictionary<Guid, Guid>();
        var costCentreId = new Dictionary<Guid, Guid>();
        var currencyId = new Dictionary<Guid, Guid>();
        var priceLevelId = new Dictionary<Guid, Guid>();   // Phase 6 slice 5
        var bomId = new Dictionary<Guid, Guid>();          // Phase 6 slice 2 (needed to resolve Job Work fill-BOM refs)
        var tdsNatureId = new Dictionary<Guid, Guid>();    // Phase 7 slice 1 (DTO nature id → re-minted target id)
        var tcsNatureId = new Dictionary<Guid, Guid>();
        // Payroll masters (Phase 8 slice 1): DTO id → re-minted target id.
        var employeeCategoryId = new Dictionary<Guid, Guid>();
        var employeeGroupId = new Dictionary<Guid, Guid>();
        var payrollUnitId = new Dictionary<Guid, Guid>();
        var attendanceTypeId = new Dictionary<Guid, Guid>();
        var employeeId = new Dictionary<Guid, Guid>();     // Phase 8 slice 2 (salary-structure scope resolution)
        var payHeadId = new Dictionary<Guid, Guid>();      // Phase 8 slice 2 (structure lines + computed-on refs)

        // Phase 6 slice 7: POS retail-till configs reference godowns + ledgers created later, so they are attached in
        // a deferred pass once those masters exist. Each pair is a newly-created POS voucher type + its exported config.
        var posConfigWork = new List<(VoucherType Domain, PosConfigDto Dto)>();

        var inv = new InventoryService(t);
        var gstService = new GstService(t);

        // 0) Company header + GST config FIRST. EnableGst auto-creates the 6 tax ledgers + Round Off, so those
        //    ledgers must be resolved to the seeded/auto-created instances (never re-created from the ledger list).
        ApplyCompanyHeader(t, journal);
        if (_model.Company.Gst is { Enabled: true } gstDto)
        {
            var config = BuildGstConfig(gstDto);
            journal.RecordGstEnabledBefore();          // snapshot the ORIGINAL config + ledger set BEFORE EnableGst mutates
            gstService.EnableGst(config); // idempotent; auto-creates tax + round-off ledgers under Duties & Taxes
        }

        // 0a) TDS/TCS config (Phase 7 slice 1). EnableTds/EnableTcs auto-create the "TDS Payable"/"TCS Payable"
        //     ledgers (reused by name from the ledger list below, like the GST tax ledgers) and preserve the
        //     exported Nature-of-Payment/Goods masters. Each master is re-minted with a fresh Guid; the DTO id →
        //     target id map lets a ledger's/item's default-nature reference resolve across companies.
        var tdsTcsService = new TdsTcsService(t);
        if (_model.Company.Tds is { Enabled: true } tdsDto)
        {
            var (config, map) = BuildTdsConfig(tdsDto);
            journal.RecordTdsEnabledBefore();
            tdsTcsService.EnableTds(config);
            foreach (var kv in map) tdsNatureId[kv.Key] = kv.Value;
        }
        if (_model.Company.Tcs is { Enabled: true } tcsDto)
        {
            var (config, map) = BuildTcsConfig(tcsDto);
            journal.RecordTcsEnabledBefore();
            tdsTcsService.EnableTcs(config);
            foreach (var kv in map) tcsNatureId[kv.Key] = kv.Value;
        }

        // 1) Groups — parents before children (topological by ParentId within the imported set).
        foreach (var g in OrderGroupsParentsFirst(_model.Payload.Groups))
        {
            var target = GroupTargets[g.Id];
            if (target.IsDuplicate)
            {
                // Reuse the existing predefined/seeded group by name — including the reserved Profit & Loss head,
                // which lives outside the 28 Groups and so needs the head-aware lookup (else it would be re-created).
                var existing = t.FindGroupOrHeadByName(target.Name)!;
                groupId[g.Id] = existing.Id;
                reused++;
                continue;
            }
            var parent = g.ParentId is { } pid ? ResolveGroupId(pid, groupId, t) : (Guid?)null;
            var declaredNature = ParseEnum<GroupNature>(g.Nature);
            // WI-7: a group's nature MUST match the nature derived from its parent ancestry. The import previously
            // accepted the caller-supplied nature VERBATIM, so a canonical file declaring Nature=Asset under Current
            // Liabilities silently landed a payable on the ASSET side of the Balance Sheet — it still "balanced", so
            // nothing failed loudly (a financial-misread corruption). Groups are added parents-before-children here,
            // so the parent chain is already on `t` and PrimaryAncestorOf resolves. A contradiction throws → the
            // whole batch rolls back all-or-nothing (Applied = false, target untouched). Shared with GroupService so
            // the master screen and the import enforce the SAME invariant.
            GroupService.ValidateNatureAgainstParent(declaredNature, parent, t);
            var domain = new Group(Guid.NewGuid(), g.Name, declaredNature, parent, g.Alias,
                isPredefined: false);
            // v51 (WF-1): the Group level of the GST hierarchy, with the same fail-fast mirror the item and the
            // sales/purchase-ledger blocks already carry (the recurring Io-bypass defect class) — a malformed HSN or
            // a positive rate on a non-taxable block throws here in pre-flight, so the whole batch rejects
            // all-or-nothing rather than persisting a block the domain would have refused.
            domain.Gst = BuildMasterGst(g.Gst);
            domain.Gst?.EnsureValid();
            t.AddGroup(domain);
            journal.RecordGroup(domain);
            groupId[g.Id] = domain.Id;
            created++;
        }

        // 2) Voucher types.
        foreach (var vt in _model.Payload.VoucherTypes)
        {
            var target = VoucherTypeTargets[vt.Id];
            if (target.IsDuplicate)
            {
                voucherTypeId[vt.Id] = t.FindVoucherTypeByName(target.Name)!.Id;
                reused++;
                continue;
            }
            // Phase 6: the additional-cost / zero-valued / POS / job-work flags ride the type verbatim. The POS
            // retail-till config (which references godowns + ledgers created later) is attached in a deferred pass.
            // v47 (numbering S3): the three scalars + the two date-keyed affix lists are constructed through the ctor
            // (get-only, ctor-injected) so an imported type ROUND-TRIPS its numbering config — a fresh surrogate id
            // is minted per affix (the DTO carries only date + particulars).
            var domain = new VoucherType(Guid.NewGuid(), vt.Name,
                ParseEnum<VoucherBaseType>(vt.BaseType), ParseEnum<NumberingMethod>(vt.Numbering),
                vt.DefaultShortcut, vt.Abbreviation, vt.IsActive, isPredefined: false,
                affectsAccounts: vt.AffectsAccounts, affectsStock: vt.AffectsStock,
                useAsManufacturingJournal: vt.UseAsManufacturingJournal,
                trackAdditionalCosts: vt.TrackAdditionalCosts,
                allowZeroValuedTransactions: vt.AllowZeroValuedTransactions,
                useForPos: vt.UseForPos,
                useForJobWork: vt.UseForJobWork,
                allowConsumption: vt.AllowConsumption,
                isStatPayment: vt.IsStatPayment,
                isRcmPaymentVoucher: vt.IsRcmPaymentVoucher,
                isGstStatAdjustment: vt.IsGstStatAdjustment,
                preventDuplicate: vt.PreventDuplicate,
                numberWidth: vt.NumberWidth,
                prefillWithZero: vt.PrefillWithZero,
                // v53 (W2-03; census 5.11): the two attested user flags ride the type verbatim.
                printAfterSaving: vt.PrintAfterSaving,
                provideNarrationForEachLedger: vt.ProvideNarrationForEachLedger,
                prefixes: ImportAffixes(vt.Prefixes),
                suffixes: ImportAffixes(vt.Suffixes));
            t.AddVoucherType(domain);
            journal.RecordVoucherType(domain);
            voucherTypeId[vt.Id] = domain.Id;
            if (vt.PosConfig is { } pcDto) posConfigWork.Add((domain, pcDto));
            created++;
        }

        // 2a) Price Levels (Phase 6 slice 5; RQ-26) — bare id+name masters referenced by a party ledger's default
        //     level and by every dated price list, so they are created BEFORE ledgers. Reused by name on an overlay
        //     import (a fresh company seeds none, so all are new here).
        foreach (var pl in _model.Payload.PriceLevels)
        {
            if (t.FindPriceLevelByName(pl.Name) is { } existing)
            {
                priceLevelId[pl.Id] = existing.Id;
                reused++;
                continue;
            }
            var domain = new PriceLevel(Guid.NewGuid(), pl.Name);
            t.AddPriceLevel(domain);
            journal.RecordPriceLevel(domain);
            priceLevelId[pl.Id] = domain.Id;
            created++;
        }

        // 2b) Currencies FIRST among the remaining masters — a ledger's CurrencyId and a forex line reference them,
        //     and an exchange rate hangs off one. The base ₹/INR is seeded on CreateSeeded, so it is reused by name.
        foreach (var cur in _model.Payload.Currencies)
        {
            var target = CurrencyTargets[cur.Id];
            if (target.IsDuplicate)
            {
                currencyId[cur.Id] = t.FindCurrencyByName(target.Name)!.Id;
                reused++;
                continue;
            }
            var domain = new Currency(Guid.NewGuid(), cur.Symbol, cur.FormalName, cur.DecimalPlaces, cur.IsBaseCurrency);
            t.AddCurrency(domain);
            journal.RecordCurrency(domain);
            currencyId[cur.Id] = domain.Id;
            created++;
        }

        // 2c) Exchange rates (dated quotes hung off a currency). Non-master rows; always added fresh.
        foreach (var r in _model.Payload.ExchangeRates)
        {
            var domain = new ExchangeRate(Guid.NewGuid(), ResolveCurrencyId(r.CurrencyId, currencyId, t),
                CompanyImportService.ParseDate(r.Date), FromMicro(r.StandardRateMicro),
                r.SellingRateMicro is { } s ? FromMicro(s) : null,
                r.BuyingRateMicro is { } b ? FromMicro(b) : null);
            t.AddExchangeRate(domain);
            journal.RecordExchangeRate(domain);
        }

        // 2d) Cost categories — the seeded "Primary Cost Category" is reused by name.
        foreach (var cc in _model.Payload.CostCategories)
        {
            var target = CostCategoryTargets[cc.Id];
            if (target.IsDuplicate)
            {
                costCategoryId[cc.Id] = t.FindCostCategoryByName(target.Name)!.Id;
                reused++;
                continue;
            }
            var domain = new CostCategory(Guid.NewGuid(), cc.Name, cc.AllocateRevenueItems,
                cc.AllocateNonRevenueItems, isPredefined: false)
            {
                Alias = cc.Alias,   // v67 (census 2.7); null in a pre-v67 document
            };
            t.AddCostCategory(domain);
            journal.RecordCostCategory(domain);
            costCategoryId[cc.Id] = domain.Id;
            created++;
        }

        // 2e) Cost centres — parents before children, each under a resolved category.
        foreach (var cn in OrderCostCentresParentsFirst(_model.Payload.CostCentres))
        {
            var target = CostCentreTargets[cn.Id];
            if (target.IsDuplicate)
            {
                costCentreId[cn.Id] = t.FindCostCentreByName(target.Name)!.Id;
                reused++;
                continue;
            }
            var parent = cn.ParentId is { } pid ? ResolveCostCentreId(pid, costCentreId, t) : (Guid?)null;
            var domain = new CostCentre(Guid.NewGuid(), cn.Name,
                ResolveCostCategoryId(cn.CategoryId, costCategoryId, t), parent, cn.Alias);
            t.AddCostCentre(domain);
            journal.RecordCostCentre(domain);
            costCentreId[cn.Id] = domain.Id;
            created++;
        }

        // 2f) Payroll masters (Phase 8 slice 1). Re-minted with fresh Guids, resolved by name across companies —
        //     categories + groups (parents first) + payroll units (simple first) first, then attendance types
        //     (reference a payroll unit + a parent) and employees (reference a group + optional category). Never
        //     routed through the domain service (the import is pre-validated); recorded in the journal for rollback.
        foreach (var ec in _model.Payload.EmployeeCategories)
        {
            var target = EmployeeCategoryTargets[ec.Id];
            if (target.IsDuplicate)
            {
                employeeCategoryId[ec.Id] = t.FindEmployeeCategoryByName(target.Name)!.Id;
                reused++;
                continue;
            }
            var domain = new EmployeeCategory(Guid.NewGuid(), ec.Name,
                ec.AllocateRevenueItems, ec.AllocateNonRevenueItems, isPredefined: false);
            t.AddEmployeeCategory(domain);
            journal.RecordEmployeeCategory(domain);
            employeeCategoryId[ec.Id] = domain.Id;
            created++;
        }

        foreach (var eg in OrderEmployeeGroupsParentsFirst(_model.Payload.EmployeeGroups))
        {
            var target = EmployeeGroupTargets[eg.Id];
            if (target.IsDuplicate)
            {
                employeeGroupId[eg.Id] = t.FindEmployeeGroupByName(target.Name)!.Id;
                reused++;
                continue;
            }
            var parent = eg.ParentId is { } pid ? ResolveEmployeeGroupId(pid, employeeGroupId, t) : (Guid?)null;
            var domain = new EmployeeGroup(Guid.NewGuid(), eg.Name, parent, eg.Alias, eg.DefineSalaryDetails);
            t.AddEmployeeGroup(domain);
            journal.RecordEmployeeGroup(domain);
            employeeGroupId[eg.Id] = domain.Id;
            created++;
        }

        foreach (var pu in OrderPayrollUnitsSimpleFirst(_model.Payload.PayrollUnits))
        {
            var target = PayrollUnitTargets[pu.Id];
            if (target.IsDuplicate)
            {
                payrollUnitId[pu.Id] = t.FindPayrollUnitByName(target.Name)!.Id;
                reused++;
                continue;
            }
            var domain = pu.IsCompound
                ? PayrollUnit.Compound(Guid.NewGuid(), pu.Symbol, pu.FormalName,
                    ResolvePayrollUnitId(pu.FirstUnitId!.Value, payrollUnitId, t),
                    ResolvePayrollUnitId(pu.TailUnitId!.Value, payrollUnitId, t),
                    pu.ConversionNumerator!.Value, pu.ConversionDenominator ?? 1)
                : PayrollUnit.Simple(Guid.NewGuid(), pu.Symbol, pu.FormalName, pu.DecimalPlaces);
            t.AddPayrollUnit(domain);
            journal.RecordPayrollUnit(domain);
            payrollUnitId[pu.Id] = domain.Id;
            created++;
        }

        foreach (var at in OrderAttendanceTypesParentsFirst(_model.Payload.AttendanceTypes))
        {
            var target = AttendanceTypeTargets[at.Id];
            if (target.IsDuplicate)
            {
                attendanceTypeId[at.Id] = t.FindAttendanceTypeByName(target.Name)!.Id;
                reused++;
                continue;
            }
            var parent = at.ParentId is { } pid ? ResolveAttendanceTypeId(pid, attendanceTypeId, t) : (Guid?)null;
            var unit = at.PayrollUnitId is { } uid ? ResolvePayrollUnitId(uid, payrollUnitId, t) : (Guid?)null;
            var domain = new AttendanceType(Guid.NewGuid(), at.Name, ParseEnum<AttendanceTypeKind>(at.Kind), parent, unit);
            t.AddAttendanceType(domain);
            journal.RecordAttendanceType(domain);
            attendanceTypeId[at.Id] = domain.Id;
            created++;
        }

        foreach (var em in _model.Payload.Employees)
        {
            var target = EmployeeTargets[em.Id];
            if (target.IsDuplicate)
            {
                employeeId[em.Id] = t.FindEmployeeByName(target.Name)!.Id;
                reused++;
                continue;
            }
            var domain = new Employee(Guid.NewGuid(), em.Name, ResolveEmployeeGroupId(em.EmployeeGroupId, employeeGroupId, t))
            {
                EmployeeCategoryId = em.EmployeeCategoryId is { } cid ? ResolveEmployeeCategoryId(cid, employeeCategoryId, t) : null,
                EmployeeNumber = em.EmployeeNumber,
                DateOfJoining = CompanyImportService.ParseDateOpt(em.DateOfJoining),
                DateOfLeaving = CompanyImportService.ParseDateOpt(em.DateOfLeaving),
                Designation = em.Designation, Function = em.Function, Location = em.Location, Gender = em.Gender,
                DateOfBirth = CompanyImportService.ParseDateOpt(em.DateOfBirth),
                Pan = em.Pan, Aadhaar = em.Aadhaar, Uan = em.Uan, PfAccountNumber = em.PfAccountNumber,
                EsiNumber = em.EsiNumber, BankAccountNumber = em.BankAccountNumber, BankName = em.BankName,
                BankIfsc = em.BankIfsc, ApplicableTaxRegime = ParseEnum<TaxRegime>(em.ApplicableTaxRegime),
                PfApplicable = em.PfApplicable, PfContributeOnHigherWages = em.PfContributeOnHigherWages,
                PfJoinDate = CompanyImportService.ParseDateOpt(em.PfJoinDate),
                EsiApplicable = em.EsiApplicable, IsPersonWithDisability = em.IsPersonWithDisability,
            };
            t.AddEmployee(domain);
            journal.RecordEmployee(domain);
            employeeId[em.Id] = domain.Id;
            created++;
        }

        // 2g) Pay heads (Phase 8 slice 2). Two passes: (1) create every pay-head shell (re-mapping group/ledger/
        //     attendance refs) so all ids exist, then (2) attach each As-Computed-Value head's computation, whose
        //     basis components reference other (now-created) pay heads. Name-deduped like the other masters.
        var createdPayHeads = new Dictionary<Guid, PayHead>();
        foreach (var ph in _model.Payload.PayHeads)
        {
            var target = PayHeadTargets[ph.Id];
            if (target.IsDuplicate)
            {
                payHeadId[ph.Id] = t.FindPayHeadByName(target.Name)!.Id;
                reused++;
                continue;
            }
            var domain = new PayHead(Guid.NewGuid(), ph.Name,
                ParseEnum<PayHeadType>(ph.PayHeadType), ParseEnum<PayHeadCalculationType>(ph.CalculationType))
            {
                DisplayName = ph.DisplayName,
                AffectsNetSalary = ph.AffectsNetSalary,
                UnderGroupId = ph.UnderGroupId is { } g ? ResolveGroupId(g, groupId, t) : null,
                // LedgerId + EmployerExpenseLedgerId reference the auto-created payroll ledgers, which are imported
                // LATER (section 3), so they are re-linked in a post-ledger pass below — not resolvable here yet.
                IncomeTaxComponent = ParseEnum<IncomeTaxComponent>(ph.IncomeTaxComponent),
                UseForGratuity = ph.UseForGratuity,
                RoundingMethod = ParseEnum<PayHeadRoundingMethod>(ph.RoundingMethod),
                RoundingLimit = MoneyCodec.FromPaisa(ph.RoundingLimitPaisa),
                CalculationPeriod = ParseEnum<PayHeadCalculationPeriod>(ph.CalculationPeriod),
                AttendanceTypeId = ph.AttendanceTypeId is { } a ? ResolveAttendanceTypeId(a, attendanceTypeId, t) : null,
                PerDayCalculationBasisDays = ph.PerDayCalculationBasisDays,
                PfComponent = ParseEnum<PfStatutoryComponent>(ph.PfComponent),
                PartOfPfWages = ph.PartOfPfWages,
                EsiComponent = ParseEnum<EsiStatutoryComponent>(ph.EsiComponent),
                PartOfEsiWages = ph.PartOfEsiWages,
                IsOvertime = ph.IsOvertime,
                PtComponent = ParseEnum<PtStatutoryComponent>(ph.PtComponent),
            };
            t.AddPayHead(domain);
            journal.RecordPayHead(domain);
            payHeadId[ph.Id] = domain.Id;
            createdPayHeads[ph.Id] = domain;
            created++;
        }
        foreach (var ph in _model.Payload.PayHeads)
        {
            if (!createdPayHeads.TryGetValue(ph.Id, out var domain)) continue;
            if (ph.ComputationComponents.Count == 0 && ph.ComputationSlabs.Count == 0) continue;
            var components = ph.ComputationComponents
                .Select(c => new PayHeadComputationComponent(ResolvePayHeadId(c.PayHeadId, payHeadId, t), c.IsSubtraction))
                .ToList();
            var slabs = ph.ComputationSlabs
                .Select(s => new PayHeadComputationSlab(
                    ParseEnum<PayHeadComputationSlabType>(s.SlabType), s.RateBasisPoints,
                    MoneyCodec.FromPaisa(s.ValuePaisa),
                    s.FromAmountPaisa is { } f ? MoneyCodec.FromPaisa(f) : (Money?)null,
                    s.ToAmountPaisa is { } to ? MoneyCodec.FromPaisa(to) : (Money?)null,
                    // v63 (census 7.19): DROPPING these on import would silently widen a one-month Labour Welfare
                    // Fund deduction into a perpetual monthly one — the imported book would compute a different
                    // payslip from the exported one, with nothing on screen to show why.
                    CompanyImportService.ParseDateOpt(s.EffectiveFrom),
                    CompanyImportService.ParseDateOpt(s.EffectiveTo)))
                .ToList();
            domain.Computation = new PayHeadComputation(components, slabs);
        }

        // 2h) Salary structures (Phase 8 slice 2). No natural name key → always re-created with a fresh Guid,
        //     re-mapping the scope (employee or group) + each line's pay head; recorded for rollback.
        foreach (var ss in _model.Payload.SalaryStructures)
        {
            var scope = ParseEnum<SalaryStructureScope>(ss.Scope);
            var scopeId = scope == SalaryStructureScope.Employee
                ? ResolveEmployeeId(ss.ScopeId, employeeId, t)
                : ResolveEmployeeGroupId(ss.ScopeId, employeeGroupId, t);
            var lines = ss.Lines
                .Select(l => new SalaryStructureLine(
                    ResolvePayHeadId(l.PayHeadId, payHeadId, t), l.Order,
                    l.AmountPaisa is { } a ? MoneyCodec.FromPaisa(a) : (Money?)null))
                .ToList();
            var domain = new SalaryStructure(Guid.NewGuid(), scope, scopeId,
                CompanyImportService.ParseDate(ss.EffectiveFrom),
                ParseEnum<SalaryStructureStartType>(ss.StartType), lines);
            t.AddSalaryStructure(domain);
            journal.RecordSalaryStructure(domain);
            created++;
        }

        // 2i) Attendance entries (Phase 8 slice 3). No natural key → always re-created with a fresh Guid, re-mapping
        //     the employee + attendance-type refs to the target's re-minted ids; recorded for rollback.
        foreach (var ae in _model.Payload.AttendanceEntries)
        {
            var domain = new AttendanceEntry(Guid.NewGuid(),
                ResolveEmployeeId(ae.EmployeeId, employeeId, t),
                ResolveAttendanceTypeId(ae.AttendanceTypeId, attendanceTypeId, t),
                CompanyImportService.ParseDate(ae.FromDate), CompanyImportService.ParseDate(ae.ToDate),
                FromMicro(ae.ValueMicro));
            t.AddAttendanceEntry(domain);
            journal.RecordAttendanceEntry(domain);
            created++;
        }

        // 2j) §192 income-tax declarations (Phase 8 slice 7). Keyed to their employee (re-mapped to the target's
        //     re-minted id); one per employee. Recorded for rollback.
        foreach (var td in _model.Payload.TaxDeclarations)
        {
            var domain = new TaxDeclaration
            {
                EmployeeId = ResolveEmployeeId(td.EmployeeId, employeeId, t),
                Section80C = MoneyCodec.FromPaisa(td.Section80CPaisa),
                Section80D = MoneyCodec.FromPaisa(td.Section80DPaisa),
                Section80CCD1B = MoneyCodec.FromPaisa(td.Section80CCD1BPaisa),
                Section80CCD2Employer = MoneyCodec.FromPaisa(td.Section80CCD2EmployerPaisa),
                HouseRentAllowanceExempt = MoneyCodec.FromPaisa(td.HraExemptPaisa),
                HomeLoanInterest24b = MoneyCodec.FromPaisa(td.HomeLoanInterestPaisa),
                OtherIncome = MoneyCodec.FromPaisa(td.OtherIncomePaisa),
                PreviousEmployerSalary = MoneyCodec.FromPaisa(td.PrevEmployerSalaryPaisa),
                PreviousEmployerTds = MoneyCodec.FromPaisa(td.PrevEmployerTdsPaisa),
            };
            t.AddTaxDeclaration(domain);
            journal.RecordTaxDeclaration(domain);
            created++;
        }

        // 3) Ledgers. Some ledgers already exist in the (freshly seeded) target BY NAME even though the pre-flight
        //    saw them as new: the 2 predefined seed ledgers (Cash, Profit & Loss A/c) and — created just above by
        //    EnableGst — the 6 GST tax ledgers + Round Off. Re-check by name here and REUSE any such instance
        //    (never duplicate it), overlaying the source's opening balance + group so a predefined/auto ledger the
        //    seed created at zero adopts the exported figure (PR-4 reconciliation). A genuine re-import duplicate
        //    (an ordinary custom ledger already present from an earlier import) is left as-is under Skip.
        foreach (var l in _model.Payload.Ledgers)
        {
            var target = LedgerTargets[l.Id];
            var existingByName = t.FindLedgerByName(l.Name);

            if (target.IsDuplicate || existingByName is not null)
            {
                var existing = existingByName ?? t.FindLedgerByName(target.Name)!;
                var seedProvided = existing.IsPredefined || existing.GstClassification is not null ||
                    existing.TdsTcsClassification is not null ||
                    string.Equals(existing.Name, GstService.RoundOffLedgerName, StringComparison.OrdinalIgnoreCase);

                if (_policy == DuplicatePolicy.MergeOpeningBalance)
                    MergeLedgerOpening(existing, l, journal);
                else if (seedProvided)
                    // A seed/auto ledger (Cash, P&L A/c, GST tax, Round Off) the target created at zero adopts the
                    // exported opening + group so the round-trip reconciles. Idempotent on re-import (same values).
                    OverlayLedger(existing, l, ResolveGroupId(l.GroupId, groupId, t), journal);

                ledgerId[l.Id] = existing.Id;
                reused++;
                continue;
            }

            var domain = new Domain.Ledger(
                Guid.NewGuid(), l.Name, ResolveGroupId(l.GroupId, groupId, t),
                MoneyCodec.FromPaisa(l.OpeningBalancePaisa), l.OpeningIsDebit, l.Alias,
                isPredefined: false, maintainBillByBill: l.MaintainBillByBill,
                defaultCreditPeriodDays: l.DefaultCreditPeriodDays,
                costCentresApplicable: l.CostCentresApplicable,
                enableChequePrinting: l.EnableChequePrinting,
                chequePrintingBankName: l.ChequePrintingBankName,
                interest: BuildInterest(l.Interest),
                currencyId: l.CurrencyId is { } cid ? ResolveCurrencyId(cid, currencyId, t) : null,
                partyGst: BuildPartyGst(l.PartyGst),
                salesPurchaseGst: BuildStockItemGst(l.SalesPurchaseGst),
                gstClassification: BuildGstClassification(l.GstClassification),
                // Phase 6 slice 3: a non-null method MARKS an additional-cost ledger (Freight/Packing/…).
                methodOfAppropriation: l.MethodOfAppropriation is { } m ? ParseEnum<MethodOfAppropriation>(m) : null,
                // Phase 6 slice 5: a party ledger's default Price Level, resolved by name across companies.
                defaultPriceLevelId: l.DefaultPriceLevelId is { } plid ? ResolvePriceLevelId(plid, priceLevelId, t) : null);
            // Phase 7 slice 1: TDS/TCS ledger applicability flags (plain properties). Nature ids resolve via the
            // re-minted maps (fallback: an already-present target nature id). A non-TDS/TCS ledger stays all-off.
            domain.TdsApplicable = l.TdsApplicable;
            domain.TdsNatureOfPaymentId = l.TdsNatureOfPaymentId is { } tn ? ResolveTdsNatureId(tn, tdsNatureId, t) : null;
            domain.DeducteeType = l.DeducteeType is { } dt ? ParseEnum<DeducteeType>(dt) : null;
            domain.PartyPan = l.PartyPan;
            domain.DeductTdsInSameVoucher = l.DeductTdsInSameVoucher;
            domain.IsTransporter = l.IsTransporter;   // T2-188, v73
            domain.TcsApplicable = l.TcsApplicable;
            domain.TcsNatureOfGoodsId = l.TcsNatureOfGoodsId is { } gn ? ResolveTcsNatureId(gn, tcsNatureId, t) : null;
            domain.CollecteeType = l.CollecteeType is { } ct ? ParseEnum<CollecteeType>(ct) : null;
            // A payable-ledger classification only appears on the auto-created TDS/TCS Payable ledgers (reused above);
            // an ordinary imported ledger never carries one, so this stays null here.
            domain.TdsTcsClassification = l.TdsTcsClassification is { } k ? ParseEnum<TdsTcsLedgerKind>(k) : null;
            // WI-4 (v45): the party Mailing Details block. Null for every ledger that carried none, so a pre-v45
            // document imports byte-for-byte to the ledger it always did (ER-13).
            domain.Mailing = BuildPartyMailing(l.Mailing);
            // Census 10.1 (v54): the Credit Limits block. 🔴 The conditional is on the NULLABLE — an imported
            // ledger that carried no limit must come back with NO limit (not zero, which would block every credit
            // transaction against it), and one that carried a limit of zero must come back blocked. A pre-v54
            // document carries neither attribute and imports exactly as it always did (ER-13).
            domain.CreditLimit = l.CreditLimitPaisa is { } clp ? MoneyCodec.FromPaisa(clp) : null;
            domain.CheckCreditDaysOnEntry = l.CheckCreditDaysOnEntry;
            domain.OverrideCreditLimitWithPostDated = l.OverrideCreditLimitWithPostDated;
            // Phase 9: mirror the item-GST guard onto the sales/purchase LEDGER block (the recurring Io-bypass defect
            // class) — a malformed §17(5)/cess/RSP block (e.g. a BlockedCreditCategory with a non-blocked eligibility)
            // throws here in pre-flight, so the whole batch rejects all-or-nothing (Applied = false, target untouched)
            // rather than persisting a block that bypasses the domain's fail-fast bijection guard.
            domain.SalesPurchaseGst?.EnsureValid();
            t.AddLedger(domain);
            journal.RecordLedger(domain);
            ledgerId[l.Id] = domain.Id;
            created++;
        }

        // 3b) Pay-head → ledger re-link (Phase 8 slice 3). A pay head's LedgerId / EmployerExpenseLedgerId point at
        //     the auto-created payroll ledgers, which only exist now that ledgers are imported. Re-resolve them into
        //     the target's re-minted ids so the payroll voucher's lines reconcile to the same ledgers (a duplicate
        //     pay head reused above is not in createdPayHeads, so its links are left as the target already has them).
        foreach (var ph in _model.Payload.PayHeads)
        {
            if (!createdPayHeads.TryGetValue(ph.Id, out var domain)) continue;
            domain.LedgerId = ph.LedgerId is { } l ? ResolveLedgerId(l, ledgerId, t) : null;
            domain.EmployerExpenseLedgerId = ph.EmployerExpenseLedgerId is { } el ? ResolveLedgerId(el, ledgerId, t) : null;
        }

        // 4) Units — simple before compound (compound references first/tail unit ids).
        foreach (var u in OrderUnitsSimpleFirst(_model.Payload.Units))
        {
            var target = UnitTargets[u.Id];
            if (target.IsDuplicate)
            {
                unitId[u.Id] = t.FindUnitByName(target.Name)!.Id;
                reused++;
                continue;
            }
            Unit domain = u.IsCompound
                ? inv.CreateCompoundUnit(u.Symbol, u.FormalName,
                    ResolveUnitId(u.FirstUnitId!.Value, unitId, t),
                    ResolveUnitId(u.TailUnitId!.Value, unitId, t),
                    u.ConversionNumerator!.Value, u.ConversionDenominator ?? 1)
                : inv.CreateSimpleUnit(u.Symbol, u.FormalName, u.DecimalPlaces, u.UnitQuantityCode);
            journal.RecordUnit(domain);
            unitId[u.Id] = domain.Id;
            created++;
        }

        // 5) Stock groups — parents before children.
        foreach (var sg in OrderStockGroupsParentsFirst(_model.Payload.StockGroups))
        {
            var target = StockGroupTargets[sg.Id];
            if (target.IsDuplicate)
            {
                stockGroupId[sg.Id] = t.FindStockGroupByName(target.Name)!.Id;
                reused++;
                continue;
            }
            var parent = sg.ParentId is { } pid ? ResolveStockGroupId(pid, stockGroupId, t) : (Guid?)null;
            // v51 (WF-1): the Stock Group level of the GST hierarchy + the pre-flight fail-fast mirror.
            // ⚠️ ORDER MATTERS AND IS NOT COSMETIC. The block is validated BEFORE CreateStockGroup, because
            // CreateStockGroup already ADDS the group to the target while `journal.RecordStockGroup` — the only
            // thing Rollback can undo — happens after. Validating in between would leave a group behind on a
            // rejected batch: Applied = false with the target quietly mutated, which is exactly the all-or-nothing
            // promise this path exists to keep.
            var gst = BuildMasterGst(sg.Gst);
            gst?.EnsureValid();
            var domain = inv.CreateStockGroup(sg.Name, parent, sg.Alias, sg.AddQuantities);
            domain.Gst = gst;
            journal.RecordStockGroup(domain);
            stockGroupId[sg.Id] = domain.Id;
            created++;
        }

        // 6) Stock categories — parents before children.
        foreach (var sc in OrderStockCategoriesParentsFirst(_model.Payload.StockCategories))
        {
            var target = StockCategoryTargets[sc.Id];
            if (target.IsDuplicate)
            {
                stockCategoryId[sc.Id] = t.FindStockCategoryByName(target.Name)!.Id;
                reused++;
                continue;
            }
            var parent = sc.ParentId is { } pid ? ResolveStockCategoryId(pid, stockCategoryId, t) : (Guid?)null;
            var domain = inv.CreateStockCategory(sc.Name, parent, sc.Alias);
            journal.RecordStockCategory(domain);
            stockCategoryId[sc.Id] = domain.Id;
            created++;
        }

        // 7) Godowns — parents before children; Main Location is predefined (reuse the seeded instance).
        foreach (var gd in OrderGodownsParentsFirst(_model.Payload.Godowns))
        {
            var target = GodownTargets[gd.Id];
            if (target.IsDuplicate)
            {
                godownId[gd.Id] = t.FindGodownByName(target.Name)!.Id;
                reused++;
                continue;
            }
            var parent = gd.ParentId is { } pid ? ResolveGodownId(pid, godownId, t) : (Guid?)null;
            var domain = inv.CreateGodown(gd.Name, parent, gd.Alias, gd.ThirdParty);
            journal.RecordGodown(domain);
            godownId[gd.Id] = domain.Id;
            created++;
        }

        // 8) Stock items.
        foreach (var i in _model.Payload.StockItems)
        {
            var target = StockItemTargets[i.Id];
            if (target.IsDuplicate)
            {
                var existing = t.FindStockItemByName(target.Name)!;
                if (_policy == DuplicatePolicy.MergeOpeningBalance)
                    MergeStockItemOpening(t, inv, existing, i.Id, godownId, journal);
                stockItemId[i.Id] = existing.Id;
                reused++;
                continue;
            }
            var domain = inv.CreateStockItem(i.Name,
                ResolveStockGroupId(i.StockGroupId, stockGroupId, t),
                ResolveUnitId(i.BaseUnitId, unitId, t),
                i.CategoryId is { } cid ? ResolveStockCategoryId(cid, stockCategoryId, t) : null,
                i.Alias, ParseEnum<StockValuationMethod>(i.ValuationMethod), i.HsnSacCode, i.IsTaxable,
                i.ReorderLevel, i.MinimumOrderQuantity, MoneyCodec.FromPaisaNullable(i.StandardCostPaisa));
            domain.Gst = BuildStockItemGst(i.Gst);
            // Phase 9 slice 1: mirror the item-GST guard into the import (the recurring Io-bypass defect class) — a
            // malformed cess/RSP block (e.g. RSP-factor mode with no declared RSP) throws here in pre-flight, so the
            // whole batch rejects all-or-nothing (Applied = false, target untouched) rather than persisting bad data.
            domain.Gst?.EnsureValid();
            // v16 batch switches (RQ-2) + v18 Set-Components (RQ-10) — plain model flags, carried verbatim. The
            // Set-Components flag is authoritative from the export; a BOM created below keeps it true (idempotent).
            domain.MaintainInBatches = i.MaintainInBatches;
            domain.TrackManufacturingDate = i.TrackManufacturingDate;
            domain.UseExpiryDates = i.UseExpiryDates;
            domain.SetComponents = i.SetComponents;
            // Phase 7 slice 1: the item's default §206C Nature-of-Goods, resolved via the re-minted map.
            domain.TcsNatureOfGoodsId = i.TcsNatureOfGoodsId is { } gn ? ResolveTcsNatureId(gn, tcsNatureId, t) : null;
            journal.RecordStockItem(domain);
            stockItemId[i.Id] = domain.Id;
            created++;
        }

        // 8b) Batch masters (Phase 6 Cluster 1; RQ-1). Each references a resolved stock item (+ optional godown),
        //     both created above. A batch is created only for a NEWLY-created item — a duplicate item reused under
        //     Skip already owns its batches (re-importing must not duplicate them); the item switches (Maintain/
        //     Track/Use-Expiry) ride along on the item created above and so need no separate reuse handling.
        foreach (var bm in _model.Payload.BatchMasters)
        {
            // Skip batches whose item was a reused duplicate (its batches already exist on the target).
            if (!stockItemId.TryGetValue(bm.StockItemId, out _) || IsReusedStockItem(bm.StockItemId)) continue;
            var batch = new BatchMaster(Guid.NewGuid(),
                ResolveStockItemId(bm.StockItemId, stockItemId, t), bm.BatchNumber,
                CompanyImportService.ParseDateOpt(bm.ManufacturingDate),
                CompanyImportService.ParseDateOpt(bm.ExpiryDate),
                ExpiryPeriod.Parse(bm.ExpiryPeriod),
                bm.GodownId is { } gid ? ResolveGodownId(gid, godownId, t) : null,
                bm.InwardQuantity,
                bm.InwardRatePaisa is { } rp ? MoneyCodec.FromPaisa(rp) : null);
            t.AddBatchMaster(batch);
            journal.RecordBatchMaster(batch);
        }

        // 8c) Bill-of-Materials masters (Phase 6 Cluster 2; RQ-9, DP-3). Each references a resolved finished-good
        //     item, resolved component items, and optional line godowns — all created above. A BOM is created only
        //     for a NEWLY-created finished good — a duplicate item reused under Skip already owns its BOMs (re-
        //     importing must not duplicate them). Routed through BomService so its guards run (item exists, name
        //     unique per item, components exist, ≥ 1 Component line) and the finished good's Set-Components flag is
        //     turned on (RQ-10). The BOM's own Guid is re-minted; FKs resolve by the DTO→target id maps.
        var bomService = new BomService(t);
        foreach (var bomDto in _model.Payload.BillsOfMaterials)
        {
            if (!stockItemId.TryGetValue(bomDto.StockItemId, out _) || IsReusedStockItem(bomDto.StockItemId)) continue;
            var lines = bomDto.Lines.Select(l => new BomLine(
                ParseEnum<BomLineType>(l.LineType),
                ResolveStockItemId(l.ComponentStockItemId, stockItemId, t),
                l.QuantityPerBlock,
                godownId: l.GodownId is { } gid ? ResolveGodownId(gid, godownId, t) : null,
                rate: l.RatePaisa is { } rp ? MoneyCodec.FromPaisa(rp) : null,
                percentOfFinishedGoodCost: l.PercentOfFinishedGoodCost)).ToList();
            var bom = bomService.CreateBom(
                ResolveStockItemId(bomDto.StockItemId, stockItemId, t), bomDto.Name, bomDto.UnitOfManufacture, lines);
            journal.RecordBillOfMaterials(bom);
            bomId[bomDto.Id] = bom.Id;
        }

        // 8d) Price Lists (Phase 6 slice 5; RQ-27) — append-only dated versions scoped to a (level, item) pair, both
        //     resolved above. The slab order is the list's own ascending order (preserved verbatim on export).
        foreach (var plDto in _model.Payload.PriceLists)
        {
            var slabs = plDto.Slabs
                .Select(s => new PriceListSlab(s.FromQty, s.ToQty, MoneyCodec.FromPaisa(s.RatePaisa), s.DiscountPercent))
                .ToList();
            var domain = new PriceList(Guid.NewGuid(),
                ResolvePriceLevelId(plDto.PriceLevelId, priceLevelId, t),
                ResolveStockItemId(plDto.StockItemId, stockItemId, t),
                CompanyImportService.ParseDate(plDto.ApplicableFrom), slabs);
            t.AddPriceList(domain);
            journal.RecordPriceList(domain);
        }

        // 8e) Reorder-Level definitions (Phase 6 slice 6; RQ-32) — per item / group / category; the target resolves
        //     by scope. Quantity-only (no money); the shared period + criteria govern both Advanced figures.
        foreach (var rd in _model.Payload.ReorderDefinitions)
        {
            var scope = ParseEnum<ReorderScope>(rd.Scope);
            var targetId = scope switch
            {
                ReorderScope.Item => ResolveStockItemId(rd.TargetId, stockItemId, t),
                ReorderScope.Group => ResolveStockGroupId(rd.TargetId, stockGroupId, t),
                ReorderScope.Category => ResolveStockCategoryId(rd.TargetId, stockCategoryId, t),
                _ => rd.TargetId,
            };
            var domain = new ReorderDefinition(Guid.NewGuid(), scope, targetId,
                rd.ReorderAdvanced, rd.ReorderQuantity, rd.MinQtyAdvanced, rd.MinOrderQuantity,
                rd.PeriodCount,
                rd.PeriodUnit is { } u ? ParseEnum<ExpiryPeriodUnit>(u) : null,
                rd.Criteria is { } cr ? ParseEnum<ReorderCriteria>(cr) : null);
            t.AddReorderDefinition(domain);
            journal.RecordReorderDefinition(domain);
        }

        // 9) Stock opening balances (only for newly-created items — a duplicate item's opening rode the merge path).
        foreach (var b in _model.Payload.StockOpeningBalances)
        {
            // Skip an opening allocation whose item was a reused duplicate under Skip (its opening already exists);
            // under MergeOpeningBalance the merge path added it.
            if (!stockItemId.TryGetValue(b.StockItemId, out var itemTargetId)) continue;
            if (IsReusedStockItem(b.StockItemId)) continue;

            var balance = inv.AddOpeningBalance(itemTargetId, ResolveGodownId(b.GodownId, godownId, t),
                b.Quantity, MoneyCodec.FromPaisa(b.RatePaisa), b.BatchLabel,
                CompanyImportService.ParseDateOpt(b.ManufacturingDate),
                CompanyImportService.ParseDateOpt(b.ExpiryDate));
            journal.RecordStockOpeningBalance(balance);
        }

        // 9b) Budgets — masters that reference resolved groups/ledgers; the "Primary Cost Category"-style seed does
        //     not apply here, so a budget is always created fresh (no predefined budgets exist).
        // 🔴 v70 (census 2.9): a budget's UnderId names a parent BUDGET (it named a group until v69, and this loop
        // resolved it through the GROUP map — a budget id there would have thrown "Group reference … could not be
        // resolved" and rolled the whole import back). Parents first, so a child's parent is already mapped; a
        // reused (same-name) budget maps to the target's own budget, whose parent is left as the target has it.
        var budgetId = new Dictionary<Guid, Guid>();
        foreach (var bd in TopoOrder(_model.Payload.Budgets, b => b.Id, b => b.UnderId))
        {
            var target = BudgetTargets[bd.Id];
            if (target.IsDuplicate)
            {
                if (t.FindBudgetByName(target.Name) is { } existingBudget) budgetId[bd.Id] = existingBudget.Id;
                reused++;
                continue;
            }
            // A pre-v70 document's GROUP parent becomes Primary (IV-328), exactly as the v69 -> v70 migration clears it.
            Guid? parentBudget = bd.UnderId is { } uid && !IsLegacyGroupBudgetParent(uid, t)
                ? budgetId.TryGetValue(uid, out var mapped) ? mapped
                  : t.FindBudget(uid)?.Id
                    ?? throw new InvalidOperationException($"Budget reference {uid} could not be resolved.")
                : null;
            var domain = new Budget(Guid.NewGuid(), bd.Name,
                CompanyImportService.ParseDate(bd.PeriodFrom), CompanyImportService.ParseDate(bd.PeriodTo),
                parentBudget);
            budgetId[bd.Id] = domain.Id;
            foreach (var bl in bd.Lines)
            {
                var type = ParseEnum<BudgetType>(bl.BudgetType);
                var amount = MoneyCodec.FromPaisa(bl.AmountPaisa);
                // v67 (census 2.9): THREE targets. The cost-centre arm is tested FIRST, for the same reason
                // BudgetMasterViewModel.AddLine tests it first — a cost-centre line has GroupId and LedgerId
                // both null, so without this arm it fell through to `bl.LedgerId!.Value` and aborted the
                // WHOLE import ("Nullable object must have a value"), not merely the budget.
                domain.AddLine(bl.CostCentreId is { } ccid
                    ? BudgetLine.ForCostCentre(ResolveCostCentreId(ccid, costCentreId, t), type, amount)
                    : bl.GroupId is { } gid
                        ? BudgetLine.ForGroup(ResolveGroupId(gid, groupId, t), type, amount)
                        : BudgetLine.ForLedger(ResolveLedgerId(bl.LedgerId!.Value, ledgerId, t), type, amount));
            }
            t.AddBudget(domain);
            journal.RecordBudget(domain);
            created++;
        }

        // 9c) Scenarios — reference resolved voucher types.
        foreach (var sc in _model.Payload.Scenarios)
        {
            var target = ScenarioTargets[sc.Id];
            if (target.IsDuplicate)
            {
                reused++;
                continue;
            }
            var domain = new Scenario(Guid.NewGuid(), sc.Name, sc.IncludeActuals,
                sc.IncludedTypeIds.Select(id => ResolveVoucherTypeId(id, voucherTypeId, t)),
                sc.ExcludedTypeIds.Select(id => ResolveVoucherTypeId(id, voucherTypeId, t)));
            t.AddScenario(domain);
            journal.RecordScenario(domain);
            created++;
        }

        // 9d) Attach POS retail-till configs (Phase 6 slice 7; DP-4) now that godowns + ledgers exist. Each config
        //     hangs off a newly-created POS Sales voucher type; its refs (default godown/party, tender-ledger map)
        //     resolve by name across companies. A rollback removes the owning voucher type, taking the config with it.
        foreach (var (domainType, pcDto) in posConfigWork)
        {
            var pc = new PosConfig
            {
                DefaultGodownId = pcDto.DefaultGodownId is { } g ? ResolveGodownId(g, godownId, t) : null,
                DefaultPartyId = pcDto.DefaultPartyId is { } p ? ResolveLedgerId(p, ledgerId, t) : null,
                PrintAfterSave = pcDto.PrintAfterSave,
                DefaultTitle = pcDto.DefaultTitle,
                Message1 = pcDto.Message1,
                Message2 = pcDto.Message2,
                Declaration = pcDto.Declaration,
            };
            foreach (var d in pcDto.TenderLedgerDefaults)
                pc.SetTenderLedgerDefault(ParseEnum<PosTenderType>(d.TenderType), ResolveLedgerId(d.LedgerId, ledgerId, t));
            domainType.PosConfig = pc;
        }

        // 10) Vouchers LAST — post through LedgerService so the full validator runs (balance, refs, pairing, stock,
        //     POS tender split).
        var posting = new LedgerService(t);
        var posted = 0;
        var voucherId = new Dictionary<Guid, Guid>();   // Phase 7 slice 3: DTO voucher id → re-minted target id (for challan links)
        foreach (var v in _model.Payload.Vouchers)
        {
            var domain = BuildVoucher(v, ledgerId, voucherTypeId, stockItemId, godownId,
                costCategoryId, costCentreId, currencyId, tdsNatureId, tcsNatureId, employeeId, payHeadId,
                unitId, t);
            // G-2: LEGACY cost-allocation strictness. A company-import file is a rehydration of books this
            // product already accepted — including under the superseded partition rule (see
            // CostAllocationStrictness) — so refusing to re-import our own export of an older company would
            // be data loss. Every other invariant still runs at full strength, and an allocation that foots
            // under NEITHER rule is still rejected. Lines admitted only by the legacy clause are listed by
            // CostAllocationDiagnostics.FindLegacyCrossCategoryLines after the import.
            posting.Post(domain, CostAllocationStrictness.Legacy);
            journal.RecordVoucher(domain);
            voucherId[v.Id] = domain.Id;
            posted++;
        }

        // 11) Inventory / order vouchers — post through InventoryPostingService (type-vs-content, Stock-Journal
        //     balance, no-negative-stock guards). They carry no accounting entry, so they post after accounting.
        //     Job Work In/Out Order vouchers post FIRST (a Material In/Out links them by id — RQ-48), so a Material
        //     voucher's order links resolve to an already-posted order. The DTO id → new domain id map backs that.
        var invPosting = new InventoryPostingService(t);
        var invVoucherId = new Dictionary<Guid, Guid>();

        void PostInventoryVoucher(InventoryVoucherDto iv)
        {
            var domain = BuildInventoryVoucher(iv, voucherTypeId, ledgerId, stockItemId, godownId, unitId, bomId, invVoucherId, t);
            invPosting.Post(domain);
            journal.RecordInventoryVoucher(domain);
            invVoucherId[iv.Id] = domain.Id;
            posted++;
        }

        foreach (var iv in _model.Payload.InventoryVouchers.Where(x => x.JobWorkOrder is not null))
            PostInventoryVoucher(iv);
        foreach (var iv in _model.Payload.InventoryVouchers.Where(x => x.JobWorkOrder is null))
            PostInventoryVoucher(iv);

        // 12) TDS deposit challans + their Stat-Payment-voucher links (Phase 7 slice 3). A challan is re-minted with a
        //     fresh Guid; its links resolve the DTO voucher id to the re-minted target voucher posted in step 10 (the
        //     Phase-6 carry-forward defect class — a new child silently dropped on export/import). Recorded in the
        //     journal so a rollback prunes them.
        var challanId = new Dictionary<Guid, Guid>();
        foreach (var chDto in _model.Payload.TdsChallans)
        {
            var challan = new TdsChallan(Guid.NewGuid(), chDto.ChallanNo, chDto.BsrCode,
                CompanyImportService.ParseDate(chDto.DepositDate), MoneyCodec.FromPaisa(chDto.AmountPaisa),
                chDto.Section, chDto.MinorHead);
            t.AddTdsChallan(challan);
            journal.RecordTdsChallan(challan);
            challanId[chDto.Id] = challan.Id;
        }
        foreach (var linkDto in _model.Payload.ChallanVoucherLinks)
        {
            if (!challanId.TryGetValue(linkDto.ChallanId, out var chId)) continue; // orphan link — challan not imported
            var vId = voucherId.TryGetValue(linkDto.VoucherId, out var mapped) ? mapped
                : t.FindVoucher(linkDto.VoucherId)?.Id;
            if (vId is null) continue; // orphan link — voucher not imported/present
            t.LinkChallanToVoucher(chId, vId.Value);
            journal.RecordChallanVoucherLink(new ChallanVoucherLink(chId, vId.Value));
        }

        // 13) TCS deposit challans + their Stat-Payment-voucher links (Phase 7 slice 6). The exact sibling of the TDS
        //     challan re-mint above: a fresh Guid per challan; each link resolves the DTO voucher id to the re-minted
        //     target voucher posted in step 10. Recorded in the journal so a rollback prunes them.
        var tcsChallanId = new Dictionary<Guid, Guid>();
        foreach (var chDto in _model.Payload.TcsChallans)
        {
            var challan = new TcsChallan(Guid.NewGuid(), chDto.ChallanNo, chDto.BsrCode,
                CompanyImportService.ParseDate(chDto.DepositDate), MoneyCodec.FromPaisa(chDto.AmountPaisa),
                chDto.CollectionCode, chDto.MinorHead);
            t.AddTcsChallan(challan);
            journal.RecordTcsChallan(challan);
            tcsChallanId[chDto.Id] = challan.Id;
        }
        foreach (var linkDto in _model.Payload.TcsChallanVoucherLinks)
        {
            if (!tcsChallanId.TryGetValue(linkDto.ChallanId, out var chId)) continue; // orphan link — challan not imported
            var vId = voucherId.TryGetValue(linkDto.VoucherId, out var mapped) ? mapped
                : t.FindVoucher(linkDto.VoucherId)?.Id;
            if (vId is null) continue; // orphan link — voucher not imported/present
            t.LinkTcsChallanToVoucher(chId, vId.Value);
            journal.RecordTcsChallanVoucherLink(new ChallanVoucherLink(chId, vId.Value));
        }

        // 14) RCM generated documents + §34-CDN links + GST-on-advance receipts (Phase 9 slice 2). Each is re-minted
        //     with a fresh Guid; its voucher/ledger references resolve the DTO id to the re-minted target
        //     (voucher/ledger maps built above), skipping an orphan whose voucher was not imported. Recorded in the
        //     journal so a rollback prunes them. CDN links + advance receipts stay empty until S2b.
        Guid? MapVoucher(Guid dtoId) =>
            voucherId.TryGetValue(dtoId, out var m) ? m : t.FindVoucher(dtoId)?.Id;
        Guid? MapVoucherOpt(Guid? dtoId) => dtoId is { } id ? MapVoucher(id) : null;
        Guid? MapLedgerOpt(Guid? dtoId) =>
            dtoId is { } id ? (ledgerId.TryGetValue(id, out var m) ? m : t.FindLedger(id)?.Id) : null;

        foreach (var d in _model.Payload.RcmDocuments)
        {
            if (MapVoucher(d.SourceVoucherId) is not { } src) continue; // orphan — source voucher not imported
            var doc = new RcmDocument(Guid.NewGuid(), ParseEnum<RcmDocumentKind>(d.Kind), src, d.SeriesNumber,
                CompanyImportService.ParseDate(d.DocDate), MapLedgerOpt(d.SupplierLedgerId));
            t.AddRcmDocument(doc);
            journal.RecordRcmDocument(doc);
        }
        // Phase 9 slice 4a: e-invoice IRP artefacts — re-minted with a fresh Guid; the source voucher resolves to the
        // re-minted target (orphans skipped). EInvoiceRecord.Rehydrate validates the invariant (a Generated record
        // requires an IRN) in pre-flight, so a malformed record rejects the whole batch (Applied = false; all-or-nothing).
        foreach (var r in _model.Payload.EInvoiceRecords)
        {
            if (MapVoucher(r.SourceVoucherId) is not { } src) continue; // orphan — source voucher not imported
            var record = EInvoiceRecord.Rehydrate(
                Guid.NewGuid(), src, r.DocumentNumberUpper, ParseEnum<EInvoiceStatus>(r.Status),
                r.Irn, r.AckNo, CompanyImportService.ParseDateOpt(r.AckDate), r.SignedQr,
                r.SignedJsonBase64 is { } b64 ? Convert.FromBase64String(b64) : null,
                CompanyImportService.ParseDateOpt(r.CancelledOn), r.CancelReasonCode, r.ErrorCode, r.ErrorMessage);
            t.AddEInvoiceRecord(record);
            journal.RecordEInvoiceRecord(record);
        }
        // Phase 9 slice 5: e-Way Bill artefacts — re-minted with a fresh Guid; the source voucher resolves to the
        // re-minted target (orphans skipped). EWayBillRecord.Rehydrate validates the invariant (a Generated record
        // requires an EWB number AND a validity) in pre-flight, so a malformed record rejects the whole batch (Applied =
        // false; all-or-nothing).
        foreach (var r in _model.Payload.EWayBillRecords)
        {
            if (MapVoucher(r.SourceVoucherId) is not { } src) continue; // orphan — source voucher not imported
            var record = EWayBillRecord.Rehydrate(
                Guid.NewGuid(), src, r.DocumentNumberUpper, ParseEnum<EWayStatus>(r.Status),
                r.SupplyType, r.SubSupplyType, r.DocType, r.ConsignmentValuePaisa,
                r.TransporterId, r.TransMode is { } tm ? ParseEnum<EWayTransportMode>(tm) : null, r.VehicleNumber,
                r.DistanceKm, r.TransportDocNo, r.ShipFromStateCode, r.ShipToStateCode, r.IsOverDimensionalCargo,
                r.ShipToGstin, r.ClosureRequested, CompanyImportService.ParseDateOpt(r.ClosedOn),
                r.EwbNumber, ParseDateTimeOffsetOpt(r.GeneratedAt), ParseDateTimeOffsetOpt(r.ValidUpto),
                CompanyImportService.ParseDateOpt(r.CancelledOn), r.CancelReasonCode, r.ErrorCode, r.ErrorMessage);
            t.AddEWayBillRecord(record);
            journal.RecordEWayBillRecord(record);
        }
        foreach (var l in _model.Payload.CreditDebitNoteLinks)
        {
            if (MapVoucher(l.CdnVoucherId) is not { } cdnv) continue; // orphan — CDN voucher not imported
            var link = new GstCreditDebitNoteLink(Guid.NewGuid(), cdnv, ParseEnum<CdnType>(l.CdnType),
                MapVoucherOpt(l.OriginalInvoiceVoucherId), l.OriginalInvoiceNumber,
                CompanyImportService.ParseDateOpt(l.OriginalInvoiceDate), l.ReasonCode, l.Is9BTarget);
            t.AddCreditDebitNoteLink(link);
            journal.RecordCreditDebitNoteLink(link);
        }
        foreach (var a in _model.Payload.AdvanceReceipts)
        {
            if (MapVoucher(a.ReceiptVoucherId) is not { } rv) continue; // orphan — receipt voucher not imported
            var adv = new GstAdvanceReceipt(Guid.NewGuid(), rv, a.IsService, MoneyCodec.FromPaisa(a.AdvanceAmountPaisa),
                a.RateBasisPoints, a.InterState, a.PlaceOfSupplyStateCode, MoneyCodec.FromPaisa(a.AdvanceTaxPaisa),
                MapVoucherOpt(a.AdjustedAgainstInvoiceVoucherId), MapVoucherOpt(a.RefundVoucherId));
            t.AddAdvanceReceipt(adv);
            journal.RecordAdvanceReceipt(adv);
        }

        // 15) Phase 9 slice 6: imported GSTR-2B/2A snapshots (owning their lines) + reconciliation results. CRITICAL
        //     divergence from S4/S5 (§7): snapshots + lines import UNCONDITIONALLY — they are external portal data, NOT
        //     orphans of a source voucher (the "in-2B-only" bucket is precisely a line with no booked purchase). Each
        //     snapshot + line is re-minted with a fresh Guid; a lineId map re-links the recon results. Only the recon
        //     matched_voucher_id is an OPTIONAL reference (MapVoucherOpt): a Matched/PartialMismatch result whose voucher
        //     is absent resolves to null → Gstr2bReconResult.Rehydrate fails the bucket invariant → the whole batch is
        //     rejected (all-or-nothing); an InPortalOnly result carries no voucher and imports cleanly. Recorded in the
        //     journal so a rollback prunes them.
        var reconLineId = new Dictionary<Guid, Guid>();
        foreach (var s in _model.Payload.Gstr2bSnapshots)
        {
            var lines = new List<Gstr2bLine>(s.Lines.Count);
            foreach (var l in s.Lines)
            {
                var newLineId = Guid.NewGuid();
                reconLineId[l.Id] = newLineId;
                lines.Add(new Gstr2bLine(
                    newLineId, l.SupplierGstin, l.SupplierTradeName, ParseEnum<Gstr2bDocType>(l.DocType), l.DocNumber,
                    l.DocNumberNorm, CompanyImportService.ParseDate(l.DocDate), l.PosStateCode, l.TaxableValuePaisa,
                    l.IgstPaisa, l.CgstPaisa, l.SgstPaisa, l.CessPaisa, l.ItcAvailable, l.ItcUnavailableReason,
                    l.ReverseCharge));
            }
            var snap = Gstr2bSnapshot.Rehydrate(
                Guid.NewGuid(), ParseEnum<GstStatementType>(s.StatementType), s.ReturnPeriod, s.RecipientGstin,
                CompanyImportService.ParseDateOpt(s.GeneratedOn), s.SourceFileHash,
                ParseDateTimeOffsetOpt(s.ImportedAt) ?? default, s.SummaryIgstPaisa, s.SummaryCgstPaisa,
                s.SummarySgstPaisa, s.SummaryCessPaisa, lines);
            t.AddGstr2bSnapshot(snap);
            journal.RecordGstr2bSnapshot(snap);
        }
        foreach (var rr in _model.Payload.Gstr2bReconResults)
        {
            // A recon result is a child of an imported 2B line — a dangling line ref is a malformed batch (reject).
            if (!reconLineId.TryGetValue(rr.LineId, out var lineId))
                throw new InvalidOperationException(
                    $"GSTR-2B reconciliation result references an unknown imported 2B line {rr.LineId}.");
            var result = Gstr2bReconResult.Rehydrate(
                Guid.NewGuid(), lineId, ParseEnum<ReconBucket>(rr.Bucket), MapVoucherOpt(rr.MatchedVoucherId),
                rr.TaxableVariancePaisa, rr.TaxVariancePaisa, rr.MatchPinned, ParseDateTimeOffsetOpt(rr.ReconciledAt));
            t.AddGstr2bReconResult(result);
            journal.RecordGstr2bReconResult(result);
        }
        // Phase 9 slice 6b: the offline IMS decisions re-link to the imported 2B lines through the SAME line-id remap.
        // A dangling line ref is a malformed batch (reject). Rehydrate runs the reversal-declaration invariant fail-fast
        // in pre-flight, so a malformed IMS action rejects the whole batch (all-or-nothing, RQ-23). Journalled for rollback.
        foreach (var ia in _model.Payload.ImsActions)
        {
            if (!reconLineId.TryGetValue(ia.LineId, out var lineId))
                throw new InvalidOperationException(
                    $"IMS action references an unknown imported 2B line {ia.LineId}.");
            var action = ImsAction.Rehydrate(
                Guid.NewGuid(), lineId, ParseEnum<ImsStatus>(ia.Status), ia.Remarks, ia.DeclaredReversalPaisa,
                ia.NoReversalDeclared, CompanyImportService.ParseDateOpt(ia.ActedOn));
            t.AddImsAction(action);
            journal.RecordImsAction(action);
        }

        // 16) Phase 9 slice 7: the electronic-ledger records (set-off lines, PMT-06 challans, DRC-03 payments, and —
        //     empty in S7a — ITC reversals). Unlike the S6 2B lines (external portal data that import unconditionally),
        //     each of these is the AUDIT of a posted voucher that is always co-exported — so a dangling voucher FK
        //     signals a corrupt batch and rejects the WHOLE import (all-or-nothing, RQ-23): RequireVoucher throws when a
        //     referenced voucher is absent. Each record is re-minted with a fresh Guid; intra-batch cross-refs
        //     (drc03_id, reclaim_of_id, source_line_id) resolve through the re-mint maps or reject. Journalled for rollback.
        Guid RequireVoucher(Guid dtoId) => MapVoucher(dtoId)
            ?? throw new InvalidOperationException(
                $"An electronic-ledger record references voucher {dtoId}, which is not in the import batch (corrupt batch).");

        foreach (var l in _model.Payload.GstSetoffLines)
        {
            var line = new GstSetoffLine(
                Guid.NewGuid(), RequireVoucher(l.VoucherId), l.Period, ParseEnum<GstTaxHead>(l.CreditHead),
                ParseEnum<GstTaxHead>(l.LiabilityHead), l.IsCash, l.AmountPaisa);
            t.AddGstSetoffLine(line);
            journal.RecordGstSetoffLine(line);
        }
        foreach (var ch in _model.Payload.GstChallans)
        {
            var challan = new GstChallan(
                Guid.NewGuid(), ch.Cpin, ch.Cin, ch.Brn, CompanyImportService.ParseDate(ch.DepositDate),
                ParseEnum<GstTaxHead>(ch.MajorHead), ParseEnum<GstMinorHead>(ch.MinorHead),
                MoneyCodec.FromPaisa(ch.AmountPaisa), RequireVoucher(ch.VoucherId), ch.InterestFlag);
            t.AddGstChallan(challan);
            journal.RecordGstChallan(challan);
        }
        var drc03IdMap = new Dictionary<Guid, Guid>();
        foreach (var d in _model.Payload.GstDrc03s)
        {
            var newId = Guid.NewGuid();
            drc03IdMap[d.Id] = newId;
            var drc03 = new GstDrc03(
                newId, d.Drc03Ref, d.Cause, d.Period, d.CgstPaisa, d.SgstPaisa, d.IgstPaisa, d.CessPaisa, d.InterestPaisa,
                d.Drc03aDemandRef, d.VoucherId is { } vid ? RequireVoucher(vid) : (Guid?)null,
                ParseDateTimeOffsetOpt(d.CreatedAt) ?? default);
            t.AddGstDrc03(drc03);
            journal.RecordGstDrc03(drc03);
        }
        var reversalIdMap = new Dictionary<Guid, Guid>();
        foreach (var r in _model.Payload.ItcReversals)
        {
            var newId = Guid.NewGuid();
            reversalIdMap[r.Id] = newId;
            Guid? reclaimOf = r.ReclaimOfId is { } rid
                ? (reversalIdMap.TryGetValue(rid, out var m) ? m
                    : throw new InvalidOperationException($"ITC reclaim references an unknown reversal {rid} (corrupt batch)."))
                : null;
            Guid? drc03 = r.Drc03Id is { } did
                ? (drc03IdMap.TryGetValue(did, out var dm) ? dm
                    : throw new InvalidOperationException($"ITC reversal references an unknown DRC-03 {did} (corrupt batch)."))
                : null;
            Guid? sourceLine = r.SourceLineId is { } slid
                ? (reconLineId.TryGetValue(slid, out var lm) ? lm
                    : throw new InvalidOperationException($"ITC reversal references an unknown 2B line {slid} (corrupt batch)."))
                : null;
            var reversal = new ItcReversal(
                newId, ParseEnum<ItcReversalRule>(r.Rule), r.Period, r.CgstPaisa, r.SgstPaisa, r.IgstPaisa, r.CessPaisa,
                r.D1BasisPaisa, r.D2BasisPaisa, MapVoucherOpt(r.SourceVoucherId), sourceLine,
                RequireVoucher(r.ReversalVoucherId), reclaimOf, drc03, ParseEnum<Table4bBucket>(r.Table4bBucket),
                ParseDateTimeOffsetOpt(r.CreatedAt) ?? default);
            t.AddItcReversal(reversal);
            journal.RecordItcReversal(reversal);
        }

        return (created, reused, posted);
    }

    private bool IsReusedStockItem(Guid dtoId) =>
        StockItemTargets.TryGetValue(dtoId, out var m) && m.IsDuplicate;

    // ---- company header + gst config ----

    private void ApplyCompanyHeader(Company t, ApplyJournal journal)
    {
        var c = _model.Company;
        journal.RecordCompanyHeader(t); // snapshot for rollback
        t.Name = c.Name;
        t.MailingName = c.MailingName ?? c.Name;
        t.Address = c.Address;
        if (c.Country is not null) t.Country = c.Country;
        t.State = c.State;
        t.Pin = c.Pin;
        t.FinancialYearStart = CompanyImportService.ParseDate(c.FinancialYearStart);
        t.BooksBeginFrom = CompanyImportService.ParseDate(c.BooksBeginFrom);
        // The supplier PIN reaches a printed tax invoice (W0-2a), so it gets the same six-digit floor the
        // recipient PIN has had since v45. Without this a canonical document carrying pin="abcdef" would
        // print "PIN: abcdef" on a statutory document.
        // 🔴 IT RUNS AFTER THE TWO DATES, NOT BEFORE THEM. EnsureValid also holds the books-begin ≥ year-start
        // invariant now, and calling it above the assignments checked the TARGET's dates instead of the
        // document's — so a canonical document carrying an impossible pair was applied unchecked and produced a
        // book that could be saved and never reopened.
        t.EnsureValid();
        if (c.BaseCurrencySymbol is not null) t.BaseCurrencySymbol = c.BaseCurrencySymbol;
        if (c.BaseCurrencyName is not null) t.BaseCurrencyName = c.BaseCurrencyName;
        t.DecimalPlaces = c.DecimalPlaces;
        if (c.DecimalUnitName is not null) t.DecimalUnitName = c.DecimalUnitName;

        // Phase 6 company feature toggles. The two plain flags are captured by the header snapshot for rollback.
        t.UseSeparateActualBilledQuantity = c.UseSeparateActualBilledQuantity;   // slice 4 (RQ-22)
        t.EnableMultiplePriceLevels = c.EnableMultiplePriceLevels;               // slice 5 (RQ-26)

        // v50 (NS-4) "Warn on Negative Stock Balance" — a plain flag, captured by the header snapshot for rollback.
        // The DTO's own initialiser is what makes a pre-v50 document arrive here as TRUE rather than false.
        t.WarnOnNegativeStock = c.WarnOnNegativeStock;

        // Phase 8 slice 1 Payroll F11 toggles — plain flags, captured by the header snapshot for rollback.
        t.PayrollEnabled = c.PayrollEnabled;
        t.PayrollStatutoryEnabled = c.PayrollStatutoryEnabled;
        // Phase 8 slice 7 §192 salary-TDS toggle — plain flag, captured by the header snapshot for rollback.
        t.SalaryTdsEnabled = c.SalaryTdsEnabled;

        // Phase 8 slice 4 Provident-Fund config — plain data holder, captured by the header snapshot for rollback.
        t.PfConfig = c.Pf is { } pf
            ? new PfConfig(pf.EpfRateBasisPoints, pf.EstablishmentCode, pf.CapWagesAtCeiling)
            : null;

        // Phase 8 slice 5 Employees'-State-Insurance config — plain data holder, captured by the header snapshot.
        t.EsiConfig = c.Esi is { } esi
            ? new EsiConfig(esi.EmployeeRateBasisPoints, esi.EmployerRateBasisPoints, esi.EmployerCode)
            : null;

        // Phase 8 slice 6 Professional-Tax config — plain data holder (config + editable slab tables), captured by
        // the header snapshot for rollback. Slab tables are rebuilt with fresh band objects preserving the exported
        // ids/bands/overrides.
        t.PtConfig = c.Pt is { } pt ? BuildPtConfig(pt) : null;

        // Phase 8 slice 9 Gratuity config — plain data holder, captured by the header snapshot for rollback.
        t.GratuityConfig = c.Gratuity is { } gr
            ? new GratuityConfig(
                MoneyCodec.FromPaisa(gr.CapPaisa),
                ParseEnum<GratuityWageBasis>(gr.WageBasis),
                ParseEnum<GratuityProvisionPopulation>(gr.Population))
            : null;

        // Phase 8 slice 9 statutory-Bonus config — plain data holder, captured by the header snapshot for rollback.
        t.BonusConfig = c.Bonus is { } bo
            ? new BonusConfig(
                bo.RateBasisPoints,
                MoneyCodec.FromPaisa(bo.CalculationCeilingPaisa),
                MoneyCodec.FromPaisa(bo.MinimumWagePaisa),
                bo.Prorate)
            : null;

        // Enable Job Order Processing through the engine (slice 8; RQ-45) so the seeded Material In/Out + Job Work
        // Order voucher types get their IsActive / UseForJobWork / AllowConsumption flags stamped exactly as the app
        // does — the export captures those stamped flags, so a reused seeded type reconciles without an overlay. The
        // prior state is recorded so a rollback fully restores both the company flag and the seeded type flags.
        if (c.EnableJobOrderProcessing != t.EnableJobOrderProcessing)
        {
            journal.RecordJobOrderProcessingBefore(t.EnableJobOrderProcessing);
            new JobWorkService(t).SetEnabled(c.EnableJobOrderProcessing);
        }
    }

    /// <summary>Builds a <see cref="PtConfig"/> from its DTO (Phase 8 slice 6), preserving the exported state /
    /// registration / wage basis and rebuilding every slab table (with its bands + month overrides).</summary>
    private static PtConfig BuildPtConfig(PtConfigDto pt)
    {
        var config = new PtConfig(pt.StateCode, pt.RegistrationNumber, ParseEnum<PtWageBasis>(pt.WageBasis));
        foreach (var s in pt.SlabTables)
        {
            var bands = s.Bands.Select(b => new PtSlabBand(
                MoneyCodec.FromPaisa(b.FromWagePaisa),
                b.ToWagePaisa is { } tw ? MoneyCodec.FromPaisa(tw) : (Money?)null,
                MoneyCodec.FromPaisa(b.MonthlyAmountPaisa),
                b.MonthOverrides.Select(o => new PtMonthOverride(o.Month, MoneyCodec.FromPaisa(o.AmountPaisa)))));
            config.AddSlabTable(new PtSlab(s.Id, s.StateCode, ParseEnum<PtGenderScope>(s.GenderScope), bands));
        }
        return config;
    }

    private static GstConfig BuildGstConfig(GstConfigDto g)
    {
        var config = new GstConfig
        {
            Enabled = true,
            Gstin = g.Gstin,
            HomeStateCode = g.HomeStateCode,
            RegistrationType = ParseEnum<GstRegistrationType>(g.RegistrationType),
            ApplicableFrom = CompanyImportService.ParseDateOpt(g.ApplicableFrom),
            Periodicity = ParseEnum<GstReturnPeriodicity>(g.Periodicity),
            // Phase 9 slice 3: composition sub-type + opt-in date. A malformed sub-type throws in pre-flight (ParseEnum)
            // ⇒ Applied = false, target untouched (all-or-nothing). GstConfig.EnsureValid then enforces the sub-type +
            // GSTIN presence for a Composition config.
            CompositionSubType = g.CompositionSubType is { } st ? ParseEnum<CompositionSubType>(st) : null,
            CompositionOptInDate = CompanyImportService.ParseDateOpt(g.CompositionOptInDate),
            // Phase 9 slice 4a: NON-SECRET e-invoice / B2C-QR / connector-mode config. No NIC credential is imported —
            // it is not in the DTO (ER-16). A malformed enum/date throws in pre-flight ⇒ all-or-nothing (RQ-23).
            EInvoicingEnabled = g.EInvoicingEnabled,
            EInvoiceApplicableFrom = CompanyImportService.ParseDateOpt(g.EInvoiceApplicableFrom),
            EInvoiceAatoThreshold = MoneyCodec.FromPaisa(g.EInvoiceAatoThresholdPaisa),
            EInvoiceApplicabilityOverride = g.EInvoiceApplicabilityOverride,
            ExemptionClasses = ParseEnum<EInvoiceExemptionClass>(g.EInvoiceExemptionClasses),
            ReportingAgeLimitApplies = g.EInvoiceReportingAgeApplies,
            ConnectorMode = ParseEnum<GstConnectorMode>(g.ConnectorMode),
            B2cDynamicQrEnabled = g.B2cDynamicQrEnabled,
            B2cQrAatoThreshold = MoneyCodec.FromPaisa(g.B2cQrAatoThresholdPaisa),
            B2cQrUpiId = g.B2cQrUpiId,
            B2cQrPayeeName = g.B2cQrPayeeName,
            // Phase 9 slice 5: NON-SECRET e-Way Bill config. No NIC credential is imported — it is not in the DTO
            // (ER-16). A malformed enum/date throws in pre-flight ⇒ all-or-nothing (RQ-23).
            EWayBillEnabled = g.EWayBillEnabled,
            EWayApplicableFrom = CompanyImportService.ParseDateOpt(g.EWayApplicableFrom),
            EWayThreshold = MoneyCodec.FromPaisa(g.EWayThresholdPaisa),
            ConsignmentBasis = ParseEnum<EWayConsignmentBasis>(g.ConsignmentBasis),
            EWayIntraStateApplicable = g.EWayIntraStateApplicable,
            // Phase 9 slice 6: the GSTR-2B reconciliation tolerance (defaults ⇒ byte-identical when off, ER-13; finding #5).
            ReconValueTolerance = MoneyCodec.FromPaisa(g.ReconValueTolerancePaisa),
            ReconDateWindowDays = g.ReconDateWindowDays,
            // v51 (WF-1): the company-level default GST block + the two source-order options. The DTO's own
            // initialisers are what make a pre-v51 document arrive here as LedgerFirst rather than as a guess — see
            // GstConfigDto for why LedgerFirst, and not the migration's StockItemFirst, is right on an IMPORT path.
            DefaultGst = BuildMasterGst(g.DefaultGst),
            SourceOfHsnSacDetails = ParseEnum<GstDetailSource>(g.SourceOfHsnSacDetails),
            SourceOfGstRate = ParseEnum<GstDetailSource>(g.SourceOfGstRate),
        };
        // NOTE: the company default block is NOT re-validated here. GstConfig.EnsureValid already calls
        // DefaultGst.EnsureValid, and that is the guard this path relies on — a second call here would be a
        // duplicate that no test can distinguish from its absence. The Stock Group and Group blocks above DO need
        // their own explicit calls: neither master has an aggregate EnsureValid that the import runs.
        // Phase 9 slice 5: preserve the exported per-state e-Way threshold overrides (fresh ids). A malformed row throws
        // here in pre-flight ⇒ Applied = false, the target company untouched (all-or-nothing).
        foreach (var t in g.EWayStateThresholds)
            config.AddEWayStateThreshold(new EWayStateThreshold(
                Guid.NewGuid(), t.StateCode, ParseEnum<EWayTransactionType>(t.TxnType), MoneyCodec.FromPaisa(t.ThresholdPaisa)));
        // Preserve the exported slabs (EnableGst only seeds defaults when none are present).
        foreach (var s in g.RateSlabs)
            config.AddRateSlab(new GstRateSlab(Guid.NewGuid(), s.RateBasisPoints, s.Label, s.IsPredefined));
        // Phase 9 slice 1: preserve the exported dated rate-history + Compensation-Cess windows (fresh ids). A
        // malformed row throws here in pre-flight ⇒ Applied = false, the target company untouched (all-or-nothing).
        foreach (var h in g.RateHistory)
            config.AddRateHistory(new GstRateHistoryEntry(
                Guid.NewGuid(), h.HsnSac, h.RateBasisPoints, ParseEnum<GstRateClass>(h.RateClass),
                CompanyImportService.ParseDate(h.EffectiveFrom), CompanyImportService.ParseDateOpt(h.EffectiveTo),
                ParseEnum<GstValuationBasis>(h.ValuationBasis), h.Label, h.IsPredefined));
        foreach (var c in g.CessRates)
            config.AddCessRate(new GstCessRate(
                Guid.NewGuid(), c.HsnSac, ParseEnum<CessValuationMode>(c.ValuationMode), c.CessRateBasisPoints,
                MoneyCodec.FromPaisa(c.CessPerUnitPaisa), c.CessRspFactorMillis,
                CompanyImportService.ParseDate(c.EffectiveFrom), CompanyImportService.ParseDateOpt(c.EffectiveTo),
                c.Label, c.IsPredefined));
        // Phase 9 slice 2: preserve the exported reverse-charge categories. The category id is PRESERVED (not re-minted)
        // so a stock item / S-P ledger's RcmCategoryId link resolves after import (the config is replaced wholesale by
        // EnableGst, so there is no collision with an existing company's categories).
        foreach (var c in g.RcmCategories)
            config.AddRcmCategory(new RcmCategory(
                c.Id, c.Notification, ParseEnum<RcmStream>(c.Stream), c.SupplyNature, ParseEnum<GstSupplyType>(c.SupplyType),
                c.HsnSac, c.RateBasisPoints, ParseEnum<RcmParty>(c.SupplierQualifier), ParseEnum<RcmParty>(c.RecipientQualifier),
                CompanyImportService.ParseDate(c.EffectiveFrom), CompanyImportService.ParseDateOpt(c.EffectiveTo),
                c.Label, c.IsPredefined));
        return config;
    }

    /// <summary>Builds a <see cref="TdsConfig"/> from its DTO (Phase 7 slice 1), preserving the exported
    /// Nature-of-Payment masters with FRESH ids and returning the DTO-id → new-id map so a ledger's default-nature
    /// reference resolves across companies.</summary>
    private static (TdsConfig Config, Dictionary<Guid, Guid> NatureIdMap) BuildTdsConfig(TdsConfigDto g)
    {
        var config = new TdsConfig
        {
            Enabled = true, Tan = g.Tan, DeductorType = ParseEnum<DeductorType>(g.DeductorType),
            ResponsiblePersonName = g.ResponsiblePersonName, ResponsiblePersonPan = g.ResponsiblePersonPan,
            ResponsiblePersonDesignation = g.ResponsiblePersonDesignation, ResponsiblePersonAddress = g.ResponsiblePersonAddress,
            SurchargeApplicable = g.SurchargeApplicable, CessApplicable = g.CessApplicable,
            Periodicity = ParseEnum<TdsTcsPeriodicity>(g.Periodicity),
            ApplicableFrom = CompanyImportService.ParseDateOpt(g.ApplicableFrom),
        };
        var map = new Dictionary<Guid, Guid>();
        foreach (var n in g.NaturesOfPayment)
        {
            var nature = new NatureOfPayment(Guid.NewGuid(), n.SectionCode, n.Name, n.RateWithPanBp, n.RateWithoutPanBp,
                n.FvuSectionCode,
                singleTransactionThreshold: n.SingleThresholdPaisa is { } s ? MoneyCodec.FromPaisa(s) : null,
                cumulativeThreshold: n.CumulativeThresholdPaisa is { } c ? MoneyCodec.FromPaisa(c) : null,
                effectiveFrom: CompanyImportService.ParseDateOpt(n.EffectiveFrom), isPredefined: n.IsPredefined,
                natureOfRemittance: n.NatureOfRemittance,   // census 6.28 clause (i), v71
                // census 6.28 clause (ii), v72 — the dated rate lines, verbatim
                rateHistory: n.RateHistory?.Select(l => new NatureOfPaymentRateLine(
                    CompanyImportService.ParseDateOpt(l.ApplicableFrom)
                        ?? throw new InvalidOperationException(
                            $"Nature of Payment '{n.SectionCode}' has a rate line with no Applicable-from date."),
                    l.RateWithPanBp, l.RateWithoutPanBp,
                    l.SingleThresholdPaisa is { } ls ? MoneyCodec.FromPaisa(ls) : null,
                    l.CumulativeThresholdPaisa is { } lc ? MoneyCodec.FromPaisa(lc) : null)),
                allowTransporterCategory: n.AllowTransporterCategory);   // T2-188, v73
            config.AddNatureOfPayment(nature);
            map[n.Id] = nature.Id;
        }
        return (config, map);
    }

    /// <summary>Builds a <see cref="TcsConfig"/> from its DTO (Phase 7 slice 1), preserving the exported
    /// Nature-of-Goods masters with FRESH ids and returning the DTO-id → new-id map.</summary>
    private static (TcsConfig Config, Dictionary<Guid, Guid> NatureIdMap) BuildTcsConfig(TcsConfigDto g)
    {
        var config = new TcsConfig
        {
            Enabled = true, Tan = g.Tan, CollectorType = ParseEnum<DeductorType>(g.CollectorType),
            ResponsiblePersonName = g.ResponsiblePersonName, ResponsiblePersonPan = g.ResponsiblePersonPan,
            ResponsiblePersonDesignation = g.ResponsiblePersonDesignation, ResponsiblePersonAddress = g.ResponsiblePersonAddress,
            SurchargeApplicable = g.SurchargeApplicable, CessApplicable = g.CessApplicable,
            Periodicity = ParseEnum<TdsTcsPeriodicity>(g.Periodicity),
            ApplicableFrom = CompanyImportService.ParseDateOpt(g.ApplicableFrom),
        };
        var map = new Dictionary<Guid, Guid>();
        foreach (var n in g.NaturesOfGoods)
        {
            var nature = new NatureOfGoods(Guid.NewGuid(), n.CollectionCode, n.Name, n.RateWithPanBp, n.RateWithoutPanBp,
                n.FvuCode,
                threshold: n.ThresholdPaisa is { } th ? MoneyCodec.FromPaisa(th) : null,
                baseIncludesGst: n.BaseIncludesGst,
                effectiveFrom: CompanyImportService.ParseDateOpt(n.EffectiveFrom), isPredefined: n.IsPredefined,
                isLegacy: n.IsLegacy, legacyCutoff: CompanyImportService.ParseDateOpt(n.LegacyCutoff),
                // census 6.36, v72 — the dated rate lines, verbatim
                rateHistory: n.RateHistory?.Select(l => new NatureOfGoodsRateLine(
                    CompanyImportService.ParseDateOpt(l.ApplicableFrom)
                        ?? throw new InvalidOperationException(
                            $"Nature of Goods '{n.CollectionCode}' has a rate line with no Applicable-from date."),
                    l.RateWithPanBp, l.RateWithoutPanBp,
                    l.ThresholdPaisa is { } lt ? MoneyCodec.FromPaisa(lt) : null)));
            config.AddNatureOfGoods(nature);
            map[n.Id] = nature.Id;
        }
        return (config, map);
    }

    // ---- voucher assembly ----

    private Voucher BuildVoucher(
        VoucherDto v,
        Dictionary<Guid, Guid> ledgerId,
        Dictionary<Guid, Guid> voucherTypeId,
        Dictionary<Guid, Guid> stockItemId,
        Dictionary<Guid, Guid> godownId,
        Dictionary<Guid, Guid> costCategoryId,
        Dictionary<Guid, Guid> costCentreId,
        Dictionary<Guid, Guid> currencyId,
        Dictionary<Guid, Guid> tdsNatureId,
        Dictionary<Guid, Guid> tcsNatureId,
        Dictionary<Guid, Guid> employeeId,
        Dictionary<Guid, Guid> payHeadId,
        Dictionary<Guid, Guid> unitId,
        Company t)
    {
        var lines = v.Lines.Select(l => new EntryLine(
            ResolveLedgerId(l.LedgerId, ledgerId, t),
            MoneyCodec.FromPaisa(l.AmountPaisa),
            ParseEnum<DrCr>(l.Side),
            billAllocations: l.BillAllocations.Count == 0 ? null : l.BillAllocations.Select(BuildBillAllocation).ToList(),
            costAllocations: l.CostAllocations.Count == 0 ? null
                : l.CostAllocations.Select(a => BuildCostAllocation(a, costCategoryId, costCentreId, t)).ToList(),
            bankAllocation: BuildBankAllocation(l.BankAllocation),
            forex: BuildForex(l.Forex, currencyId, t),
            gst: BuildGstLineTax(l.Gst),
            tds: BuildTdsLineTax(l.Tds, tdsNatureId, ledgerId, t),
            tcs: BuildTcsLineTax(l.Tcs, tcsNatureId, ledgerId, t),
            payroll: BuildPayrollLineDetail(l.Payroll, employeeId, payHeadId, t),
            narration: l.Narration));   // census 5.11 (v68)

        var invLines = v.InventoryLines.Count == 0
            ? null
            : v.InventoryLines.Select(il => new VoucherInventoryLine(
                ResolveStockItemId(il.StockItemId, stockItemId, t),
                ResolveGodownId(il.GodownId, godownId, t),
                il.Quantity, MoneyCodec.FromPaisa(il.RatePaisa),
                ParseEnum<StockDirection>(il.Direction), il.BatchLabel,
                // Phase 6 slice 4: Billed defaults to Actual when null (feature off ⇒ byte-identical, ER-13).
                billedQuantity: il.BilledQuantity,
                // WI-10 Gap 2: the line unit, re-mapped onto the TARGET company's unit (the same resolver the
                // pure-stock allocations use). null ⇒ the item's base unit ⇒ byte-identical (ER-13).
                unitId: il.UnitId is { } uid ? ResolveUnitId(uid, unitId, t) : null,
                // Census 9.8 / 9.7 — the two tracking strings, verbatim and NOT re-mapped. They are
                // deliberately not foreign keys (see InventoryAllocation.TrackingNumber), so there is no id
                // to resolve; re-mapping them would invent a link the operator never typed. Without this the
                // import silently erased every bill-to-note link in the exported company.
                trackingNumber: il.TrackingNumber,
                costTrackingNumber: il.CostTrackingNumber,
                // T2-11 (v74): the keyed terms, verbatim. The line refuses a pair that does not produce its rate.
                listRate: il.ListRatePaisa is { } lp ? MoneyCodec.FromPaisa(lp) : null,
                discountPercent: il.DiscountPercent)).ToList();

        // Phase 6 slice 7: POS payment tenders (empty for every non-POS voucher). The tender ledgers resolve by name.
        var posTenders = v.PosTenders.Count == 0
            ? null
            : v.PosTenders.Select(pt => new PosTender(
                ParseEnum<PosTenderType>(pt.TenderType),
                ResolveLedgerId(pt.LedgerId, ledgerId, t),
                MoneyCodec.FromPaisa(pt.AmountPaisa),
                pt.TenderedPaisa is { } td ? MoneyCodec.FromPaisa(td) : null,
                pt.ChangePaisa is { } ch ? MoneyCodec.FromPaisa(ch) : null,
                pt.CardNo, pt.BankName, pt.ChequeNo)).ToList();

        var built = new Voucher(
            Guid.NewGuid(), ResolveVoucherTypeId(v.TypeId, voucherTypeId, t),
            CompanyImportService.ParseDate(v.Date), lines, v.Number, v.Narration,
            v.PartyId is { } pid ? ResolveLedgerId(pid, ledgerId, t) : null,
            v.Cancelled, v.Optional, v.PostDated, CompanyImportService.ParseDateOpt(v.ApplicableUpto),
            invLines, posTenders,
            // v48 (numbering S5): the counterparty reference carries across the import (the mandatory Io mirror).
            referenceNo: v.ReferenceNo, referenceDate: CompanyImportService.ParseDateOpt(v.ReferenceDate),
            // v49: the accounting-invoice (service-invoice) flag carries across too, so an imported service invoice
            // still prints as the tax invoice it was issued as. false for every other voucher (ER-13).
            isAccountingInvoice: v.IsAccountingInvoice);
        built.IsImportOfGoods = v.IsImportOfGoods;   // v75 (T2-212): the import-of-goods flag carries across too
        // v76 (T2-212 (5)): the annual-computation mark carries across by name; absent reads "not marked".
        if (v.GstAnnualOverride is { } mark) built.GstAnnualOverride = ParseEnum<GstAnnualOverride>(mark);
        return built;
    }

    private static BillAllocation BuildBillAllocation(BillAllocationDto a) => new(
        ParseEnum<BillRefType>(a.RefType), a.Name, MoneyCodec.FromPaisa(a.AmountPaisa),
        CompanyImportService.ParseDateOpt(a.DueDate), a.CreditPeriodDays);

    /// <summary>Micros ("× 1,000,000") → exact decimal (mirrors the SQLite forex/rate scale).</summary>
    private const decimal MicroScale = 1_000_000m;
    private static decimal FromMicro(long micro) => micro / MicroScale;

    private static CostAllocation BuildCostAllocation(
        CostAllocationDto a, Dictionary<Guid, Guid> costCategoryId, Dictionary<Guid, Guid> costCentreId, Company t) =>
        new(ResolveCostCategoryId(a.CategoryId, costCategoryId, t),
            ResolveCostCentreId(a.CentreId, costCentreId, t), MoneyCodec.FromPaisa(a.AmountPaisa));

    private static BankAllocation? BuildBankAllocation(BankAllocationDto? b) => b is null ? null : new BankAllocation(
        ParseEnum<BankTransactionType>(b.TransactionType), b.InstrumentNumber,
        CompanyImportService.ParseDateOpt(b.InstrumentDate), CompanyImportService.ParseDateOpt(b.BankDate));

    private static ForexInfo? BuildForex(ForexDto? f, Dictionary<Guid, Guid> currencyId, Company t) => f is null ? null
        : new ForexInfo(ResolveCurrencyId(f.CurrencyId, currencyId, t),
            MoneyCodec.FromPaisa(f.ForexAmountPaisa), FromMicro(f.RateMicro));

    private static GstLineTax? BuildGstLineTax(GstLineTaxDto? g) => g is null ? null : new GstLineTax(
        ParseEnum<GstTaxHead>(g.TaxHead), g.RateBasisPoints, MoneyCodec.FromPaisa(g.TaxableValuePaisa),
        // Phase 9 slice 2: reverse-charge tag. Phase 9 slice 7: the set-off / reversal adjustment tag.
        isReverseCharge: g.IsReverseCharge,
        rcmScheme: g.RcmScheme is { } s ? ParseEnum<RcmItcScheme>(s) : null,
        adjustment: g.Adjustment is { } adj ? ParseEnum<GstAdjustmentKind>(adj) : null);

    /// <summary>Rebuilds a line's payroll detail (Phase 8 slice 3), re-mapping the source employee + pay-head ids
    /// into the target company's re-minted ids so the per-employee salary breakdown reconciles across companies
    /// (paisa- and count-exact). Null for a non-payroll line; the pay head is null for the net Salary-Payable line.</summary>
    private static PayrollLineDetail? BuildPayrollLineDetail(
        PayrollLineDto? d, Dictionary<Guid, Guid> employeeId, Dictionary<Guid, Guid> payHeadId, Company t) =>
        d is null ? null : new PayrollLineDetail(
            ResolveEmployeeId(d.EmployeeId, employeeId, t),
            d.PayHeadId is { } ph ? ResolvePayHeadId(ph, payHeadId, t) : null,
            ParseEnum<PayrollLineCategory>(d.Category),
            MoneyCodec.FromPaisa(d.AmountPaisa));

    /// <summary>Rebuilds a line's TDS withholding detail (Phase 7 slice 2), re-mapping the source nature id and
    /// deductee-ledger id into the target company's re-minted ids so the withholding reconciles across companies
    /// (paisa- and count-exact). Null for a non-TDS line.</summary>
    private static TdsLineTax? BuildTdsLineTax(
        TdsLineTaxDto? d, Dictionary<Guid, Guid> tdsNatureId, Dictionary<Guid, Guid> ledgerId, Company t) =>
        d is null ? null : new TdsLineTax(
            ResolveTdsNatureId(d.NatureId, tdsNatureId, t), d.SectionCode,
            MoneyCodec.FromPaisa(d.AssessableValuePaisa), d.RateBasisPoints,
            MoneyCodec.FromPaisa(d.TdsAmountPaisa),
            ResolveLedgerId(d.DeducteeLedgerId, ledgerId, t), d.PanApplied,
            d.ExemptInLieuOfPan);   // T2-188, v73

    /// <summary>Rebuilds a line's TCS collection detail (Phase 7 slice 5; the additive mirror of the TDS carve-out),
    /// re-mapping the source Nature-of-Goods id and collectee-ledger id into the target company's re-minted ids so
    /// the collection reconciles across companies (paisa- and count-exact). Null for a non-TCS line.</summary>
    private static TcsLineTax? BuildTcsLineTax(
        TcsLineTaxDto? d, Dictionary<Guid, Guid> tcsNatureId, Dictionary<Guid, Guid> ledgerId, Company t) =>
        d is null ? null : new TcsLineTax(
            ResolveTcsNatureId(d.NatureId, tcsNatureId, t), d.CollectionCode,
            MoneyCodec.FromPaisa(d.AssessableValuePaisa), d.RateBasisPoints,
            MoneyCodec.FromPaisa(d.TcsAmountPaisa),
            ResolveLedgerId(d.CollecteeLedgerId, ledgerId, t), d.PanApplied);

    private static InterestParameters? BuildInterest(InterestParametersDto? i) => i is null ? null : new InterestParameters(
        i.Enabled, i.RatePercent, ParseEnum<InterestPer>(i.Per), ParseEnum<InterestOnBalance>(i.OnBalance),
        ParseEnum<InterestApplicability>(i.Applicability), CompanyImportService.ParseDateOpt(i.CalculateFrom),
        ParseEnum<InterestStyle>(i.Style), ParseEnum<InterestRoundingMethod>(i.RoundingMethod), i.RoundingDecimals);

    // ---- inventory / order voucher assembly (engine-routed via InventoryPostingService) ----

    private InventoryVoucher BuildInventoryVoucher(
        InventoryVoucherDto v,
        Dictionary<Guid, Guid> voucherTypeId,
        Dictionary<Guid, Guid> ledgerId,
        Dictionary<Guid, Guid> stockItemId,
        Dictionary<Guid, Guid> godownId,
        Dictionary<Guid, Guid> unitId,
        Dictionary<Guid, Guid> bomId,
        Dictionary<Guid, Guid> invVoucherId,
        Company t)
    {
        var typeId = ResolveVoucherTypeId(v.TypeId, voucherTypeId, t);
        var date = CompanyImportService.ParseDate(v.Date);
        var party = v.PartyId is { } pid ? ResolveLedgerId(pid, ledgerId, t) : (Guid?)null;

        InventoryAllocation MapAlloc(InventoryAllocationDto a) => new(
            ResolveStockItemId(a.StockItemId, stockItemId, t), ResolveGodownId(a.GodownId, godownId, t),
            a.Quantity, ParseEnum<StockDirection>(a.Direction),
            a.RatePaisa is { } rp ? MoneyCodec.FromPaisa(rp) : null, a.BatchLabel,
            a.UnitId is { } uid ? ResolveUnitId(uid, unitId, t) : null,
            // Census 9.8 / 9.7 — the note side, verbatim. See the item-line comment above.
            a.TrackingNumber, a.CostTrackingNumber);

        // Reconstruct EVERY part verbatim (Phase 6: additional-cost lines, Job Work order payload, order links) and
        // rehydrate through FromStorage, then post through the engine (InventoryPostingService validates the
        // content-vs-base-type, Stock-Journal / Material balance, and the no-negative-stock guard). This preserves
        // the Stock-Journal-vs-Material distinction (both carry source + destination) without a lossy shape guess.
        var source = v.Allocations.Select(MapAlloc).ToList();
        var destination = v.DestinationAllocations.Select(MapAlloc).ToList();
        var orderLines = v.OrderLines.Select(l => new OrderLine(
            ResolveStockItemId(l.StockItemId, stockItemId, t), ResolveGodownId(l.GodownId, godownId, t),
            l.Quantity, l.RatePaisa is { } rp ? MoneyCodec.FromPaisa(rp) : null)).ToList();
        var physicalLines = v.PhysicalLines.Select(l => new PhysicalStockLine(
            ResolveStockItemId(l.StockItemId, stockItemId, t), ResolveGodownId(l.GodownId, godownId, t),
            l.CountedQuantity, l.BatchLabel)).ToList();

        // Additional-cost lines (Phase 6 slice 3; RQ-20) on a Stock-Journal transfer — resolve the cost ledger.
        var additionalCostLines = v.AdditionalCostLines.Select(a => new AdditionalCostLine(
            ResolveLedgerId(a.LedgerId, ledgerId, t), MoneyCodec.FromPaisa(a.AmountPaisa))).ToList();

        // Job Work In/Out Order payload (Phase 6 slice 8; RQ-47) — finished good + tracked component lines.
        var jobWorkOrder = v.JobWorkOrder is { } j ? BuildJobWorkOrder(j, stockItemId, godownId, bomId, t) : null;

        // Material In/Out order links (Phase 6 slice 8; RQ-48) — each is a source Job Work Order voucher's id,
        // resolved to its already-posted target voucher (order vouchers are posted first).
        var orderLinks = v.OrderLinks.Select(id => invVoucherId.TryGetValue(id, out var did) ? did
            : t.FindInventoryVoucher(id)?.Id
            ?? throw new InvalidOperationException($"Material voucher references unknown Job Work order {id}.")).ToList();

        var imported = InventoryVoucher.FromStorage(Guid.NewGuid(), typeId, date,
            source, destination, orderLines, physicalLines,
            v.Number, v.Narration, party, v.Cancelled, v.PostDated,
            additionalCostLines, jobWorkOrder, orderLinks);
        imported.Optional = v.Optional;   // v69 (census 5.7): Ctrl+L on a stock/order voucher
        return imported;
    }

    private JobWorkOrder BuildJobWorkOrder(
        JobWorkOrderDto j,
        Dictionary<Guid, Guid> stockItemId,
        Dictionary<Guid, Guid> godownId,
        Dictionary<Guid, Guid> bomId,
        Company t)
    {
        var lines = j.Lines.Select(l => new JobWorkOrderLine(
            ResolveStockItemId(l.ComponentStockItemId, stockItemId, t),
            ParseEnum<JobWorkComponentTrack>(l.Track),
            l.Quantity,
            l.GodownId is { } g ? ResolveGodownId(g, godownId, t) : null,
            CompanyImportService.ParseDateOpt(l.DueDate),
            l.RatePaisa is { } r ? MoneyCodec.FromPaisa(r) : null)).ToList();

        return new JobWorkOrder(
            ParseEnum<JobWorkDirection>(j.Direction), j.OrderNo,
            ResolveStockItemId(j.FinishedGoodStockItemId, stockItemId, t), j.FinishedGoodQuantity, lines,
            finishedGoodRate: j.FinishedGoodRatePaisa is { } fr ? MoneyCodec.FromPaisa(fr) : null,
            finishedGoodDueDate: CompanyImportService.ParseDateOpt(j.FinishedGoodDueDate),
            finishedGoodGodownId: j.FinishedGoodGodownId is { } fgg ? ResolveGodownId(fgg, godownId, t) : null,
            trackingComponents: j.TrackingComponents,
            // Provenance BOM link (Slice-2), resolved to the re-minted target BOM id.
            fillComponentsBomId: j.FillComponentsBomId is { } b
                ? (bomId.TryGetValue(b, out var bid) ? bid : t.FindBillOfMaterials(b)?.Id
                    ?? throw new InvalidOperationException($"Job Work order references unknown Bill of Materials {b}."))
                : null,
            durationOfProcess: j.DurationOfProcess, natureOfProcessing: j.NatureOfProcessing);
    }

    /// <summary>Materialises the v45 party Mailing Details block; <c>null</c> stays <c>null</c>, so a document
    /// exported before v45 (or from a company with no party addresses) imports to exactly the same ledger it did
    /// before. Carries no State — the party State arrives on the partyGst block, the single place-of-supply
    /// driver — and is validated fail-fast so a malformed PIN rejects the batch instead of persisting.</summary>
    private static PartyMailingDetails? BuildPartyMailing(PartyMailingDto? m)
    {
        if (m is null) return null;
        var block = new PartyMailingDetails
        {
            MailingName = m.MailingName, Address = m.Address, Country = m.Country, Pincode = m.Pincode,
        };
        block.Normalize();
        block.EnsureValid();
        return block.IsEmpty ? null : block;
    }

    private static PartyGstDetails? BuildPartyGst(PartyGstDto? p) => p is null ? null : new PartyGstDetails
    {
        RegistrationType = ParseEnum<GstRegistrationType>(p.RegistrationType),
        Gstin = p.Gstin,
        StateCode = p.StateCode,
        // Phase 9 slice 2: reverse-charge qualifiers.
        IsPromoter = p.IsPromoter,
        IsBodyCorporate = p.IsBodyCorporate,
        // v75 (T2-212): the party type carries across; absent ⇒ an ordinary party.
        PartyType = p.PartyType is null ? GstPartyType.NotApplicable : ParseEnum<GstPartyType>(p.PartyType),
    };

    /// <summary>Builds the narrow v51 <see cref="MasterGstDetails"/> block a Stock Group / Group / company default
    /// carries, or <c>null</c> when the document has none (WF-1). Callers must follow with
    /// <see cref="MasterGstDetails.EnsureValid"/> so a malformed block rejects the batch in pre-flight.</summary>
    private static MasterGstDetails? BuildMasterGst(MasterGstDto? m) => m is null ? null : new MasterGstDetails
    {
        HsnSac = m.HsnSac,
        Taxability = ParseEnum<GstTaxability>(m.Taxability),
        RateBasisPoints = m.RateBasisPoints,
        SupplyType = ParseEnum<GstSupplyType>(m.SupplyType),
    };

    private static StockItemGstDetails? BuildStockItemGst(StockItemGstDto? s) => s is null ? null : new StockItemGstDetails
    {
        HsnSac = s.HsnSac,
        Taxability = ParseEnum<GstTaxability>(s.Taxability),
        RateBasisPoints = s.RateBasisPoints,
        SupplyType = ParseEnum<GstSupplyType>(s.SupplyType),
        // Phase 9 slice 1: RSP valuation + Compensation-Cess (long? paisa → Money?).
        ValuationBasis = ParseEnum<GstValuationBasis>(s.ValuationBasis),
        CessApplicable = s.CessApplicable,
        CessValuationMode = s.CessValuationMode is { } m ? ParseEnum<CessValuationMode>(m) : null,
        CessRateBasisPoints = s.CessRateBasisPoints,
        CessPerUnit = MoneyCodec.FromPaisaNullable(s.CessPerUnitPaisa),
        CessRspFactorMillis = s.CessRspFactorMillis,
        RetailSalePrice = MoneyCodec.FromPaisaNullable(s.RspPaisa),
        // Phase 9 slice 2: reverse-charge flags. RcmCategoryId is passed through (the category id is preserved on import,
        // see BuildGstConfig) so the item→category link resolves.
        ReverseChargeApplicable = s.ReverseChargeApplicable,
        GtaForwardCharge = s.GtaForwardCharge,
        RcmCategoryId = s.RcmCategoryId,
        // Phase 9 slice 6b: §17(5) ITC-eligibility (default Eligible/None ⇒ byte-identical, ER-13).
        ItcEligibility = ParseEnum<ItcEligibility>(s.ItcEligibility),
        BlockedCreditCategory = ParseEnum<BlockedCreditCategory>(s.BlockedCreditCategory),
    };

    private static LedgerGstClassification? BuildGstClassification(LedgerGstClassificationDto? c) => c is null ? null
        : new LedgerGstClassification(
            ParseEnum<GstTaxHead>(c.TaxHead), ParseEnum<GstTaxDirection>(c.Direction), c.IsReverseCharge);

    // ---- duplicate merges ----

    /// <summary>Overlays the exported opening balance + group onto a reused seed/auto ledger (Cash, P&amp;L A/c,
    /// GST tax ledgers, Round Off) so a fresh-company round-trip reconciles. Snapshots first for rollback.</summary>
    private static void OverlayLedger(Domain.Ledger existing, LedgerDto incoming, Guid groupId, ApplyJournal journal)
    {
        journal.RecordLedgerOpeningSnapshot(existing, captureGroup: true);
        existing.OpeningBalance = MoneyCodec.FromPaisa(incoming.OpeningBalancePaisa);
        existing.OpeningIsDebit = incoming.OpeningIsDebit;
        existing.GroupId = groupId;
    }

    private static void MergeLedgerOpening(Domain.Ledger existing, LedgerDto incoming, ApplyJournal journal)
    {
        journal.RecordLedgerOpeningSnapshot(existing, captureGroup: false);
        // Add signed openings, then normalise back to magnitude + side.
        var signed = existing.SignedOpening + (incoming.OpeningIsDebit
            ? MoneyCodec.FromPaisa(incoming.OpeningBalancePaisa).Amount
            : -MoneyCodec.FromPaisa(incoming.OpeningBalancePaisa).Amount);
        existing.OpeningIsDebit = signed >= 0m;
        existing.OpeningBalance = new Money(Math.Abs(signed));
    }

    private void MergeStockItemOpening(
        Company t, InventoryService inv, StockItem existing, Guid dtoItemId,
        Dictionary<Guid, Guid> godownId, ApplyJournal journal)
    {
        foreach (var b in _model.Payload.StockOpeningBalances.Where(x => x.StockItemId == dtoItemId))
        {
            var balance = inv.AddOpeningBalance(existing.Id, ResolveGodownId(b.GodownId, godownId, t),
                b.Quantity, MoneyCodec.FromPaisa(b.RatePaisa), b.BatchLabel,
                CompanyImportService.ParseDateOpt(b.ManufacturingDate), CompanyImportService.ParseDateOpt(b.ExpiryDate));
            journal.RecordStockOpeningBalance(balance);
        }
    }

    // ---- id resolution (DTO id → target domain id; a mapped import id or an already-present target id) ----

    private static Guid ResolveGroupId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindGroup(dtoId)?.Id
            ?? throw new InvalidOperationException($"Group reference {dtoId} could not be resolved.");
    private static Guid ResolveLedgerId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindLedger(dtoId)?.Id
            ?? throw new InvalidOperationException($"Ledger reference {dtoId} could not be resolved.");
    private static Guid ResolveVoucherTypeId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindVoucherType(dtoId)?.Id
            ?? throw new InvalidOperationException($"Voucher type reference {dtoId} could not be resolved.");
    private static Guid ResolveUnitId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindUnit(dtoId)?.Id
            ?? throw new InvalidOperationException($"Unit reference {dtoId} could not be resolved.");
    private static Guid ResolveStockGroupId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindStockGroup(dtoId)?.Id
            ?? throw new InvalidOperationException($"Stock group reference {dtoId} could not be resolved.");
    private static Guid ResolveStockCategoryId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindStockCategory(dtoId)?.Id
            ?? throw new InvalidOperationException($"Stock category reference {dtoId} could not be resolved.");
    private static Guid ResolveGodownId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindGodown(dtoId)?.Id
            ?? throw new InvalidOperationException($"Godown reference {dtoId} could not be resolved.");
    private static Guid ResolveStockItemId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindStockItem(dtoId)?.Id
            ?? throw new InvalidOperationException($"Stock item reference {dtoId} could not be resolved.");
    private static Guid ResolveCostCategoryId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindCostCategory(dtoId)?.Id
            ?? throw new InvalidOperationException($"Cost category reference {dtoId} could not be resolved.");
    private static Guid ResolveCostCentreId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindCostCentre(dtoId)?.Id
            ?? throw new InvalidOperationException($"Cost centre reference {dtoId} could not be resolved.");
    private static Guid ResolveCurrencyId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindCurrency(dtoId)?.Id
            ?? throw new InvalidOperationException($"Currency reference {dtoId} could not be resolved.");
    private static Guid ResolvePriceLevelId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindPriceLevel(dtoId)?.Id
            ?? throw new InvalidOperationException($"Price level reference {dtoId} could not be resolved.");
    private static Guid ResolveTdsNatureId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindNatureOfPayment(dtoId)?.Id
            ?? throw new InvalidOperationException($"Nature-of-Payment reference {dtoId} could not be resolved.");
    private static Guid ResolveTcsNatureId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindNatureOfGoods(dtoId)?.Id
            ?? throw new InvalidOperationException($"Nature-of-Goods reference {dtoId} could not be resolved.");
    private static Guid ResolveEmployeeCategoryId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindEmployeeCategory(dtoId)?.Id
            ?? throw new InvalidOperationException($"Employee category reference {dtoId} could not be resolved.");
    private static Guid ResolveEmployeeGroupId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindEmployeeGroup(dtoId)?.Id
            ?? throw new InvalidOperationException($"Employee group reference {dtoId} could not be resolved.");
    private static Guid ResolvePayrollUnitId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindPayrollUnit(dtoId)?.Id
            ?? throw new InvalidOperationException($"Payroll unit reference {dtoId} could not be resolved.");
    private static Guid ResolveAttendanceTypeId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindAttendanceType(dtoId)?.Id
            ?? throw new InvalidOperationException($"Attendance type reference {dtoId} could not be resolved.");
    private static Guid ResolveEmployeeId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindEmployee(dtoId)?.Id
            ?? throw new InvalidOperationException($"Employee reference {dtoId} could not be resolved.");
    private static Guid ResolvePayHeadId(Guid dtoId, Dictionary<Guid, Guid> map, Company t) =>
        map.TryGetValue(dtoId, out var id) ? id : t.FindPayHead(dtoId)?.Id
            ?? throw new InvalidOperationException($"Pay head reference {dtoId} could not be resolved.");

    // ---- dependency ordering (parents before children; simple units before compound) ----

    private IEnumerable<GroupDto> OrderGroupsParentsFirst(IReadOnlyList<GroupDto> groups)
        => TopoOrder(groups, g => g.Id, g => g.ParentId);
    private IEnumerable<StockGroupDto> OrderStockGroupsParentsFirst(IReadOnlyList<StockGroupDto> groups)
        => TopoOrder(groups, g => g.Id, g => g.ParentId);
    private IEnumerable<StockCategoryDto> OrderStockCategoriesParentsFirst(IReadOnlyList<StockCategoryDto> cats)
        => TopoOrder(cats, c => c.Id, c => c.ParentId);
    private IEnumerable<GodownDto> OrderGodownsParentsFirst(IReadOnlyList<GodownDto> godowns)
        => TopoOrder(godowns, g => g.Id, g => g.ParentId);
    private IEnumerable<CostCentreDto> OrderCostCentresParentsFirst(IReadOnlyList<CostCentreDto> centres)
        => TopoOrder(centres, c => c.Id, c => c.ParentId);
    private IEnumerable<EmployeeGroupDto> OrderEmployeeGroupsParentsFirst(IReadOnlyList<EmployeeGroupDto> groups)
        => TopoOrder(groups, g => g.Id, g => g.ParentId);
    private IEnumerable<AttendanceTypeDto> OrderAttendanceTypesParentsFirst(IReadOnlyList<AttendanceTypeDto> types)
        => TopoOrder(types, a => a.Id, a => a.ParentId);

    private static IEnumerable<UnitDto> OrderUnitsSimpleFirst(IReadOnlyList<UnitDto> units)
        => units.Where(u => !u.IsCompound).Concat(units.Where(u => u.IsCompound));
    private static IEnumerable<PayrollUnitDto> OrderPayrollUnitsSimpleFirst(IReadOnlyList<PayrollUnitDto> units)
        => units.Where(u => !u.IsCompound).Concat(units.Where(u => u.IsCompound));

    /// <summary>Stable topological sort: emit an item only after its parent (when the parent is in the set).
    /// A parent that lives in the target (not in the import) imposes no ordering constraint.</summary>
    private static IEnumerable<T> TopoOrder<T>(IReadOnlyList<T> items, Func<T, Guid> idOf, Func<T, Guid?> parentOf)
    {
        var byId = items.ToDictionary(idOf);
        var emitted = new HashSet<Guid>();
        var result = new List<T>(items.Count);

        void Emit(T item)
        {
            var id = idOf(item);
            if (!emitted.Add(id)) return;
            if (parentOf(item) is { } pid && byId.TryGetValue(pid, out var parent) && !emitted.Contains(pid))
                Emit(parent);
            result.Add(item);
        }

        foreach (var item in items) Emit(item);
        return result;
    }

    private static TEnum ParseEnum<TEnum>(string name) where TEnum : struct, Enum => Enum.Parse<TEnum>(name);

    /// <summary>Rebuilds a voucher type's date-keyed affix rows from the DTO list (v47; numbering S3). A fresh
    /// surrogate id is minted per row (the DTO carries only date + particulars — the id is a private tie-break
    /// seed); a malformed date throws in pre-flight ⇒ all-or-nothing (RQ-23). <c>null</c> ⇒ no rows.</summary>
    private static IEnumerable<VoucherNumberAffix> ImportAffixes(IReadOnlyList<VoucherNumberAffixDto>? affixes) =>
        (affixes ?? [])
            .Select(a => new VoucherNumberAffix(
                Guid.NewGuid(), CompanyImportService.ParseDate(a.ApplicableFrom), a.Particulars))
            .ToList();

    /// <summary>Parses an optional ISO round-trip (o) <see cref="DateTimeOffset"/> (Phase 9 slice 5 e-Way generation
    /// timestamp / validity); a malformed value throws in pre-flight ⇒ all-or-nothing (RQ-23).</summary>
    private static DateTimeOffset? ParseDateTimeOffsetOpt(string? iso) =>
        string.IsNullOrEmpty(iso)
            ? null
            : DateTimeOffset.Parse(iso, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind);
}
