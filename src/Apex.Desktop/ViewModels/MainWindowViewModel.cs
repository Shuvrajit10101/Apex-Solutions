using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
// Aliased rather than importing Apex.Ledger.Services wholesale: this file deliberately fully-qualifies engine
// services (ManufacturingJournalService, …) so that namespace cannot start shadowing Apex.Desktop.Services.
using VoucherTypeResolver = Apex.Ledger.Services.VoucherTypeResolver;
// User ruling 26 — the on-open warning for a book whose closing stock value moved at schema v65. Aliased rather
// than importing the namespace, matching the other Services types pulled in below.
using ValuationRemediationNotice = Apex.Ledger.Services.ValuationRemediationNotice;
// Phase 10.11 S4 — the Delete guards. Aliased for the reason above, not imported.
using MasterDeletionRules = Apex.Ledger.Services.MasterDeletionRules;
// Census row 5.5 — Insert Voucher's number-series planner. Aliased for the reason above, not imported.
using VoucherInsertion = Apex.Ledger.Services.VoucherInsertion;
using VoucherInsertionPlan = Apex.Ledger.Services.VoucherInsertionPlan;

namespace Apex.Desktop.ViewModels;

/// <summary>Which screen the single window is currently showing.</summary>
public enum Screen
{
    CompanySelect,
    CreateCompany,

    // Company Alteration — the profile fields of the OPEN company (mailing name, postal block, book dates,
    // base currency), reached from the Gateway's Company section. Its own screen id rather than a mode flag on
    // CreateCompany because the two are reached from different places: creation must work with no company open,
    // alteration needs one.
    AlterCompany,

    Gateway,
    Report,

    // WI-12 — the Day-Book "Add Voucher" (Alt+A) voucher-type picker: a menu column of every ACTIVE voucher
    // type appended to the RIGHT of the live Day Book (the report stays bound beneath it, mirroring the F12
    // report-config column), so picking a type opens that entry over the Day Book and Esc pops back to it.
    AddVoucherPicker,

    // W28 V3 (census 5.2 / 5.7 / 5.8) — the Day-Book "Exception Reports" (Ctrl+J) picker: a menu column of the
    // vendor's three exception registers appended to the RIGHT of the live Day Book, exactly like the Alt+A
    // picker above. The vendor names the set outright: "The Exception Reports available in the Day Book in
    // TallyPrime are of Optional Vouchers, Cancelled Vouchers, and Post-Dated Vouchers"
    // (help.tallysolutions.com/tally-prime/accounting-financial-reports/day-book-tally/).
    ExceptionReportsPicker,

    // census 11.4 gap (a) — the Day-Book "Voucher Type" (F4) FILTER picker: a menu column of "All Vouchers" plus
    // every ACTIVE voucher type the company holds, appended to the RIGHT of the report exactly like the
    // two pickers above (Reports stays bound beneath, Esc pops back to the same book). Vendor, verbatim:
    // "Day Book > F4 (Voucher Type), and select the Debit Note voucher type." and "Press F4 (Voucher Type) >
    // Purchase." (help.tallysolutions.com/tally-prime/accounting-financial-reports/day-book-tally/).
    // 🔴 CORRECTED 2026-10-09 (A12, wave 45): this comment used to say "every voucher type that the live book
    // actually lists". It is neither that set nor a superset of it — OpenVoucherTypeFilterPicker lists
    // Company.VoucherTypes.Where(t => t.IsActive), while DayBook.Build has NO IsActive test at all (grep over
    // DayBook.cs = 0 hits). So a DEACTIVATED type whose historical vouchers still list in the book cannot be
    // narrowed to, and an active type with no voucher in the window IS offered and opens an empty book.
    VoucherTypeFilterPicker,

    // Census 11.13 / 11.9 (T2-24) — the F6 AGEING METHOD picker over a live Bills Receivable / Payable or Overdue
    // Receivables / Payables report: "Select the appropriate Ageing Methods from Ageing by Bill Date or Ageing by
    // Due Date and press Enter." (help.tallysolutions.com/tally-prime/analysis-verification/outstandings-tally/).
    // Same menu-column shape as the F4 picker above: pushed by PushMenuColumn, so the report stays bound beneath.
    AgeingMethodPicker,

    // Census 11.13 / 11.9 (T2-24, IV-305) — the F6 AGEING CRITERIA page column, pushed after a basis is taken on the
    // picker above: "Specify the required ageing criteria and press Enter." (the same vendor page, step 4). A page
    // column like Ctrl+B Basis of Values, so the report stays bound beneath and Esc returns to it unchanged.
    AgeingCriteria,

    // 🔴 census 6.23 / T2-121(i) — the voucher-entry "Company/Tax Registration" (F3) picker: a menu column of
    // every registration the company holds, appended to the RIGHT of the LIVE voucher-entry screen exactly like
    // the three pickers above sit over a live report (the entry column stays bound beneath, so Esc pops back to
    // the half-keyed voucher with every line intact). Vendor, verbatim: "For TallyPrime 3.0 & later, if you have
    // multiple registrations, press F3 (Company/Tax Registration) and select the registration under which you
    // want to create the voucher." (help.tallysolutions.com/tally-prime/gst-regular-sales/gst-sales-tally/).
    // Its own screen id rather than reusing AddVoucherPicker because that one is excluded by name from the
    // Day-Book destructive-verb guards (see IsDayBookRowHidden) and this column never sits over the Day Book.
    GstRegistrationPicker,

    ReportConfig,

    // W2-13a (census 14.5) — the Ctrl+B "Basis of Values" panel: the report Scale Factor, pushed as a cascade
    // column over the live report exactly like the F12 config panel beside it.
    BasisOfValues,

    // Census 2.13 — the Ctrl+J "Exception Reports" panel over the Chart of Accounts: the vendor's derived
    // "Show Unused" view ("List of Ledgers (Unused)"). Same cascade-column shape as BasisOfValues above.
    ExceptionReports,

    ReportSortFilter,
    AddComparisonColumn,
    AutoColumns,
    SaveView,
    SavedViews,

    // 🔴 THE FOUR REPORT MENUS THE VENDOR PUTS ON A REPORT (Ctrl+H / Alt+P / Alt+E / Alt+M). All four are MENU
    // columns, not page columns, so none of them needs a panel view model — the screen id exists so the shell can
    // tell "the print menu is the active pane" from "the report is", and so each opener can refuse to stack a
    // second copy of itself. See ReportChordMenus.cs for the vendor quotes and for what each menu withholds.
    ChangeViewMenu,
    PrintMenu,
    ExportMenu,
    ShareMenu,

    // 14.2 — Switch To (Ctrl+G): the jump-anywhere destination list. Its own screen id (not a mode on the
    // Gateway) because it owns the keyboard while it is up: bare letters TYPE INTO ITS PREFIX FILTER rather
    // than activating a menu hotkey, which is the one thing the cascade's own columns do not do.
    SwitchTo,

    // 14.9 — the Alt+K company menu. A MENU column, not a page column, so it needs no panel view model; the
    // screen id exists so the shell can tell "the company menu is the active pane" from "the Gateway is".
    CompanyMenu,

    /// <summary>Census 16.2 — Alt+K (Company) &gt; <b>Users and Passwords</b>: the vendor's "Users for Company"
    /// screen (security levels, users, and the one-way password verifiers). Its own screen id, pushed as a
    /// cascade column over the company menu that opened it.</summary>
    SecurityUsers,

    /// <summary>Census 16.2 — Alt+K (Company) &gt; <b>Password Policy</b>: the minimum-length and expiry knobs.
    /// A sibling of <see cref="SecurityUsers"/> on the same Alt+K family.</summary>
    PasswordPolicy,

    /// <summary>🔴 Census 16.1 — Alt+K (Company) &gt; <b>Data Vault</b>: set, change or remove the passphrase
    /// that encrypts the open company's whole book. A third sibling on the same Alt+K family.</summary>
    DataVault,

    /// <summary>🔴 Census 16.1 — the passphrase prompt reached by choosing a VAULTED company on Company
    /// Select. Its own screen id rather than a mode on <see cref="DataVault"/>, because it is reached with NO
    /// company open and its Ctrl+A means "open this book", not "change its passphrase".</summary>
    CompanyUnlock,

    // 14.4 — More Details (Ctrl+I): the vendor's per-instance optional-field panel, pushed as a cascade column
    // OVER the live voucher exactly like the F12 report-config column sits over its report. The voucher
    // underneath stays bound (BindPageColumn re-hydrates it on Escape), because More Details edits THAT
    // voucher — a panel that replaced the entry screen would have nothing to reveal a field on.
    MoreDetails,

    PrintPreview,
    PrintConfig,

    /// <summary>
    /// Census row 12.5 — the Ctrl+P "Printer" panel over an open Print Preview: choose a physical print queue
    /// and a copy count, then Ctrl+A to hand the job to the platform spooler. Its own screen id (rather than a
    /// mode on <see cref="PrintConfig"/>) because it sits over the preview like the config panel does and must
    /// pop back to it, and because Ctrl+A means "print" here and "apply the knobs" there.
    /// </summary>
    Printer,

    /// <summary>W2-32 (census 12.6): Reports → Statements of Accounts → Multi-Account Printing — the panel that
    /// selects a SET of accounts and prints them as one collated job.</summary>
    MultiAccountPrint,

    /// <summary>Census 12.6 (the multi-VOUCHER half): Reports → Statements of Accounts → Multi-Voucher Printing
    /// — the panel that selects a RANGE of vouchers (type, party, period) and prints them as one collated
    /// job.</summary>
    MultiVoucherPrint,

    /// <summary>Census 12.7's EXPORT ARM: the Alt+E &gt; Others column that writes a multi-account job to
    /// one file per account. Its own screen rather than <see cref="Export"/> because the panel is a different
    /// type with a different Apply: <see cref="MainWindowViewModel.ApplyExport"/> dereferences
    /// <c>ExportPanel</c>, which is null here, so sharing the screen would have left Ctrl+A silently inert.</summary>
    MultiAccountExport,
    Export,
    ExportData,
    ImportData,

    // Data -> Backup / Restore: the backup carve-out from the otherwise-excluded Phase 10, because plan.md names
    // backup as the mitigation for its OWN top-ranked data-loss risk (R-7).
    BackupCompany,
    RestoreCompany,

    /// <summary>Data → Split → <b>Verify Data</b> (census 16.5's precondition, and 16.6's missing standalone
    /// verify verb): the read-only integrity check on the open company's database.</summary>
    VerifyData,

    /// <summary>Data → Split → <b>Split Data</b> (census row 16.5): writes one or two NEW companies from the
    /// open company's book and leaves the original as it is.</summary>
    SplitCompany,

    EmailCompose,
    SmtpSettings,

    /// <summary>
    /// Census row 1.8 — <b>F1 (Help) &gt; Settings</b>: the APPLICATION-wide configuration surface, pushed as a
    /// cascade column exactly like the F12 report-config panel. Its own screen id (not a mode on the Gateway)
    /// because Ctrl+A means "apply these settings" while it is up, and Escape must pop back to what was beneath.
    /// <para>🔴 This is the F1 surface the vendor ships, NOT the removed F12 global Configuration tree — see
    /// <see cref="AppSettingsViewModel"/> for the vendor quotes and user ruling 21.</para>
    /// </summary>
    AppSettings,

    /// <summary>
    /// W / the "WhatsApp" badge (census row 14.10) — the "Share via WhatsApp" panel: save the document, then
    /// open a prepared <c>wa.me</c> link. It is a SIBLING of <see cref="EmailCompose"/> on the same share
    /// family and carries the same offline contract: nothing is sent, and (WhatsApp's link scheme carrying
    /// text only) the file is NOT attached — the operator attaches the saved file themselves.
    /// </summary>
    WhatsAppShare,

    /// <summary>
    /// The graphical dashboard (census row 14.3) — Default / Sales / Purchase, reached from Reports → Dashboard.
    /// Line and bar marks only; pie charts are a documented deliberate non-feature of the surface being cloned.
    /// </summary>
    Dashboard,

    /// <summary>Alt+C over an open dashboard: the tile-configuration column.</summary>
    DashboardTileConfig,

    VoucherEntry,
    InventoryVoucherEntry,
    LedgerMaster,
    AccountGroupMaster,

    /// <summary>
    /// W2-20 / WBB-1 (census 2.12, and the multi-stock-item clause of 3.3) — the Multi Masters grid, for all five
    /// built families and BOTH verbs. The id is still named <c>…Create</c> for history; the open grid's
    /// <see cref="MultiMasterCreateViewModel.Mode"/> is what says which verb it is running.
    /// </summary>
    MultiMasterCreate,

    /// <summary>
    /// WBB-1 (census 2.12) — the <b>Alt+H (Multi-Masters)</b> column opened from the Chart of Accounts, offering
    /// the vendor's two verbs (<i>Multi Create</i> / <i>Multi Alter</i>) over each built family.
    /// </summary>
    MultiMastersMenu,

    ChartOfAccounts,
    Outstandings,
    CostCategoryMaster,
    CostCentreMaster,
    CostReport,
    BudgetMaster,
    BudgetVariance,
    BankReconciliation,
    BankStatementImport,
    ScenarioMaster,
    InterestReport,
    CurrencyMaster,
    ForexReport,
    StockGroupMaster,
    StockCategoryMaster,
    UnitMaster,
    GodownMaster,
    StockItemMaster,
    BatchMaster,
    BatchAllocation,
    BomMaster,
    BomNameList,
    CopyBomDetails,
    ManufacturingJournalEntry,
    JobWorkOrderEntry,
    MaterialMovementEntry,
    PosBilling,
    GstConfig,
    GstRateSetup,

    // F12 voucher-numbering configuration (numbering-design-v2 §5; §9 S4) — pushed as a cascade column over a
    // voucher-entry context; edits the per-type Prefix/Suffix/Width/Prefill/Prevent-duplicate S3-persisted fields.
    VoucherNumberingConfig,

    // Composition returns (Phase 9 slice 3; RQ-16) — CMP-08 (quarterly) + GSTR-4 (annual), surfaced only for a
    // Composition dealer under Reports → Statutory Reports → Composition Returns.
    Cmp08Report,
    Gstr4Report,

    // Advanced-GST read-only report/return screens (Phase 9 UI-1; RQ-17) — surfaced for a Regular GST company under
    // Reports → Statutory Reports → Annual Returns / GST Returns (Advanced).
    /// <summary>The FORM GSTR-6 Input Service Distributor return (census row 6.24) — surfaced only for a company
    /// that actually holds an ISD registration, under Reports → Statutory Reports → GST Returns (Advanced).</summary>
    Gstr6Report,

    // The GST offline-return JSON files page (W2-06; census row 6.10) — surfaced for BOTH registration types, under
    // Reports → Statutory Reports → GST Returns (Advanced) (Regular) and → Composition Returns (Composition).
    GstOfflineReturns,

    ElectronicLedgersReport,
    ItcSetOffReport,
    ItcReversalReport,
    Gstr2bReconReport,
    ItcGateReport,
    QrmpReport,
    GstAmendmentsReport,
    EInvoiceEWayStatusReport,

    // Advanced-GST INTERACTIVE action screens (Phase 9 UI-2; RQ-17) — the screens that DRIVE the engine's actions,
    // surfaced for a Regular GST company under Reports → Statutory Reports → GST Actions. Opening one posts nothing;
    // only an explicit action mutates.
    ImsActions,
    RunSetOff,
    PostItcReversal,
    RecordIsdCredit,
    Drc03Payment,
    ImportGstr2b,
    GenerateEInvoice,
    GenerateEWayBill,

    // W2-03 (census 2.4, 5.10, 5.11) — the Voucher Type master: create / alter / display / delete, the numbering
    // method picker, the two user flags, and Show Inactive -> activate. Reached from Masters -> Create -> Voucher
    // Type. It is the ONLY route in this application that can flip VoucherType.IsActive, which is what makes the
    // seeded-inactive payroll voucher types postable.
    VoucherTypeMaster,

    NatureOfPaymentMaster,
    NatureOfGoodsMaster,

    /// <summary>Census 6.23 — Masters → Create → Statutory Masters → <b>GST Registration</b>: the vendor's
    /// "Create another GST Registration for the Company". Lists every registration the company holds and creates
    /// additional ones. Gated on <see cref="Company.GstEnabled"/>.</summary>
    GstRegistrationsMaster,

    /// <summary>Census 6.25 — Masters → Create → Statutory Masters → <b>GST Classification</b>: the vendor's
    /// reusable HSN/SAC + rate bundle. Gated on <see cref="Company.GstEnabled"/>.</summary>
    GstClassificationMaster,
    TdsStatPayment,
    ChallanReconciliation,
    Form26Q,
    TcsStatPayment,
    TcsChallanReconciliation,
    Form27EQ,
    Form16A,
    Form27D,
    Form27A,
    PriceLevelsMaster,
    PriceListsMaster,
    ReorderLevelsMaster,

    // Payroll masters (Phase 8 slice 1; RQ-1/RQ-2/RQ-3) — surfaced only when F11 "Maintain Payroll" is on.
    EmployeeCategoryMaster,
    EmployeeGroupMaster,
    EmployeeMaster,
    PayrollUnitMaster,
    AttendanceTypeMaster,

    // Payroll masters (Phase 8 slice 2; RQ-4/RQ-5) — Pay Head + Salary Details, same F11 gate.
    PayHeadMaster,
    SalaryStructureMaster,

    // Payroll vouchers (Phase 8 slice 3; RQ-6/RQ-7) — Attendance / Production + Payroll, same F11 gate.
    AttendanceVoucherEntry,
    PayrollVoucherEntry,

    // Payroll statutory reports — PF ECR / Challan (Phase 8 slice 4; RQ-9), ESI Monthly Contribution
    // (Phase 8 slice 5; RQ-10) and PT Deduction Register (Phase 8 slice 6; RQ-11), all gated on Payroll Statutory.
    PfEcrReport,
    EsiContributionReport,
    ProfessionalTaxRegister,

    // Gratuity provision + statutory Bonus registers (Phase 8 slice 9; RQ-14/RQ-15) — under Reports → Statutory
    // Reports → Payroll, each gated on its own enrolment (GratuityConfig / BonusConfig).
    GratuityProvisionRegister,
    BonusRegister,

    // §192 salary-TDS (Phase 8 slice 7; RQ-12/RQ-13) — the per-employee Form-12BB declaration master + the Form 24Q
    // return and Form 16 certificate reports, all gated on the F11 "Enable Salary TDS" switch.
    TaxDeclarationMaster,
    Form24Q,
    Form16,
    Form12Ba,

    // Kerala Flood Cess return (census row 6.26) — under Reports → Statutory Reports, surfaced only for a Kerala
    // GST registrant whose books could contain a supply inside the levy's own closed window (01-08-2019 → 31-07-2021).
    KeralaFloodCessReturn,

    LedgerVouchers,
    VoucherDetail,

    /// <summary>
    /// Census rows 4.9–4.16 — the read-only drill target for a <b>pure-stock</b> voucher (Stock Journal,
    /// Physical Stock, Delivery/Receipt Note, Sales/Purchase Order, Rejection In/Out), reached by Enter on its
    /// Day Book row. Its own screen id rather than a mode on <see cref="VoucherDetail"/> because the two panes
    /// render different columns and the lifecycle arms must be able to tell which aggregate the active column
    /// owns — see <c>InventoryVoucherDetailViewModel</c> for the full statement.
    /// </summary>
    InventoryVoucherDetail,
}

/// <summary>
/// Which Gateway submenu the RIGHTMOST menu column of the cascade is currently showing. The Gateway
/// root is always column 1; the <c>Vouchers</c> and <c>Create</c> submenus appear as an extra menu
/// column to its right. Kept for the step-back semantics the tests assert.
/// </summary>
public enum GatewayMenu
{
    Root,
    Vouchers,
    Create,
    Outstandings,
    StatementsOfAccounts,
    CostCentres,
    Budgets,
    Banking,
    OtherVouchers,
    OrderVouchers,
    InventoryVouchers,
    InventoryReports,

    // Reports → Inventory Reports → Batch (Phase 6 Cluster 1; RQ-8/RQ-54): Batch-wise + Age Analysis.
    InventoryBatchReports,

    GstReports,
    Statements,
    ExceptionReports,

    /// <summary>Reports → Dashboard (census row 14.3): the Default / Sales / Purchase graphical dashboards.</summary>
    Dashboard,

    // Account Books family (catalog §16 / RQ-30): Cash Book / Bank Book / Ledger, each drilling to a
    // ledger picker that opens that ledger's LedgerBook (a pure reuse of the existing RQ-7 drill).
    AccountBooks,
    CashBook,
    BankBook,
    LedgerBooks,

    // W2-12 (census 11.7): Reports → Account Books → Groups → Group Summary / Group Vouchers each open a
    // DATA-DRIVEN picker column of the company's own accounting groups, mirroring the ledger-book pickers
    // above (so a bare letter FILTERS the list rather than firing a computed hotkey — the WI-2/WI-9 rule).
    GroupSummaryPicker,
    GroupVouchersPicker,

    // Reports → Statutory Reports (Phase 7 slice 8): the TDS/TCS exception & outstanding reports, nested under
    // TDS Reports / TCS Reports sub-groups (+ a common Ledgers-without-PAN report spanning both taxes).
    StatutoryReports,

    // W-N1 (census 15.1 / 15.5 / 15.6): Reports -> Statutory Reports -> VAT Reports, and its Declaration Forms
    // sub-column. Two levels, never a flat dump — the computation and the two declaration-form registers are
    // different kinds of working paper and the vendor groups them apart.
    VatReports,
    VatDeclarationForms,
    TdsReports,
    TcsReports,

    // Reports → Statutory Reports → Composition Returns (Phase 9 slice 3): CMP-08 + GSTR-4, surfaced only for a
    // Composition dealer.
    CompositionReturns,

    // Reports → Statutory Reports → Annual Returns / GST Returns (Advanced) (Phase 9 UI-1): the advanced-GST
    // read-only report screens, surfaced only for a Regular GST company.
    AnnualReturns,
    GstAdvancedReturns,

    // Reports → Statutory Reports → GST Actions (Phase 9 UI-2): the advanced-GST INTERACTIVE screens (IMS, run
    // set-off, post reversal, import 2B, generate e-invoice / e-Way Bill), surfaced only for a Regular GST company.
    GstActions,

    // Reports → Statutory Reports → Payroll (PF) (Phase 8 slice 4): the PF ECR / Challan report, nested under a
    // Payroll sub-group only when Payroll Statutory is enabled.
    PayrollStatutoryReports,

    // Reports → Payroll Reports (Phase 8 slice 8): the payslip + pay sheet + payroll register + attendance register +
    // payment advice, a group under the Reports root shown only when Payroll is enabled.
    PayrollReports,

    // Data -> Backup / Restore: the two data-safety screens, nested under a "Data" section on the Gateway root so
    // backup is reachable through the ordinary cascade, not a hidden hotkey.
    Data,

    // Data -> Split (census 16.5): Verify Data + Split Data, the vendor's own pairing —
    // "Alt+Y (Data) > Split > Verify Data" and "Alt+Y (Data) > Split > Split Data"
    // (help.tallysolutions.com/split-company-data-tally/).
    Split,

    // Census 6.28 clause (iii) / 6.36 (wave 13, track ic): Masters -> Alter Master, and the two DATA-DRIVEN pickers
    // under it that list the company's own Natures of Payment / Natures of Goods for alteration. The vendor route is
    // "Alt+G (Go To) > Create Master/Alter Master > TDS Nature of Payments"
    // (help.tallysolutions.com/tally-prime/india-tds/form-27q-tally/) and "Alt+G (Go To) > Alter Master > TCS Nature
    // of Goods" (help.tallysolutions.com/tcs-faq-tally/).
    AlterMaster,
    AlterNatureOfPaymentPicker,
    AlterNatureOfGoodsPicker,
}

/// <summary>
/// The single-window shell view model — the Gateway-of-Apex-Solutions state machine, now driving a
/// CASCADING MULTI-COLUMN ("Miller columns") Gateway. Column 1 is the root Gateway menu; drilling into
/// a group item (Vouchers / Create) adds a submenu column to its right, and drilling into a page item
/// (a report, a voucher-entry screen, a ledger master, or the chart of accounts) adds a page column to
/// the right — earlier columns stay visible, showing their selected item in a dim "inactive" style.
/// Changing the selection in an earlier column discards every column to its right.
///
/// <para>The pre-company screens (Company Select / Create Company) keep the classic single centred
/// <see cref="Menu"/>. On the Gateway, <see cref="Menu"/> and <see cref="SelectedIndex"/> transparently
/// project the ACTIVE column so the keyboard driver and the existing tests keep working. Kept
/// UI-toolkit-free so it is unit-testable headlessly.</para>
/// </summary>
public sealed partial class MainWindowViewModel : ViewModelBase
{
    private readonly CompanyStorage _storage;

    [ObservableProperty] private Screen _currentScreen = Screen.CompanySelect;
    [ObservableProperty] private string _screenTitle = "Select Company";
    [ObservableProperty] private string _statusCompany = "No company loaded";
    [ObservableProperty] private string _statusDate = string.Empty;
    [ObservableProperty] private string _newCompanyName = string.Empty;
    [ObservableProperty] private string? _message;

    /// <summary>
    /// The classic single centred menu — used only on the pre-company screens (Company Select /
    /// Create Company). On the Gateway the cascade in <see cref="Columns"/> is shown instead; there,
    /// this collection mirrors the ACTIVE column so keyboard/tests see the focused list.
    /// </summary>
    public ObservableCollection<MenuItemViewModel> Menu { get; } = new();

    /// <summary>
    /// The cascading Gateway columns (left → right). Non-empty only while a company is open and the
    /// Gateway is showing; the pre-company screens use <see cref="Menu"/> instead.
    /// </summary>
    public ObservableCollection<GatewayColumn> Columns { get; } = new();

    /// <summary>The right-hand vertical button bar for the current screen.</summary>
    public ObservableCollection<ButtonBarItem> ButtonBar { get; } = new();

    /// <summary>True whenever the cascading Gateway (rather than the centred menu) is showing.</summary>
    [ObservableProperty] private bool _isGatewayCascade;

    /// <summary>The reports view model, non-null only while a report page column is open (rightmost).</summary>
    [ObservableProperty] private ReportsViewModel? _reports;

    /// <summary>The voucher-entry view model, non-null only while a voucher page column is open.</summary>
    [ObservableProperty] private VoucherEntryViewModel? _voucherEntry;

    /// <summary>The inventory/order voucher-entry view model, non-null only while such a page column is open.</summary>
    [ObservableProperty] private InventoryVoucherEntryViewModel? _inventoryVoucherEntry;

    /// <summary>The ledger-master view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private LedgerMasterViewModel? _ledgerMaster;

    /// <summary>The accounting-Group master view model, non-null only while that page column is open (WI-7).</summary>
    [ObservableProperty] private AccountGroupMasterViewModel? _accountGroupMaster;

    /// <summary>The W2-20 Multi Ledger / Multi Group grid, non-null only while that page column is open.</summary>
    [ObservableProperty] private MultiMasterCreateViewModel? _multiMasterCreate;

    /// <summary>
    /// W2-14 (census 14.1) — the Go To (Alt+G) overlay, non-null only while it is up.
    /// <para>Deliberately NOT a cascade column and NOT a <see cref="Screen"/>: Go To floats OVER whatever the
    /// operator is doing and leaves it untouched if dismissed — the vendor's own framing is "without having to
    /// move out of the screen you have already opened". Making it a page column would tear the open screen's
    /// column down to show it, which is the opposite of the feature.</para>
    /// </summary>
    [ObservableProperty] private GoToViewModel? _goTo;

    /// <summary>True while the Go To overlay is up (the window's key arms and the view both gate on it).</summary>
    public bool IsGoToOpen => GoTo is not null;

    partial void OnGoToChanged(GoToViewModel? value) => OnPropertyChanged(nameof(IsGoToOpen));

    /// <summary>The chart-of-accounts tree view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private ChartOfAccountsViewModel? _chartOfAccounts;

    /// <summary>The Outstandings (Receivables/Payables) view model, non-null only while that page is open.</summary>
    [ObservableProperty] private OutstandingsViewModel? _outstandings;

    /// <summary>The Cost-Category master view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private CostCategoryMasterViewModel? _costCategoryMaster;

    /// <summary>The Cost-Centre master view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private CostCentreMasterViewModel? _costCentreMaster;

    /// <summary>The cost-report (Category Summary / Break-up) view model, non-null only while that page is open.</summary>
    [ObservableProperty] private CostReportsViewModel? _costReports;

    /// <summary>The Budget-creation master view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private BudgetMasterViewModel? _budgetMaster;

    /// <summary>The Budget Variance report view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private BudgetVarianceViewModel? _budgetVariance;

    /// <summary>The Bank Reconciliation (BRS) view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private BankReconciliationViewModel? _bankReconciliation;

    /// <summary>The Import Bank Statement view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private BankStatementImportViewModel? _bankStatementImport;

    /// <summary>The Scenario-creation master view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private ScenarioMasterViewModel? _scenarioMaster;

    /// <summary>The Interest Calculation report view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private InterestReportViewModel? _interestReport;

    /// <summary>The Currency-creation master (+ Rates of Exchange) view model, non-null only while that page is open.</summary>
    [ObservableProperty] private CurrencyMasterViewModel? _currencyMaster;

    /// <summary>The Forex Gain/Loss (unrealized revaluation) report view model, non-null only while that page is open.</summary>
    [ObservableProperty] private ForexReportViewModel? _forexReport;

    /// <summary>The Stock-Group master view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private StockGroupMasterViewModel? _stockGroupMaster;

    /// <summary>The Stock-Category master view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private StockCategoryMasterViewModel? _stockCategoryMaster;

    /// <summary>The Unit-of-Measure master view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private UnitMasterViewModel? _unitMaster;

    /// <summary>The open Voucher Type master, or <c>null</c> (W2-03; census 2.4).</summary>
    [ObservableProperty] private VoucherTypeMasterViewModel? _voucherTypeMaster;

    /// <summary>The Godown master view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private GodownMasterViewModel? _godownMaster;

    /// <summary>The Stock-Item master view model, non-null only while that page column is open.</summary>
    [ObservableProperty] private StockItemMasterViewModel? _stockItemMaster;

    /// <summary>The Batch/Lot master view model (Phase 6 Cluster 1), non-null only while that page column is open.</summary>
    [ObservableProperty] private BatchMasterViewModel? _batchMaster;

    /// <summary>The batch-allocation sub-screen view model (Phase 6 Cluster 1; RQ-3), non-null only while it is open.</summary>
    [ObservableProperty] private BatchAllocationViewModel? _batchAllocation;

    /// <summary>The Bill-of-Materials master view model (Phase 6 Cluster 2; RQ-9), non-null only while that page is open.</summary>
    [ObservableProperty] private BomMasterViewModel? _bomMaster;

    /// <summary>Census 3.9 — the Stock Item Multi Components (M BOM) name list, non-null only while that page is open.</summary>
    [ObservableProperty] private BomNameListViewModel? _bomNameList;

    /// <summary>Census 3.9 — the Copy BoM Details sub-screen (Ctrl+C on the components screen), non-null only while it is open.</summary>
    [ObservableProperty] private CopyBomDetailsViewModel? _copyBomDetails;

    /// <summary>The Manufacturing-Journal voucher-entry view model (Phase 6 Cluster 2; RQ-11), non-null only while it is open.</summary>
    [ObservableProperty] private ManufacturingJournalEntryViewModel? _manufacturingJournalEntry;

    /// <summary>The Job Work In/Out Order voucher-entry view model (Phase 6 slice 8; RQ-47), non-null only while it is open.</summary>
    [ObservableProperty] private JobWorkOrderEntryViewModel? _jobWorkOrderEntry;

    /// <summary>The Material In/Out movement voucher-entry view model (Phase 6 slice 8; RQ-48), non-null only while it is open.</summary>
    [ObservableProperty] private MaterialMovementEntryViewModel? _materialMovementEntry;

    [ObservableProperty] private PosBillingViewModel? _posBilling;

    /// <summary>The Company Alteration profile page, non-null only while that page is open.</summary>
    [ObservableProperty] private CompanyProfileViewModel? _alterCompany;

    /// <summary>The company GST-configuration (F11 Features → GST) view model, non-null only while that page is open.</summary>
    [ObservableProperty] private GstConfigViewModel? _gstConfig;

    /// <summary>The F12 voucher-numbering configuration (numbering S4) view model, non-null only while that page is open.</summary>
    [ObservableProperty] private VoucherNumberingConfigViewModel? _voucherNumberingConfig;

    /// <summary>The GST Rate Setup (dated GST 2.0 rate + cess bulk maintenance) view model, non-null only while open.</summary>
    [ObservableProperty] private GstRateSetupViewModel? _gstRateSetup;

    /// <summary>The CMP-08 composition quarterly-statement report (Phase 9 slice 3), non-null only while that page is open.</summary>
    [ObservableProperty] private Cmp08ReportViewModel? _cmp08Report;

    /// <summary>The GSTR-4 composition annual-return report (Phase 9 slice 3), non-null only while that page is open.</summary>
    [ObservableProperty] private Gstr4ReportViewModel? _gstr4Report;

    // 🔴 THE TWO ANNUAL-RETURN PAGE PROPERTIES ARE GONE, AND SO ARE Screen.Gstr9Report /
    // Screen.Gstr9cReport and their two MainWindow.axaml page templates. W-BJ re-homed both returns onto
    // ReportKind.Gstr9AnnualReturn / ReportKind.Gstr9cReconciliation, after which NOTHING assigned these
    // properties but ResetPageColumns' own `= null`: the templates could never become visible, and the two
    // page view models they bound could never be constructed by production. Removed rather than left as
    // residue, because an unreachable page that still calls a GST engine is a call site every
    // registration-scope sweep has to re-examine and dismiss. The two view models survive ONLY as the
    // transcription oracle of RehomedReportSurfaceBjTests, which compares the re-homed matrix to the
    // superseded page line for line; nothing in src/ constructs them.
    /// <summary>The GSTR-6 Input Service Distributor return (census row 6.24), non-null only while that page is open.</summary>
    [ObservableProperty] private Gstr6ReportViewModel? _gstr6Report;

    /// <summary>The GST offline-return JSON files page (W2-06), non-null only while that page is open.</summary>
    [ObservableProperty] private GstOfflineReturnsViewModel? _gstOfflineReturns;

    /// <summary>The GST electronic-ledgers report (Phase 9 UI-1), non-null only while that page is open.</summary>
    [ObservableProperty] private ElectronicLedgersReportViewModel? _electronicLedgersReport;

    /// <summary>The Rule-88A ITC set-off (display-only) report (Phase 9 UI-1), non-null only while that page is open.</summary>
    [ObservableProperty] private ItcSetOffReportViewModel? _itcSetOffReport;

    /// <summary>The ITC-reversal (display-only) report (Phase 9 UI-1), non-null only while that page is open.</summary>
    [ObservableProperty] private ItcReversalReportViewModel? _itcReversalReport;

    /// <summary>The GSTR-2B reconciliation report (Phase 9 UI-1), non-null only while that page is open.</summary>
    [ObservableProperty] private Gstr2bReconReportViewModel? _gstr2bReconReport;

    /// <summary>The ITC-gate (§16(2)(aa) / §17(5)) advisory report (Phase 9 UI-1), non-null only while that page is open.</summary>
    [ObservableProperty] private ItcGateReportViewModel? _itcGateReport;

    /// <summary>The QRMP / IFF cadence report (Phase 9 UI-1), non-null only while that page is open.</summary>
    [ObservableProperty] private QrmpReportViewModel? _qrmpReport;

    /// <summary>The GSTR-1/3B amendments report (Phase 9 UI-1), non-null only while that page is open.</summary>
    [ObservableProperty] private GstAmendmentsReportViewModel? _gstAmendmentsReport;

    /// <summary>The e-Invoice / e-Way status report (Phase 9 UI-1), non-null only while that page is open.</summary>
    [ObservableProperty] private EInvoiceEWayStatusReportViewModel? _eInvoiceEWayStatusReport;

    /// <summary>The IMS (Accept / Reject / Pending) action screen (Phase 9 UI-2), non-null only while that page is open.</summary>
    [ObservableProperty] private ImsActionsViewModel? _imsActions;

    /// <summary>The Run Set-Off (Rule 88A) &amp; Pay action screen (Phase 9 UI-2), non-null only while that page is open.</summary>
    [ObservableProperty] private RunSetOffViewModel? _runSetOff;

    /// <summary>The Post-ITC-Reversal action screen (Phase 9 UI-2), non-null only while that page is open.</summary>
    [ObservableProperty] private PostItcReversalViewModel? _postItcReversal;

    /// <summary>The Record-ISD-Credit action screen (census row 6.24), non-null only while that page is open.</summary>
    [ObservableProperty] private RecordIsdCreditViewModel? _recordIsdCredit;

    /// <summary>The DRC-03 voluntary-payment action screen (census row 6.20), non-null only while that page is open.</summary>
    [ObservableProperty] private Drc03PaymentViewModel? _drc03Payment;

    /// <summary>The Import-GSTR-2B action screen (Phase 9 UI-2), non-null only while that page is open.</summary>
    [ObservableProperty] private ImportGstr2bViewModel? _importGstr2b;

    /// <summary>The Generate-e-Invoice action screen (Phase 9 UI-2), non-null only while that page is open.</summary>
    [ObservableProperty] private GenerateEInvoiceViewModel? _generateEInvoice;

    /// <summary>The Generate-e-Way-Bill action screen (Phase 9 UI-2), non-null only while that page is open.</summary>
    [ObservableProperty] private GenerateEWayBillViewModel? _generateEWayBill;

    /// <summary>The Nature-of-Payment (TDS section) master (Phase 7 slice 1), non-null only while that page is open.</summary>
    [ObservableProperty] private NatureOfPaymentMasterViewModel? _natureOfPaymentMaster;

    /// <summary>The Nature-of-Goods (§206C TCS) master (Phase 7 slice 1), non-null only while that page is open.</summary>
    [ObservableProperty] private NatureOfGoodsMasterViewModel? _natureOfGoodsMaster;

    /// <summary>Census 6.23 — the GST Registrations master page column.</summary>
    [ObservableProperty] private GstRegistrationsMasterViewModel? _gstRegistrationsMaster;

    /// <summary>Census 6.25 — the GST Classification master page column.</summary>
    [ObservableProperty] private GstClassificationMasterViewModel? _gstClassificationMaster;

    /// <summary>The TDS Stat-Payment (deposit) page (Phase 7 slice 3), non-null only while that page is open.</summary>
    [ObservableProperty] private TdsStatPaymentViewModel? _tdsStatPayment;

    /// <summary>The Challan Reconciliation (Alt+R) report (Phase 7 slice 3), non-null only while that page is open.</summary>
    [ObservableProperty] private ChallanReconciliationViewModel? _challanReconciliation;

    /// <summary>The Form 26Q quarterly-TDS-return report (Phase 7 slice 4), non-null only while that page is open.</summary>
    [ObservableProperty] private Form26QViewModel? _form26Q;

    /// <summary>The TCS Stat-Payment (deposit) page (Phase 7 slice 6), non-null only while that page is open.</summary>
    [ObservableProperty] private TcsStatPaymentViewModel? _tcsStatPayment;

    /// <summary>The TCS Challan Reconciliation report (Phase 7 slice 6), non-null only while that page is open.</summary>
    [ObservableProperty] private TcsChallanReconciliationViewModel? _tcsChallanReconciliation;

    /// <summary>The Form 27EQ quarterly-TCS-return report (Phase 7 slice 6), non-null only while that page is open.</summary>
    [ObservableProperty] private Form27EQViewModel? _form27EQ;

    /// <summary>The Form 16A TDS-certificate report (Phase 7 slice 7), non-null only while that page is open.</summary>
    [ObservableProperty] private Form16AViewModel? _form16A;

    /// <summary>The Form 27D TCS-certificate report (Phase 7 slice 7), non-null only while that page is open.</summary>
    [ObservableProperty] private Form27DViewModel? _form27D;

    /// <summary>The Form 27A return-control-chart report (Phase 7 slice 7), non-null only while that page is open.</summary>
    [ObservableProperty] private Form27AViewModel? _form27A;

    /// <summary>The Price Level creation master (slice 5; RQ-26), non-null only while that page is open.</summary>
    [ObservableProperty] private PriceLevelsViewModel? _priceLevels;

    /// <summary>The Price List creation master (slice 5; RQ-27), non-null only while that page is open.</summary>
    [ObservableProperty] private PriceListsViewModel? _priceLists;

    /// <summary>The Reorder Levels master (slice 6; RQ-32), non-null only while that page is open.</summary>
    [ObservableProperty] private ReorderLevelsViewModel? _reorderLevels;

    // Payroll master page VMs (Phase 8 slice 1). Bound from the cascade page column via an EXPLICIT
    // {Binding #Root.((vm:MainWindowViewModel)DataContext).XMaster} path in MainWindow.axaml, not the implicit
    // x:DataType fallback the other master ContentControls use: the Avalonia 12 XamlIl compiled-binding
    // transformer intermittently fails to resolve these (session-new) members through the GatewayColumn→Window
    // fallback on a clean build (AVLN2000), which breaks the CI build and leaves the ContentControls mis-visible
    // → a layout storm that hangs the headless window tests. The explicit #Root path resolves deterministically.

    /// <summary>The Employee-Category master (Phase 8 slice 1; RQ-2), non-null only while that page column is open.</summary>
    [ObservableProperty] private EmployeeCategoryMasterViewModel? _employeeCategoryMaster;

    /// <summary>The Employee-Group master (Phase 8 slice 1; RQ-2), non-null only while that page column is open.</summary>
    [ObservableProperty] private EmployeeGroupMasterViewModel? _employeeGroupMaster;

    /// <summary>The Employee master (Phase 8 slice 1; RQ-2), non-null only while that page column is open.</summary>
    [ObservableProperty] private EmployeeMasterViewModel? _employeeMaster;

    /// <summary>The Payroll-Unit master (Phase 8 slice 1; RQ-3), non-null only while that page column is open.</summary>
    [ObservableProperty] private PayrollUnitMasterViewModel? _payrollUnitMaster;

    /// <summary>The Attendance/Production-Type master (Phase 8 slice 1; RQ-3), non-null only while that page is open.</summary>
    [ObservableProperty] private AttendanceTypeMasterViewModel? _attendanceTypeMaster;

    /// <summary>The Pay Head master (Phase 8 slice 2; RQ-4), non-null only while that page column is open.</summary>
    [ObservableProperty] private PayHeadMasterViewModel? _payHeadMaster;

    /// <summary>The Salary Details / structure master (Phase 8 slice 2; RQ-5), non-null only while that page is open.</summary>
    [ObservableProperty] private SalaryStructureMasterViewModel? _salaryDetails;

    /// <summary>The Attendance / Production voucher entry (Phase 8 slice 3; RQ-6), non-null only while that page is open.</summary>
    [ObservableProperty] private AttendanceVoucherEntryViewModel? _attendanceVoucher;

    /// <summary>The Payroll voucher entry (Phase 8 slice 3; RQ-7), non-null only while that page column is open.</summary>
    [ObservableProperty] private PayrollVoucherEntryViewModel? _payrollVoucher;

    /// <summary>The PF ECR / Challan report (Phase 8 slice 4; RQ-9), non-null only while that page column is open.</summary>
    [ObservableProperty] private PfEcrReportViewModel? _pfEcrReport;

    /// <summary>The ESI Monthly Contribution report (Phase 8 slice 5; RQ-10), non-null only while that page column is
    /// open.</summary>
    [ObservableProperty] private EsiContributionReportViewModel? _esiContributionReport;

    /// <summary>The PT Deduction Register report (Phase 8 slice 6; RQ-11), non-null only while that page column is
    /// open.</summary>
    [ObservableProperty] private ProfessionalTaxRegisterViewModel? _professionalTaxRegister;

    /// <summary>The Gratuity Provision register (Phase 8 slice 9; RQ-14), non-null only while that page column is open.</summary>
    [ObservableProperty] private GratuityProvisionRegisterViewModel? _gratuityProvisionRegister;

    /// <summary>The statutory-Bonus register (Phase 8 slice 9; RQ-15), non-null only while that page column is open.</summary>
    [ObservableProperty] private BonusRegisterViewModel? _bonusRegister;

    /// <summary>
    /// The Kerala Flood Cess return page (census row 6.26), non-null only while that page column is open.
    /// <para>Named <c>…Page</c>, not <c>…Return</c>, deliberately: <see cref="Apex.Ledger.Reports.KeralaFloodCessReturn"/>
    /// is the engine's projection record and this file imports <c>Apex.Ledger.Reports</c>, so a property called
    /// <c>KeralaFloodCessReturn</c> would shadow that type inside every expression in this 9,000-line file.</para>
    /// </summary>
    [ObservableProperty] private KeralaFloodCessReturnViewModel? _keralaFloodCessPage;

    /// <summary>The per-employee Income-Tax Declaration (Form 12BB) master (Phase 8 slice 7; RQ-12), non-null only
    /// while that page column is open.</summary>
    [ObservableProperty] private TaxDeclarationViewModel? _taxDeclarationMaster;

    /// <summary>The Form 24Q quarterly salary-TDS-return report (Phase 8 slice 7; RQ-13), non-null only while that
    /// page column is open.</summary>
    [ObservableProperty] private Form24QViewModel? _form24Q;

    /// <summary>The Form 16 salary-TDS-certificate report (Phase 8 slice 7; RQ-13), non-null only while that page
    /// column is open.</summary>
    [ObservableProperty] private Form16ViewModel? _form16;

    /// <summary>The Form 12BA / 123 statement-of-perquisites screen (census row 6.42), non-null only while that page
    /// is open. It is Form 16's annexure and sits immediately after it in the Payroll menu.</summary>
    [ObservableProperty] private Form12BaViewModel? _form12Ba;

    /// <summary>The F12 report-Configuration panel view model, non-null only while that config column is open (RQ-6).</summary>
    [ObservableProperty] private ReportConfigViewModel? _reportConfig;

    /// <summary>The Ctrl+B "Basis of Values" (Scale Factor) panel view model, non-null only while that
    /// column is open (W2-13a, census row 14.5).</summary>
    [ObservableProperty] private BasisOfValuesViewModel? _basisOfValues;

    /// <summary>The F6 ageing criteria panel view model, non-null only while that column is open over Bills
    /// Receivable / Payable or Overdue Receivables / Payables (census 11.13, IV-305).</summary>
    [ObservableProperty] private AgeingCriteriaViewModel? _ageingCriteria;

    /// <summary>The Ctrl+J "Exception Reports" panel view model, non-null only while that column is open over the
    /// Chart of Accounts (census row 2.13 — the derived "Show Unused" view).</summary>
    [ObservableProperty] private ExceptionReportsViewModel? _exceptionReports;

    /// <summary>The Alt+F12 report Sort/Filter panel view model, non-null only while that view column is open (RQ-3).</summary>
    [ObservableProperty] private ReportSortFilterViewModel? _reportSortFilter;

    /// <summary>The Alt+C "Add Comparison Column" panel view model, non-null only while that panel column is open (RQ-4).</summary>
    [ObservableProperty] private AddComparisonColumnViewModel? _addComparisonColumn;

    /// <summary>The Alt+N "Auto Columns" chooser view model, non-null only while that panel column is open (RQ-4).</summary>
    [ObservableProperty] private AutoColumnsViewModel? _autoColumns;

    /// <summary>The Ctrl+S "Save View" panel view model, non-null only while that panel column is open (RQ-8).</summary>
    [ObservableProperty] private SaveViewViewModel? _saveView;

    /// <summary>The Alt+K "Saved Views" list panel view model, non-null only while that panel column is open (RQ-8).</summary>
    [ObservableProperty] private SavedViewsViewModel? _savedViews;

    /// <summary>The Ctrl+G "Switch To" destination list (census 14.2), non-null only while that column is open.</summary>
    [ObservableProperty] private SwitchToViewModel? _switchTo;

    /// <summary>The Ctrl+I "More Details" optional-field panel (census 14.4), non-null only while that column is open.</summary>
    [ObservableProperty] private MoreDetailsViewModel? _moreDetails;

    /// <summary>The P / Ctrl+P "Print Preview" panel view model, non-null only while that preview column is open (RQ-9).</summary>
    [ObservableProperty] private PrintPreviewViewModel? _printPreview;

    /// <summary>The F12 print-config panel (RQ-12) over a voucher/invoice preview, non-null only while that column is open.</summary>
    [ObservableProperty] private PrintConfigViewModel? _printConfigPanel;

    /// <summary>The Ctrl+P "Printer" panel (census 12.5) over a preview, non-null only while that column is open.</summary>
    [ObservableProperty] private PrinterSelectionViewModel? _printerPanel;

    /// <summary>
    /// The physical print queues this shell offers (census 12.5). Defaults to the platform shim; the headless
    /// tests substitute a fake, because <b>no CI runner has a printer</b> and a capability no test can reach is
    /// a capability no one can prove is reachable — the same reason <c>MainWindow.FilePathPicker</c> is settable.
    /// </summary>
    internal IPrinterDevices PrinterDevices { get; set; } = PlatformPrinting.Devices();

    /// <summary>
    /// The spooler hand-off (census 12.5). Defaults to the platform shim; substituted by a recording fake in
    /// tests. This is the single call in the whole track that no runner can execute, which is exactly why it is
    /// the only thing behind this property.
    /// </summary>
    internal IPrintJobSubmitter PrintJobSubmitter { get; set; } = PlatformPrinting.Submitter();

    /// <summary>The W2-32 "Multi-Account Printing" panel (census 12.6), non-null only while that page column is
    /// open. It is what makes <see cref="MultiAccountPrintViewModel"/> reachable at all.</summary>
    [ObservableProperty] private MultiAccountPrintViewModel? _multiAccountPrint;

    /// <summary>The "Multi-Voucher Printing" panel (census 12.6, the multi-VOUCHER half), non-null only while
    /// that page column is open. It is what makes <see cref="MultiVoucherPrintViewModel"/> reachable at all —
    /// the half of row 12.6 that the multi-account panel's own remarks have recorded as absent since PR #56.
    /// </summary>
    [ObservableProperty] private MultiVoucherPrintViewModel? _multiVoucherPrint;

    /// <summary>The multi-account "Export" panel (census 12.7's export arm), non-null only while that column
    /// is open. It is what makes <see cref="MultiAccountExportViewModel"/> reachable at all - the same thing
    /// <see cref="MultiAccountPrint"/> is for the print panel, and the lesson T2-40 was filed for.</summary>
    [ObservableProperty] private MultiAccountExportViewModel? _multiAccountExportPanel;

    /// <summary>The E / Alt+E "Export" panel view model (RQ-14/16), non-null only while that panel column is open.</summary>
    [ObservableProperty] private ExportViewModel? _exportPanel;

    /// <summary>The Y "Export Data" (canonical company backup, RQ-19/DP-4) panel, non-null only while that column is open.</summary>
    [ObservableProperty] private ExportDataViewModel? _exportDataPanel;

    /// <summary>The O / Alt+O "Import" (canonical/CSV company import, RQ-20..24) panel, non-null only while that column is open.</summary>
    [ObservableProperty] private ImportDataViewModel? _importDataPanel;

    /// <summary>The Data -> "Backup Company" panel (the R-7 carve-out), non-null only while that column is open.</summary>
    [ObservableProperty] private BackupCompanyViewModel? _backupCompanyPanel;

    /// <summary>The Data -> "Restore Company" panel (the R-7 carve-out), non-null only while that column is open.</summary>
    [ObservableProperty] private RestoreCompanyViewModel? _restoreCompanyPanel;

    /// <summary>The Data -> Split -> "Verify Data" panel (census 16.5/16.6), non-null only while that column is open.</summary>
    [ObservableProperty] private VerifyDataViewModel? _verifyDataPanel;

    /// <summary>The Data -> Split -> "Split Data" panel (census 16.5), non-null only while that column is open.</summary>
    [ObservableProperty] private SplitCompanyViewModel? _splitCompanyPanel;

    /// <summary>The M / Ctrl+M "E-Mail" compose panel (RQ-25/26), non-null only while that column is open.</summary>
    [ObservableProperty] private EmailComposeViewModel? _emailCompose;

    /// <summary>The "SMTP Settings" capture panel (RQ-27), non-null only while that column is open.</summary>
    [ObservableProperty] private SmtpSettingsViewModel? _smtpSettings;

    /// <summary>Census 1.8 — the F1 (Help) &gt; Settings page, non-null only while that column is open.</summary>
    [ObservableProperty] private AppSettingsViewModel? _appSettings;

    /// <summary>
    /// <b>F1 (Help) &gt; Settings &gt; Display &gt; Show bottom bar.</b> Drives the window's status strip (the
    /// "Company: … Current Date: …" navy bar). Vendor: <i>"You can set Show bottom bar to No if you need to
    /// disable the bottom bar to increase viewing space on your screen."</i>
    ///
    /// <para>🔴 <b>Scoped to the STATUS STRIP alone.</b> The notice line and the Accept? (Y/N) prompt share that
    /// same grid row but are bound to their own conditions and are deliberately NOT gated by this flag: the
    /// vendor's sentence buys viewing space, and a switch that could silence a refusal the operator must read
    /// would be a different — and much worse — feature wearing this one's caption.</para>
    /// </summary>
    [ObservableProperty] private bool _showBottomBar = true;

    /// <summary>Census 16.2 — the "Users for Company" panel (Alt+K &gt; Users and Passwords), non-null only
    /// while that column is open.</summary>
    [ObservableProperty] private SecurityUsersViewModel? _securityUsers;

    /// <summary>Census 16.2 — the "Password Policy" panel (Alt+K &gt; Password Policy), non-null only while
    /// that column is open.</summary>
    [ObservableProperty] private PasswordPolicyViewModel? _passwordPolicy;

    /// <summary>🔴 Census 16.1 — the "Data Vault" panel (Alt+K &gt; Data Vault), non-null only while that
    /// column is open.</summary>
    [ObservableProperty] private CompanyVaultViewModel? _dataVault;

    /// <summary>🔴 Census 16.1 — the passphrase prompt for a VAULTED company chosen on Company Select,
    /// non-null only while it is up. Unlike every other panel here it is reached with NO company open.</summary>
    [ObservableProperty] private CompanyUnlockViewModel? _companyUnlock;

    /// <summary>The W "Share via WhatsApp" panel (census row 14.10), non-null only while that column is open.</summary>
    [ObservableProperty] private WhatsAppShareViewModel? _whatsAppShare;

    /// <summary>The graphical dashboard (census row 14.3), non-null only while that column is open.</summary>
    [ObservableProperty] private DashboardViewModel? _dashboard;

    /// <summary>The RQ-7 ledger-vouchers drill column (a drilled TB/BS/P&amp;L ledger's LedgerBook), non-null only while open.</summary>
    [ObservableProperty] private LedgerVouchersViewModel? _ledgerVouchers;

    /// <summary>The RQ-7 read-only voucher-detail drill column, non-null only while that column is open (rightmost).</summary>
    [ObservableProperty] private VoucherDetailViewModel? _voucherDetail;

    /// <summary>Census 4.9–4.16 — the read-only PURE-STOCK voucher-detail drill column, non-null only while
    /// that column is open (rightmost).</summary>
    [ObservableProperty] private InventoryVoucherDetailViewModel? _inventoryVoucherDetail;

    /// <summary>
    /// True on the pre-company centred-menu screens (Company Select / Create Company). On the Gateway
    /// the cascade view (<see cref="IsGatewayCascade"/>) is shown instead of this centred menu.
    /// </summary>
    public bool IsMenuScreen => !IsGatewayCascade
        && Reports is null && VoucherEntry is null && InventoryVoucherEntry is null && LedgerMaster is null
        && AccountGroupMaster is null
        && MultiMasterCreate is null
        && ChartOfAccounts is null
        && Outstandings is null && CostCategoryMaster is null && CostCentreMaster is null
        && CostReports is null && BudgetMaster is null && BudgetVariance is null
        && BankReconciliation is null && BankStatementImport is null && ScenarioMaster is null
        && InterestReport is null && CurrencyMaster is null && ForexReport is null
        && StockGroupMaster is null && StockCategoryMaster is null && UnitMaster is null
        && VoucherTypeMaster is null
        && GodownMaster is null && StockItemMaster is null && BatchMaster is null && BatchAllocation is null
        && BomMaster is null && BomNameList is null && CopyBomDetails is null && ManufacturingJournalEntry is null && PosBilling is null
        && JobWorkOrderEntry is null && MaterialMovementEntry is null
        && PriceLevels is null && PriceLists is null && ReorderLevels is null
        && EmployeeCategoryMaster is null && EmployeeGroupMaster is null && EmployeeMaster is null
        && PayrollUnitMaster is null && AttendanceTypeMaster is null
        && PayHeadMaster is null && SalaryDetails is null
        && AttendanceVoucher is null && PayrollVoucher is null && PfEcrReport is null
        && EsiContributionReport is null && ProfessionalTaxRegister is null
        && GratuityProvisionRegister is null && BonusRegister is null
        && TaxDeclarationMaster is null && Form24Q is null && Form16 is null && Form12Ba is null
        && GstConfig is null && GstRateSetup is null && Cmp08Report is null && Gstr4Report is null
        && Gstr6Report is null && GstOfflineReturns is null
        && ElectronicLedgersReport is null
        && ItcSetOffReport is null && ItcReversalReport is null && Gstr2bReconReport is null
        && ItcGateReport is null && QrmpReport is null && GstAmendmentsReport is null
        && EInvoiceEWayStatusReport is null
        && ImsActions is null && RunSetOff is null && PostItcReversal is null && Drc03Payment is null
        && RecordIsdCredit is null
        && ImportGstr2b is null
        && GenerateEInvoice is null && GenerateEWayBill is null
        && NatureOfPaymentMaster is null && NatureOfGoodsMaster is null
        && GstRegistrationsMaster is null && GstClassificationMaster is null
        && TdsStatPayment is null && ChallanReconciliation is null && Form26Q is null
        && TcsStatPayment is null && TcsChallanReconciliation is null && Form27EQ is null
        && Form16A is null && Form27D is null && Form27A is null
        && ReportConfig is null
        && ReportSortFilter is null && AddComparisonColumn is null && AutoColumns is null
        && SaveView is null && SavedViews is null && SwitchTo is null && MoreDetails is null
        && PrintPreview is null && PrintConfigPanel is null
        && PrinterPanel is null
        && MultiAccountPrint is null && MultiAccountExportPanel is null
        && ExportPanel is null && ExportDataPanel is null && ImportDataPanel is null
        && BackupCompanyPanel is null && RestoreCompanyPanel is null
        && VerifyDataPanel is null && SplitCompanyPanel is null
        && EmailCompose is null && SmtpSettings is null && AppSettings is null
        && SecurityUsers is null && PasswordPolicy is null && DataVault is null && CompanyUnlock is null
        && LedgerVouchers is null && VoucherDetail is null && InventoryVoucherDetail is null;

    partial void OnReportsChanged(ReportsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnVoucherEntryChanged(VoucherEntryViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnInventoryVoucherEntryChanged(InventoryVoucherEntryViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnLedgerMasterChanged(LedgerMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnAccountGroupMasterChanged(AccountGroupMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnMultiMasterCreateChanged(MultiMasterCreateViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnChartOfAccountsChanged(ChartOfAccountsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnOutstandingsChanged(OutstandingsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnCostCategoryMasterChanged(CostCategoryMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnCostCentreMasterChanged(CostCentreMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnCostReportsChanged(CostReportsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnBudgetMasterChanged(BudgetMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnBudgetVarianceChanged(BudgetVarianceViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnBankReconciliationChanged(BankReconciliationViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnBankStatementImportChanged(BankStatementImportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnScenarioMasterChanged(ScenarioMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnInterestReportChanged(InterestReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnCurrencyMasterChanged(CurrencyMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnForexReportChanged(ForexReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnStockGroupMasterChanged(StockGroupMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnStockCategoryMasterChanged(StockCategoryMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnUnitMasterChanged(UnitMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnVoucherTypeMasterChanged(VoucherTypeMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnGodownMasterChanged(GodownMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnStockItemMasterChanged(StockItemMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnBatchMasterChanged(BatchMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnBatchAllocationChanged(BatchAllocationViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnBomMasterChanged(BomMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnBomNameListChanged(BomNameListViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnCopyBomDetailsChanged(CopyBomDetailsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnManufacturingJournalEntryChanged(ManufacturingJournalEntryViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnJobWorkOrderEntryChanged(JobWorkOrderEntryViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnMaterialMovementEntryChanged(MaterialMovementEntryViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnPosBillingChanged(PosBillingViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnGstConfigChanged(GstConfigViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnGstRateSetupChanged(GstRateSetupViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnCmp08ReportChanged(Cmp08ReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnGstr4ReportChanged(Gstr4ReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnGstr6ReportChanged(Gstr6ReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnGstOfflineReturnsChanged(GstOfflineReturnsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnElectronicLedgersReportChanged(ElectronicLedgersReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnItcSetOffReportChanged(ItcSetOffReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnItcReversalReportChanged(ItcReversalReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnGstr2bReconReportChanged(Gstr2bReconReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnItcGateReportChanged(ItcGateReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnQrmpReportChanged(QrmpReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnGstAmendmentsReportChanged(GstAmendmentsReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnEInvoiceEWayStatusReportChanged(EInvoiceEWayStatusReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnImsActionsChanged(ImsActionsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnRunSetOffChanged(RunSetOffViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnPostItcReversalChanged(PostItcReversalViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnRecordIsdCreditChanged(RecordIsdCreditViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnDrc03PaymentChanged(Drc03PaymentViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnImportGstr2bChanged(ImportGstr2bViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnGenerateEInvoiceChanged(GenerateEInvoiceViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnGenerateEWayBillChanged(GenerateEWayBillViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnNatureOfPaymentMasterChanged(NatureOfPaymentMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnNatureOfGoodsMasterChanged(NatureOfGoodsMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnGstRegistrationsMasterChanged(GstRegistrationsMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnGstClassificationMasterChanged(GstClassificationMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnTdsStatPaymentChanged(TdsStatPaymentViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnChallanReconciliationChanged(ChallanReconciliationViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnForm26QChanged(Form26QViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnTcsStatPaymentChanged(TcsStatPaymentViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnTcsChallanReconciliationChanged(TcsChallanReconciliationViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnForm27EQChanged(Form27EQViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnForm16AChanged(Form16AViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnForm27DChanged(Form27DViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnForm27AChanged(Form27AViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnPriceLevelsChanged(PriceLevelsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnPriceListsChanged(PriceListsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnReorderLevelsChanged(ReorderLevelsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnEmployeeCategoryMasterChanged(EmployeeCategoryMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnEmployeeGroupMasterChanged(EmployeeGroupMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnEmployeeMasterChanged(EmployeeMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnPayrollUnitMasterChanged(PayrollUnitMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnAttendanceTypeMasterChanged(AttendanceTypeMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnPayHeadMasterChanged(PayHeadMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnSalaryDetailsChanged(SalaryStructureMasterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnAttendanceVoucherChanged(AttendanceVoucherEntryViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnPayrollVoucherChanged(PayrollVoucherEntryViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnPfEcrReportChanged(PfEcrReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnEsiContributionReportChanged(EsiContributionReportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnProfessionalTaxRegisterChanged(ProfessionalTaxRegisterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnGratuityProvisionRegisterChanged(GratuityProvisionRegisterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnBonusRegisterChanged(BonusRegisterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnTaxDeclarationMasterChanged(TaxDeclarationViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnForm24QChanged(Form24QViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnForm16Changed(Form16ViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnForm12BaChanged(Form12BaViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnReportConfigChanged(ReportConfigViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnReportSortFilterChanged(ReportSortFilterViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnAddComparisonColumnChanged(AddComparisonColumnViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnAutoColumnsChanged(AutoColumnsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnSaveViewChanged(SaveViewViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnSavedViewsChanged(SavedViewsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnSwitchToChanged(SwitchToViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnMoreDetailsChanged(MoreDetailsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnPrintPreviewChanged(PrintPreviewViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnPrintConfigPanelChanged(PrintConfigViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnPrinterPanelChanged(PrinterSelectionViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnMultiAccountPrintChanged(MultiAccountPrintViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnMultiVoucherPrintChanged(MultiVoucherPrintViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnMultiAccountExportPanelChanged(MultiAccountExportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnExportPanelChanged(ExportViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnExportDataPanelChanged(ExportDataViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnImportDataPanelChanged(ImportDataViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnBackupCompanyPanelChanged(BackupCompanyViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnRestoreCompanyPanelChanged(RestoreCompanyViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnVerifyDataPanelChanged(VerifyDataViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnSplitCompanyPanelChanged(SplitCompanyViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnEmailComposeChanged(EmailComposeViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnSmtpSettingsChanged(SmtpSettingsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnAppSettingsChanged(AppSettingsViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnSecurityUsersChanged(SecurityUsersViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnPasswordPolicyChanged(PasswordPolicyViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnDataVaultChanged(CompanyVaultViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnCompanyUnlockChanged(CompanyUnlockViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnLedgerVouchersChanged(LedgerVouchersViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnVoucherDetailChanged(VoucherDetailViewModel? value) => OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnInventoryVoucherDetailChanged(InventoryVoucherDetailViewModel? value) =>
        OnPropertyChanged(nameof(IsMenuScreen));
    partial void OnIsGatewayCascadeChanged(bool value) => OnPropertyChanged(nameof(IsMenuScreen));

    /// <summary>
    /// Which Gateway submenu the rightmost MENU column is showing (Root / Vouchers / Create) — for the
    /// step-back semantics. A page column on top of the root reads as <see cref="GatewayMenu.Root"/>.
    /// </summary>
    public GatewayMenu CurrentGatewayMenu { get; private set; } = GatewayMenu.Root;

    /// <summary>The currently open company (null before one is selected/created).</summary>
    public Company? Company { get; private set; }

    /// <summary>Index of the highlighted item in the centred pre-company menu.</summary>
    private int _menuSelectedIndex;

    private int _activeColumnIndex;

    /// <summary>
    /// Index of the focused (active) column in the cascade.
    /// <para>
    /// WI-2 — this setter is also the single reset point for picker type-ahead. Focus moving to a different
    /// column is exactly "Esc / a completed selection / entering or leaving a column", so clearing the prefix
    /// on BOTH the column being left and the one being entered covers every reset the feature needs, with no
    /// per-call-site resets to forget at the ~125 places a column is pushed. Type-ahead itself never touches
    /// this index (it only moves the highlight), so a prefix being typed is never cleared underneath it.
    /// </para>
    /// </summary>
    public int ActiveColumnIndex
    {
        get => _activeColumnIndex;
        private set
        {
            if (_activeColumnIndex == value) return;

            ColumnAtOrNull(_activeColumnIndex)?.ResetTypeAhead();
            _activeColumnIndex = value;
            ColumnAtOrNull(value)?.ResetTypeAhead();
        }
    }

    /// <summary>The cascade column at <paramref name="index"/>, or null when out of range.</summary>
    private GatewayColumn? ColumnAtOrNull(int index) =>
        index >= 0 && index < Columns.Count ? Columns[index] : null;

    public MainWindowViewModel() : this(new CompanyStorage()) { }

    public MainWindowViewModel(CompanyStorage storage)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));

        // Built HERE and not in ShowCreateCompany, so it is never null. The company-creation screen is driven
        // directly by ~150 test fixtures that set NewCompanyName and call CreateCompany() without ever opening
        // the screen; a lazily-built form would make CreateCompany read a null and need a second code path.
        CreateCompanyProfile = new CompanyProfileViewModel(_storage, () => { });

        // WI-9: the SHARED choke point for bare-letter hotkeys. Columns are pushed from ~125 call sites, so
        // assigning here — as a column enters the cascade — is what makes the accelerators reach EVERY menu
        // column (root, submenu, picker) instead of only the ones a builder remembered to call. Page columns
        // hold no rows, so it is a no-op for them.
        Columns.CollectionChanged += (_, e) =>
        {
            // WI-2: a column POPPED off the cascade (Esc / Back / a page replacing it) is left with whatever
            // type-ahead prefix was mid-flight. It is removed BEFORE ActiveColumnIndex moves, so the focus-change
            // reset cannot see it — clear it here, where every removal passes.
            if (e.OldItems is not null)
                foreach (GatewayColumn column in e.OldItems)
                    column.ResetTypeAhead();

            if (e.NewItems is null) return;
            foreach (GatewayColumn column in e.NewItems)
                column.AssignHotKeys();
        };

        ShowCompanySelect();
    }

    // =============================================================== screen: company select

    /// <summary>
    /// Shows the company-selection menu: existing companies + Create + Load Demo.
    ///
    /// <para>🔴 <b>It dismisses the Go To overlay.</b> <c>ClearSubScreens</c> does not null
    /// <see cref="GoTo"/> (the overlay is not a column), so before this line a shut — or any other route to this
    /// screen — left the jump list floating over Company Select with an index built from a company that is no
    /// longer open. <see cref="CanOpenGoTo"/> already refuses to OPEN it here for exactly that reason; leaving one
    /// already up was the same state arrived at from the other side.</para>
    /// </summary>
    public void ShowCompanySelect()
    {
        CurrentScreen = Screen.CompanySelect;
        ScreenTitle = "Company Info — Select Company";
        Message = null;
        CloseGoTo();
        ClearSubScreens();
        LeaveCascade();
        Menu.Clear();

        foreach (var entry in _storage.ListCompanies())
        {
            var captured = entry;
            Menu.Add(new MenuItemViewModel(captured.Name, () => OpenExisting(captured), "Open"));
        }

        Menu.Add(new MenuItemViewModel("Create Company", ShowCreateCompany, "F3"));

        // 🔴 THE FRESH-INSTALL DOOR TO RESTORE — census row 13.2, the headline of T1-7: "Restore is unreachable
        // on a fresh install … the exact disaster-recovery case backup exists for is the one case it cannot
        // serve." A machine that has just lost its only company lands HERE, on a screen that offered Create and
        // a demo, and the operator holding the backup had nowhere to go. Removing the two locks on the Data
        // menu makes the panel reachable once something is open; this row is what makes it reachable when
        // NOTHING is. It is listed on every visit, not only when the list above is empty: a second machine that
        // already has one book still needs to restore a different one onto it.
        Menu.Add(new MenuItemViewModel("Restore Company", OpenRestoreCompany, "Restore"));

        Menu.Add(new MenuItemViewModel("Load Robert Demo", LoadRobertDemo, "Demo"));

        SetMenuSelected(0);
        BuildButtonBar();
    }

    /// <summary>
    /// The company-creation form's profile fields (mailing name, postal block, book dates, base currency).
    ///
    /// <para><b>The NAME is deliberately NOT read from here.</b> It stays on <see cref="NewCompanyName"/>,
    /// which ~150 test fixtures set directly before calling <see cref="CreateCompany"/>, and which the
    /// creation form has always bound. Routing it through this form as well would give the same value two
    /// homes and one of them would eventually go stale.</para>
    /// </summary>
    public CompanyProfileViewModel CreateCompanyProfile { get; }

    private void ShowCreateCompany()
    {
        CurrentScreen = Screen.CreateCompany;
        ScreenTitle = "Company Creation";
        NewCompanyName = string.Empty;
        ResetCreateCompanyProfile();
        Message = "Enter the company details, then press Ctrl+A (or Enter) to create.";
        LeaveCascade();
        Menu.Clear();
        BuildButtonBar();
    }

    /// <summary>Clears the creation form back to its seeded defaults, so a second create starts blank.</summary>
    private void ResetCreateCompanyProfile()
    {
        CreateCompanyProfile.MailingName = string.Empty;
        CreateCompanyProfile.Address = string.Empty;
        CreateCompanyProfile.SelectedState = null;
        CreateCompanyProfile.Country = "India";
        CreateCompanyProfile.Pin = string.Empty;
        CreateCompanyProfile.FinancialYearStartText = string.Empty;
        CreateCompanyProfile.BooksBeginFromText = string.Empty;
        CreateCompanyProfile.BaseCurrencySymbol = "₹";
        CreateCompanyProfile.BaseCurrencyName = "INR";
        CreateCompanyProfile.DecimalPlacesText = "2";
        CreateCompanyProfile.DecimalUnitName = "Paisa";
        CreateCompanyProfile.ClearMessage();
    }

    /// <summary>
    /// Creates a fresh seeded company from the creation form, saves it, and opens it. No-op on a blank name.
    ///
    /// <para><b>A creation where nothing but the name was typed must stay byte-identical to what this method
    /// produced before the form existed.</b> Every profile field is applied only when it was actually typed —
    /// blank leaves the seeded default in place — and the two dates are passed through as <c>null</c> so
    /// <c>CompanyFactory.CreateSeeded</c>'s own defaulting still governs. That is what keeps ~150 existing
    /// fixtures, and every book already on disk, exactly where they were.</para>
    ///
    /// <para><b>🔴 THE NAME COLLISION IS REFUSED HERE, and it is a book-eater, not a nicety.</b> The company's
    /// <c>.db</c> path is derived from its name with the invalid filename characters replaced
    /// (<c>CompanyStorage.PathForName</c>), and <c>CompanyStorage.Load</c> takes the FIRST company row in the
    /// file. So creating "Acme/Traders" on a machine that already has "Acme_Traders" used to write a SECOND
    /// company row into the FIRST company's file, with no exception and no message — and everything typed into
    /// the second one then became unreachable forever, because the loader never returns it. <b>Alteration refuses
    /// the same collision</b> — <c>CompanyStorage.Rename</c> tests the sanitised destination path before it moves
    /// anything (this comment used to say alteration "refuses to rename" outright, which was true only while the
    /// rename was carved out; census row 1.4 shipped it 2026-09-05). Create and alter must agree on which names
    /// are refusable, so the check is here too. <c>Exists</c> tests the SANITISED path, which is what makes it catch the colliding pair rather than
    /// only the identical name. <b>WHICH pairs collide is platform-dependent</b> — <c>/</c> collapses
    /// everywhere, <c>:</c> only on Windows; see <c>CompanyStorage.PathForName</c> for the full note.</para>
    ///
    /// <para><b>And the domain's own refusals are reported, not thrown.</b> <c>CreateSeeded</c> runs
    /// <c>new Company(...)</c>, whose constructor throws on an impossible pair of book dates; nothing between
    /// here and the Avalonia dispatcher catches, so an escaped exception is a crash with no message on the
    /// form. The screen pre-validates, and this is the backstop behind it.</para>
    /// </summary>
    public void CreateCompany()
    {
        var name = (NewCompanyName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            Message = "A company name is required.";
            return;
        }

        if (_storage.Exists(name))
        {
            Message = $"A company file already exists for '{name}'. "
                    + "Company names must differ by more than the characters a filename cannot hold.";
            return;
        }

        // Pre-validate the typed profile BEFORE anything is created, so a bad PIN or an impossible pair of
        // book dates is a message on the form rather than a half-created company.
        if (!CreateCompanyProfile.TryReadForCreate(out var profile))
        {
            Message = CreateCompanyProfile.Message;
            return;
        }

        Company company;
        try
        {
            company = Apex.Ledger.Services.CompanyFactory.CreateSeeded(
                name, profile.FinancialYearStart, profile.BooksBeginFrom);

            if (profile.MailingName is { } mailing) company.MailingName = mailing;
            if (profile.Address is { } address) company.Address = address;
            if (profile.State is { } state) company.State = state;
            if (profile.Country is { } country) company.Country = country;
            if (profile.Pin is { } pin) company.Pin = pin;
            if (profile.BaseCurrencySymbol is { } symbol) company.BaseCurrencySymbol = symbol;
            if (profile.BaseCurrencyName is { } currency) company.BaseCurrencyName = currency;
            if (profile.DecimalPlaces is { } places) company.DecimalPlaces = places;
            if (profile.DecimalUnitName is { } unit) company.DecimalUnitName = unit;

            _storage.Save(company);
        }
        catch (Exception ex) when (SaveFailure.IsReportable(ex))
        {
            // Nothing has been opened, so there is nothing to roll back — the half-built aggregate is local and
            // is dropped with the frame. The form keeps everything the operator typed.
            CreateCompanyProfile.Refuse(ex.Message);
            Message = ex.Message;
            return;
        }

        OpenCompany(company);
    }

    /// <summary>
    /// Opens <b>Company Alteration</b> for the OPEN company as a cascade page column: the same profile fields
    /// the creation screen captures, pre-filled.
    ///
    /// <para><b>This screen carries BOTH company verbs census row 1.4 owes</b>, and it is the reference product's
    /// own screen for both (RULING 14 / R7 — <i>help.tallysolutions.com/…/set-up-company-tally/</i>): editing the
    /// <b>Name</b> and accepting RENAMES the book (see <see cref="CompanyProfileViewModel.IsNameEditable"/> — the
    /// name shipped read-only until 2026-09-05 and this comment said so), and <b>Alt+D</b> raises the confirmation
    /// that DELETES it (see <see cref="RequestDeleteOpenCompany"/>).</para>
    ///
    /// <para><b>No accelerator — and the honest reason is scope, not a chord collision.</b> The reference
    /// product reaches company alteration through a COMPANY MENU on <c>Alt+K</c> (Book PDF p.15, Study Guide
    /// pp.61/267 — both [V]). This row shipped saying that chord "is already bound in this application", which
    /// overstates it: measured at <c>Views/MainWindow.axaml.cs</c> line 757 (re-pointed 2026-08-18 — the
    /// comment cited line 653, which now holds the Ctrl+T post-dated toggle; re-located by CONTENT, since the
    /// file's only <c>Key.K</c> test is the one quoted next), the saved-views binding is
    /// <c>Key.K &amp;&amp; Alt &amp;&amp; vm.IsReportContext</c> — it is bound in REPORT context only, and on
    /// the Gateway root column, where this row lives, <c>Alt+K</c> is unbound. The dispatcher already scopes
    /// that chord by context, so a Gateway-scoped one would follow the existing pattern rather than create an
    /// arbitration hazard.
    /// <b>What is actually missing is the menu the chord opens.</b> The attested route is Alt+K → a company
    /// menu → Alter, and this application has no company menu; binding Alt+K straight to this one page would
    /// be an invented shortcut wearing an attested chord, which is worse than none. The row is therefore
    /// reached by arrow and Enter, like Chart of Accounts, and the company menu is logged as owed —
    /// <c>docs/w0-2-company-screen-grounding.md</c> §9 item 17.</para>
    /// </summary>
    public void ShowAlterCompany()
    {
        if (Company is null) return;

        // 🔴 `onChanged` re-syncs the STATUS LINE as well as the button bar, and that became load-bearing when the
        // Name field went editable for census row 1.4: accepting this screen can now RENAME the open book, and the
        // status line — which names the open company — would otherwise keep showing the old name until the operator
        // shut and re-opened the company. `Company` is a plain property with no change notification, so nothing
        // else would ever notice.
        var page = new CompanyProfileViewModel(Company, _storage, onChanged: () =>
        {
            if (Company is { } open) StatusCompany = open.Name;
            BuildButtonBar();
        });
        OpenPageColumn(new GatewayColumn("Company Alteration", page), Screen.AlterCompany,
            "Company Alteration", () => AlterCompany = page);
    }

    /// <summary>
    /// RELEASES the open book — <see cref="Company"/> goes null, the status line stops naming it — and returns to
    /// Company Select.
    ///
    /// <para>🔴 <b>Its ONE caller is the company DELETE (census row 1.4), and that is why it is private.</b> Once
    /// the <c>.db</c> is gone the shell cannot be left holding an aggregate whose file no longer exists: every
    /// later save would silently re-create the deleted book at the same path. W2-18 first wrote this as a public
    /// "Shut Company" verb for a Gateway menu column that <see cref="BuildRootColumn"/> now explains was removed
    /// as unfaithful — leaving it public would have left a method no operator could reach, which is the exact
    /// defect class (<c>CompanyStorage.Rename</c>, <c>CostReports.BuildLedgerBreakup</c>) this pass exists to stop
    /// repeating. <b>The Shut verb itself is NOT claimed as built</b>: it belongs with the Alt+K top menu, inside
    /// open user ruling U-6.</para>
    ///
    /// <para><b>The three status fields are reset by hand because nothing else does it.</b> <see cref="Company"/>
    /// is a plain property, not an <c>[ObservableProperty]</c>, so there is no change handler to hang this on;
    /// <see cref="OpenCompany"/> sets these three together on the way in and this is their only way out.
    /// <see cref="ShowCompanySelect"/> then clears the sub screens and the cascade.</para>
    /// </summary>
    private void ReleaseOpenCompany()
    {
        Company = null;
        OpenEntry = null;
        // 🔴 Census 16.1 — the held passphrase must not outlive the book it opens. Shutting a vaulted company
        // and opening a DIFFERENT one would otherwise leave the vault session pointing at the old file, and
        // every save on the new company would land in the old company's encrypted book.
        _storage.CloseVault();
        StatusCompany = "No company loaded";
        StatusDate = string.Empty;
        ShowCompanySelect();
    }

    /// <summary>Builds, saves and opens the embedded Robert demo (creating a populated company).</summary>
    public void LoadRobertDemo()
    {
        var name = UniqueDemoName();
        var company = DemoData.BuildRobert(name);
        _storage.Save(company);
        OpenCompany(company);
    }

    private string UniqueDemoName()
    {
        var baseName = DemoData.DefaultName;
        if (!_storage.Exists(baseName)) return baseName;
        for (var i = 2; i < 1000; i++)
        {
            var candidate = $"{baseName} ({i})";
            if (!_storage.Exists(candidate)) return candidate;
        }
        return $"{baseName} {Guid.NewGuid():N}";
    }

    /// <summary>
    /// 🔴 <b>Census 16.1 — WHICH FILE the open company came from.</b> Null when no company is open, or when
    /// the open one is a demo that has never been written to disk.
    ///
    /// <para>It had to be introduced because the file is no longer derivable from the name: a vaulted book
    /// lives under an opaque filename with no name in it at all. Every screen that acts on the FILE rather
    /// than the aggregate — today that is the Data Vault — reads it, and the vault re-points it whenever an
    /// operation MOVES the book.</para>
    /// </summary>
    public CompanyEntry? OpenEntry { get; private set; }

    /// <summary>
    /// Opens a company chosen on Company Select.
    ///
    /// <para>🔴 <b>Census 16.1 — a VAULTED company diverts to the passphrase prompt instead of opening.</b>
    /// Without this the row is listed (as asterisks) and Enter on it simply fails, which is the "listed but
    /// unopenable" half-feature this row's design explicitly refused to ship.</para>
    /// </summary>
    private void OpenExisting(CompanyEntry entry)
    {
        if (entry.IsVaulted)
        {
            ShowCompanyUnlock(entry);
            return;
        }

        try
        {
            var company = _storage.Load(entry);
            OpenCompany(company, entry);
        }
        catch (Exception ex)
        {
            Message = $"Could not open '{entry.Name}': {ex.Message}";
        }
    }

    /// <summary>Puts up the passphrase prompt for a vaulted company (census 16.1).</summary>
    private void ShowCompanyUnlock(CompanyEntry entry)
    {
        var prompt = new CompanyUnlockViewModel(entry);
        CurrentScreen = Screen.CompanyUnlock;
        ScreenTitle = prompt.Title;
        Message = null;
        Menu.Clear();
        LeaveCascade();
        CompanyUnlock = prompt;
        BuildButtonBar();
    }

    // =============================================================== screen: gateway (cascade)

    /// <param name="entry">
    /// 🔴 Census 16.1 — WHICH FILE this company came from. Supplied by the two paths that opened a book that
    /// already existed (<see cref="OpenExisting"/> and <see cref="UnlockCompany"/>); left null by creation and
    /// by the demo loader, which have just written a PLAIN book at the name-derived path and so can have it
    /// derived. Deriving it unconditionally would be wrong for a vaulted book, whose file is not named after
    /// it — and setting it here rather than at each call site is what stops a stale entry from a previously
    /// open company surviving into this one.
    /// </param>
    private void OpenCompany(Company company, CompanyEntry? entry = null)
    {
        OpenEntry = entry ?? new CompanyEntry(company.Name, _storage.PathForName(company.Name));
        Company = company;
        StatusCompany = company.Name;
        StatusDate = ApexDate.Format(company.FinancialYearStart);
        ShowGateway();

        // 🔴 USER RULING 26 — the on-open warning for a book whose CLOSING STOCK VALUE MOVED on upgrade to
        // schema v65 (census 3.4, defect T0-2). It is raised AFTER ShowGateway deliberately: ShowGateway clears
        // `Message`, and `Notice` is an 11px status line wiped on the next change of screen — neither survives
        // long enough, and neither is loud enough, for a change that moves the Balance Sheet. This gets its own
        // persistent banner that the operator must dismiss. Empty for every book the migration never touched,
        // which is the whole point: see ValuationRemediationNotice.
        ValuationRemediationWarning = ValuationRemediationNotice.For(company);
    }

    /// <summary>
    /// 🔴 <b>The ruling-26 upgrade warning currently on screen</b> — non-empty only for a book whose stock items
    /// were migrated off the retired Last-Sale-Cost basis at schema v65, and therefore whose closing stock,
    /// Profit &amp; Loss and Balance Sheet figures moved. Rendered as a dismissible banner across the top of the
    /// Gateway, not in the status bar. Set by <see cref="OpenCompany"/>; cleared only by the operator.
    /// </summary>
    [ObservableProperty] private string _valuationRemediationWarning = string.Empty;

    /// <summary>
    /// Dismisses the ruling-26 upgrade warning for this session.
    ///
    /// <para>🔴 <b>Dismissal is SESSION-LOCAL and does not clear the
    /// <see cref="StockItem.ValuationRemediatedFrom"/> marker</b>, so the warning returns on the next open. That
    /// is a deliberately conservative choice, stated rather than hidden: clearing the marker would destroy the
    /// only record that a book's figures were restated, and this build will not silently discard evidence of a
    /// movement in reported profit. Whether acknowledgement should persist is a user decision, recorded as owed.</para>
    /// </summary>
    public void DismissValuationRemediationWarning() => ValuationRemediationWarning = string.Empty;

    /// <summary>
    /// Shows the cascading Gateway of Apex Solutions for the open company: column 1 is the root menu
    /// (MASTERS / TRANSACTIONS / REPORTS sections with their items), reset to a single column with the
    /// first item highlighted. Drilling in adds columns to the right.
    /// </summary>
    public void ShowGateway()
    {
        if (Company is null) { ShowCompanySelect(); return; }

        CurrentScreen = Screen.Gateway;
        CurrentGatewayMenu = GatewayMenu.Root;
        ScreenTitle = "Gateway of Apex Solutions";
        Message = null;
        ClearSubScreens();
        EnterCascade();

        Columns.Clear();
        // WI-1 (DEFECT 2) — the cascade was rebuilt from scratch, so any armed Alt+C request lost its column.
        AbandonCreateOnTheFlyIfColumnGone();
        Columns.Add(BuildRootColumn());
        ActiveColumnIndex = 0;
        Columns[0].SelectFirstSelectable();
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Builds the root Gateway menu column (its section headers and their items).</summary>
    private GatewayColumn BuildRootColumn()
    {
        var col = new GatewayColumn("Gateway of Apex Solutions");

        // ---- MASTERS ----
        // "Alter Company" sits HERE, between Create and Chart of Accounts, and the placement is a correction,
        // not a preference. `docs/invented-vs-cloned.md` IV-29 records this exact menu as invented — "The
        // Gateway's sections and vocabulary are ours, not Tally's — and 'Alter' is not on it" — diagnoses the
        // cause as "the menu GREW A SECTION PER PHASE rather than being laid out once from the reference
        // product", and prescribes: add "Alter" to MASTERS. This row first shipped as a NEW "Company" section
        // placed AHEAD of Masters, i.e. all three moves IV-29 names as wrong, and it moved the Gateway's
        // default keyboard highlight off Masters → Create for every entry into the screen — a product-wide
        // navigation change riding in on an address-capture slice. Under Masters the highlight is back where
        // it was and the section list is the one the register already catalogues.
        // The DIVERGENCE that remains is recorded rather than hidden: the reference product's Masters → Alter
        // is a master-alteration submenu, whereas this row alters the COMPANY. See IV-29 and
        // docs/w0-2-company-screen-grounding.md §9 item 17.
        col.Add(MenuItemViewModel.Header("Masters"));
        col.Add(new MenuItemViewModel("Create", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        // Census 6.28 clause (iii) / 6.36 (wave 13, track ic) — "Alter Master", the vendor's own name for the
        // master-alteration route ("Alt+G (Go To) > Create Master/Alter Master > TDS Nature of Payments",
        // help.tallysolutions.com/tally-prime/india-tds/form-27q-tally/; "Alt+G (Go To) > Alter Master > TCS Nature
        // of Goods", help.tallysolutions.com/tcs-faq-tally/, both read by content 2026-11-24). Go To indexes the
        // menu, so this row is what makes Alt+G > Alter Master real. 🔴 IT LISTS ONLY THE TWO STATUTORY MASTERS and
        // is surfaced only when TDS or TCS is on: every other master is still altered from its own list
        // (Ctrl+Enter), and widening this submenu to them is not this wave's work (IV-380). Gated so a company with
        // neither tax sees exactly the root it always did (ER-13).
        if (TdsFeatureOn || TcsFeatureOn)
            col.Add(new MenuItemViewModel("Alter Master", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        col.Add(new MenuItemViewModel("Alter Company", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Chart of Accounts", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        // ---- STATUTORY (F11 Company Features → Statutory Configuration) ----
        // This one F11 page hosts GST *and* TDS/TCS, Payroll Statutory (PF/ESI/PT) and §192 salary-TDS, gratuity and
        // bonus (its own title is "Statutory Configuration (F11)"). Labelling the entry "GST" hid the salary-TDS
        // enable toggle from anyone not looking under GST (WI-8); "GST & Taxation" signals the tax config lives here.
        col.Add(MenuItemViewModel.Header("Statutory"));
        col.Add(new MenuItemViewModel("GST & Taxation", () => { }, "F11", isSubItem: true, kind: MenuItemKind.Page));
        // GST Rate Setup (dated GST 2.0 rate + cess bulk maintenance; Phase 9 slice 1) — only once GST is enabled.
        if (Company is { GstEnabled: true })
            col.Add(new MenuItemViewModel("GST Rate Setup", () => { }, "Ctrl+R", isSubItem: true, kind: MenuItemKind.Page));

        // ---- TRANSACTIONS ----
        col.Add(MenuItemViewModel.Header("Transactions"));
        col.Add(new MenuItemViewModel("Vouchers", () => { }, "F4–F9  ▸", isSubItem: true, kind: MenuItemKind.Group));
        col.Add(new MenuItemViewModel("Banking", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        col.Add(new MenuItemViewModel("Day Book", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        // ---- REPORTS ----
        col.Add(MenuItemViewModel.Header("Reports"));
        col.Add(new MenuItemViewModel("Balance Sheet", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Profit & Loss A/c", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Trial Balance", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Account Books", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        col.Add(new MenuItemViewModel("Statements", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        col.Add(new MenuItemViewModel("Statements of Accounts", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        col.Add(new MenuItemViewModel("Inventory Reports", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        col.Add(new MenuItemViewModel("GST Reports", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        col.Add(new MenuItemViewModel("Exception Reports", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        // Dashboard (census row 14.3) — the graphical dashboards (line and bar charts only; pie charts are a
        // documented deliberate non-feature).
        // 🔴 THE ROUTE CLAIM THAT USED TO SIT HERE WAS FALSE. It said "the reference product reaches these from
        // F1 > Settings > Startup", so this row was framed as a fallback we invented. Measured 2026-09-07 at
        // help.tallysolutions.com/dashboard-in-tallyprime/: the documented route is "Gateway > Dashboard" (or
        // Alt+G > Dashboard). F1 > Settings > Startup is the separate STARTUP PREFERENCE ("Open Dashboard on
        // loading a Company"), not the way in. This row IS on the root Gateway column, so it matches the
        // vendor's route rather than diverging from it; the startup preference is what we do not have, and it
        // needs a Settings screen that does not exist in src/ yet.
        col.Add(new MenuItemViewModel("Dashboard", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));

        // Payroll Reports (Phase 8 slice 8; RQ-16; catalog §14) — the payslip + pay sheet + payroll register +
        // attendance register + payment advice. Surfaced only when the F11 feature "Maintain Payroll" is on (ER-13),
        // so a company that never enables Payroll is byte-identical to the pre-slice Reports menu.
        if (PayrollFeatureOn)
            col.Add(new MenuItemViewModel("Payroll Reports", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));

        // Statutory Reports (Phase 7 slice 8; catalog §13) — the TDS/TCS exception & outstanding reports and, from
        // Phase 8 slice 4, the Payroll (PF) statutory reports; from Phase 9 slice 3 the Composition Returns (CMP-08 /
        // GSTR-4); from Phase 9 UI-1 the Annual Returns / GST Returns (Advanced) groups. Surfaced only when the F11
        // feature enables TDS, TCS or Payroll Statutory, or the company is a Composition dealer or a Regular GST
        // dealer (ER-13), so a company using none is byte-identical to the pre-slice Reports menu. This group is the
        // ONLY door to the advanced-GST screens, so a plain Regular GST company (GST on, no TDS/TCS/Payroll) must see
        // it — omitting IsRegularGstDealer here made all ten UI-1 screens unreachable through the real cascade.
        // 🔴 W-N1 ADDED `{ VatEnabled: true }` TO THIS DISJUNCTION, AND ITS ABSENCE WAS A REAL DEFECT CAUGHT BY
        // StateVatCstReachabilityTests. A liquor or fuel dealer running on State VAT typically has NO GST
        // registration, NO TDS and NO payroll — so without this clause the whole Statutory Reports hub was
        // missing for exactly the companies census area 15 exists to serve, and the three VAT reports below it
        // were unreachable through the real cascade. That is the same omission that once made all ten Phase-9
        // UI-1 screens unreachable by leaving IsRegularGstDealer out of this line.
        if (TdsFeatureOn || TcsFeatureOn || PayrollStatutoryFeatureOn || VatFeatureOn
            || IsCompositionDealer || IsRegularGstDealer)
            col.Add(new MenuItemViewModel("Statutory Reports", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));

        // ---- DATA (the backup/restore carve-out from the otherwise-excluded Phase 10) ----
        // plan.md names backup/restore as the mitigation for its OWN top-ranked data-loss risk (R-7) and then puts
        // it in a phase that is excluded. It is surfaced here as a first-class Gateway section, not a hidden
        // hotkey, because a safety net nobody can find is not a safety net. Only Backup/Restore is carved out —
        // the rest of Phase 10 (security, roles, audit trail, vault) stays excluded.
        col.Add(MenuItemViewModel.Header("Data"));
        col.Add(new MenuItemViewModel("Backup / Restore", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        // Split Company Data (census row 16.5) — the vendor's own Data-menu pairing, quoted at BuildSplitColumn:
        // "Alt+Y (Data) > Split > Verify Data" and "Alt+Y (Data) > Split > Split Data".
        //
        // 🔴 THE LABEL IS THE VENDOR'S NAME FOR THE FEATURE ("Split Company Data") RATHER THAN ITS MENU WORD
        // ("Split"), AND THAT IS A MEASURED DECISION, NOT A SLIP. WI-9 computes this column's bare-letter
        // accelerators, and "Split" has no free letter here (S/p/l/i/t are all taken), so pass 2's augmenting
        // walk re-housed the incumbents to make room — and it took C AWAY FROM "Create", the most-memorised
        // key on the Gateway. "Split Company Data" claims the free 'm' in "Company" in pass 1 and moves
        // nothing. DashboardReachabilityTests.The_root_Gateway_column_paints_exactly_these_accelerators is
        // where that was caught and is where the whole map is pinned; do not shorten this label without
        // re-reading it.
        col.Add(new MenuItemViewModel("Split Company Data", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));

        // 🔴 NO "Company" SECTION IS ADDED HERE, AND THAT IS THE FIDELITY ANSWER, NOT AN OMISSION.
        // W2-18 built one (Header "Company" + a Group row drilling to Create / Alter / Select / Shut) and it was
        // REMOVED on 2026-09-05 rather than re-pointed, because the shipped inventory test
        // `GatewayHierarchyTests.Gateway_exposes_the_sections_with_their_items_nested` caught it and the test was
        // RIGHT on two independent authorities:
        //   • RULING 14 / R7 — the vendor's own help puts every company verb on the TOP MENU, not on this screen:
        //     help.tallysolutions.com/…/set-up-company-tally/ reads "press Alt+K (Company) > Create" and
        //     "press Alt+K (Company) > Alter", and …/company-faq-tally/ gives Alt+F3 (Select Company). A Gateway
        //     SECTION is not where the reference product keeps them.
        //   • `docs/invented-vs-cloned.md` IV-29 states the reference Gateway verbatim — Masters · Transactions ·
        //     Utilities · Reports — and its †† 2026-08-17 block records that W0-2b added exactly this "Company"
        //     section once already and it was corrected out, with the diagnosis that this menu's standing fault
        //     is having GROWN A SECTION PER PHASE. Re-adding it lower down repeats the move it names.
        // Census row 14.9 therefore stays OPEN. What it actually needs is the Alt+K top-menu shell, and the chord
        // is inside open user ruling U-6 — a build agent must not assign it. See the finish-b4 artefact.

        // ---- top-level action: change company ----
        col.Add(new MenuItemViewModel("Quit — Change Company", ShowCompanySelect, "F3", kind: MenuItemKind.Action));

        return col;
    }

    /// <summary>
    /// Builds the "Vouchers" submenu column (Transactions → Vouchers): the eight accounting voucher types —
    /// Contra/Payment/Receipt/Journal/Sales/Purchase under F4–F9, then Credit Note (Alt+F6) and Debit Note
    /// (Alt+F5) — each a page item under its key.
    /// </summary>
    private GatewayColumn BuildVouchersColumn()
    {
        var col = new GatewayColumn("Vouchers");
        col.Add(MenuItemViewModel.Header("Vouchers"));
        col.Add(new MenuItemViewModel("Contra", () => { }, "F4", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Payment", () => { }, "F5", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Receipt", () => { }, "F6", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Journal", () => { }, "F7", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Sales", () => { }, "F8", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Purchase", () => { }, "F9", isSubItem: true, kind: MenuItemKind.Page));
        // Credit Note / Debit Note (Alt+F6 / Alt+F5). Two of the predefined types had NO menu row anywhere in the
        // app — reachable only by their accelerator or the Day-Book Alt+A picker, so an operator who did not
        // already know the key could not find them at all. They belong here beside the sales they reverse (Book
        // p.24 lists Credit Note at #11 and Debit Note at #12), nested under this same VOUCHERS header rather
        // than buried under "Other Vouchers" with the provisional kinds — they are ordinary weekly accounting
        // vouchers (decision D9 option A). The hints are TallyPrime's keys, and the keys this app already binds,
        // so neither row can advertise a dead key.
        col.Add(new MenuItemViewModel("Credit Note", () => { }, "Alt+F6", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Debit Note", () => { }, "Alt+F5", isSubItem: true, kind: MenuItemKind.Page));

        // Inventory (stock/order) voucher kinds under their own groups (professional hierarchy):
        // Order Vouchers [PO, SO]; Inventory Vouchers [GRN, Delivery, Rejection In/Out, Stock Journal, Physical Stock].
        col.Add(MenuItemViewModel.Header("Inventory"));
        col.Add(new MenuItemViewModel("Order Vouchers", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        col.Add(new MenuItemViewModel("Inventory Vouchers", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));

        // Provisional (off-books) voucher kinds under their own group (Reversing Journal / Memorandum).
        col.Add(MenuItemViewModel.Header("Other Vouchers"));
        col.Add(new MenuItemViewModel("Other Vouchers", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));

        // TDS / TCS Stat Payment (Phase 7 slices 3 & 6; catalog §13) — the Payment "Ctrl+F" deposit of the accrued
        // TDS/TCS Payable liability. Each entry is surfaced only when its F11 feature is on, so a company that enables
        // neither is byte-identical (ER-13). The "Statutory" header appears once when either tax is enabled.
        if (Company is { TdsEnabled: true } or { TcsEnabled: true })
        {
            col.Add(MenuItemViewModel.Header("Statutory"));
            if (Company is { TdsEnabled: true })
                col.Add(new MenuItemViewModel("TDS Stat Payment", () => { }, "Ctrl+F", isSubItem: true, kind: MenuItemKind.Page));
            // The TCS deposit deposits collected TCS; its in-screen deposit action is Ctrl+A (no global open accelerator
            // is advertised, so Ctrl+F stays unambiguously the TDS deposit even when both taxes are on — no dead key).
            if (Company is { TcsEnabled: true })
                col.Add(new MenuItemViewModel("TCS Stat Payment", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        }

        // Payroll vouchers (Phase 8 slice 3; RQ-6/RQ-7) — the Attendance / Production voucher (records attendance
        // values, non-accounting) and the Payroll voucher (Ctrl+F4, posts the balanced integrated salary entry),
        // surfaced under their own nested section only when the F11 feature "Maintain Payroll" is on. A company that
        // never enables Payroll shows neither and is byte-identical (ER-13), so the whole header hides when off.
        if (Company is { PayrollEnabled: true })
        {
            col.Add(MenuItemViewModel.Header("Payroll"));
            col.Add(new MenuItemViewModel("Attendance / Production", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Payroll", () => { }, "Ctrl+F4", isSubItem: true, kind: MenuItemKind.Page));
        }
        return col;
    }

    /// <summary>
    /// Builds the "Order Vouchers" submenu column (Transactions → Vouchers → Order Vouchers): the two order
    /// kinds — <b>Purchase Order</b> (Ctrl+F9) and <b>Sales Order</b> (Ctrl+F8) — each a page item. Orders
    /// carry ordered-item lines only and post no stock/accounting effect (an outstanding commitment).
    /// </summary>
    private GatewayColumn BuildOrderVouchersColumn()
    {
        var col = new GatewayColumn("Order Vouchers");
        col.Add(MenuItemViewModel.Header("Order Vouchers"));
        col.Add(new MenuItemViewModel("Purchase Order", () => { }, "Ctrl+F9", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Sales Order", () => { }, "Ctrl+F8", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// Builds the "Inventory Vouchers" submenu column (Transactions → Vouchers → Inventory Vouchers): the six
    /// stock-moving kinds — <b>Receipt Note (GRN)</b> (Alt+F9), <b>Delivery Note</b> (Alt+F8),
    /// <b>Rejection In</b> (Ctrl+F6), <b>Rejection Out</b> (Ctrl+F5), <b>Stock Journal</b> (Alt+F7) and
    /// <b>Physical Stock</b> (Ctrl+F7) — each a page item. They move stock only (no accounting entry, DP-5).
    /// </summary>
    private GatewayColumn BuildInventoryVouchersColumn()
    {
        var col = new GatewayColumn("Inventory Vouchers");
        col.Add(MenuItemViewModel.Header("Inventory Vouchers"));
        col.Add(new MenuItemViewModel("Receipt Note", () => { }, "Alt+F9", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Delivery Note", () => { }, "Alt+F8", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Rejection In", () => { }, "Ctrl+F6", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Rejection Out", () => { }, "Ctrl+F5", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Stock Journal", () => { }, "Alt+F7", isSubItem: true, kind: MenuItemKind.Page));
        // Physical Stock is Ctrl+F7 (TallyPrime's official key). This row printed "F10", which in this app opens
        // the Other Vouchers menu — an advertised key that did something else, while Ctrl+F7 was bound to nothing.
        col.Add(new MenuItemViewModel("Physical Stock", () => { }, "Ctrl+F7", isSubItem: true, kind: MenuItemKind.Page));
        // Manufacturing Journal (Phase 6 Cluster 2; RQ-11/RQ-53) — a Stock-Journal-derived type reached under
        // Inventory Vouchers via Alt+F7 (the manufacturing shortcut), surfaced only when the F12 config
        // "Set Components (BOM)" is on (RQ-10/RQ-52), so a non-BOM company is unaffected.
        if (Company is { SetComponentsBom: true })
            col.Add(new MenuItemViewModel("Manufacturing Journal", () => { }, "Alt+F7", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// Opens the "Order Vouchers" submenu column directly (Transactions → Vouchers → Order Vouchers) — the
    /// public entry the Ctrl+F8/F9 hotkeys / tests use. Rebuilds the cascade to [root → Vouchers → Order
    /// Vouchers] and focuses it.
    /// </summary>
    public void ShowOrderVouchersMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        ShowVouchersMenu();
        SelectVouchersChild("Order Vouchers");
        OpenSubmenuColumn(BuildOrderVouchersColumn(), GatewayMenu.OrderVouchers,
            "Gateway of Apex Solutions — Order Vouchers");
    }

    /// <summary>
    /// Opens the "Inventory Vouchers" submenu column directly (Transactions → Vouchers → Inventory Vouchers) —
    /// the public entry the Alt+F7/8/9 + Ctrl+F5/6 hotkeys / tests use. Rebuilds the cascade to
    /// [root → Vouchers → Inventory Vouchers] and focuses it.
    /// </summary>
    public void ShowInventoryVouchersMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        ShowVouchersMenu();
        SelectVouchersChild("Inventory Vouchers");
        OpenSubmenuColumn(BuildInventoryVouchersColumn(), GatewayMenu.InventoryVouchers,
            "Gateway of Apex Solutions — Inventory Vouchers");
    }

    /// <summary>Highlights a named child of the (rightmost) Vouchers submenu column before drilling into it.</summary>
    private void SelectVouchersChild(string label)
    {
        var vouchers = Columns[^1];
        for (var i = 0; i < vouchers.Items.Count; i++)
            if (vouchers.Items[i].IsSelectable && vouchers.Items[i].Label == label)
            {
                vouchers.SetSelected(i);
                break;
            }
    }

    /// <summary>
    /// Builds the "Other Vouchers" submenu column (Transactions → Vouchers → Other Vouchers): the two
    /// provisional voucher kinds — <b>Reversing Journal</b> (carries an Applicable-Upto date) and
    /// <b>Memorandum</b> (a non-affecting suspense entry) — each a page item under this group.
    /// </summary>
    private GatewayColumn BuildOtherVouchersColumn()
    {
        var col = new GatewayColumn("Other Vouchers");
        col.Add(MenuItemViewModel.Header("Other Vouchers"));
        col.Add(new MenuItemViewModel("Reversing Journal", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Memorandum", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // POS Billing (Phase 6 slice 7; RQ-38..RQ-44): a Sales item-invoice with a tender split, posted through a
        // user-created POS-flagged Sales type (auto-created on first use, mirroring the Manufacturing Journal).
        col.Add(new MenuItemViewModel("POS Billing", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // Job Work vouchers (Phase 6 slice 8; RQ-45/RQ-47/RQ-48/RQ-54) — the four seeded types reached under F10
        // Other Vouchers, surfaced only when the F11 feature "Enable Job Order Processing" is on (RQ-52), so a
        // company that never enables it is byte-identical (ER-13).
        if (Company is { EnableJobOrderProcessing: true })
        {
            col.Add(MenuItemViewModel.Header("Job Work"));
            col.Add(new MenuItemViewModel("Job Work In Order", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Job Work Out Order", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Material In", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Material Out", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        }
        return col;
    }

    /// <summary>
    /// Builds the "Banking" submenu column (Transactions → Banking), nested under named section headers rather
    /// than dumped flat: <b>Reconciliation</b> (Bank Reconciliation, Import Bank Statement), <b>Cheque
    /// Management</b> (Cheque Printing) and <b>Advices</b> (Payment Advice).
    ///
    /// <para><b>Vendor grounding.</b> <c>help.tallysolutions.com/banking/</c>, "Banking Utilities in TallyPrime",
    /// puts cheque printing and the payment advice in this same Banking menu;
    /// <c>help.tallysolutions.com/print-cheques/</c> names the Cheque Printing report and
    /// <c>help.tallysolutions.com/payment-advice/</c> the supplier advice. The column carried exactly two rows
    /// before this wave, which is the shortfall census row 8.9 records.</para>
    ///
    /// <para>✅ <b>The third header is now "Slips &amp; Advices", because the Deposit Slip has landed.</b> It used
    /// to read "Advices" alone, deliberately, because row 8.6's four header fields — account number, branch,
    /// account-holder name, bank name — had no source on <c>ledgers</c> and a section captioned for a document
    /// the menu does not carry is how a census cell gets graded present when it is absent. Schema v57 added the
    /// three bank identity columns (the fourth, the account holder, is the company's mailing name), so the
    /// document exists and the caption is honest again.</para>
    /// </summary>
    private GatewayColumn BuildBankingColumn()
    {
        var col = new GatewayColumn("Banking");
        col.Add(MenuItemViewModel.Header("Reconciliation"));
        col.Add(new MenuItemViewModel("Bank Reconciliation", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Import Bank Statement", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(MenuItemViewModel.Header("Cheque Management"));
        col.Add(new MenuItemViewModel("Cheque Printing", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Cheque Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(MenuItemViewModel.Header("Slips & Advices"));
        col.Add(new MenuItemViewModel("Deposit Slip", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Payment Advice (Suppliers)", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // Census 8.10 — its own section, because an e-payment is neither a reconciliation nor a piece of
        // stationery: it is money about to leave the account on an instruction file the bank ingests.
        // help.tallysolutions.com/tally-prime/banking-utilities/e-payments-tally/ keeps e-Payments in this same
        // Banking Utilities menu. Rows 8.11 (Connected Banking) and 8.12 (Payment Request) are NOT here: both
        // need a live vendor subscription, which §1.1 rule 4 puts out of scope, and a menu row that leads
        // nowhere is how a census cell gets graded present when it is absent.
        col.Add(MenuItemViewModel.Header("Payments"));
        col.Add(new MenuItemViewModel("e-Payments", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// Builds the "Backup / Restore" submenu column (Data → Backup / Restore): the two data-safety pages. A backup
    /// is a version-stamped snapshot of the company DATABASE taken through the SQLite Online Backup API — a
    /// different thing from Export Data (which serialises the aggregate to JSON/XML for interchange), and the two
    /// are deliberately not conflated in the menu.
    /// </summary>
    private GatewayColumn BuildDataColumn()
    {
        var col = new GatewayColumn("Backup / Restore");
        col.Add(MenuItemViewModel.Header("Backup / Restore"));

        // 🔴 BACKUP IS OFFERED ONLY WITH A COMPANY OPEN; RESTORE IS OFFERED ALWAYS. The two are not symmetric
        // and this column used to treat them as if they were. Backup copies the OPEN book, so with nothing open
        // there is nothing to copy and the row would be a door onto a no-op. Restore is the opposite: the case
        // it exists for is precisely the machine that has no company — a new install, or a disk that lost one.
        // Census 13.2 (= T1-7, widened by T1-20): "the exact disaster-recovery case backup exists for is the
        // one case it cannot serve."
        if (Company is not null)
            col.Add(new MenuItemViewModel("Backup Company", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        col.Add(new MenuItemViewModel("Restore Company", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// Builds the "Split Company Data" submenu column (Data → Split): <b>Verify Data</b> then <b>Split Data</b>, in that
    /// order and under that parent because that is where the reference product keeps them —
    /// <i>"Press <b>Alt+Y</b> (Data) &gt; <b>Split</b> &gt; <b>Verify Data</b>"</i> and <i>"Press <b>Alt+Y</b>
    /// (Data) &gt; <b>Split</b> &gt; <b>Split Data</b>"</i>
    /// (<c>help.tallysolutions.com/split-company-data-tally/</c>).
    ///
    /// <para>Verify is listed FIRST deliberately: the same page makes it the precondition — <i>"it is
    /// recommended to verify your data and resolve the errors after data verification"</i> — and the split
    /// itself refuses to run while verification fails, so a menu that put Split first would offer the operator
    /// a door that is bolted.</para>
    ///
    /// <para><b>No new chord is claimed.</b> Both pages ride the existing Alt+Y door to the Data menu and the
    /// ordinary arrows-and-Enter cascade. Census 14.5 / 14.7 / 14.9 record what happens when a build agent
    /// picks a chord of its own.</para>
    /// </summary>
    private GatewayColumn BuildSplitColumn()
    {
        var col = new GatewayColumn("Split Company Data");
        col.Add(MenuItemViewModel.Header("Split Company Data"));
        col.Add(new MenuItemViewModel("Verify Data", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Split Data", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>Builds the "Create" submenu column (Masters → Create): the master-creation entries,
    /// nested under an Accounting section and a Cost section (professional hierarchy).</summary>
    private GatewayColumn BuildCreateColumn()
    {
        var col = new GatewayColumn("Create");
        col.Add(MenuItemViewModel.Header("Accounting Masters"));
        col.Add(new MenuItemViewModel("Ledger", () => { }, "Alt+C", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Group", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // W2-03 (census 2.4) — the Voucher Type master. Always available: every company has the 24 seeded types
        // whether or not it ever adds one of its own, and this is the only screen that can reconfigure them or
        // switch one back on.
        col.Add(new MenuItemViewModel("Voucher Type", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        // W2-20 / WBB-1 (census 2.12) — Multi Masters. The vendor reaches these with Alt+H from the Chart of
        // Accounts — a chord NOW BOUND, see OpenMultiMasters — and they are ALSO nested under their own section of
        // the Create column so they stay reachable by the same arrows-and-Enter cascade as every other master,
        // never ONLY as a chord (UI contract). The Alter side of the family lives on the Alt+H column, because a
        // column headed "Create" must not offer an alteration.
        //
        // 🔴 These are the CREATE grids for five of the families the vendor documents. The count "two of the
        // vendor's six" in census row 2.12 is an uncited internal number — the vendor page closes its list with
        // "and so on" — and MultiMasterKind carries the per-family citations. Employees and Employee Groups are
        // attested and deliberately absent: Area 7 is out of scope by user rulings 29+30.
        //
        // 🔴 NO SHORTCUT HINT ON THESE ROWS, and the omission is deliberate. "Multi Ledger" used to advertise
        // "Alt+H". The chord is real but it is SCOPED to the Chart of Accounts — OpenMultiMasters early-returns
        // unless IsChartOfAccountsScreen, and the Key.H arm in MainWindow.axaml.cs tests the same flag — so it
        // is inert on every screen that shows this column, which is the only place the hint was ever displayed.
        // And even where it does fire it opens the Multi Masters MENU, not Multi Ledger Creation. A hint for a
        // chord that does nothing here, to a destination that is not this row, is worse than no hint: contrast
        // the "Ledger / Alt+C" row above, whose arm is global and whose destination is that very master.
        col.Add(MenuItemViewModel.Header("Multi Masters"));
        col.Add(new MenuItemViewModel("Multi Ledger", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Multi Group", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Multi Stock Item", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Multi Godown", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // The cost family goes with the F11 flag, exactly as the single-master Cost section below does — a row
        // that opens a grid of cost centres is meaningless in a company that has no cost centres.
        if (CostCentresFeatureOn)
            col.Add(new MenuItemViewModel("Multi Cost Centre", () => { }, "", isSubItem: true,
                kind: MenuItemKind.Page));

        // F11 → Accounting → "Enable Cost Centres" (census row 1.7). The whole Cost Masters SECTION goes with
        // the flag — the header too, because a section heading standing over nothing is the kind of empty
        // scaffolding this cascade is not allowed to show.
        if (CostCentresFeatureOn)
        {
            col.Add(MenuItemViewModel.Header("Cost Masters"));
            col.Add(new MenuItemViewModel("Cost Category", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Cost Centre", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        }

        col.Add(MenuItemViewModel.Header("Inventory Masters"));
        col.Add(new MenuItemViewModel("Stock Group", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Stock Category", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Unit", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Godown", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Stock Item", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // Reorder Levels master (Phase 6 slice 6; RQ-32/RQ-54) — a core inventory master (per item / group /
        // category), always available; a company with no definitions falls back to the legacy per-item fields so
        // the Reorder-Status report is unchanged (ER-13).
        col.Add(new MenuItemViewModel("Reorder Levels", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // Batch / Lot master (Phase 6 Cluster 1; RQ-1/RQ-54) — surfaced only when the company flag
        // "Maintain Batch-wise details" is on (RQ-52), so a non-batch company is unaffected.
        if (Company is { MaintainBatchwiseDetails: true })
            col.Add(new MenuItemViewModel("Batch", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // Bill of Materials master (Phase 6 Cluster 2; RQ-9/RQ-54) — surfaced only when the F12 config
        // "Set Components (BOM)" is on (RQ-10/RQ-52), so a non-BOM company is unaffected.
        if (Company is { SetComponentsBom: true })
            col.Add(new MenuItemViewModel("Bill of Materials", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // Price Level / Price List masters (Phase 6 slice 5; RQ-26/RQ-27/RQ-54) — surfaced only when the F11
        // flag "Enable multiple Price Levels" is on (RQ-52), so a non-price-level company is unaffected.
        if (Company is { EnableMultiplePriceLevels: true })
        {
            col.Add(new MenuItemViewModel("Price Level", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Price List", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        }

        col.Add(MenuItemViewModel.Header("Budgets & Controls"));
        col.Add(new MenuItemViewModel("Budget", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Scenario", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        col.Add(MenuItemViewModel.Header("Multi-Currency"));
        col.Add(new MenuItemViewModel("Currency", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        // Statutory Masters (Phase 7 slice 1; TDS/TCS) — the Nature-of-Payment (TDS section) master surfaces only
        // when the F11 feature "Enable TDS" is on; Nature-of-Goods (§206C) only when "Enable TCS" is on. A company
        // with neither is byte-identical (ER-13), so the whole header hides when both are off.
        // v61 (census 6.23 / 6.25): the two GST masters join the SAME "Statutory Masters" section rather than
        // starting a flat sibling list — the section already exists for TDS/TCS and the professional-hierarchy
        // rule is that every item nests under a parent section. Both are gated on GstEnabled, so a non-GST
        // company sees neither and the header still hides when nothing under it applies (ER-13).
        if (Company is { TdsEnabled: true } or { TcsEnabled: true } or { GstEnabled: true })
        {
            col.Add(MenuItemViewModel.Header("Statutory Masters"));
            if (Company is { TdsEnabled: true })
                col.Add(new MenuItemViewModel("Nature of Payment", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            if (Company is { TcsEnabled: true })
                col.Add(new MenuItemViewModel("Nature of Goods", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            if (Company is { GstEnabled: true })
            {
                col.Add(new MenuItemViewModel("GST Registration", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
                col.Add(new MenuItemViewModel("GST Classification", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            }
        }

        // Payroll Masters (Phase 8 slice 1; RQ-2/RQ-3) — the employee / payroll-unit / attendance-type masters,
        // surfaced under their own nested section only when the F11 feature "Maintain Payroll" is on. A company
        // that never enables Payroll carries no payroll masters and is byte-identical (ER-13), so the whole header
        // hides when the flag is off.
        if (Company is { PayrollEnabled: true })
        {
            col.Add(MenuItemViewModel.Header("Payroll Masters"));
            col.Add(new MenuItemViewModel("Employee Category", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Employee Group", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Employee", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Payroll Unit", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Attendance / Production Type", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            // Phase 8 slice 2 (RQ-4/RQ-5): Pay Head + Salary Details, the heart of the salary structure.
            col.Add(new MenuItemViewModel("Pay Head", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Salary Details", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            // Phase 8 slice 7 (RQ-12): the per-employee income-tax declaration (Form 12BB), surfaced only when the
            // F11 feature "Enable Salary TDS" is on (ER-13) — its figures drive the §192 salary-TDS estimate.
            if (Company is { SalaryTdsEnabled: true })
                col.Add(new MenuItemViewModel("Income Tax Declaration", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        }
        return col;
    }

    /// <summary>
    /// Builds the "Statements of Accounts" hub submenu column (Reports → Statements of Accounts): the two
    /// statement groups — <b>Outstandings</b> (Receivables/Payables) and <b>Cost Centres</b> (Category
    /// Summary / Cost Centre Break-up) — each a Group item drilling into its own submenu column.
    /// </summary>
    private GatewayColumn BuildStatementsOfAccountsColumn()
    {
        var col = new GatewayColumn("Statements of Accounts");
        col.Add(MenuItemViewModel.Header("Statements of Accounts"));
        col.Add(new MenuItemViewModel("Outstandings", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        // F11 → Accounting → "Enable Cost Centres" / "Enable Interest Calculation" (census row 1.7): the two
        // report entries the vendor gates on those company features leave the hub with them.
        if (CostCentresFeatureOn)
            col.Add(new MenuItemViewModel("Cost Centres", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        col.Add(new MenuItemViewModel("Budgets", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        // 🔴 W-Y4: this row branches on InterestCalculationFeatureOn rather than re-inlining
        // `Company?.EnableInterestCalculation != false`, because the report it opens is now a ReportKind and the
        // saved-view door asks ReportFeatureGate.InterestCalculation — which is defined AS this property. Two
        // copies of the same condition is exactly the drift MainWindowViewModel.ReportFeatureGates.cs was written
        // to make impossible, and a re-inlined condition at a report-menu site re-opens it.
        if (InterestCalculationFeatureOn)
            col.Add(new MenuItemViewModel("Interest Calculation", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Forex Gain/Loss", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // W2-12 (census 11.8): Statistics — the counts of vouchers entered and masters created. The vendor
        // places it under Statement of Accounts, which is this hub.
        col.Add(new MenuItemViewModel("Statistics", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // W2-32 (census 12.6): Multi-Account Printing — select a SET of accounts and print them as one collated
        // job of ledger accounts, reminder letters or confirmations of accounts. It is nested HERE, under its
        // parent section, because these are statements ABOUT accounts (the UI contract forbids a flat dump).
        //
        // 🔴 ROW 12.6 IS ALSO ONLY HALF CLOSED, and this was not previously written down anywhere. The row reads
        // "Multi-account printing / MULTI-VOUCHER (RANGE) PRINTING", and its evidence cell names both: "nothing
        // iterates a set of ACCOUNTS **or VOUCHERS** into one print job". This panel iterates accounts. NOTHING
        // here iterates vouchers — there is no way to say "print vouchers 10 to 25 as one job", and the opener
        // still builds exactly one preview from exactly one drilled voucher. The F10 page RANGE that W2-31 taught
        // the document renderers is row 12.4's range of SHEETS, not this row's range of VOUCHERS, and must not be
        // counted for it. So: 12.6 multi-account = done; 12.6 multi-voucher = ABSENT and still open.
        //
        // 🔴 ROW 12.7 IS **NOT** CLOSED BY THIS ENTRY, AND THIS COMMENT USED TO SAY IT WAS. What is true is only
        // that TWO of that row's three documents now have a route: 12.7's reminder letter and confirmation of
        // accounts are multi-account OUTPUTS rather than standalone documents (census §1.3 item 22), and this hub
        // reaches both. THREE things the row records are still absent, and none of them is built here:
        //   • the DELIVERY CHALLAN — the row's third item, which is the Delivery Note VOUCHER printed. Our
        //     print projector is inventory-blind and no drill route reaches it. Nothing in this slice touches it.
        //   • the Alt+P print menu and the Alt+E export menu, which are where the reference product reaches these
        //     two documents ("Print Multi-Account Reports", "Export Reminder Letters"). Alt+P is unbound and
        //     Alt+E fires the current-object export; that is the shared menu shell filed as T2-20, upstream of
        //     nine census rows, and it is not this slice's to build alone.
        //   • EXPORT of the job at all — this panel prints, and has no export arm.
        // So the honest grade this entry supports is 12.6 PARTIAL and 12.7 PARTIAL — NEITHER row is closed, and
        // an earlier draft of this very comment said "12.6 closed" two lines after listing what 12.6 is still
        // missing, which is how a false closure claim gets written by someone who knows better. Naming a row in
        // a comment records what the code is FOR; it never moves the row. (Seven false closure claims of exactly
        // this shape were found in the record two passes ago — this was the eighth, and the "12.6 closed" line
        // would have been the ninth.)
        col.Add(new MenuItemViewModel("Multi-Account Printing", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        // Census 12.6, the MULTI-VOUCHER half — the row's other named capability, and the gap the block above
        // has recorded since PR #56 ("NOTHING here iterates vouchers — there is no way to say 'print vouchers
        // 10 to 25 as one job'"). This entry is that way. It selects a RANGE of vouchers by voucher type, party
        // and period and prints them as one collated job (PrintKind.VoucherSet), each voucher drawn by the renderer
        // that prints it alone.
        //
        // 🔴 THE PAGE RANGE IS STILL NOT THIS ROW'S RANGE, and that distinction is kept exactly as the block
        // above draws it: F10 selects SHEETS within a job (row 12.4); this selects VOUCHERS (row 12.6). The two
        // compose and neither is the other.
        //
        // Vendor grounding is quoted in full on MultiVoucherPrintViewModel: the reference product reaches this
        // from Alt+P > Others > Multi-Voucher and configures it by Voucher Type, and its release notes attest
        // the party and period axes.
        //
        // 🔴 IT IS NESTED HERE AND IS *NOT* ON Alt+P > Others, AND THAT IS A DIVERGENCE THIS COMMENT STATES
        // PLAINLY RATHER THAN EXPLAINING AWAY. An earlier draft of this very comment justified the placement by
        // saying "the Alt+P print menu is unbound across the whole product (T2-20)". THAT CLAIM IS FALSE AT THIS
        // HEAD and was struck before it shipped: MainWindowViewModel.OpenPrintMenu binds Alt+P and
        // ReportPrintMenu.BuildColumn gives it a two-row column, whose "Others" row already runs
        // OpenMultiAccountPrint. T2-20 recorded a real measurement in 2026-09-04 and the shell landed since.
        // (Justifying a design with a stale defect register is the same shape as justifying one with a
        // quotation nobody re-opened — which this project has now caught twelve times.)
        //
        // So the honest statement is: the vendor's Others row leads to a LIST of reports and ours leads
        // straight to the multi-ACCOUNT panel, so there is no second entry to hang Multi-Voucher on without
        // reshaping that shared column — which pins row 13.5's fidelity test (ReportChordFidelityTests asserts
        // Alt+P > Others lands on Screen.MultiAccountPrint) and is not this slice's to re-cut. Nesting here
        // keeps the panel reachable by the ordinary arrows-and-Enter cascade, which the UI contract requires of
        // every screen anyway. When the Others list is built, this panel gains a second door and does not move.
        col.Add(new MenuItemViewModel("Multi-Voucher Printing", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// Builds the "Outstandings" submenu column (Reports → Statements of Accounts → Outstandings): the
    /// Receivables and Payables pages, each a page item under this Outstandings group.
    /// </summary>
    private GatewayColumn BuildOutstandingsColumn()
    {
        var col = new GatewayColumn("Outstandings");
        col.Add(MenuItemViewModel.Header("Outstandings"));
        col.Add(new MenuItemViewModel("Receivables", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Payables", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// Builds the "Cost Centres" submenu column (Reports → Statements of Accounts → Cost Centres): the
    /// Category Summary and Cost Centre Break-up report pages, each a page item under this group.
    /// </summary>
    private GatewayColumn BuildCostCentresColumn()
    {
        var col = new GatewayColumn("Cost Centres");
        col.Add(MenuItemViewModel.Header("Cost Centres"));
        col.Add(new MenuItemViewModel("Category Summary", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Cost Centre Break-up", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // 🔴 W-V2 — THE THIRD COST REPORT, WHICH HAS EXISTED ALL ALONG WITH NO WAY IN.
        // CostReports.BuildLedgerBreakup has been implemented, documented and unit-tested since Phase 2 and had
        // ZERO production callers; seven source comments across this repository cite it by name as the example
        // of careful, correct-looking, unreachable code counted as delivered. Nothing was wrong with it. This
        // row is the door. Do not remove it without removing the engine.
        col.Add(new MenuItemViewModel("Ledger Break-up", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // Census 11.10 (wave 46) — THE FOURTH COST REPORT, and the level this family never had. The vendor lists
        // it beside the other three: "You can view the monthly breakup of income and expense details along with
        // the closing balance for the selected Cost Centre" and "Press Alt+G (Go To) > type Cost Centre Monthly
        // Summary" (help.tallysolutions.com/tally-prime/financial-controlling/cost-centre-or-profit-centre-tally/,
        // by content 2026-10-13). The census called it absent "because that primitive does not exist (T1-32)";
        // Apex.Ledger.Reports.CostCentreMonthlySummary is that primitive and this row is its door.
        col.Add(new MenuItemViewModel("Cost Centre Monthly Summary", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// Builds the "Budgets" submenu column (Reports → Statements of Accounts → Budgets): the Budget
    /// Variance report page (Budget vs Actual vs Variance), a page item under this Budgets group.
    /// </summary>
    private GatewayColumn BuildBudgetsColumn()
    {
        var col = new GatewayColumn("Budgets");
        col.Add(MenuItemViewModel.Header("Budgets"));
        col.Add(new MenuItemViewModel("Budget Variance", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// Builds the "Inventory Reports" submenu column (Reports → Inventory Reports): the nine Phase-3 stock
    /// reports nested under three sub-sections (professional hierarchy, never flat) — <b>Stock</b> (Stock
    /// Summary, Godown Summary, Stock Movement), <b>Analysis</b> (Reorder Status) and <b>Registers</b> (Receipt
    /// Note, Delivery Note, Rejection, Physical Stock, Order). Each is a page item reusing
    /// <see cref="Screen.Report"/> + <see cref="OpenReport(ReportKind)"/>.
    /// </summary>
    private GatewayColumn BuildInventoryReportsColumn()
    {
        var col = new GatewayColumn("Inventory Reports");
        col.Add(MenuItemViewModel.Header("Stock"));
        col.Add(new MenuItemViewModel("Stock Summary", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Godown Summary", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Stock Movement", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        col.Add(MenuItemViewModel.Header("Analysis"));
        col.Add(new MenuItemViewModel("Reorder Status", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // Batch reports (Phase 6 Cluster 1; RQ-8/RQ-54) nest under a Batch sub-group — surfaced only when the
        // company flag "Maintain Batch-wise details" is on (RQ-52).
        if (BatchwiseFeatureOn)
            col.Add(new MenuItemViewModel("Batch", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));

        // Price List report (Phase 6 slice 5; RQ-31/RQ-54) nests beside the analysis reports — surfaced only when
        // the F11 flag "Enable multiple Price Levels" is on (RQ-52), so a non-price-level company is unaffected.
        if (PriceLevelsFeatureOn)
            col.Add(new MenuItemViewModel("Price List", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        col.Add(MenuItemViewModel.Header("Registers"));
        col.Add(new MenuItemViewModel("Receipt Note Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Delivery Note Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Rejection Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Physical Stock Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Order Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // POS Register (Phase 6 slice 7; RQ-44): the day-close tender view of POS bills — surfaced only when a
        // POS-flagged Sales type exists (mirrors the batch/price-list conditional surfacing).
        if (PosSalesFeatureOn)
            col.Add(new MenuItemViewModel("POS Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        // W-K1 (census 9.8): the two Bills Pending reports — the unreconciled ends of the Tracking Number
        // mechanism — nest under their own sub-section, surfaced only when the F11 feature "Use tracking numbers"
        // is on. With the flag off there is no way to key a tracking number, so the reports would always be empty.
        if (TrackingNumbersFeatureOn)
        {
            col.Add(MenuItemViewModel.Header("Bills Pending"));
            col.Add(new MenuItemViewModel("Purchase Bills Pending", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Sales Bills Pending", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        }

        // W-K1 (census 9.7): the vendor's three Item Cost Analysis reports, surfaced only when F11 "Enable Cost
        // Tracking" is on. The vendor groups them under Statements of Inventory → Item Cost Analysis; this
        // product's equivalent home is the Inventory Reports column, and they keep the vendor's own heading.
        if (CostTrackingFeatureOn)
        {
            col.Add(MenuItemViewModel.Header("Item Cost Analysis"));
            col.Add(new MenuItemViewModel("Stock Item Cost Analysis", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Stock Group Cost Analysis", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Cost Track Break-up", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        }

        // W-K1 (census 9.6): Job Work Analysis, surfaced only when F11 "Enable Job Costing" is on.
        // 🔴 It sits BESIDE the Job WORK ORDER reports below, not inside them: job COSTING (a cost dimension over
        // projects) and job WORK ORDER PROCESSING (sending material to a sub-contractor) are different features
        // with different F11 gates, and folding them into one section would imply one switch drives both.
        if (JobCostingFeatureOn)
        {
            col.Add(MenuItemViewModel.Header("Job Costing"));
            col.Add(new MenuItemViewModel("Job Work Analysis", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        }

        // Job Work reports (Phase 6 slice 8; RQ-51/RQ-54) nest under their own sub-section — surfaced only when the
        // F11 feature "Enable Job Order Processing" is on (RQ-52), so a non-job-work company is byte-identical (ER-13).
        if (JobOrderProcessingFeatureOn)
        {
            col.Add(MenuItemViewModel.Header("Job Work Reports"));
            col.Add(new MenuItemViewModel("Job Work In Order Book", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Job Work Out Order Book", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Material In Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Material Out Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        }
        return col;
    }

    /// <summary>
    /// Opens the "Reports → Inventory Reports" submenu column directly (the public entry a hotkey/test uses).
    /// Rebuilds the cascade to [root → Inventory Reports] and focuses the submenu.
    /// </summary>
    public void ShowInventoryReportsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Inventory Reports");
        OpenSubmenuColumn(BuildInventoryReportsColumn(), GatewayMenu.InventoryReports,
            "Gateway of Apex Solutions — Inventory Reports");
    }

    /// <summary>
    /// Builds the "Batch" submenu column (Reports → Inventory Reports → Batch; Phase 6 Cluster 1; RQ-8/RQ-54):
    /// the two batch reports nested under a single <b>Batch</b> section — <b>Batch-wise</b> (per item/batch
    /// inwards/outwards/closing with mfg &amp; expiry) and <b>Age Analysis</b> (batches expiring within N days,
    /// past-expiry flagged distinctly). Each is a page item reusing <see cref="Screen.Report"/> +
    /// <see cref="OpenReport(ReportKind, Guid?)"/>.
    /// </summary>
    private GatewayColumn BuildInventoryBatchReportsColumn()
    {
        var col = new GatewayColumn("Batch");
        col.Add(MenuItemViewModel.Header("Batch"));
        col.Add(new MenuItemViewModel("Batch-wise", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Age Analysis", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// Opens the "Reports → Inventory Reports → Batch" submenu column directly (the public entry a hotkey/test
    /// uses). Rebuilds the cascade to [root → Inventory Reports → Batch] and focuses the submenu.
    /// </summary>
    public void ShowInventoryBatchReportsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        ShowInventoryReportsMenu();
        SelectSubmenuItem("Batch");
        OpenSubmenuColumn(BuildInventoryBatchReportsColumn(), GatewayMenu.InventoryBatchReports,
            "Gateway of Apex Solutions — Batch Reports");
    }

    /// <summary>
    /// Builds the "GST Reports" submenu column (Reports → GST Reports; slice 4d): the three Phase-4 GST returns
    /// nested under a single <b>GST</b> section — <b>Tax Analysis</b> (period tax by rate/head), <b>GSTR-1</b>
    /// (outward supplies: B2B/B2C, rate-wise, HSN) and <b>GSTR-3B</b> (summary: outward, ITC, net payable). Each
    /// is a page item reusing <see cref="Screen.Report"/> + <see cref="OpenReport(ReportKind)"/>. Shown whether
    /// or not GST is enabled; a GST-off company opens the report to a friendly empty state (never crashes).
    /// </summary>
    /// <summary>
    /// The FY-gated <b>"Form NNN"</b> menu label (CA S9) — the 1961-Act number for FY 2025-26 and earlier, the
    /// confirmed 2025-Act number from FY 2026-27 onward. A form with <b>no confirmed renumbering</b> (e.g. 27A) falls
    /// through unchanged, which is what keeps unverified artifacts from being silently re-cited.
    /// <para>When <b>no company — and therefore no financial year — is in scope</b> the <b>dual</b> form
    /// ("Form 24Q / 138") is shown rather than guessing a vocabulary. Every current caller is company-gated, so the
    /// dual branch is a safety net rather than the normal path.</para>
    /// <para><b>Keep <see cref="ActivateMenuItem"/> in step:</b> menu activation dispatches on this label string, so
    /// each renumbered label needs its own case there or the item becomes unreachable.</para>
    /// </summary>
    private string FormMenuLabel(string legacyForm) => Company is { } company
        ? $"Form {StatuteVocabulary.FormLabel(legacyForm, company.FinancialYearStart.Year)}"
        : $"Form {StatuteVocabulary.FormLabelDual(legacyForm)}";

    private GatewayColumn BuildGstReportsColumn()
    {
        var col = new GatewayColumn("GST Reports");
        col.Add(MenuItemViewModel.Header("GST"));
        col.Add(new MenuItemViewModel("Tax Analysis", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("GSTR-1", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("GSTR-3B", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        // Challan Reconciliation (Phase 7 slice 3; catalog §13) — deposits vs deductions per section. Surfaced
        // under its own TDS header only when the F11 feature "Enable TDS" is on (ER-13), reached by Alt+R too.
        if (TdsFeatureOn)
        {
            col.Add(MenuItemViewModel.Header("TDS"));
            col.Add(new MenuItemViewModel("Challan Reconciliation", () => { }, "Alt+R", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel(FormMenuLabel("26Q"), () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel(FormMenuLabel("16A"), () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            // Form 27A carries NO confirmed 2025-Act renumbering, so FormMenuLabel deliberately leaves it alone.
            col.Add(new MenuItemViewModel("Form 27A (TDS)", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        }

        // TCS Challan Reconciliation + Form 27EQ (Phase 7 slice 6; catalog §13) — the collector's mirror of the TDS
        // pair. Surfaced under their own TCS header only when the F11 feature "Enable TCS" is on (ER-13). No global
        // open accelerator (Alt+R stays the TDS recon even when both taxes are on — no colliding/dead key).
        if (TcsFeatureOn)
        {
            col.Add(MenuItemViewModel.Header("TCS"));
            col.Add(new MenuItemViewModel("TCS Challan Reconciliation", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel(FormMenuLabel("27EQ"), () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel(FormMenuLabel("27D"), () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel("Form 27A (TCS)", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        }
        return col;
    }

    /// <summary>
    /// Builds the "Statements" submenu column (Reports → Statements; RQ-5 part 1): the three financial-analysis
    /// statements nested under a single <b>Financial Statements</b> section — <b>Cash Flow</b> (cash &amp; bank
    /// inflows/outflows reconciling opening to closing), <b>Funds Flow</b> (sources &amp; applications of funds)
    /// and <b>Ratio Analysis</b> (the standard accounting ratios). Each is a page item reusing
    /// <see cref="Screen.Report"/> + <see cref="OpenReport(ReportKind)"/>; all three honour the F2/Alt+F2 period.
    /// </summary>
    private GatewayColumn BuildStatementsColumn()
    {
        var col = new GatewayColumn("Statements");
        col.Add(MenuItemViewModel.Header("Financial Statements"));
        col.Add(new MenuItemViewModel("Cash Flow", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Funds Flow", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Ratio Analysis", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// Opens the "Reports → Statements" submenu column directly (the public entry a hotkey/test uses).
    /// Rebuilds the cascade to [root → Statements] and focuses the submenu.
    /// </summary>
    public void ShowStatementsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Statements");
        OpenSubmenuColumn(BuildStatementsColumn(), GatewayMenu.Statements,
            "Gateway of Apex Solutions — Statements");
    }

    // =============================================================== Account Books (catalog §16 / RQ-30)

    /// <summary>
    /// Builds the "Account Books" hub submenu column (Reports → Account Books; catalog §16 / RQ-30): the three
    /// core books — <b>Cash Book</b>, <b>Bank Book</b> and <b>Ledger</b> — each a Group drilling into a picker
    /// of the relevant ledgers. Each picked ledger opens that ledger's
    /// <see cref="Apex.Ledger.Reports.LedgerBook"/> via the existing RQ-7 drill (<see cref="OpenLedgerVouchers"/>) —
    /// a pure reuse of an existing projection, no new engine report. Cash Book / Bank Book are the Ledger book
    /// filtered to a Cash-in-Hand / Bank ledger (<see cref="Apex.Ledger.Reports.ClassificationRules"/>). The
    /// per-voucher registers (Sales / Purchase / …) are the <b>Registers</b> section below.
    ///
    /// <para><b>W2-12 (census 11.6 / 11.7)</b> added two further sections, so the column nests under three
    /// named headers and is never a flat dump. 🔴 The <b>Registers</b> rows are NOT the Day Book filtered by
    /// voucher type — that note used to stand here and was wrong. A register opens <b>month-wise</b> and the
    /// voucher-wise listing is what a month row drills into; see
    /// <see cref="Apex.Ledger.Reports.VoucherRegister"/>.</para>
    /// </summary>
    private GatewayColumn BuildAccountBooksColumn()
    {
        var col = new GatewayColumn("Account Books");
        col.Add(MenuItemViewModel.Header("Account Books"));
        col.Add(new MenuItemViewModel("Cash Book", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        col.Add(new MenuItemViewModel("Bank Book", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        col.Add(new MenuItemViewModel("Ledger", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));

        // ---- REGISTERS (census 11.6) ----
        col.Add(MenuItemViewModel.Header("Registers"));
        col.Add(new MenuItemViewModel("Sales Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Purchase Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Journal Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Credit Note Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Debit Note Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        // ---- GROUPS (census 11.7) — each drills into a picker of the company's own groups. ----
        col.Add(MenuItemViewModel.Header("Groups"));
        col.Add(new MenuItemViewModel("Group Summary", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        col.Add(new MenuItemViewModel("Group Vouchers", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        return col;
    }

    /// <summary>
    /// Builds a group-picker submenu column for a W2-12 group report (Group Summary / Group Vouchers): one
    /// page item per accounting group, name-sorted. Activating a group opens that report scoped to it.
    /// Data-driven like the ledger-book pickers, so a bare letter filters rather than activating.
    /// </summary>
    private GatewayColumn BuildGroupPickerColumn(string title)
    {
        var col = new GatewayColumn(title) { Kind = GatewayColumnKind.DataDriven };
        col.Add(MenuItemViewModel.Header(title));

        var groups = Company is null
            ? System.Array.Empty<Apex.Ledger.Domain.Group>()
            : Company.Groups.OrderBy(g => g.Name, System.StringComparer.OrdinalIgnoreCase).ToArray();

        if (groups.Length == 0)
            col.Add(MenuItemViewModel.Header("(no groups)"));
        else
            foreach (var group in groups)
                col.Add(new MenuItemViewModel(group.Name, () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        return col;
    }

    /// <summary>Opens "Reports → Account Books → Group Summary" (the group picker) directly.</summary>
    public void ShowGroupSummaryMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Account Books");
        OpenSubmenuColumn(BuildGroupPickerColumn("Group Summary"), GatewayMenu.GroupSummaryPicker,
            "Gateway of Apex Solutions — Group Summary");
    }

    /// <summary>Opens "Reports → Account Books → Group Vouchers" (the group picker) directly.</summary>
    public void ShowGroupVouchersMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Account Books");
        OpenSubmenuColumn(BuildGroupPickerColumn("Group Vouchers"), GatewayMenu.GroupVouchersPicker,
            "Gateway of Apex Solutions — Group Vouchers");
    }

    /// <summary>
    /// Opens a group-scoped W2-12 report for the group with <paramref name="groupName"/> (the label of a row
    /// in the group picker). A safe no-op when the name does not resolve.
    /// </summary>
    public void OpenGroupReportByName(ReportKind kind, string groupName)
    {
        var group = Company?.FindGroupByName(groupName);
        if (group is null) return;
        OpenGroupReport(kind, group.Id);
    }

    /// <summary>
    /// Opens the "Reports → Account Books" hub submenu column directly (the public entry a hotkey/test uses).
    /// Rebuilds the cascade to [root → Account Books] and focuses the hub.
    /// </summary>
    public void ShowAccountBooksMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Account Books");
        OpenSubmenuColumn(BuildAccountBooksColumn(), GatewayMenu.AccountBooks,
            "Gateway of Apex Solutions — Account Books");
    }

    /// <summary>
    /// Builds a ledger-picker submenu column for an Account Book: one page item per ledger matching
    /// <paramref name="include"/> (all ledgers for Ledger, cash-only for Cash Book, bank-only for Bank Book),
    /// name-sorted. Activating a ledger opens its <see cref="Apex.Ledger.Reports.LedgerBook"/> over the books
    /// period via <see cref="OpenLedgerVouchers"/>. An empty match shows a single non-selectable note.
    /// </summary>
    private GatewayColumn BuildLedgerBookPickerColumn(string title, Func<Apex.Ledger.Domain.Ledger, bool> include)
    {
        // WI-2/WI-9 conflict rule: this column's rows are the COMPANY'S ledgers, not authored menu options, so a
        // bare letter must FILTER it (type-ahead) rather than activate a computed hotkey. Marking the kind is
        // what routes the keystroke; see GatewayColumnKind.
        var col = new GatewayColumn(title) { Kind = GatewayColumnKind.DataDriven };
        col.Add(MenuItemViewModel.Header(title));

        var ledgers = Company is null
            ? System.Array.Empty<Apex.Ledger.Domain.Ledger>()
            : Company.Ledgers.Where(include)
                .OrderBy(l => l.Name, System.StringComparer.OrdinalIgnoreCase)
                .ToArray();

        if (ledgers.Length == 0)
            col.Add(MenuItemViewModel.Header("(no matching ledgers)"));
        else
            foreach (var ledger in ledgers)
                col.Add(new MenuItemViewModel(ledger.Name, () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        // WI-1 — THE CORPUS'S SECOND ENTRY POINT: "Alt+C … in place of the Ledger field OR select Create option
        // under List of Ledger Accounts" (Study Guide ~2046–47). Only the key half shipped; this is the list
        // half. The row is PINNED at the end of the real ledgers, arrow-reachable and Enter-activated, and runs
        // the SAME CreateLedgerShortcut dispatch as the key — one mechanism, two entry points, rather than a
        // parallel path that could drift. It is flagged IsCreateRow so type-ahead SKIPS it: a bare "c" must
        // filter to the ledger named "Cash", never land the highlight on "Create Ledger".
        col.Add(new MenuItemViewModel("Create Ledger",
            () => CreateLedgerShortcut(MasterCreateFields.Ledger, caller: null),
            "Alt+C", isSubItem: true, kind: MenuItemKind.Action)
        { IsCreateRow = true });

        return col;
    }

    /// <summary>Opens the "Account Books → Cash Book" ledger picker (Cash-in-Hand ledgers only).</summary>
    public void ShowCashBookMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        ShowAccountBooksMenu();
        SelectSubmenuItem("Cash Book");
        OpenSubmenuColumn(
            BuildLedgerBookPickerColumn("Cash Book",
                l => Apex.Ledger.Reports.ClassificationRules.IsCashLedger(l, Company)),
            GatewayMenu.CashBook, "Gateway of Apex Solutions — Cash Book");
    }

    /// <summary>Opens the "Account Books → Bank Book" ledger picker (Bank-Accounts / Bank-OD ledgers only).</summary>
    public void ShowBankBookMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        ShowAccountBooksMenu();
        SelectSubmenuItem("Bank Book");
        OpenSubmenuColumn(
            BuildLedgerBookPickerColumn("Bank Book",
                l => Apex.Ledger.Reports.ClassificationRules.IsBankLedger(l, Company)),
            GatewayMenu.BankBook, "Gateway of Apex Solutions — Bank Book");
    }

    /// <summary>Opens the "Account Books → Ledger" picker (every ledger — the classic Ledger book).</summary>
    public void ShowLedgerBooksMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        ShowAccountBooksMenu();
        SelectSubmenuItem("Ledger");
        OpenSubmenuColumn(
            BuildLedgerBookPickerColumn("Ledger", _ => true),
            GatewayMenu.LedgerBooks, "Gateway of Apex Solutions — Ledger");
    }

    /// <summary>
    /// Opens a ledger's Account-Book (its <see cref="Apex.Ledger.Reports.LedgerBook"/>) by ledger NAME — the
    /// action an Account-Books picker row triggers. Resolves the name to its ledger and drills to the book over
    /// the books period (books-begin → default as-of), reusing <see cref="OpenLedgerVouchers"/>. A safe no-op on
    /// an unknown name.
    /// </summary>
    public void OpenAccountBook(string ledgerName)
    {
        if (Company is null || string.IsNullOrWhiteSpace(ledgerName)) return;
        var ledger = Company.Ledgers.FirstOrDefault(
            l => string.Equals(l.Name, ledgerName, System.StringComparison.OrdinalIgnoreCase));
        if (ledger is null) return;

        var from = Company.BooksBeginFrom;
        var to = AccountBooksAsOf();
        OpenLedgerVouchers(ledger.Id, from, to);
    }

    /// <summary>The as-of upper bound an Account Book covers: the last voucher date, or the financial-year end
    /// when the company has no vouchers (matching the report default; no clock).</summary>
    private DateOnly AccountBooksAsOf()
    {
        DateOnly? last = null;
        foreach (var v in Company!.Vouchers)
            if (last is null || v.Date > last.Value) last = v.Date;
        return last ?? Company.FinancialYearStart.AddYears(1).AddDays(-1);
    }

    /// <summary>Highlights the named item in the rightmost (just-opened) submenu column, if present, so the
    /// drilled child column reads as its child (mirrors the Other-Vouchers drill helper).</summary>
    private void SelectSubmenuItem(string label)
    {
        if (Columns.Count == 0) return;
        var col = Columns[^1];
        for (var i = 0; i < col.Items.Count; i++)
            if (col.Items[i].IsSelectable && col.Items[i].Label == label)
            {
                col.SetSelected(i);
                return;
            }
    }

    /// <summary>
    /// Builds the "Exception Reports" submenu column (Reports → Exception Reports; RQ-5 part 2): the four
    /// exception surfacers nested under a single <b>Exception Reports</b> section — <b>Negative Stock</b>
    /// (items with a negative on-hand quantity), <b>Negative Cash / Bank</b> (cash/bank ledgers that have
    /// gone credit / overdrawn), the <b>Memorandum Register</b> (non-accounting memo vouchers) and the
    /// <b>Reversing Journal Register</b> (reversing journals with their applicable-upto date). Each is a page
    /// item reusing <see cref="Screen.Report"/> + <see cref="OpenReport(ReportKind, Guid?)"/>; Negative Stock
    /// and Negative Cash / Bank honour the F2 as-of, the two registers honour the F2/Alt+F2 period.
    /// </summary>
    /// <summary>
    /// Builds the "Dashboard" submenu column (Reports → Dashboard; census row 14.3): the three dashboard types
    /// the reference product ships — <b>Default</b>, <b>Sales</b> and <b>Purchase</b>. Each is a page item
    /// opening <see cref="Screen.Dashboard"/> through <see cref="OpenDashboard(DashboardKind)"/>.
    ///
    /// <para>🔴 <b>The vendor's own route in is not cloned, and this comment is the record of why.</b> There it
    /// is reached from <c>F1 &gt; Settings &gt; Startup</c> — measured against this tree, there is no Settings
    /// screen, no Startup preference and no startup-screen mechanism anywhere in <c>src/</c>, so that route has
    /// no host to hang from. Nesting the dashboards under Reports makes them reachable today; making one of them
    /// the STARTUP screen is separate work that needs a Settings screen first, and is not claimed here.</para>
    /// </summary>
    private GatewayColumn BuildDashboardColumn()
    {
        var col = new GatewayColumn("Dashboard");
        col.Add(MenuItemViewModel.Header("Dashboard"));
        col.Add(new MenuItemViewModel("Default Dashboard", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Sales Dashboard", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Purchase Dashboard", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// Opens the "Dashboard" submenu column directly.
    ///
    /// <para><b>No caller in <c>src/</c>, and that is stated rather than hedged.</b> The operator's real route is
    /// the generic group dispatch in <c>ActivateSelected</c> — <b>Gateway → Dashboard → one of the three</b>.
    /// ("Reports" is a section HEADER on the root column, not a column of its own, so it is not a step the
    /// operator takes: the Dashboard row is one keystroke from the root, which is what makes this match the
    /// vendor's documented "Gateway &gt; Dashboard".) That is the route the reachability tests walk. This method
    /// exists as the named public door the tests use
    /// to reach the submenu without replaying the whole cascade, and it is the door a future Alt-chord or Go-To
    /// entry for "Dashboard" would bind to. It is honest-but-unused, NOT a dead capability: it opens the same
    /// column the dispatch opens, and nothing in the shell advertises a verb it does not perform.</para>
    /// </summary>
    public void ShowDashboardMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Dashboard");
        OpenSubmenuColumn(BuildDashboardColumn(), GatewayMenu.Dashboard,
            "Gateway of Apex Solutions — Dashboard");
    }

    /// <summary>
    /// Opens a graphical dashboard as its own cascading column to the RIGHT of the Dashboard submenu.
    ///
    /// <para><b>The period is the WHOLE financial year</b>, not "up to the last posted voucher" the way an
    /// as-of report like an Account Book is. A dashboard is a period overview: its x-axis must be the year, so
    /// the quiet months at the end of it are visible as the real zeros they are, and so the axis does not
    /// silently change shape every time a voucher is posted. It is derived purely from the company's own
    /// financial-year start — no clock reads anywhere in this path, so two runs produce identical charts.</para>
    /// </summary>
    public void OpenDashboard(DashboardKind kind)
    {
        if (Company is not { } company) { ShowCompanySelect(); return; }

        var panel = new DashboardViewModel(company, kind,
                                           company.FinancialYearStart,
                                           company.FinancialYearStart.AddYears(1).AddDays(-1));
        Dashboard = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.Dashboard;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// Alt+C over an open dashboard — opens the tile-configuration column for the highlighted tile, as a further
    /// cascading column, never a stacked overlay.
    ///
    /// <para>🔴 <b>THAT SECOND CLAUSE IS ONLY TRUE BECAUSE OF THE BINDING IN THE VIEW, AND IT WAS FALSE WHEN
    /// FIRST WRITTEN.</b> Pushing the column here is not sufficient: the page templates are evaluated once per
    /// GatewayColumn, so a template bound to <c>Dashboard.TileConfig</c> matched on the DASHBOARD column and
    /// painted the panel over the chart while the pushed column came up blank. It is bound to the pushed
    /// column's own <c>DashboardTileConfig</c> projection instead, and
    /// <c>Alt_C_renders_the_config_panel_INSIDE_the_column_it_pushed</c> is what keeps this sentence honest —
    /// it asserts the panel's nearest GatewayColumn ancestor, not merely that the panel exists somewhere in
    /// the window (which is what the original test asserted, and why the defect shipped green).</para>
    ///
    /// <para>The tile it configures is <c>SelectedTileIndex</c>, which the Up/Down arrows move (see
    /// <c>StepActive</c>) and the tile's own title row paints.</para>
    /// </summary>
    public void OpenDashboardTileConfig()
    {
        if (Dashboard is not { } dash || dash.Tiles.Count == 0) return;
        if (dash.TileConfig is not null) return;    // already open — don't stack a second one

        dash.OpenTileConfig();
        var cfg = dash.TileConfig!;
        Columns.Add(new GatewayColumn(cfg.Title, cfg));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.DashboardTileConfig;
        ScreenTitle = cfg.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    private GatewayColumn BuildExceptionReportsColumn()
    {
        var col = new GatewayColumn("Exception Reports");
        col.Add(MenuItemViewModel.Header("Exception Reports"));
        col.Add(new MenuItemViewModel("Negative Stock", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Negative Cash / Bank", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Memorandum Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Reversing Journal Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // Census 5.7 / 5.8 (wave 10) — the two provisional-voucher registers, on the vendor's Gateway route as well as
        // the Day Book's Ctrl+J. help.tallysolutions.com/tally-prime/accounting/accounting-entry-tally/, opened by
        // content 2026-11-02: "Gateway of Tally > Display More Reports > Exception Reports > Optional Vouchers." and
        // "… > Exception Reports > Post-Dated Vouchers.", plus "Press Alt+G (Go to) > type or select Optional
        // Vouchers". Go To's index is walked from this menu, so these rows also put both labels in the Alt+G list.
        // The vendor's intermediate period-summary step is not cloned (IV-313): the register opens on the period.
        col.Add(new MenuItemViewModel("Optional Vouchers", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Post-Dated Vouchers", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // Census 11.13 — the two overdue views. Vendor (TallyPrime, help.tallysolutions.com/
        // manage-receivables-outstanding-tally/): "Alternatively, you can use Alt+G (Go To) > Overdue Receivables."
        // and the same for Overdue Payables. Go To's index is WALKED from this menu (BuildGoToIndex), so these two
        // rows are what put both labels in the Alt+G list — no second table to keep in step.
        col.Add(new MenuItemViewModel("Overdue Receivables", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Overdue Payables", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// Opens the "Reports → Exception Reports" submenu column directly (the public entry a hotkey/test uses).
    /// Rebuilds the cascade to [root → Exception Reports] and focuses the submenu.
    /// </summary>
    public void ShowExceptionReportsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Exception Reports");
        OpenSubmenuColumn(BuildExceptionReportsColumn(), GatewayMenu.ExceptionReports,
            "Gateway of Apex Solutions — Exception Reports");
    }

    /// <summary>
    /// Opens the "Reports → GST Reports" submenu column directly (the public entry a hotkey/test uses).
    /// Rebuilds the cascade to [root → GST Reports] and focuses the submenu.
    /// </summary>
    public void ShowGstReportsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("GST Reports");
        OpenSubmenuColumn(BuildGstReportsColumn(), GatewayMenu.GstReports,
            "Gateway of Apex Solutions — GST Reports");
    }

    // =============================================================== Statutory Reports (Phase 7 slice 8)

    /// <summary>
    /// Builds the "Statutory Reports" hub submenu column (Reports → Statutory Reports; Phase 7 slice 8): the
    /// TDS/TCS exception &amp; outstanding reports nested under two <b>Group</b> sub-columns — <b>TDS Reports</b>
    /// (present only when TDS is enabled) and <b>TCS Reports</b> (present only when TCS is enabled) — plus a common
    /// <b>Ledgers without PAN</b> page (R9 spans both taxes). Never a flat dump: the nine reports live two levels
    /// deep under their tax family, matching how Form 26Q / 27EQ / certificates are grouped under GST Reports.
    /// </summary>
    private GatewayColumn BuildStatutoryReportsColumn()
    {
        var col = new GatewayColumn("Statutory Reports");
        col.Add(MenuItemViewModel.Header("Statutory Reports"));
        if (TdsFeatureOn)
            col.Add(new MenuItemViewModel("TDS Reports", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        if (TcsFeatureOn)
            col.Add(new MenuItemViewModel("TCS Reports", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        // Payroll statutory reports (Phase 8 slice 4/5; RQ-9/RQ-10) nest under their own Payroll sub-group, surfaced
        // only when the F11 feature "Enable Payroll Statutory" is on (ER-13).
        if (PayrollStatutoryFeatureOn)
            col.Add(new MenuItemViewModel("Payroll", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        // Composition Returns (Phase 9 slice 3; RQ-16) nest under their own sub-group, surfaced only for a Composition
        // dealer (ER-13). A Regular company never sees CMP-08 / GSTR-4.
        if (IsCompositionDealer)
            col.Add(new MenuItemViewModel("Composition Returns", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        // Advanced-GST report screens (Phase 9 UI-1; RQ-17) nest under two sub-groups, surfaced only for a Regular GST
        // company (ER-13). A Composition / GST-off company never sees them.
        if (IsRegularGstDealer)
        {
            col.Add(new MenuItemViewModel("Annual Returns", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
            col.Add(new MenuItemViewModel("GST Returns (Advanced)", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
            // Phase 9 UI-2: the INTERACTIVE advanced-GST screens (the ones that drive the engine's actions) sit in
            // their own sibling group, so the read-only projections above stay visibly separate from the mutators.
            col.Add(new MenuItemViewModel("GST Actions", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        }
        // Kerala Flood Cess (census row 6.26) — a KERALA STATE levy, so it sits at the Statutory-Reports level beside
        // the Central GST groups rather than inside them, and it is surfaced only for a company that could actually
        // have a return to file (see IsKeralaFloodCessRelevant). A company outside Kerala, a Composition dealer, or a
        // company whose books begin after the levy lapsed never sees it — a menu item that always opens an
        // always-empty report is a dead capability, not a feature.
        if (IsKeralaFloodCessRelevant)
            col.Add(new MenuItemViewModel("Kerala Flood Cess", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // W-N1 (census 15.1 / 15.5 / 15.6) — State VAT & CST, for the goods GST never absorbed. Gated on the
        // F11 VAT switch, so a company that never enabled VAT is byte-identical to the pre-slice menu (ER-13).
        // A dealer in ordinary GST goods must never meet a VAT menu row: it would invite them to compute a tax
        // abolished for their trade, which is the harm this whole area is gated against.
        if (VatFeatureOn)
            col.Add(new MenuItemViewModel("VAT Reports", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        // R9 Ledgers/Parties without PAN spans both taxes, so it sits at the Statutory-Reports level — but only
        // when a tax is on (a payroll-only company that never enabled TDS/TCS has no PAN report to show).
        if (TdsFeatureOn || TcsFeatureOn)
            col.Add(new MenuItemViewModel("Ledgers without PAN", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// Builds the <b>VAT Reports</b> submenu column (Reports → Statutory Reports → VAT Reports; census 15.5 /
    /// 15.6): the VAT Computation page, and the two CST Declaration Forms registers under their own nested
    /// group — the vendor's own grouping ("Statutory Reports &gt; VAT Reports &gt; <i>Declaration Forms</i>",
    /// help.tallysolutions.com/tally-prime/reports/forms-receivables-tally/).
    ///
    /// <para>Nested rather than flat on purpose: a computation and a forms register answer different questions,
    /// and three rows in one list is how the next two rows get dumped beside them.</para>
    /// </summary>
    private GatewayColumn BuildVatReportsColumn()
    {
        var col = new GatewayColumn("VAT Reports");
        col.Add(MenuItemViewModel.Header("VAT Reports"));
        col.Add(new MenuItemViewModel("VAT Computation", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Declaration Forms", () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        return col;
    }

    /// <summary>
    /// Builds the <b>Declaration Forms</b> submenu column (Reports → Statutory Reports → VAT Reports →
    /// Declaration Forms; census 15.6): the vendor's Forms Receivable and Forms Issuable, named verbatim.
    /// </summary>
    private GatewayColumn BuildVatDeclarationFormsColumn()
    {
        var col = new GatewayColumn("Declaration Forms");
        col.Add(MenuItemViewModel.Header("Declaration Forms"));
        col.Add(new MenuItemViewModel("Forms Receivable", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Forms Issuable", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>
    /// 🔴 True iff the <b>Kerala Flood Cess</b> return could possibly have anything on it for the open company
    /// (census row 6.26) — the gate on both the menu item and the open path (ER-13).
    ///
    /// <para>Three conjuncts, each from the Kerala GST Department's own FAQ as cited in
    /// <see cref="Apex.Ledger.Services.KeralaFloodCess"/>:</para>
    /// <list type="number">
    ///   <item>The company holds a <b>Kerala</b> GST registration (FAQ Q11/Q21) — a levy under a Kerala Act is
    ///     collected by Kerala registrants, so no other company has a return to file.</item>
    ///   <item>It is <b>not</b> a Composition dealer (FAQ Q14 — "Composition tax payers are exempted from the levy").</item>
    ///   <item>🔴 Its <b>books begin on or before 31-Jul-2021</b>, the day the levy lapsed. A company whose books
    ///     start after that date cannot hold a single leviable supply, so the report would open empty <em>forever</em>.
    ///     Surfacing it there would be exactly the dead-capability shape this project keeps filing.</item>
    /// </list>
    /// </summary>
    private bool IsKeralaFloodCessRelevant =>
        Company is { } c
        && KeralaFloodCessReturnBuilder.IsKeralaRegisteredSupplier(c)
        && c.Gst?.RegistrationType != GstRegistrationType.Composition
        && c.BooksBeginFrom <= Apex.Ledger.Services.KeralaFloodCess.Cessation;

    /// <summary>Builds the "Payroll" submenu column (Reports → Statutory Reports → Payroll; Phase 8 slice 4/5/6;
    /// RQ-9/RQ-10/RQ-11): the PF ECR / Challan report page (member-wise ECR 2.0 + the A/c 1/2/10/21/22 challan totals),
    /// the ESI Monthly Contribution report page (per-IP EE 0.75% / ER 3.25% + the offline monthly file) and the PT
    /// Deduction Register (per-employee monthly PT + FY cumulative + totals).</summary>
    private GatewayColumn BuildPayrollStatutoryReportsColumn()
    {
        var col = new GatewayColumn("Payroll");

        // W7-D2 — NESTED, not a flat dump. Thirteen rows under one "Payroll Statutory" header would be exactly the
        // flat column the standing UI rule forbids, and it would also stop matching the reference product, which
        // nests these under Provident Fund / Employee State Insurance sub-groups. Three headers, same treatment
        // BuildCreateColumn() already uses.
        col.Add(MenuItemViewModel.Header("Provident Fund"));
        col.Add(new MenuItemViewModel("PF ECR / Challan", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("PF Form 3A", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("PF Form 5", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("PF Form 6A", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("PF Form 10", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("PF Form 12A", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        col.Add(MenuItemViewModel.Header("Employee State Insurance"));
        col.Add(new MenuItemViewModel("ESI Monthly Contribution", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("ESI Form 3", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("ESI Form 5", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("ESI Form 6", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        col.Add(MenuItemViewModel.Header("Other Payroll Statutory"));
        // Census 7.25 — the roll-up OVER the PF / ESI / PT computations above, which is why it sits beneath them
        // rather than in their place. Always surfaced: it reports on whichever statutory heads exist, and an
        // establishment with none gets a named empty state rather than a missing menu row.
        col.Add(new MenuItemViewModel("Payroll Statutory Summary", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("PT Deduction Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // Gratuity provision + statutory Bonus registers (Phase 8 slice 9; RQ-14/RQ-15) — each surfaced only when the
        // establishment is enrolled for that statute (GratuityConfig / BonusConfig), so a company that uses neither is
        // byte-identical to the pre-slice Payroll submenu (ER-13). NAMED PROPERTIES, for the same reason as the
        // §192 rows below: these two were the last report rows in this file still testing the company inline, and
        // the inline test is one condition SHORT of the gate the table evaluates (which also asks for the statute
        // switch). No live drift — EnableGratuity/EnableStatutoryBonus turn the statute on — but a row and its
        // gate written as two different expressions is exactly how the Income Tax Computation hole opened.
        if (GratuityRegisterFeatureOn)
            col.Add(new MenuItemViewModel("Gratuity Provision", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        if (BonusRegisterFeatureOn)
            col.Add(new MenuItemViewModel("Bonus Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // §192 salary-TDS return + certificate (Phase 8 slice 7; RQ-13) — surfaced only when the F11 feature
        // "Enable Salary TDS" is on (ER-13), mirroring how the TDS/TCS returns gate on Enable TDS/TCS.
        // 🔴 NAMED PROPERTY, NOT AN INLINE PATTERN. This row is the one the gate table got wrong: it was mapped
        // to the Payroll-Statutory GROUP gate while the row carries a second condition, so Alt+K opened the
        // Income Tax Computation on a company whose menu row had gone. Both sides now read SalaryTdsFeatureOn.
        if (SalaryTdsFeatureOn)
        {
            col.Add(new MenuItemViewModel(FormMenuLabel("24Q"), () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            col.Add(new MenuItemViewModel(FormMenuLabel("16"), () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            // Census 7.26 — the per-employee computation in Form 16 shape. It reads the SAME annual computation
            // Form 16 Part B does, so it sits immediately beside the certificate it reconciles to, and behind the
            // same "Enable Salary TDS" gate: without §192 there is no computation to report.
            col.Add(new MenuItemViewModel("Income Tax Computation", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
            // Form 12BA / 123 is the Form 16 ANNEXURE (statement of perquisites, rule 26A(2)(b)); it is issued to the
            // same employee for the same year off the same data path, so it sits immediately beside its certificate.
            col.Add(new MenuItemViewModel(FormMenuLabel("12BA"), () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        }
        return col;
    }

    /// <summary>Builds the "TDS Reports" submenu column: the four §194x TDS projections (R1–R4).</summary>
    private GatewayColumn BuildTdsReportsColumn()
    {
        var col = new GatewayColumn("TDS Reports");
        col.Add(MenuItemViewModel.Header("TDS Reports"));
        col.Add(new MenuItemViewModel("TDS Outstandings", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("TDS Not Deducted", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("TDS Interest u/s 201(1A)", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("TDS Nature of Payment Summary", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>Builds the "TCS Reports" submenu column: the four §206C TCS projections (R5–R8).</summary>
    private GatewayColumn BuildTcsReportsColumn()
    {
        var col = new GatewayColumn("TCS Reports");
        col.Add(MenuItemViewModel.Header("TCS Reports"));
        col.Add(new MenuItemViewModel("TCS Outstandings", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("TCS Not Collected", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("TCS Interest u/s 206C(7)", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("TCS Nature of Goods Summary", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>True iff the open company is a GST Composition dealer (drives the Composition Returns surfacing).</summary>
    private bool IsCompositionDealer =>
        Company?.Gst is { Enabled: true, RegistrationType: GstRegistrationType.Composition };

    /// <summary>True iff the open company is a Regular GST dealer (drives the advanced-GST report surfacing; Phase 9
    /// UI-1). A Composition / GST-off company never sees the Annual Returns / GST Returns (Advanced) groups (ER-13).
    ///
    /// <para>🔴 <b>W-BJ: THIS IS NOW AN ALIAS, NOT A SECOND COPY OF THE CONDITION.</b> The two annual returns were
    /// re-homed onto <see cref="ReportKind.Gstr9AnnualReturn"/> / <see cref="ReportKind.Gstr9cReconciliation"/>, so
    /// the saved-view door (Ctrl+H) asks <see cref="ReportFeatureGate.RegularGstDealer"/> — which is defined AS
    /// <see cref="RegularGstDealerFeatureOn"/>. Two copies of the same expression is exactly the drift
    /// <c>MainWindowViewModel.ReportFeatureGates.cs</c> exists to make impossible, and the measured consequence of
    /// that drift was a saved view opening the Pay Sheet on a company with payroll switched off.</para></summary>
    private bool IsRegularGstDealer => RegularGstDealerFeatureOn;

    /// <summary>
    /// True iff the open company holds at least one <b>Input Service Distributor</b> registration (census row 6.24) —
    /// the gate on the GSTR-6 row and its page. Deliberately separate from <see cref="IsRegularGstDealer"/>: an ISD
    /// is an extra registration held ALONGSIDE the operating one, not a different kind of company, so the ordinary
    /// Regular-dealer surfacing is untouched. False for every company that has never created one, which keeps the
    /// GST Returns (Advanced) column byte-identical to before this slice (ER-13).
    /// </summary>
    private bool HasIsdRegistration => Company?.Gst is { Enabled: true, HasIsdRegistration: true };

    /// <summary>Builds the "Annual Returns" submenu column (Reports → Statutory Reports → Annual Returns; Phase 9 UI-1;
    /// RQ-17): the two annual GST returns — <b>GSTR-9</b> (annual return) and <b>GSTR-9C</b> (reconciliation statement) —
    /// each a page item projecting the pure Gstr9 / Gstr9c engines.</summary>
    private GatewayColumn BuildAnnualReturnsColumn()
    {
        var col = new GatewayColumn("Annual Returns");
        col.Add(MenuItemViewModel.Header("Annual Returns"));
        col.Add(new MenuItemViewModel("GSTR-9", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("GSTR-9C", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>Builds the "GST Returns (Advanced)" submenu column (Reports → Statutory Reports → GST Returns
    /// (Advanced); Phase 9 UI-1; RQ-17): the advanced-GST read-only report screens — electronic ledgers, ITC set-off,
    /// ITC reversal, GSTR-2B reconciliation, ITC gate, QRMP / IFF, GSTR-1/3B amendments and e-Invoice / e-Way status —
    /// each a page item projecting the pure engines.</summary>
    private GatewayColumn BuildGstAdvancedReturnsColumn()
    {
        var col = new GatewayColumn("GST Returns (Advanced)");
        col.Add(MenuItemViewModel.Header("GST Returns (Advanced)"));
        col.Add(new MenuItemViewModel("Electronic Ledgers", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("ITC Set-Off", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("ITC Reversal", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("GSTR-2B Reconciliation", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("ITC Gate", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("QRMP / IFF", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("GST Amendments", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("e-Invoice / e-Way Status", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // Census row 6.24: the Input Service Distributor return. Shown ONLY when the company actually holds an ISD
        // registration — GSTR-6 is filed by an ISD and by nobody else (§39(4)), and a row leading to an empty page
        // for every other company would be a false affordance. A company with no ISD sees this column exactly as it
        // was before the slice (ER-13).
        if (HasIsdRegistration)
            col.Add(new MenuItemViewModel("GSTR-6 (ISD)", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // W2-06 (census row 6.10): the offline JSON files a Regular dealer actually uploads — GSTR-1 / 3B / 9 / 9C.
        col.Add(new MenuItemViewModel("Offline Return Files (JSON)", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>Opens the "Reports → Statutory Reports → Annual Returns" submenu column directly (the public entry a
    /// hotkey/test uses). A no-op unless the company is a Regular GST dealer.</summary>
    public void ShowAnnualReturnsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        if (!IsRegularGstDealer) return;   // group hidden for a Composition / GST-off company (ER-13)
        ShowStatutoryReportsMenu();
        SelectSubmenuItem("Annual Returns");
        OpenSubmenuColumn(BuildAnnualReturnsColumn(), GatewayMenu.AnnualReturns,
            "Gateway of Apex Solutions — Annual Returns");
    }

    /// <summary>Builds the "GST Actions" submenu column (Reports → Statutory Reports → GST Actions; Phase 9 UI-2;
    /// RQ-17): the advanced-GST <b>interactive</b> screens — the ones that DRIVE the engine's actions rather than
    /// merely project them: the IMS accept/reject/pending dashboard, the Rule-88A set-off + cash discharge, the ITC
    /// reversal poster, the GSTR-2B import, and the offline e-Invoice / e-Way Bill generators. Opening any of them
    /// posts nothing — only an explicit action on the page mutates.</summary>
    private GatewayColumn BuildGstActionsColumn()
    {
        var col = new GatewayColumn("GST Actions");
        col.Add(MenuItemViewModel.Header("GST Actions"));
        col.Add(new MenuItemViewModel("IMS (Accept / Reject / Pending)", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Run Set-Off & Pay", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Post ITC Reversal", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Record ISD Credit", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("DRC-03 Voluntary Payment", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Import GSTR-2B", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Generate e-Invoice", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Generate e-Way Bill", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>Opens the "Reports → Statutory Reports → GST Actions" submenu column directly (the public entry a
    /// hotkey/test uses). A no-op unless the company is a Regular GST dealer.</summary>
    public void ShowGstActionsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        if (!IsRegularGstDealer) return;   // group hidden for a Composition / GST-off company (ER-13)
        ShowStatutoryReportsMenu();
        SelectSubmenuItem("GST Actions");
        OpenSubmenuColumn(BuildGstActionsColumn(), GatewayMenu.GstActions,
            "Gateway of Apex Solutions — GST Actions");
    }

    /// <summary>Opens the "Reports → Statutory Reports → GST Returns (Advanced)" submenu column directly (the public
    /// entry a hotkey/test uses). A no-op unless the company is a Regular GST dealer.</summary>
    public void ShowGstAdvancedReturnsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        if (!IsRegularGstDealer) return;   // group hidden for a Composition / GST-off company (ER-13)
        ShowStatutoryReportsMenu();
        SelectSubmenuItem("GST Returns (Advanced)");
        OpenSubmenuColumn(BuildGstAdvancedReturnsColumn(), GatewayMenu.GstAdvancedReturns,
            "Gateway of Apex Solutions — GST Returns (Advanced)");
    }

    /// <summary>Builds the "Composition Returns" submenu column (Reports → Statutory Reports → Composition Returns;
    /// Phase 9 slice 3; RQ-16): the two composition GST returns — <b>CMP-08</b> (quarterly self-assessed statement) and
    /// <b>GSTR-4</b> (annual return) — each a page item reusing the pure Cmp08 / Gstr4 engine projections.</summary>
    private GatewayColumn BuildCompositionReturnsColumn()
    {
        var col = new GatewayColumn("Composition Returns");
        col.Add(MenuItemViewModel.Header("Composition Returns"));
        col.Add(new MenuItemViewModel("CMP-08", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("GSTR-4", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        // W2-06 (census rows 6.13 / 6.10): GSTR-9A, the composition annual return, and the offline JSON files.
        col.Add(new MenuItemViewModel("GSTR-9A", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Offline Return Files (JSON)", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>Opens the "Reports → Statutory Reports → Composition Returns" submenu column directly (the public entry
    /// a hotkey/test uses). A no-op unless the company is a Composition dealer.</summary>
    public void ShowCompositionReturnsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        if (!IsCompositionDealer) return;   // group hidden for a Regular company (ER-13)
        ShowStatutoryReportsMenu();
        SelectSubmenuItem("Composition Returns");
        OpenSubmenuColumn(BuildCompositionReturnsColumn(), GatewayMenu.CompositionReturns,
            "Gateway of Apex Solutions — Composition Returns");
    }

    /// <summary>Opens the "Reports → Statutory Reports" hub submenu column directly (the public entry a hotkey/test
    /// uses). Rebuilds the cascade to [root → Statutory Reports] and focuses the hub.</summary>
    public void ShowStatutoryReportsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Statutory Reports");
        OpenSubmenuColumn(BuildStatutoryReportsColumn(), GatewayMenu.StatutoryReports,
            "Gateway of Apex Solutions — Statutory Reports");
    }

    /// <summary>Opens the "Reports → Statutory Reports → TDS Reports" submenu column directly.</summary>
    public void ShowTdsReportsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        ShowStatutoryReportsMenu();
        SelectSubmenuItem("TDS Reports");
        OpenSubmenuColumn(BuildTdsReportsColumn(), GatewayMenu.TdsReports,
            "Gateway of Apex Solutions — TDS Reports");
    }

    /// <summary>Opens the "Reports → Statutory Reports → TCS Reports" submenu column directly.</summary>
    public void ShowTcsReportsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        ShowStatutoryReportsMenu();
        SelectSubmenuItem("TCS Reports");
        OpenSubmenuColumn(BuildTcsReportsColumn(), GatewayMenu.TcsReports,
            "Gateway of Apex Solutions — TCS Reports");
    }

    /// <summary>Opens the "Reports → Statutory Reports → Payroll" submenu column directly (Phase 8 slice 4/5).</summary>
    public void ShowPayrollStatutoryReportsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        ShowStatutoryReportsMenu();
        SelectSubmenuItem("Payroll");
        OpenSubmenuColumn(BuildPayrollStatutoryReportsColumn(), GatewayMenu.PayrollStatutoryReports,
            "Gateway of Apex Solutions — Payroll");
    }

    /// <summary>Builds the "Payroll Reports" submenu column (Reports → Payroll Reports; Phase 8 slice 8; RQ-16;
    /// catalog §14): the Payslip (single-employee detail + PDF), the Pay Sheet (employees × pay heads), the Payroll
    /// Register/Statement (columnar salary summary), the Attendance Register (employees × attendance types) and the
    /// Payment/Bank Advice (net-pay-per-employee bank list) — all pure projections over the posted payroll data.</summary>
    private GatewayColumn BuildPayrollReportsColumn()
    {
        var col = new GatewayColumn("Payroll Reports");

        // W-J1 — NESTED under three headers, not a flat list of ten. Ten page rows under one heading is exactly
        // the flat dump the standing UI rule forbids, and the three bands are the vendor's own division:
        // statements of pay, the attendance side, and the two transposed breakups.
        col.Add(MenuItemViewModel.Header("Statements of Pay"));
        col.Add(new MenuItemViewModel("Payslip", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Pay Sheet", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Payroll Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Payment Advice", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        // 🔴 The Register and the Sheet are TWO vendor reports on two vendor pages (census 7.15 and 7.22). They
        // sit side by side, under one heading, precisely so nobody folds one into the other again.
        col.Add(MenuItemViewModel.Header("Attendance"));
        col.Add(new MenuItemViewModel("Attendance Register", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Attendance Sheet", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));

        // Census 7.23 / 7.24 — the same data transposed; each is its own report with its own scope picker.
        col.Add(MenuItemViewModel.Header("Breakups"));
        col.Add(new MenuItemViewModel("Pay Head Employee Breakup", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        col.Add(new MenuItemViewModel("Employee Pay Head Breakup", () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>Opens the "Reports → Payroll Reports" submenu column directly (Phase 8 slice 8; RQ-16) — the public
    /// entry a hotkey/test uses. A no-op when Payroll is off (the group is not surfaced).</summary>
    public void ShowPayrollReportsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        if (!PayrollFeatureOn) return;   // group hidden when Payroll is off (ER-13)
        SelectRootItem("Payroll Reports");
        OpenSubmenuColumn(BuildPayrollReportsColumn(), GatewayMenu.PayrollReports,
            "Gateway of Apex Solutions — Payroll Reports");
    }

    /// <summary>
    /// Opens the "Vouchers" submenu column directly (Transactions → Vouchers). Rebuilds the cascade to
    /// [root → Vouchers] and focuses the Vouchers column — the public entry the F-keys/tests use.
    /// </summary>
    public void ShowVouchersMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Vouchers");
        OpenSubmenuColumn(BuildVouchersColumn(), GatewayMenu.Vouchers,
            "Gateway of Apex Solutions — Vouchers");
    }

    /// <summary>
    /// Opens the "Other Vouchers" submenu column directly (Transactions → Vouchers → Other Vouchers).
    /// Rebuilds the cascade to [root → Vouchers → Other Vouchers] and focuses it — the public entry a
    /// hotkey/test uses.
    /// </summary>
    public void ShowOtherVouchersMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        // Rebuild the cascade down to the Vouchers submenu, then push Other Vouchers onto it.
        ShowVouchersMenu();
        var vouchers = Columns[^1];
        for (var i = 0; i < vouchers.Items.Count; i++)
            if (vouchers.Items[i].IsSelectable && vouchers.Items[i].Label == "Other Vouchers")
            {
                vouchers.SetSelected(i);
                break;
            }
        OpenSubmenuColumn(BuildOtherVouchersColumn(), GatewayMenu.OtherVouchers,
            "Gateway of Apex Solutions — Other Vouchers");
    }

    /// <summary>
    /// Opens the "Create" submenu column directly (Masters → Create). Rebuilds the cascade to
    /// [root → Create] and focuses the Create column.
    /// </summary>
    public void ShowCreateMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Create");
        OpenSubmenuColumn(BuildCreateColumn(), GatewayMenu.Create,
            "Gateway of Apex Solutions — Create");
    }

    /// <summary>Highlights the named root item and trims the cascade back to the root column.</summary>
    private void SelectRootItem(string label)
    {
        if (Columns.Count == 0 || !Columns[0].IsMenu) ShowGateway();

        // 🔴 ShowGateway() BOUNCES TO COMPANY SELECT WHEN NO COMPANY IS OPEN, and that path can leave the
        // cascade with no menu column at all — so Columns[0] is NOT safe to index here. Census 13.2 made this
        // reachable for the first time: ShowDataMenu() now runs with nothing open (that was the whole point of
        // removing its early return), and before this guard it threw ArgumentOutOfRangeException from
        // List<T>.get_Item instead of opening the Restore route the row is about. There is simply no Gateway
        // root to highlight in that state; the caller's OpenSubmenuColumn appends its column regardless.
        if (Columns.Count == 0) return;

        TrimColumnsAfter(0);
        var root = Columns[0];
        for (var i = 0; i < root.Items.Count; i++)
            if (root.Items[i].IsSelectable && root.Items[i].Label == label)
            {
                root.SetSelected(i);
                break;
            }
    }

    /// <summary>
    /// Pushes a submenu menu column onto the cascade and focuses it. Used by the direct
    /// <see cref="ShowVouchersMenu"/> / <see cref="ShowCreateMenu"/> entries.
    /// </summary>
    private void OpenSubmenuColumn(GatewayColumn column, GatewayMenu menu, string title)
    {
        ClearSubScreens();
        Columns.Add(column);
        column.SelectFirstSelectable();
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.Gateway;
        CurrentGatewayMenu = menu;
        ScreenTitle = title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    // =============================================================== screen: report

    /// <summary>
    /// Opens a report as a page column on the right of the cascade (when a company/Gateway is open) —
    /// or, when called cold (e.g. from a test/F-key before the cascade exists), as the sole page. For a
    /// <see cref="ReportKind.StockItemMovement"/> report, <paramref name="stockItemId"/> scopes it to one
    /// item (the Stock-Summary drill target); it is ignored by the other kinds. A Stock-Summary report is
    /// wired so drilling a row (Enter / double-click a stock item) opens that item's movement report.
    /// </summary>
    public void OpenReport(ReportKind kind, Guid? stockItemId = null)
    {
        if (Company is null) return;

        var reports = new ReportsViewModel(Company, kind, stockItemId);
        WireReportDrills(reports);
        OpenPageColumn(new GatewayColumn(reports.Title, reports), Screen.Report, reports.Title,
            () => Reports = reports);
    }

    /// <summary>
    /// Opens one of the eight W7-D2 <b>payroll statutory forms</b> (PF Forms 3A / 5 / 6A / 10 / 12A — census 7.20;
    /// ESI Forms 3 / 5 / 6 — census 7.21) as a report page, plus the payroll kinds the same dispatch routes
    /// (the statutory summary, the attendance sheet, the two pay-head breakups and the income-tax computation).
    ///
    /// <para>🔴 <b>IT ASKS THE KIND'S OWN GATE, NOT ONE FIXED FLAG.</b> It used to test
    /// <c>PayrollStatutoryFeatureOn</c> for every kind it is handed, which is the right question for the eight
    /// forms and the wrong one for the rest: the Income Tax Computation's menu row carries a further
    /// <c>Enable Salary TDS</c> test, so a company with the statute on and §192 off lost the row from the menu
    /// and from Go To while this opener still let the dispatch through. <see cref="ReportKindIsPermitted"/> is the
    /// one question every other report door asks, and it resolves through the SAME named properties the menu
    /// builders branch on — so the menu row, Go To, the saved view and this opener cannot drift apart.</para>
    /// </summary>
    public void OpenPayrollStatutoryForm(ReportKind kind)
    {
        if (!ReportKindIsPermitted(kind)) return;
        OpenReport(kind);
    }

    /// <summary>
    /// Wires every RQ-7 drill event a report can raise to the shell handler that opens its target. Factored
    /// out of <see cref="OpenReport"/> so the W2-12 openers below — which construct a scoped
    /// <see cref="ReportsViewModel"/> rather than calling <see cref="OpenReport"/> — cannot silently ship a
    /// report whose rows look drillable and do nothing.
    /// </summary>
    private void WireReportDrills(ReportsViewModel reports)
    {
        if (reports.Kind == ReportKind.StockSummary)
            reports.DrillToMovementRequested += id => OpenReport(ReportKind.StockItemMovement, id);
        // RQ-7 universal drill-down: a TB/BS/P&L ledger row opens that ledger's vouchers as a NEW cascading
        // column (the report pane persists); a Day Book row opens the voucher's read-only detail.
        reports.DrillToLedgerRequested += (ledgerId, from, to, movement) => OpenLedgerVouchers(ledgerId, from, to, movement);
        reports.DrillToVoucherRequested += OpenVoucherDetail;
        // Census 4.9–4.16: a Day Book row standing for a pure-stock voucher opens ITS read-only detail. Wired
        // here, in the shared WireReportDrills, for the reason this method's own summary gives — a drill wired
        // inside OpenReport alone is absent from every scoped ReportsViewModel the W2-12 openers construct, and
        // ships rows that look drillable and do nothing.
        reports.DrillToInventoryVoucherRequested += OpenInventoryVoucherDetail;

        // ---- W2-12 (census 11.6 / 11.7) ----
        reports.DrillToRegisterMonthRequested += (kind, from, to) => OpenRegisterMonth(kind, from, to);
        // Census 4.17 clause (2), wave 15 track kc — a memorandum on the register's voucher-wise level opens in
        // alteration, where a type key converts it.
        reports.AlterVoucherRequested += id => OpenMemorandumForAlteration(id);
        reports.DrillToGroupSummaryRequested += groupId => OpenGroupReport(ReportKind.GroupSummary, groupId);
        reports.DrillToLedgerMonthlyRequested += (ledgerId, from, to) => OpenLedgerMonthlySummary(ledgerId, from, to);
    }

    /// <summary>
    /// W2-12 (census 11.6). Opens a register's <b>voucher-wise</b> level for one month, as its OWN cascade
    /// column to the right of the month-wise register it drilled from — so the month list persists beneath
    /// and Esc/Back restores it, exactly like every other drill in the product.
    /// </summary>
    public void OpenRegisterMonth(ReportKind kind, DateOnly from, DateOnly to)
    {
        if (Company is null) return;

        var vm = new ReportsViewModel(Company, kind,
            period: new Apex.Ledger.Reports.PeriodRange(from, to), registerVoucherLevel: true);
        WireReportDrills(vm);
        OpenDrillColumn(new GatewayColumn(vm.Title, vm), Screen.Report, vm.Title, () => Reports = vm);
    }

    /// <summary>
    /// W2-12 (census 11.7). Opens a group-scoped report (Group Summary / Group Vouchers) as a page column.
    /// A safe no-op on an unknown group id.
    /// </summary>
    public void OpenGroupReport(ReportKind kind, Guid groupId)
    {
        if (Company is null || groupId == Guid.Empty) return;

        var vm = new ReportsViewModel(Company, kind, scopeMasterId: groupId);
        WireReportDrills(vm);
        OpenPageColumn(new GatewayColumn(vm.Title, vm), Screen.Report, vm.Title, () => Reports = vm);
    }

    /// <summary>
    /// W2-12 (census T1-32). Opens a ledger's Monthly Summary as a drill column — the level between a group
    /// or account book and the voucher list. Its month rows drill on into
    /// <see cref="OpenLedgerVouchers"/> for that month.
    /// </summary>
    public void OpenLedgerMonthlySummary(Guid ledgerId, DateOnly from, DateOnly to)
    {
        if (Company is null || ledgerId == Guid.Empty) return;

        var vm = new ReportsViewModel(Company, ReportKind.LedgerMonthlySummary,
            scopeMasterId: ledgerId, period: new Apex.Ledger.Reports.PeriodRange(from, to));
        WireReportDrills(vm);
        OpenDrillColumn(new GatewayColumn(vm.Title, vm), Screen.Report, vm.Title, () => Reports = vm);
    }

    /// <summary>
    /// <b>F6 (Monthly) on a ledger book — open that ledger's Monthly Summary</b> (census 11.5).
    ///
    /// <para>🔴 <b>THE GAP THIS CLOSES IS A MISSING CHORD, NOT A MISSING REPORT.</b>
    /// <see cref="ReportKind.LedgerMonthlySummary"/> and <see cref="OpenLedgerMonthlySummary"/> already shipped
    /// for the 11.7 group drill, and a group-summary ledger row could reach the monthly view — but an operator
    /// who opened the SAME ledger through Reports → Account Books → Ledger had no keystroke that reached it at
    /// all. A capability reachable from one route and not from the route the vendor documents is the shape this
    /// project counts as absent.</para>
    ///
    /// <para>The summary is opened over the book's OWN window (<see cref="LedgerVouchersViewModel.PeriodFrom"/> /
    /// <see cref="LedgerVouchersViewModel.PeriodTo"/>) rather than the company's default period, so the months it
    /// lists foot to the book the operator is standing on. Its month rows drill straight back into
    /// <see cref="OpenLedgerVouchers"/> for that month, which is the vendor's own next level down.</para>
    /// </summary>
    public void OpenMonthlySummaryForLedgerBook()
    {
        if (Company is null || LedgerVouchers is not { } book) return;
        OpenLedgerMonthlySummary(book.LedgerId, book.PeriodFrom, book.PeriodTo);
    }

    /// <summary>
    /// The keyboard-first report drill (Enter / double-click on the highlighted report row). Dispatched by the
    /// report's own kind: Stock Summary → the item's movement report; TB/BS/P&amp;L → that ledger's vouchers;
    /// Day Book → the voucher's detail. A safe no-op on any non-drillable row. Also serves a drilled
    /// ledger-vouchers column (its posting rows drill one level deeper into the voucher).
    /// </summary>
    public void DrillReport(ReportRow? row)
    {
        if (LedgerVouchers is not null) LedgerVouchers.Drill(row);
        else Reports?.Drill(row);
    }

    /// <summary>
    /// RQ-7 keyboard-Enter drill (defect-1): drills the ACTIVE pane's highlighted row using the row the pane's
    /// grid two-way-bound as its <c>SelectedRow</c> — so the drill does not depend on which control holds focus.
    /// Returns true iff a drill was performed (a drillable row on a report / ledger-vouchers pane), letting the
    /// shell's Enter handler mark the key handled ahead of the generic cascade Enter. A safe no-op (false) on a
    /// non-drillable row, on a voucher-detail pane, or on any non-report screen.
    /// </summary>
    public bool DrillSelectedRow()
    {
        // A ledger-vouchers drill column takes priority: its posting rows drill one level deeper.
        if (CurrentScreen == Screen.LedgerVouchers && LedgerVouchers is { SelectedRow: { CanDrill: true } lvRow })
        {
            LedgerVouchers.Drill(lvRow);
            return true;
        }

        // An accounting report (TB/BS/P&L/Day Book) or Stock Summary: drill the highlighted row.
        if (CurrentScreen == Screen.Report && Reports is { SelectedRow: { CanDrill: true } reportRow })
        {
            Reports.Drill(reportRow);
            return true;
        }

        return false;
    }

    // =============================================================== screen: RQ-7 ledger-vouchers drill

    /// <summary>
    /// Opens the RQ-7 ledger-vouchers drill target — the drilled ledger's <see cref="Apex.Ledger.Reports.LedgerBook"/>
    /// over [<paramref name="from"/>,<paramref name="to"/>] — as its OWN cascading column to the RIGHT of the
    /// report it drilled from (mirroring <see cref="OpenReportConfig"/>): the report stays live beneath so Esc/Back
    /// pops this column and restores it. The posting rows are themselves drillable into the voucher detail. A
    /// safe no-op on a non-drillable id (the engine returns an empty book anyway).
    /// </summary>
    public void OpenLedgerVouchers(Guid ledgerId, DateOnly from, DateOnly to, bool movement = false)
    {
        if (Company is null || ledgerId == Guid.Empty) return;

        var vm = new LedgerVouchersViewModel(Company, ledgerId, from, to, movement);
        vm.DrillToVoucherRequested += OpenVoucherDetail;
        OpenDrillColumn(new GatewayColumn(vm.Title, vm), Screen.LedgerVouchers, vm.Title, () => LedgerVouchers = vm);
    }

    /// <summary>
    /// Opens the RQ-7 voucher-detail drill target — a read-only view of the voucher — as its OWN cascading column
    /// to the RIGHT of the report/ledger-vouchers column it drilled from (the prior pane persists; Esc/Back pops).
    /// A safe no-op when the id does not resolve to a voucher.
    /// </summary>
    public void OpenVoucherDetail(Guid voucherId)
    {
        if (Company is null) return;
        var voucher = Company.FindVoucher(voucherId);
        if (voucher is null) return;

        var vm = new VoucherDetailViewModel(Company, voucher);
        OpenDrillColumn(new GatewayColumn(vm.Title, vm), Screen.VoucherDetail, vm.Title, () => VoucherDetail = vm);
    }

    /// <summary>
    /// Census rows 4.9–4.16 — opens the read-only detail of a <b>pure-stock</b> voucher as its own cascading
    /// column to the RIGHT of the Day Book it drilled from (the prior pane persists; Esc/Back pops), exactly as
    /// <see cref="OpenVoucherDetail"/> does for the accounting aggregate. A safe no-op when the id does not
    /// resolve to an inventory voucher.
    ///
    /// <para><b>KEYBOARD ROUTE, stated end to end because a capability no user can reach is not complete:</b>
    /// Gateway → Reports → Day Book (or the bare <c>D</c> quick-jump), arrow to the Stock Journal / Physical
    /// Stock / Delivery Note / Receipt Note / order / Rejection row, <b>Enter</b> to open this pane.
    /// <b>Alt+X</b> cancels it and <b>Alt+D</b> deletes it <b>from the Day Book row</b>; Alt+D additionally works
    /// from inside this column.</para>
    ///
    /// <para>⚠️ <b>CORRECTED — the two verbs are NOT symmetric here, and the sentence above used to say they
    /// were.</b> It claimed both worked "from either the Day Book row or this column". Measured: Alt+X's key arm
    /// is gated on <c>vm.IsLiveReportPage</c>, which is <c>Reports is not null &amp;&amp; CurrentScreen ==
    /// Screen.Report</c> — so Alt+X does not fire from ANY drill column. <b>That asymmetry is pre-existing and
    /// applies identically to the accounting <see cref="Screen.VoucherDetail"/> column</b>, so it is reported
    /// rather than quietly fixed for this aggregate alone: widening it here would make a stock voucher MORE
    /// cancellable than an ordinary one, which is a worse inconsistency than the one it removes. Widening Alt+X
    /// to both detail columns together is a small, separate change and is owed to the user as a decision.</para>
    /// </summary>
    public void OpenInventoryVoucherDetail(Guid voucherId)
    {
        if (Company is null) return;
        if (Company.FindInventoryVoucher(voucherId) is not { } voucher) return;

        var vm = new InventoryVoucherDetailViewModel(Company, voucher);
        OpenDrillColumn(new GatewayColumn(vm.Title, vm), Screen.InventoryVoucherDetail, vm.Title,
            () => InventoryVoucherDetail = vm);
    }

    /// <summary>
    /// Appends a drill column to the RIGHT of the cascade WITHOUT trimming the pane it drilled from — the RQ-7
    /// Miller-column drill (prior panes persist), unlike <see cref="OpenPageColumn"/> which replaces the page.
    /// Esc/Back pops it and <see cref="RehydratePageFromRightmostColumn"/> re-binds the surviving pane.
    /// </summary>
    private void OpenDrillColumn(GatewayColumn column, Screen screen, string title, Action setPage)
    {
        if (Columns.Count == 0) return; // nothing to drill from
        setPage();
        Columns.Add(column);
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = screen;
        ScreenTitle = title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    // =============================================================== screen: report configuration (F12)

    /// <summary>
    /// F12 — opens the report Configuration panel (RQ-1/2/6) as its own cascading column to the RIGHT of the
    /// open report, never a stacked overlay. Unlike the other page-openers it does NOT trim the report page
    /// column: the report stays live (its <see cref="Reports"/> binding intact) so applying the panel
    /// re-projects the same report in place. A no-op unless a report is currently open. Re-pressing F12 while
    /// the panel is open is a no-op (there is already a config column).
    /// </summary>
    public void OpenReportConfig()
    {
        if (Reports is null) return;                 // only meaningful over an open report
        if (ReportConfig is not null) return;        // panel already open — don't stack a second one

        var config = new ReportConfigViewModel(Reports);
        ReportConfig = config;
        Columns.Add(new GatewayColumn(config.Title, config));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.ReportConfig;
        ScreenTitle = config.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Apply button on the F12 config panel: apply the settings and re-run the report.</summary>
    public void ApplyReportConfig() => ReportConfig?.Apply();

    /// <summary>
    /// Alt+F12 — opens the report Sort/Filter panel (RQ-3) as its own cascading column to the RIGHT of the open
    /// report, never a stacked overlay, mirroring <see cref="OpenReportConfig"/>. The report stays live beneath
    /// the panel so applying re-projects it in place. A no-op unless a report is open; re-pressing Alt+F12 while
    /// the panel is open is a no-op (there is already a sort/filter column).
    /// </summary>
    public void OpenReportSortFilter()
    {
        if (Reports is null) return;                 // only meaningful over an open report
        if (ReportSortFilter is not null) return;    // panel already open — don't stack a second one

        var panel = new ReportSortFilterViewModel(Reports);
        ReportSortFilter = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.ReportSortFilter;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Apply button on the Alt+F12 sort/filter panel: apply the view and re-run the report.</summary>
    public void ApplyReportSortFilter() => ReportSortFilter?.Apply();

    /// <summary>The Clear button on the Alt+F12 sort/filter panel: reset the view to the identity and re-run.</summary>
    public void ClearReportSortFilter() => ReportSortFilter?.Clear();

    // =============================================================== W2-13a: Ctrl+B Basis of Values (census 14.5)

    /// <summary>
    /// <b>Ctrl+B — Basis of Values.</b> Opens the Scale-Factor panel as its own cascading column to the RIGHT of
    /// the open report, never a stacked overlay, mirroring <see cref="OpenReportConfig"/>. The report stays live
    /// beneath it so applying re-projects in place.
    ///
    /// <para>Refused — quietly, with no column pushed — unless the open report actually supports the scale
    /// (<see cref="ReportsViewModel.SupportsScaleFactor"/>). A panel that opens on a report it cannot change is
    /// the dead-control defect this project has caught before; the button-bar row dims in the same condition so
    /// the key and the badge agree.</para>
    ///
    /// <para>🔴 <b>AND REFUSED WHILE A COLUMN IS DRAWN OVER THE REPORT — the half that was missing, and the
    /// door is where it belongs.</b> The key arm in <c>MainWindow.OnKeyDown</c> has always required
    /// <see cref="IsReportContext"/> (so it is inert under an action menu, which is what
    /// <see cref="IsActionMenuColumn"/> makes false); the BADGE was gated on <c>SupportsScaleFactor</c> alone
    /// and this door on nothing else at all. So with an Alt+P / Alt+E / Alt+M / Ctrl+H menu up, the key
    /// correctly refused while the badge stayed LIT, and clicking it stacked a Basis-of-Values column on top of
    /// the modal menu. Three gates, two of them wrong, and the button-bar row's own comment claimed "the key arm
    /// carries the identical guard" while it did not — the same species as the two share badges fixed last pass.
    /// Putting the clause HERE means the key, the badge and any future caller cannot disagree again: the badge
    /// now mirrors this door, rather than the two being written out twice and drifting.</para>
    /// </summary>
    public void OpenBasisOfValues()
    {
        if (!IsReportContext) return;                 // a column is drawn over the report — see IsActionMenuColumn
        // Census 11.13: Bills Receivable / Payable carry Type of Bills and no Scale Factor, so the door is the union.
        if (Reports is not { SupportsBasisOfValues: true }) return;
        if (BasisOfValues is not null) return;        // panel already open — don't stack a second one

        var panel = new BasisOfValuesViewModel(Reports);
        BasisOfValues = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.BasisOfValues;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// Ctrl+A / the Apply button on the Ctrl+B panel: apply the Scale Factor, then pop the panel so the operator
    /// lands back on the re-scaled report rather than on a spent column.
    /// </summary>
    public void ApplyBasisOfValues()
    {
        if (BasisOfValues is null) return;
        BasisOfValues.Apply();
        if (CurrentScreen == Screen.BasisOfValues) Back();
    }

    // ============================================= census 2.13: Ctrl+J Exception Reports (Show Unused)

    /// <summary>
    /// <b>Ctrl+J — Exception Reports.</b> Opens the "Show Unused" panel as its own cascading column to the RIGHT of
    /// the open Chart of Accounts, mirroring <see cref="OpenBasisOfValues"/> exactly. The tree stays live beneath
    /// it so applying re-projects in place.
    ///
    /// <para>Scoped to the Chart of Accounts and refused quietly everywhere else, so the chord is a safe no-op
    /// app-wide. It is the vendor's own chord for this feature and was unbound in this application.</para>
    /// </summary>
    public void OpenExceptionReports()
    {
        if (!IsChartOfAccountsScreen) return;
        if (ExceptionReports is not null) return;     // panel already open — don't stack a second one

        var panel = new ExceptionReportsViewModel(ChartOfAccounts!);
        ExceptionReports = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.ExceptionReports;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// Ctrl+A / the Apply button on the Ctrl+J panel: apply the chosen view to the live tree, then pop the panel so
    /// the operator lands back on the re-filtered Chart of Accounts rather than on a spent column.
    /// </summary>
    public void ApplyExceptionReports()
    {
        if (ExceptionReports is null) return;
        ExceptionReports.Apply();

        // The tree's own heading changed with the filter ("List of Ledgers (Unused)"), so the shell's title must
        // follow it — otherwise the operator lands back on a filtered pane still captioned "Chart of Accounts".
        var caption = ChartOfAccounts?.Title;
        if (CurrentScreen == Screen.ExceptionReports) Back();
        if (caption is { Length: > 0 } && CurrentScreen == Screen.ChartOfAccounts)
        {
            ScreenTitle = caption;
            var column = Columns.LastOrDefault(c => c.Chart is not null);
            if (column is not null) column.Title = caption;
        }
    }

    /// <summary>
    /// True while a report is the ACTIVE page (or its F12 config panel is open) — the report-parameter
    /// shortcuts (F2, F12, Alt+F1, Alt+F2, Alt+F12, Alt+C, Alt+N) act on it. False when a drill column
    /// (LedgerVouchers / VoucherDetail) is the active/rightmost pane even though the report still exists
    /// beneath it: those shortcuts must be inert there so they never re-parameterise or re-open config on the
    /// underlying report the user has drilled away from (RQ-7). Enter (drill) and Esc/Back still work in the
    /// drill columns via their own handling.
    ///
    /// <para>🔴 <b>IT IS ALSO FALSE UNDER AN ACTION-MENU COLUMN, AND THAT CLAUSE CLOSED A CONFIDENTIALITY
    /// DEFECT.</b> See <see cref="IsActionMenuColumn"/> for the whole account of it. In one line: the four
    /// action menus deliberately leave <see cref="Reports"/> bound, so without that clause this property went
    /// TRUE the instant the menu's own screen id replaced <see cref="Screen.VoucherDetail"/> — and the bare-W
    /// arm, reached from the Share menu's own painted W, then handed a third party the whole Day Book in place
    /// of the one invoice the operator had drilled into.</para>
    ///
    /// <para>🔴 <b>T2-159 — <see cref="Screen.InventoryVoucherDetail"/> IS A DRILL COLUMN TOO, AND LEAVING IT OFF
    /// THIS LIST WAS A CONFIDENTIALITY DEFECT.</b> The pure-stock drill pane (census 4.9–4.16) is raised from the
    /// Day Book or a stock register exactly as <see cref="Screen.VoucherDetail"/> is, so <see cref="Reports"/> is
    /// still bound beneath it — and with the screen missing here this property stayed TRUE on it. Measured on
    /// main before the fix, on a two-consignee book: Ctrl+E on a drilled Delivery Note opened the Export panel
    /// for <b>the whole Day Book</b> and wrote both consignees' goods to disk, and Alt+M &gt; E-Mail attached the
    /// same register to the draft. F2 / F12 / Alt+F1 / Alt+F2 / Alt+F12 re-parameterised the hidden register in
    /// the same way. The pane now answers Export, Print and Share for ITSELF
    /// (<see cref="IsExportablePage"/> / <see cref="IsPrintablePage"/> / <see cref="IsShareablePage"/> each carry
    /// an explicit arm for it), and the report shortcuts are inert on it, as they are on the other two drill
    /// columns. <c>DrilledVoucherEgressTests</c> asserts it on the written file and the composed <c>.eml</c>.</para>
    ///
    /// <para>🔴 <b>THE SAME SHAPE, COUNTED ACROSS EVERY DRILL COLUMN — AND THREE MORE SCREENS CARRIED IT.</b>
    /// <c>OpenDrillColumn</c> is the one helper that appends a column WITHOUT clearing <see cref="Reports"/>, and
    /// it has nine call sites. Two raise <see cref="Screen.Report"/> itself (the report-to-report drills, where
    /// this property is meant to be true). The other seven raise <see cref="Screen.LedgerVouchers"/>,
    /// <see cref="Screen.VoucherDetail"/>, <see cref="Screen.InventoryVoucherDetail"/>, and the voucher-alteration
    /// family — <see cref="Screen.VoucherEntry"/> (Ctrl+Enter alteration AND Alt+2 duplicate),
    /// <see cref="Screen.InventoryVoucherEntry"/> (stock-voucher alteration) and <see cref="Screen.PosBilling"/>
    /// (POS bill alteration). Only the first two were on this list. MEASURED, not inferred: Ctrl+Enter on a Day
    /// Book Delivery Note opened its alteration screen with focus on no text field, and Ctrl+E then opened Export
    /// for <b>"Day Book"</b> over the voucher being altered — the T2-159 leak from a second door. The voucher-entry
    /// screens own their own F2 (date), Alt+C (create master) and Ctrl+P; none of the report verbs belongs there.
    /// So all three voucher-entry drill screens are excluded too, which makes this list equal to the set of
    /// non-report screens <c>OpenDrillColumn</c> can raise.</para>
    /// </summary>
    public bool IsReportContext => Reports is not null
        && CurrentScreen is not (Screen.LedgerVouchers or Screen.VoucherDetail or Screen.InventoryVoucherDetail
            or Screen.VoucherEntry or Screen.InventoryVoucherEntry or Screen.PosBilling)
        && !IsActionMenuColumn
        && !IsDrillPageAboveReport();

    /// <summary>
    /// 🔴 <b>T2-159, THE THIRD DOOR (wave 7 review) — A COLUMN STACKED OVER A DRILL PAGE IS NOT "ON THE REPORT".</b>
    /// Excluding the drill screens' own ids from <see cref="IsReportContext"/> was not enough: Print Preview,
    /// Export, E-Mail, WhatsApp, Printer and Print Config columns are appended ON TOP of a drilled voucher pane
    /// and carry their own screen ids, while <see cref="Reports"/> stays bound two columns down. MEASURED on the
    /// branch before this clause, through the real key handler on a two-consignee book: a drilled Delivery Note,
    /// then P (the challan's preview), then Ctrl+E / Ctrl+M / Alt+M &gt; E-Mail / W wrote or attached the
    /// <b>whole Day Book</b> — the other consignee included; and the same on a drilled accounting voucher's
    /// preview. So the cascade is walked from the top: if a drilled voucher / ledger-vouchers / voucher-entry
    /// page is met before the report page itself, the report is NOT the context and its verbs stay inert.
    /// </summary>
    private bool IsDrillPageAboveReport()
    {
        for (int i = Columns.Count - 1; i >= 0; i--)
        {
            var page = Columns[i].Page;
            if (page is null) continue;
            if (ReferenceEquals(page, Reports)) return false;
            if (page is VoucherDetailViewModel or InventoryVoucherDetailViewModel or LedgerVouchersViewModel
                or VoucherEntryViewModel or InventoryVoucherEntryViewModel or PosBillingViewModel)
                return true;
        }
        return false;
    }

    /// <summary>
    /// True while one of the four ACTION-MENU columns (Ctrl+H Change View, Alt+P Print, Alt+E Export, Alt+M
    /// Share) is the pane the operator is standing in.
    ///
    /// <para>🔴 <b>WHY THIS PROPERTY EXISTS: IT MAKES A COMMENTED INVARIANT TRUE THAT THE CODE WAS
    /// VIOLATING.</b> <c>GatewayColumn.ReservedLetters</c> reserves only <b>O</b> and <b>Y</b>, and states in
    /// its own remarks that <b>E / P / M</b> need no reservation "because <see cref="IsExportablePage"/> /
    /// <see cref="IsPrintablePage"/> are both false while a menu column is on top". That sentence was true of
    /// <see cref="OpenCompanyMenu"/>, which calls <c>ClearSubScreens</c> and so nulls <see cref="Reports"/>. It
    /// was NOT true of <see cref="PushMenuColumn"/>, which deliberately does not — clearing would make every
    /// row of an action menu a no-op on the very thing it acts upon. So the four action menus left both
    /// predicates TRUE, every bare-letter arm gated on them stayed live, and because those arms sit far earlier
    /// in the window's first-match-wins chain than the menu-letter dispatch, they swallowed the menu's own
    /// painted hotkeys before the row could ever run.
    /// </para>
    ///
    /// <para>🔴 <b>THE MEASURED CONSEQUENCE WAS A CONFIDENTIALITY BREACH, NOT A ROUTING NUISANCE.</b> On a
    /// drilled voucher: Alt+M opens Share, whose WhatsApp row is painted with <b>W</b>. Pressing W matched the
    /// bare-W arm instead, which calls <c>OpenWhatsAppShare()</c> with the menu column STILL ON TOP — so
    /// <c>CurrentScreen</c> was <see cref="Screen.ShareMenu"/>, the voucher branch missed, <c>IsReportContext</c>
    /// went true, and the panel was built from the REPORT. The operator asking to share one invoice was handed a
    /// document titled "Day Book": every voucher of every party for the period, to a third party.
    /// <c>PopMenuColumn</c> could not save it, because the row that calls it never ran.
    /// </para>
    ///
    /// <para>🔴 <b>WHY THE FIX IS HERE AND NOT IN <c>ReservedLetters</c>.</b> Reserving E/P/M/W in the hotkey
    /// assigner would only stop those letters being PAINTED — the arms would stay live, so the letters would
    /// still fire the wrong verb, and the menu would additionally lose the accelerators the vendor's own menus
    /// have. Worse, "which letters to reserve" would have to be re-derived every time a row label changes, and
    /// the list would silently rot; the Share menu's second row is <i>WhatsApp</i> today, and W is not a letter
    /// anyone reserving "E, P and M" would have thought to add. Making the predicates false instead kills the
    /// whole class at its root: while an action menu is up, NOTHING outside that menu can claim a bare letter,
    /// so the only thing that can answer the operator's keystroke is the row the product painted it on. The
    /// invariant <c>ReservedLetters</c> asserts is now enforced by code rather than assumed by a comment.
    /// </para>
    ///
    /// <para><b>Scope, and why this cannot regress a shipped behaviour.</b> All four screen ids are new with
    /// this slice, so no keystroke that had a meaning before reaches a different verb because of this clause.
    /// The menu ROWS are unaffected: each pops its own column through <see cref="PopMenuColumn"/> and only then
    /// runs its verb, by which time the screen id and the predicates are back to the page underneath. One
    /// behaviour does change by design — a second menu's chord pressed while a menu is already up is now inert
    /// rather than swapping menus. That is the correct reading of a modal menu column: Escape pops it, and the
    /// vendor documents no menu-to-menu route.</para>
    /// </summary>
    public bool IsActionMenuColumn =>
        CurrentScreen is Screen.ChangeViewMenu or Screen.PrintMenu or Screen.ExportMenu or Screen.ShareMenu;

    /// <summary>
    /// True only while the report page is the <b>ACTIVE COLUMN</b> — the operator is standing ON the report, not
    /// in something stacked over it.
    ///
    /// <para>🔴 <b>Why this exists next to <see cref="IsReportContext"/> rather than replacing it.</b> The two
    /// answer different questions and a destructive verb needs this one. <see cref="IsReportContext"/> is
    /// deliberately TRUE while an F12 config panel, an Alt+F12 sort/filter panel, an Alt+A add-voucher picker, an
    /// Alt+K saved-views panel or a Print Preview column is open, because each of those leaves
    /// <see cref="Reports"/> bound beneath it and the report-PARAMETER shortcuts must keep acting on the report
    /// underneath. Phase 10.11 S3's Alt+X arm was written on it and inherited exactly that width: with the Day
    /// Book row still highlighted behind the column, Alt+X raised the cancellation for the voucher BEHIND
    /// whichever panel the operator was in, and a single Y voided it. <c>IsPickerOpen</c> does not close that hole
    /// — it sees an open ComboBox popup, not a Miller column.</para>
    ///
    /// <para>Deliberately expressed as <see cref="Screen.Report"/> and nothing else, which is the same test
    /// <see cref="DrillSelectedRow"/> already uses to decide that the report's own Enter belongs to it:
    /// <see cref="Reports"/> is bound under exactly one screen (<see cref="OpenReport"/> and the column
    /// re-bind), so this is "the live report page and no other surface".</para>
    /// </summary>
    public bool IsLiveReportPage => Reports is not null && CurrentScreen == Screen.Report;

    /// <summary>
    /// True while a <b>ledger book</b> (the Ledger Vouchers list) is the active page — the single context the
    /// vendor's <b>F6 (Monthly)</b> is offered in (census 11.5).
    ///
    /// <para>Fidelity (R7 / ruling 14). The vendor's route is "Gateway of Tally &gt; Display More Reports &gt;
    /// Accounts Books &gt; Ledger", which lands on the <b>Ledger Vouchers</b> report, and from there
    /// "Press <b>F6 (Monthly)</b> to view the monthly summary" (<c>help.tallysolutions.com/accounting-faq/</c>).
    /// So the monthly summary is the vendor's SECOND level, reached by a chord — not the first level the account
    /// book opens on. This product already had the summary as a primitive
    /// (<see cref="OpenLedgerMonthlySummary"/>, built for the 11.7 group drill) and no chord reaching it from a
    /// ledger book, which is the gap this closes.</para>
    /// </summary>
    public bool IsLedgerBookPage => CurrentScreen == Screen.LedgerVouchers && LedgerVouchers is not null;

    /// <summary>
    /// True while the LIVE report is the Day Book (WI-12) — the single context the Alt+A "Add Voucher" picker is
    /// offered in. Stays true while its own picker column is open (<see cref="Reports"/> is left bound beneath the
    /// picker), so Esc/Back returns to the same live Day Book.
    /// </summary>
    public bool IsDayBookReport => Reports is { Kind: ReportKind.DayBook }
        && CurrentScreen is not (Screen.LedgerVouchers or Screen.VoucherDetail);

    /// <summary>
    /// 🔴 <b>True while ANY column is drawn on top of the live Day Book</b>, so the highlighted row is BEHIND
    /// the pane the operator is standing in. Every Day-Book verb that acts on <c>Reports.SelectedRow</c> must
    /// refuse while this is true, because the operator cannot see which row the verb would take.
    ///
    /// <para><b>ONE PREDICATE RATHER THAN A SCREEN-NAME EXCLUSION LIST PER VERB, AND THAT IS THE WHOLE POINT.</b>
    /// <see cref="RequestInsertVoucherAtHighlight"/> and <see cref="OpenAddVoucherFromReport"/> each carried their
    /// own <c>CurrentScreen == Screen.AddVoucherPicker</c> exclusion. When W28 V3 added
    /// <see cref="Screen.ExceptionReportsPicker"/> — which also leaves <see cref="Reports"/> bound, so
    /// <see cref="IsDayBookReport"/> stays TRUE beneath it — neither list was extended, and Alt+I fired on a
    /// hidden Day Book row: an INSERT renumbers everything after the anchor, so the operator could renumber the
    /// series off a row they never saw. That was hoisted into this single member so it could not be missed
    /// again, and <c>ExceptionReportsRegisterTests</c> asserts every verb against it.</para>
    ///
    /// <para>🔴 <b>IT WAS MISSED AGAIN ANYWAY, AND THAT IS WHY IT IS NO LONGER A LIST.</b> Hoisting the
    /// exclusion into one member fixed the "three call sites" half of the problem and left the other half
    /// untouched: the member still named SCREENS, so every new column screen had to remember to join the list.
    /// The report-chord slice then added four more — <see cref="Screen.ChangeViewMenu"/>,
    /// <see cref="Screen.PrintMenu"/>, <see cref="Screen.ExportMenu"/>, <see cref="Screen.ShareMenu"/> — each of
    /// which deliberately leaves <see cref="Reports"/> bound beneath it (see <see cref="PushMenuColumn"/>), and
    /// the list was not extended. Alt+I, Alt+A and Ctrl+J all fired through a modal menu onto the hidden row
    /// again, badges lit, exactly as before. A NAMED LIST CANNOT CLOSE THIS CLASS; it can only ever record the
    /// columns someone remembered.
    ///
    /// <para>So the test is now STRUCTURAL and mentions no screen at all. The live Day Book is its own column,
    /// and a column that is active reports <see cref="Screen.Report"/> through <see cref="BindPageColumn"/>.
    /// Therefore "something is drawn over it" is exactly "the active screen is not the report" — true for every
    /// column that exists today, every column added tomorrow, and (deliberately) for the F12 config and
    /// Alt+F12 sort/filter panels, which hide the row just as completely and used to be missed by the list.
    /// The only way back to false is to pop the column, which is the behaviour the operator expects.</para></para>
    ///
    /// <para>It is deliberately NOT folded into <see cref="IsDayBookReport"/> itself: that property must stay
    /// true under a column, because the column is appended BESIDE the live book and Esc pops back to it.</para>
    ///
    /// <para><b>The name changed with the meaning.</b> It was <c>IsDayBookPickerOpen</c> while it named two
    /// pickers; a reader checking whether a new MENU column needed adding could reasonably read that name and
    /// conclude it did not apply, which is one of the two reasons this recurred.</para>
    /// </summary>
    public bool IsDayBookRowHidden => CurrentScreen != Screen.Report;

    /// <summary>
    /// True while the LIVE report is the <b>Memorandum Register</b> (census 4.17) — the single context the
    /// "Convert Memorandum" verb is offered in.
    ///
    /// <para>🔴 <b>It is <see cref="IsLiveReportPage"/>-shaped (<c>Screen.Report</c> only), NOT
    /// <see cref="IsReportContext"/>-shaped, and that is inherited rather than re-derived.</b> Converting a
    /// memorandum POSTS A REAL VOUCHER and destroys the memo, so it is a destructive verb by
    /// <see cref="IsDeleteTargetPage"/>'s own standard, and that property's remarks record exactly what
    /// <c>IsReportContext</c> costs here: with an F12 config, an Alt+F12 sort/filter or a Print Preview column
    /// stacked over the register, the chord would act on the row BEHIND the column the operator is standing in.
    /// <see cref="IsDayBookReport"/> is deliberately NOT copied — it admits the drill screens so its picker column
    /// can stay open over it, and this verb has no such column.</para>
    /// </summary>
    public bool IsMemorandumRegisterReport =>
        Reports is { Kind: ReportKind.MemorandumRegister } && CurrentScreen == Screen.Report;

    /// <summary>
    /// True on a page that Print (P/Ctrl+P) can render (RQ-9/10/11): an open report, a drilled voucher-detail
    /// (which prints the voucher / tax invoice), or a page that snapshots itself through
    /// <see cref="IMasterListExportSource"/>. Used to gate the Print shortcut.
    ///
    /// <para>🔴 <b>The third arm was added for census 6.31 / 6.38 and is deliberately the GENERAL one.</b> Those
    /// two rows — the TDS and TCS Challan Reconciliations — were filed as "output dead ends": real statutory
    /// pages an operator reads and then cannot get off the screen, because they are not report pages and so
    /// neither E (Export) nor P (Print) had anything to act on. The narrow fix would have been to name those two
    /// screens here. That was rejected: the same dead end is recorded against rows 6.11, 6.12, 6.19 and 6.42 as
    /// well, and a per-screen list is exactly how four of them came to be dead in the first place. Gating on the
    /// snapshot interface instead means a page becomes printable the moment it can describe its own grid — the
    /// same rule <see cref="IsExportablePage"/> already used for E.</para>
    ///
    /// <para>This widens Print to every master list too (Groups, Cost Centres, Godowns, Units, Currencies, …),
    /// which is the vendor's behaviour and was already true of Export.</para>
    ///
    /// <para>🔴 <b>The leading <c>!IsActionMenuColumn</c> is belt AND braces, deliberately.</b> With
    /// <see cref="IsReportContext"/> now carrying the same clause, and a menu column having no
    /// <c>Page</c> for <c>TopMasterExportSource()</c> to find, this property is already false under an action
    /// menu — today. The guard is stated anyway because BOTH of those are incidental: a future menu column
    /// built with a page view model would silently restore the hole through the third arm, and that hole is a
    /// confidentiality defect (see <see cref="IsActionMenuColumn"/>), not a cosmetic one. This is the property
    /// the bare <b>M</b>, <b>W</b> and <b>P</b> arms are gated on; it says so here rather than relying on two
    /// other files staying shaped as they are.</para>
    /// </summary>
    public bool IsPrintablePage =>
        !IsActionMenuColumn
        && (IsReportContext
            || (CurrentScreen == Screen.VoucherDetail && VoucherDetail is not null)
            // T2-159: this arm used to be supplied BY ACCIDENT through IsReportContext, which was wrongly TRUE
            // on the pure-stock drill pane. With that hole closed the pane needs its own arm, or P / Ctrl+P /
            // Alt+P would go dead on it. OpenPrintPreview prints the challan or refuses by name.
            || (CurrentScreen == Screen.InventoryVoucherDetail && InventoryVoucherDetail is not null)
            || TopMasterExportSource() is not null);

    /// <summary>
    /// True on a page either SHARE channel can actually build a document from — a drilled voucher, or a live
    /// report. It is deliberately the EXACT disjunction <see cref="OpenEmailCompose"/> and
    /// <see cref="OpenWhatsAppShare"/> test internally before they will construct a panel, restated once here
    /// so a caller can ask the question before it opens a door.
    ///
    /// <para>🔴 <b>IT IS NARROWER THAN <see cref="IsPrintablePage"/>, AND THE DIFFERENCE IS A MENU OF DEAD
    /// ROWS.</b> <c>IsPrintablePage</c> carries a third arm — <c>TopMasterExportSource()</c> — so it is TRUE on
    /// every master list (Chart of Accounts, Groups, Godowns, Units, …). Neither share channel can act on a
    /// master list: both fall through their two branches and <c>return</c>. Gating <c>OpenShareMenu</c> on
    /// printability therefore DREW THE SHARE MENU over a master list with <b>both</b> of its rows inert — E-Mail
    /// and WhatsApp each popped the column and did nothing. That fails this project's own completeness bar
    /// ("every row reachable by a user from the keyboard") in the worst way: the row is on screen, painted with
    /// its letter, and answers nothing. A menu that opens and cannot act is the same species of defect as the
    /// dead chord census 14.4 was graded ABSENT for.</para>
    ///
    /// <para><b>The leading <c>!IsActionMenuColumn</c> is kept for the reason <see cref="IsPrintablePage"/>
    /// states.</b> It is already implied — <see cref="IsReportContext"/> carries the clause and an action-menu
    /// screen id is never <see cref="Screen.VoucherDetail"/> — but the confidentiality invariant is stated
    /// where it is relied on rather than inherited from the shape of two other properties.</para>
    ///
    /// <para><b>The bare M / W arms are deliberately NOT re-gated onto this.</b> They are shipped doors; on a
    /// master list they already match, swallow the key and no-op, so moving them would change what an unclaimed
    /// letter falls through to (type-ahead on a data-driven column) — a behaviour change this slice did not
    /// measure. That dead bare key is pre-existing and is reported rather than quietly altered.
    /// 🔴 <b>AMENDED: the no-op is no longer SILENT.</b> The guard is still <c>IsPrintablePage</c> and the key is
    /// still swallowed on all 45 such screens — that half stands — but
    /// <see cref="OpenEmailCompose"/> / <see cref="OpenWhatsAppShare"/> now raise a refusal on the window-level
    /// <see cref="Notice"/> bar instead of returning with nothing said. See <c>ShareChannelUnavailableMessage</c>
    /// for the 45-screen measurement, for why <see cref="Message"/> alone paints on none of them, and for why
    /// re-gating is still refused as unmeasured.</para>
    /// </summary>
    public bool IsShareablePage =>
        !IsActionMenuColumn
        && ((CurrentScreen == Screen.VoucherDetail && VoucherDetail is not null)
            // T2-159: the drilled pure-stock voucher. Both channels then attach ITS challan or refuse BY NAME
            // (a Stock Journal has no document) — so the menu opens and every row answers.
            || (CurrentScreen == Screen.InventoryVoucherDetail && InventoryVoucherDetail is not null)
            || (IsReportContext && Reports is not null));

    /// <summary>
    /// F2 on a report — opens the Configuration panel focused on the single as-of date (RQ-1). The panel is
    /// the keyboard-first date-entry surface (there is no modal date dialog); it opens seeded from the report's
    /// current as-of with the period window off, so accepting sets the as-of.
    /// </summary>
    public void ReportSetAsOf()
    {
        if (Reports is null) return;
        OpenReportConfig();
        if (ReportConfig is { } cfg) cfg.UsePeriod = false;
    }

    /// <summary>
    /// Alt+F2 on a report — opens the Configuration panel focused on the [from,to] period window (RQ-1), with
    /// the window enabled so accepting sets an explicit period. Seeded from the report's current window (or the
    /// as-of when none is set yet).
    /// </summary>
    public void ReportSetPeriod()
    {
        if (Reports is null) return;
        OpenReportConfig();
        if (ReportConfig is { } cfg) cfg.UsePeriod = true;
    }

    /// <summary>Alt+F1 on a report — toggles detailed↔summary in place (RQ-2). A no-op on reports that do not roll up.</summary>
    public void ReportToggleDetailed() => Reports?.ToggleDetailed();

    // =============================================================== F2 — set the date, in whatever window (WI-5 4c)

    /// <summary>
    /// The open ENTRY page's working-date field, or <c>null</c> when the current screen has none. This is what
    /// makes <b>F2 — Date</b> work beyond reports: previously F2 was a stub on every non-report screen that
    /// merely printed the financial-year start to the status line, so on a voucher-entry screen — precisely the
    /// case the corpus documents ("Date — Type date of Purchase/Sale transactions by pressing F2") — it did
    /// nothing useful.
    /// </summary>
    public ISetsWorkingDate? ActiveWorkingDateTarget => CurrentScreen switch
    {
        Screen.VoucherEntry => VoucherEntry,
        Screen.InventoryVoucherEntry => InventoryVoucherEntry,
        Screen.ManufacturingJournalEntry => ManufacturingJournalEntry,
        Screen.JobWorkOrderEntry => JobWorkOrderEntry,
        Screen.MaterialMovementEntry => MaterialMovementEntry,
        Screen.PosBilling => PosBilling,
        Screen.AttendanceVoucherEntry => AttendanceVoucher,
        Screen.PayrollVoucherEntry => PayrollVoucher,
        _ => null,
    };

    /// <summary>True while the open screen owns a working date that F2 can set.</summary>
    public bool IsWorkingDateContext => ActiveWorkingDateTarget is not null;

    /// <summary>
    /// Raised when F2 asks to set the working date on an entry screen. The shell (view) responds by moving the
    /// caret into that screen's working-date box — the keyboard-first equivalent of Tally's F2 date prompt.
    /// <b>It deliberately does NOT open a calendar/DatePicker</b>: the app has zero DatePicker controls by
    /// design, and F2 must stay a keyboard action.
    /// </summary>
    public event EventHandler? WorkingDateEditRequested;

    /// <summary>
    /// <b>F2 — Date.</b> On an entry screen this puts the caret in the working-date field so the operator types
    /// the date (read by the one shared day-first parser, echoed canonically). Everywhere else it reports the
    /// current working date. Reports never reach here — their bare F2 is intercepted earlier and sets the
    /// report as-of instead (the Tally F2 / Alt+F2 split, left untouched).
    /// </summary>
    public void SetWorkingDate()
    {
        if (ActiveWorkingDateTarget is { } target)
        {
            StatusDate = target.WorkingDateText;
            WorkingDateEditRequested?.Invoke(this, EventArgs.Empty);
            Message = $"F2 — set the date (type {ApexDate.Canonical}, e.g. 01-Apr-2020).";
            return;
        }

        Message = StatusDate;
    }

    /// <summary>
    /// Keeps the status bar's "Current Date" showing the WORKING date of the open entry screen. Previously
    /// <see cref="StatusDate"/> was written once, at company open, with the financial-year start and never
    /// updated again — so it disagreed with the voucher being entered.
    /// </summary>
    public void RefreshStatusDate()
    {
        if (ActiveWorkingDateTarget is { } target) StatusDate = target.WorkingDateText;
    }

    /// <summary>True while the open report is the Reorder Status report (drives its F8 / Ctrl+F9 shortcuts).</summary>
    public bool IsReorderStatusReport => IsReportContext && Reports is { IsReorderStatus: true };

    /// <summary>F8 on the Reorder Status report — toggles the "reorder only" filter (RQ-53). A no-op otherwise.</summary>
    public void ReportToggleReorderOnly()
    {
        if (Reports is { IsReorderStatus: true } r) r.ToggleReorderOnly();
    }

    /// <summary>True while the open report is the supplier <b>Payment Advice</b> (census 8.7) — the guard the
    /// window's report-scoped F8 arm tests, exactly as <see cref="IsReorderStatusReport"/> does for its own.</summary>
    public bool IsSupplierPaymentAdviceReport => IsReportContext && Reports is { IsSupplierPaymentAdvice: true };

    /// <summary>F8 on the supplier Payment Advice — narrows it to the payments the bank statement has matched
    /// (<c>help.tallysolutions.com/payment-advice/</c>). A no-op on every other report.</summary>
    public void ReportToggleAdviceReconciledOnly()
    {
        if (Reports is { IsSupplierPaymentAdvice: true } r) r.ToggleAdviceReconciledOnly();
    }

    /// <summary>True while the open report is either half of the <b>Cheque Register</b> (census 8.5) — the guard
    /// the window's report-scoped F8 arm tests.</summary>
    public bool IsChequeRegisterReport => IsReportContext && Reports is { IsChequeRegister: true };

    /// <summary>F8 on the Cheque Register — the vendor's Cheque Status Filter
    /// (<c>help.tallysolutions.com/cheque-register/</c>). A no-op on every other report.</summary>
    public void ReportCycleChequeStatusFilter()
    {
        if (Reports is { IsChequeRegister: true } r) r.CycleChequeStatusFilter();
    }

    /// <summary>True while the open report is the Cheque Register's LEAF LIST — the guard the window's Alt+A arm
    /// tests. The summary has no leaf to alter, so Alt+A is deliberately dead there rather than acting on a row
    /// that stands for a whole cheque book.</summary>
    public bool IsChequeRegisterDetailReport =>
        IsReportContext && Reports is { Kind: ReportKind.ChequeRegisterDetail };

    /// <summary>Alt+A on the Cheque Register's leaf list — the vendor's "Alter Status"
    /// (<c>help.tallysolutions.com/cheque-register/</c>). Cycles the highlighted leaf's operator status and
    /// persists. A no-op on every other report.</summary>
    public void ReportAlterChequeStatus()
    {
        if (Company is null) return;
        if (Reports is not { Kind: ReportKind.ChequeRegisterDetail } r) return;
        if (!r.AlterHighlightedChequeStatus(out var message)) { Notice = message; return; }
        _storage.Save(Company);
        Notice = message;
    }

    /// <summary>True while the open report is either <b>Declaration Forms</b> register (census 15.6) — the
    /// guard the window's report-scoped Alt+S arm tests, so the chord is dead on every other report.</summary>
    public bool IsCstFormsReport => IsReportContext && Reports is { IsCstForms: true };

    /// <summary>
    /// Alt+S on a Declaration Forms register — the vendor's <i>"Set/Alter Form No"</i>
    /// (<c>help.tallysolutions.com/tally-prime/reports/forms-receivables-tally/</c>). Opens the editor over the
    /// highlighted transaction; a no-op on every other report.
    ///
    /// <para>🔴 <b>THIS ARM IS WHAT MAKES CENSUS ROW 15.6 REACHABLE AT ALL.</b> Nothing else in this build
    /// writes a CST declaration form: without it the four <c>vouchers.cst_form_*</c> columns would have storage,
    /// two reports that read them, and no key an operator could press to fill one in — the dead-capability shape
    /// this project has filed three times.</para>
    /// </summary>
    public void ReportBeginSetCstForm()
    {
        if (Reports is not { IsCstForms: true } r) return;
        if (!r.BeginSetCstForm(out var message)) Notice = message;
    }

    /// <summary>
    /// Applies the open Set/Alter Form No. editor and PERSISTS. The report validates and mutates; saving is this
    /// method's job, because a read-only projection must not hold a storage handle (see
    /// <c>ReportsViewModel.ApplySetCstForm</c>).
    /// </summary>
    public void ReportApplySetCstForm()
    {
        if (Company is null) return;
        if (Reports is not { IsCstForms: true } r) return;
        if (!r.ApplySetCstForm()) return;
        _storage.Save(Company);
        Notice = "Declaration form saved.";
    }

    /// <summary>True while the open report is the <b>Deposit Slip</b> (census 8.6) — the guard the window's
    /// report-scoped F5 arm tests. 🔴 It must be report-scoped: the GLOBAL F5 opens a Payment voucher, and an
    /// unscoped arm would open one on top of the slip.</summary>
    public bool IsDepositSlipReport => IsReportContext && Reports is { IsDepositSlip: true };

    /// <summary>F5 on the Deposit Slip — switches between the Cash and the Cheque slip
    /// (<c>help.tallysolutions.com/deposit-slips/</c>). A no-op on every other report.</summary>
    public void ReportToggleDepositSlipKind()
    {
        if (Reports is { IsDepositSlip: true } r) r.ToggleDepositSlipKind();
    }

    /// <summary>
    /// Ctrl+F9 on the Reorder Status report — raises a <b>Purchase Order</b> pre-filled from the selected row (the
    /// item, the company's main location, and the "Order to be Placed" quantity; RQ-53/Book p.161). Falls back to a
    /// blank Purchase Order when no drillable row is selected or the row's order quantity is zero.
    /// </summary>
    public void RaisePurchaseOrderFromReorder()
    {
        if (Company is null) return;
        if (Reports is not { IsReorderStatus: true } r) return;

        var row = r.SelectedRow;
        if (row?.DrillStockItemId is not { } itemId || row.ReorderOrderQuantity <= 0m)
        {
            OpenInventoryVoucher(VoucherBaseType.PurchaseOrder);   // no actionable row → a blank order
            return;
        }

        OpenInventoryVoucher(VoucherBaseType.PurchaseOrder);
        if (InventoryVoucherEntry is not { } entry) return;

        var item = Company.FindStockItem(itemId);
        if (item is null) return;
        var line = entry.Lines.FirstOrDefault() ?? entry.AddLine();
        line.SelectedItem = item;
        line.SelectedGodown = Company.MainLocation ?? Company.Godowns.FirstOrDefault();
        line.QuantityText = row.ReorderOrderQuantity.ToString("0.######",
            System.Globalization.CultureInfo.InvariantCulture);
    }

    // =============================================================== screen: comparative columns (Alt+C / Alt+N)

    /// <summary>
    /// Alt+C — opens the "Add Comparison Column" panel (RQ-4) as its own cascading column to the RIGHT of the open
    /// report, never a stacked overlay, mirroring <see cref="OpenReportConfig"/>. The report stays live beneath the
    /// panel so applying appends a comparison column and re-renders the report in place. A no-op unless a
    /// comparative-capable report is open; re-pressing Alt+C while the panel is open is a no-op.
    /// </summary>
    public void OpenAddComparisonColumn()
    {
        if (Reports is null || !Reports.SupportsComparative) return; // only over a comparative-capable report
        if (AddComparisonColumn is not null) return;                 // panel already open — don't stack a second
        CloseComparativePanelsExcept(null);                          // the two panels are mutually exclusive

        var panel = new AddComparisonColumnViewModel(Reports);
        AddComparisonColumn = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.AddComparisonColumn;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Add button on the Alt+C panel: append the comparison column and re-render.</summary>
    public void ApplyAddComparisonColumn() => AddComparisonColumn?.Apply();

    /// <summary>
    /// Alt+N — opens the "Auto Columns" chooser (RQ-4) as its own cascading column to the RIGHT of the open
    /// report, never a stacked overlay, mirroring <see cref="OpenAddComparisonColumn"/>. Applying generates the
    /// chosen axis (by month / by scenario) on the live report. A no-op unless a comparative-capable report is
    /// open; re-pressing Alt+N while the panel is open is a no-op.
    /// </summary>
    public void OpenAutoColumns()
    {
        if (Reports is null || !Reports.SupportsComparative) return;
        if (AutoColumns is not null) return;
        CloseComparativePanelsExcept(null);

        var panel = new AutoColumnsViewModel(Reports);
        AutoColumns = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.AutoColumns;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Generate button on the Alt+N panel: generate the chosen axis and re-render.</summary>
    public void ApplyAutoColumns() => AutoColumns?.Apply();

    /// <summary>Resets the active report back to a single column (the Clear action on either comparative panel).</summary>
    public void ClearComparative() => Reports?.ClearComparative();

    /// <summary>
    /// Pops any open Alt+C / Alt+N comparative panel column so only one panel is ever stacked beside the report.
    /// The <paramref name="keep"/> argument is reserved for future use; currently both panels are closed.
    /// </summary>
    private void CloseComparativePanelsExcept(object? keep)
    {
        // Only one comparative panel is ever open at a time (opening the other pops this one). Pop the rightmost
        // column if it hosts a comparative panel, so switching Alt+C ↔ Alt+N replaces rather than stacks.
        if (Columns.Count > 0 && Columns[^1].Page is AddComparisonColumnViewModel or AutoColumnsViewModel)
        {
            Columns.RemoveAt(Columns.Count - 1);
            AddComparisonColumn = null;
            AutoColumns = null;
        }
    }

    // =============================================================== screen: Save View / Saved Views (RQ-8)

    /// <summary>
    /// Ctrl+S — opens the "Save View" panel (RQ-8) as its own cascading column to the RIGHT of the open report,
    /// never a stacked overlay, mirroring <see cref="OpenReportConfig"/>. The report stays live beneath the panel;
    /// applying captures the report's current CONFIGURATION TUPLE and upserts it (by name) into the company's
    /// store — no figures are stored (ER-9). A no-op unless a report is open; re-pressing Ctrl+S while the panel
    /// is open is a no-op (there is already a Save-View column).
    /// </summary>
    public void OpenSaveView()
    {
        if (Reports is null || Company is null) return; // only over an open report of an open company
        if (SaveView is not null) return;               // panel already open — don't stack a second

        var panel = new SaveViewViewModel(Reports, Company, _storage);
        SaveView = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.SaveView;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Save button on the Save-View panel: save the view, then pop the panel on success so
    /// the report is the active pane again (a rejected blank name leaves the panel open with its error).</summary>
    public void ApplySaveView()
    {
        if (SaveView is null) return;
        if (SaveView.Apply()) BackFromPage();
    }

    /// <summary>
    /// Opens the "Saved Views" list (RQ-8), nested under Reports as its own cascading column to the RIGHT
    /// of the open report (keyboard-first, never a flat dump). Lists this company's saved views; the user opens
    /// (applies) or deletes one. A no-op unless a company is open; re-pressing while the panel is open is a
    /// no-op. Unlike the other report panels it does not require a report to be open — it is reachable over any
    /// report page and lists the company's views regardless.
    ///
    /// <para>🔴 <b>ITS DOOR IS NO LONGER Alt+K, AND THAT IS THE FIDELITY FIX THIS SLICE EXISTS FOR.</b> This
    /// method was bound to <c>Alt+K</c> in report context, which did two wrong things at once: it put an
    /// APEX-INVENTED chord on a key the vendor documents as the COMPANY MENU
    /// (help.tallysolutions.com/tally-prime/keyboard-shortcuts-tally/ — <c>Alt+K</c>: "To open the company menu
    /// with the list of actions related to managing your company"), and it therefore made that company menu
    /// UNREACHABLE on every one of this build's 82 report kinds. The vendor recalls a saved view through
    /// <c>Ctrl+H</c> (Change View) instead
    /// (help.tallysolutions.com/use-save-view-feature-in-tallyprime/: "press Ctrl+H (Change View), and select the
    /// view"), so that is the door now — see <see cref="OpenChangeViewMenu"/> — and
    /// <see cref="ShellChordTable"/> has handed Alt+K back to the company menu on reports.</para>
    /// </summary>
    /// <param name="forDeletion">True when the operator arrived by the Change View menu's <b>Delete Saved
    /// Views</b> row rather than its <b>Saved Views</b> row. The vendor's two rows reach one list; this only
    /// changes the status line so the panel says which verb was asked for.</param>
    public void OpenSavedViews(bool forDeletion = false)
    {
        if (Company is null) return;      // needs a company to scope the views to

        // 🔴 THE PANEL IS ALREADY OPEN — DO NOT STACK A SECOND, AND DO NOT SILENTLY DO NOTHING EITHER.
        //
        // The guard used to be a bare `return`, and it was BLIND: this method is reached through
        // `PopMenuColumn(Screen.ChangeViewMenu)` → BackFromPage → ClearSubScreens, which has nulled `SavedViews`
        // one statement earlier. `RehydratePageFromRightmostColumn` now re-binds the surviving panel column
        // before this line runs (see BindPageColumn's SavedViewsViewModel arm), which is what makes the guard
        // able to see the panel on screen at all — measured: Ctrl+H over an open Saved Views panel used to draw a
        // SECOND identical column, the first a dead ghost, with `Reports` unbound beneath both.
        //
        // And it answers the row instead of swallowing it: the vendor reaches ONE list by two rows, so arriving by
        // "Delete Saved Views" over an already-open panel arms the delete verb on the panel that is up and focuses
        // it, rather than leaving a documented menu row inert whenever the list happens to be open already.
        //
        // 🔴 ARM ONLY WHAT IT CAN ALSO SHOW, AND THAT ORDER IS THE FIX FOR A SILENT MIS-ARM.
        // `FocusRightmostPageColumn` reports FALSE when the panel is BURIED — the operator opened the panel,
        // then opened something over it (report → Ctrl+H → Saved Views → Alt+P → Current → Ctrl+H → Delete
        // Saved Views reaches exactly that). `EnterDeleteMode()` used to run FIRST and unconditionally, so on
        // that route the documented menu row did nothing the operator could SEE while quietly switching the
        // off-screen panel into delete mode — and their next Enter on it, which they would press expecting to
        // open the highlighted view, armed a DELETE of it instead. Arming a pane that is not on screen is the
        // hidden-row defect this file guards everywhere else; it has no business being reachable from a menu.
        if (SavedViews is { } open)
        {
            if (FocusRightmostPageColumn(open) && forDeletion) open.EnterDeleteMode();
            return;
        }

        var panel = new SavedViewsViewModel(Company, _storage);
        panel.OpenRequested += ApplySavedView;
        if (forDeletion) panel.EnterDeleteMode();
        SavedViews = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.SavedViews;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// Makes the RIGHTMOST column the active pane again when it is the one projecting <paramref name="page"/>,
    /// without pushing anything. Used by a panel opener that finds its own panel already up: the operator asked
    /// for that panel, so the honest answer is to put them back on it rather than to no-op or stack a duplicate.
    ///
    /// <para><b>Deliberately the rightmost only.</b> Moving <see cref="ActiveColumnIndex"/> to a column with other
    /// columns still drawn to its right would invent a cascade state this shell does not otherwise produce (the
    /// active pane is always the last one), and the alternative — trimming those columns away — would discard a
    /// panel the operator never asked to close. When the panel is buried, this reports false and the caller leaves
    /// the cascade exactly as it is.</para>
    /// </summary>
    private bool FocusRightmostPageColumn(object page)
    {
        if (Columns.Count == 0 || !ReferenceEquals(Columns[^1].Page, page)) return false;
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = BindPageColumn(Columns[^1]);
        ScreenTitle = Columns[^1].Title;
        SyncActiveColumn();
        BuildButtonBar();
        return true;
    }

    /// <summary>The Open action on the Saved-Views panel: apply the highlighted saved view (delegates to the
    /// panel, which raises the open request the shell services via <see cref="ApplySavedView"/>).</summary>
    public void OpenSelectedSavedView() => SavedViews?.Open();

    /// <summary>
    /// The Saved-Views panel's <b>Enter</b>, which means different things by the menu row the operator arrived
    /// through — and this method exists because one of those two rows previously led to a verb with NO KEYBOARD
    /// DOOR AT ALL.
    ///
    /// <para>Arriving by <c>Ctrl+H &gt; Saved Views</c>, Enter OPENS (applies) the highlighted view, exactly as
    /// before. Arriving by <c>Ctrl+H &gt; Delete Saved Views</c>, Enter arms and then confirms the delete —
    /// the vendor's own two-press flow (help.tallysolutions.com/use-save-view-feature-in-tallyprime/: choose the
    /// view and press <b>Enter</b>, then <i>"Press Enter or Y to confirm deletion"</i>). Before this, the only
    /// route to <see cref="DeleteSelectedSavedView"/> in the entire product was a mouse Click handler on the
    /// panel's button, so the <i>Delete Saved Views</i> menu row was keyboard-reachable and its verb was not.
    /// See <see cref="SavedViewsViewModel.TakeDeleteStep"/>.</para>
    /// </summary>
    public void TakeSavedViewsRow()
    {
        if (SavedViews is not { } panel) return;
        if (panel.TakeDeleteStep()) return;
        panel.Open();
    }

    /// <summary>
    /// True only while the Saved-Views panel is the active pane AND its delete is ARMED on the highlighted row —
    /// the one state in which the vendor's <c>Y</c> confirmation key means anything. The key arm that reads this is
    /// scoped by it rather than by the screen, so a bare <b>Y</b> on that panel is claimed only where it acts and
    /// falls through untouched everywhere else.
    /// </summary>
    public bool IsSavedViewDeleteArmed =>
        CurrentScreen == Screen.SavedViews
        && SavedViews is { IsDeleteMode: true, PendingDeleteName: not null };

    /// <summary>
    /// The vendor's second confirmation key for a saved-view delete: <i>"Press Enter or Y to confirm deletion"</i>
    /// (help.tallysolutions.com/use-save-view-feature-in-tallyprime/). Confirms an already-armed delete and never
    /// arms one — see <see cref="SavedViewsViewModel.ConfirmDeleteWithY"/>. Returns true when it consumed the key.
    /// </summary>
    public bool ConfirmSavedViewDeleteWithY() => SavedViews?.ConfirmDeleteWithY() ?? false;

    /// <summary>The Delete action on the Saved-Views panel: delete the highlighted saved view and refresh the list.
    /// Kept as the direct verb for the panel's mouse button; the keyboard reaches it through
    /// <see cref="TakeSavedViewsRow"/>, which carries the vendor's confirmation step.</summary>
    public void DeleteSelectedSavedView() => SavedViews?.Delete();

    // ============================= the four report menus: Ctrl+H / Alt+P / Alt+E / Alt+M (11.16, 12.1, 12.6, 13.5)
    //
    // 🔴 WHY THESE FOUR ARE ONE SLICE. The vendor's shortcut table pairs a "current object" chord with a "MENU"
    // chord six times over (help.tallysolutions.com/tally-prime/keyboard-shortcuts-tally/, Across TallyPrime).
    // This build shipped three of the current-object halves and NONE of the menu halves, so measured before this
    // slice: Alt+P inert, Alt+M inert, Alt+E silently doing Ctrl+E's job, Ctrl+E unreachable on a report, and the
    // vendor's Ctrl+L / Ctrl+H view chords consumed or unbound. The row labels and the withheld capabilities live
    // in ReportChordMenus.cs beside their vendor quotes.

    /// <summary>
    /// Pushes a MENU column (items, no page view model) and makes it the active pane — the
    /// <see cref="OpenCompanyMenu"/> shape, minus its <c>ClearSubScreens</c>.
    ///
    /// <para>🔴 <b>NOT calling <c>ClearSubScreens</c> is the whole reason this helper exists.</b> The company
    /// menu is a NAVIGATION menu: it replaces what you were doing, so nulling <see cref="Reports"/> on the way in
    /// is correct there. These four are ACTION menus over the thing you are standing on — every row acts on the
    /// live report or drilled voucher beneath — so clearing it would make every row a no-op. The report stays
    /// bound and the menu is simply a column on top of it, exactly as the Saved Views panel already is.</para>
    /// </summary>
    private void PushMenuColumn(GatewayColumn column, Screen screen)
    {
        Columns.Add(column);
        column.SelectFirstSelectable();
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = screen;
        ScreenTitle = column.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// Pops the menu column named by <paramref name="menuScreen"/> before its chosen row runs its verb.
    ///
    /// <para>🔴 <b>THIS IS LOAD-BEARING, NOT TIDYING, AND THE DEFECT IT PREVENTS IS A WRONG ATTACHMENT.</b>
    /// <see cref="OpenEmailCompose"/> and <see cref="OpenWhatsAppShare"/> both branch on
    /// <c>CurrentScreen == Screen.VoucherDetail</c> to decide whether they are sharing the drilled voucher or the
    /// report. With the menu column still on top, <c>CurrentScreen</c> is <see cref="Screen.ShareMenu"/>, that
    /// branch misses, and <see cref="IsReportContext"/> — which excludes VoucherDetail BY SCREEN ID and so goes
    /// TRUE the moment the screen id is something else — sends the operator the report underneath instead of the
    /// invoice they were looking at. <see cref="OpenExport"/> has the same shape through
    /// <c>TopMasterExportSource()</c>, which reads the TOP column: with the menu on top a master list would
    /// export as whatever report was last bound. Popping first restores both, through the same
    /// <see cref="BackFromPage"/> path an F12 config column already uses (it re-binds the surviving page column
    /// and its screen id via <c>RehydratePageFromRightmostColumn</c>).</para>
    /// </summary>
    private void PopMenuColumn(Screen menuScreen)
    {
        if (CurrentScreen == menuScreen && Columns.Count > 1)
            BackFromPage();
    }

    /// <summary>
    /// <b>Ctrl+H — Change View</b> (census row 11.16). Vendor, verbatim
    /// (help.tallysolutions.com/use-save-view-feature-in-tallyprime/): a saved view is recalled by "press Ctrl+H
    /// (Change View), and select the view", and the same menu carries "Ctrl+H (Change View) &gt; Delete Saved
    /// Views" and "Ctrl+H (Change View) &gt; Show Original View".
    ///
    /// <para>🔴 <b>IT DOES NOT DISPLACE THE SHIPPED Ctrl+H.</b> <see cref="ChangeMode"/> owns Ctrl+H on a
    /// voucher (the vendor's one mode-change key, and ruling 17 re-homed the item-invoice toggle onto it). That
    /// arm is gated <c>IsChangeModeEntry</c> — a VOUCHER predicate — and this one on
    /// <see cref="IsReportContext"/>, which requires a non-null <see cref="Reports"/>. The two cannot both hold:
    /// opening a voucher runs <c>ClearSubScreens</c>, which nulls <c>Reports</c>. The window's handler tests the
    /// voucher arm FIRST regardless, so even if that ever changed the shipped chord wins.</para>
    /// </summary>
    public void OpenChangeViewMenu()
    {
        if (!IsReportContext) return;                        // only over a live report
        if (Company is null) return;                         // saved views are scoped to a company
        if (CurrentScreen == Screen.ChangeViewMenu) return;  // re-press must not stack a second

        PushMenuColumn(
            ChangeViewMenu.BuildColumn(
                savedViews: () => { PopMenuColumn(Screen.ChangeViewMenu); OpenSavedViews(); },
                deleteSavedViews: () => { PopMenuColumn(Screen.ChangeViewMenu); OpenSavedViews(forDeletion: true); },
                showOriginalView: () => { PopMenuColumn(Screen.ChangeViewMenu); ShowOriginalReportView(); }),
            Screen.ChangeViewMenu);
    }

    /// <summary>
    /// <b>Ctrl+H &gt; Show Original View</b> — reverts the open report to its default configuration. Vendor,
    /// verbatim: "Ctrl+H (Change View) &gt; Show Original View".
    ///
    /// <para><b>It re-opens the same report kind rather than un-picking each knob</b>, which is exactly what
    /// <see cref="ApplySavedView"/> already does in reverse: that method calls <c>OpenReport(kind)</c> for a
    /// FRESH report and then applies a saved config on top. Show Original View is that first half alone — a fresh
    /// report of the same kind, at the configuration a report opens with — so "original" means the same thing in
    /// both directions and no second definition of "default" can drift away from the first.</para>
    /// </summary>
    public void ShowOriginalReportView()
    {
        if (Reports is not { } report) return;
        OpenReport(report.Kind);
    }

    /// <summary>
    /// <b>Alt+P — the print menu</b> (census rows 12.1 / 12.6). Vendor, verbatim: <c>Alt+P</c> — "To open the
    /// print menu for printing transactions or reports."
    ///
    /// <para>🔴 <b>Alt+P WAS INERT ON EVERY SCREEN IN THIS BUILD.</b> The window's bare-P arm reads
    /// <c>!e.KeyModifiers.HasFlag(KeyModifiers.Alt)</c> and the menu quick-jump at the bottom of that handler
    /// requires <c>KeyModifiers == None</c>, so nothing matched Alt+P at all — a documented vendor chord that
    /// did nothing anywhere. Nothing is displaced by taking it.</para>
    /// </summary>
    public void OpenPrintMenu()
    {
        if (!IsPrintablePage) return;                   // same gate the Ctrl+P "Current" row will meet
        if (CurrentScreen == Screen.PrintMenu) return;  // re-press must not stack a second

        PushMenuColumn(
            ReportPrintMenu.BuildColumn(
                current: () => { PopMenuColumn(Screen.PrintMenu); OpenPrintPreview(); },
                others: () => { PopMenuColumn(Screen.PrintMenu); OpenMultiAccountPrint(); }),
            Screen.PrintMenu);
    }

    /// <summary>
    /// <b>Alt+E — the export menu</b> (census row 13.5). Vendor, verbatim: <c>Alt+E</c> — "To open the export
    /// menu for exporting masters, transactions, or reports."
    ///
    /// <para>🔴 <b>THIS CHORD WAS DOING Ctrl+E's JOB.</b> The window's E arm guarded only <c>!Control</c>, so the
    /// bare E and Alt+E both opened the CURRENT-object export panel directly, while Ctrl+E — the chord the vendor
    /// gives that verb — was bound on <see cref="Screen.RestoreCompany"/> alone and was inert on every report.
    /// Both halves move to where the vendor documents them in the same edit, because moving one without the
    /// other would leave the operator with no export chord at all on some screen.</para>
    ///
    /// <para><b>The bare E is untouched.</b> It is this application's own quick key, it is advertised on the
    /// header hint as "E: Export", and it is not a vendor chord to get wrong.</para>
    /// </summary>
    public void OpenExportMenu()
    {
        if (!IsExportablePage) return;
        if (CurrentScreen == Screen.ExportMenu) return;  // re-press must not stack a second

        PushMenuColumn(
            ReportExportMenu.BuildColumn(
                current: () => { PopMenuColumn(Screen.ExportMenu); OpenExport(); },
                others: () => { PopMenuColumn(Screen.ExportMenu); OpenMultiAccountPrint(); }),
            Screen.ExportMenu);
    }

    /// <summary>
    /// <b>Alt+M — the Share menu</b> (census rows 13.7 / 14.10). Vendor, verbatim: <c>Alt+M</c> — "To open the
    /// Share menu for sharing transactions or reports through e-mail or WhatsApp."
    ///
    /// <para>🔴 <b>IT ALSO CLOSES IV-64.</b> <c>docs/invented-vs-cloned.md</c> IV-64 records that WhatsApp was
    /// put on an invented <c>W</c> chord while the vendor nests it under exactly this Alt+M beside e-mail, and
    /// names that nesting as the route to build. Both channels now hang off the vendor's chord. The W chord is
    /// deliberately NOT removed — it is a shipped door, deleting it would regress an operator who uses it, and
    /// IV-64 asks for the vendor route to exist rather than for the extra one to go.</para>
    /// </summary>
    public void OpenShareMenu()
    {
        // 🔴 IsShareablePage, NOT IsPrintablePage — CORRECTED AFTER MEASUREMENT. This line read
        // `if (!IsPrintablePage) return;` with the comment "the gate both channels already carry". That comment
        // was false in the same way the E/P/M invariant next door was false: printability includes every MASTER
        // LIST through TopMasterExportSource(), and NEITHER share channel can build a panel from one — both
        // OpenEmailCompose and OpenWhatsAppShare fall through their branches and return. So on the Chart of
        // Accounts, Alt+M drew a Share menu whose E-Mail and WhatsApp rows were BOTH inert. See IsShareablePage.
        if (!IsShareablePage) return;                   // the gate both channels really do carry
        if (CurrentScreen == Screen.ShareMenu) return;  // re-press must not stack a second

        PushMenuColumn(
            ReportShareMenu.BuildColumn(
                email: () => { PopMenuColumn(Screen.ShareMenu); OpenEmailCompose(); },
                whatsApp: () => { PopMenuColumn(Screen.ShareMenu); OpenWhatsAppShare(); }),
            Screen.ShareMenu);
    }

    // =============================================================== the navigation shell (census 14.2 / 14.9)
    //
    // Two top-level chords that are not "a report" and not "a master": Ctrl+G Switch To and Alt+K Company.
    // 🔴 CENSUS 14.4 (More Details, Ctrl+I) IS NOW DELIVERED — see OpenMoreDetails below. It had waited on the
    // open chord ruling U-6, which USER RULING 17 (2026-09-06) closed: Ctrl+I is More Details, and the
    // item-invoice toggle re-homes to Ctrl+H with no Ctrl+I alias. The long argument that used to sit beside
    // ShellChordTable.Table — including the measured reason the context-partition compromise could not work —
    // is preserved there as the record of why the row waited, with the ruling's resolution appended.
    //
    // Both chords are arbitrated by ShellChordTable, and both open through the SAME
    // overlay shape OpenSavedViews established — push a column, focus it, set the screen id — so neither of them
    // touches a Gateway column BUILDER. That last point is load-bearing rather than tidy:
    // GatewayHierarchyTests pins the Gateway root column at exactly
    // Masters / Statutory / Transactions / Reports / Data, and a "Company" SECTION on that column was built and
    // removed TWICE (W0-2b, then W2-18) against docs/invented-vs-cloned.md IV-29's finding that this menu's
    // standing fault is having grown a section per phase. An overlay is invisible to that test, which is
    // exactly why it is the right shape and not merely a convenient one.

    // NOTE: two public BuildRootColumnForWalk / BuildGroupColumnForWalk helpers stood here to feed a SECOND
    // walk of the Gateway tree inside ShellDestinations. That walk is gone — Switch To now projects the
    // shipped Go To index (see ShellDestinations) — so the helpers went with it rather than remaining as
    // public methods no caller reaches, which is the dead-capability class this project keeps filing.

    /// <summary>
    /// 🔴 <b>THE SHELL IS LIVE: a company is open AND the cascade that holds its screens is on screen.</b>
    ///
    /// <para><b>The defect this closes, measured.</b> <see cref="ShowCompanySelect"/> (bare F3, the button bar's
    /// "Company" action, and now Alt+F3) calls <see cref="LeaveCascade"/> — <c>Columns.Clear()</c> and
    /// <c>IsGatewayCascade = false</c> — but deliberately does NOT release <see cref="Company"/>: the operator is
    /// choosing another book, and the loaded one stays loaded until they pick. So <c>Company is not null</c> is
    /// TRUE on a screen where the cascade region is HIDDEN. A chord predicated on the company alone therefore
    /// fired there and pushed its column into a region nothing draws: two keystrokes (Alt+F3 then Ctrl+G, or
    /// Alt+F3 then Alt+K) produced a BLANK WINDOW THAT OWNED THE KEYBOARD, because
    /// <c>CurrentScreen</c> had moved to the panel's screen id while <see cref="IsMenuScreen"/> had gone false
    /// with it.</para>
    ///
    /// <para><b>Why exactly these two screens.</b> <see cref="LeaveCascade"/> has exactly two callers —
    /// <see cref="ShowCompanySelect"/> and <c>ShowCreateCompany</c> — so
    /// <see cref="Screen.CompanySelect"/> and <see cref="Screen.CreateCompany"/> ARE the set of states in which a
    /// company can be loaded with no cascade to put a column in. The predicate is written as the state it means,
    /// not as <c>IsGatewayCascade</c>, because a page column (a report, a master) legitimately leaves the cascade
    /// flag true and must keep its chords.</para>
    ///
    /// <para><b>One predicate, not two.</b> <see cref="CanOpenGoTo"/> had already derived exactly this test for
    /// exactly this reason (its index IS the open company's menu) and now reads this property rather than
    /// repeating it, so the shell can never come to disagree with itself about whether it is live.</para>
    /// </summary>
    public bool HasLiveCompanyShell =>
        Company is not null && CurrentScreen is not (Screen.CompanySelect or Screen.CreateCompany);

    /// <summary>
    /// 🔴 <b>The operator is standing on a screen that holds keying which tearing the shell down would SILENTLY
    /// DESTROY.</b> Read by the two verbs that tear it down — <see cref="ShutCompany"/> and
    /// <see cref="OpenCompanyMenu"/> — never as a chord predicate; see those two for why.
    ///
    /// <para><b>The class, and the precedent it is copied from.</b> This is <see cref="OpenVoucherFromTypeKey"/>'s
    /// defect exactly: a single keystroke reaching <c>ClearSubScreens</c>, which nulls <see cref="VoucherEntry"/>
    /// and every master view model unconditionally — no prompt, no <see cref="Notice"/>, no <c>Message</c>, the
    /// keying gone. That guard is written on <see cref="VoucherEntryViewModel.HasUnsavedWork"/> and NOT on
    /// <c>IsAltering</c>, for the reason recorded there; this one inherits that decision rather than re-deriving
    /// it, so a blank fresh voucher screen is not "work" and does not block anything.</para>
    ///
    /// <para><b>Why the master arm is the SCREEN and not a dirtiness flag.</b> No master view model exposes one —
    /// <c>HasUnsavedWork</c> exists on <see cref="VoucherEntryViewModel"/> alone — so screen presence is the only
    /// honest proxy available today, and it is deliberately the conservative direction: it refuses on a blank
    /// master form too. The cost of that is one extra Esc; the cost of the other direction is a destroyed master.
    /// Adding <c>HasUnsavedWork</c> to the master view models would narrow this and is REPORTED, not smuggled in
    /// here. <see cref="Screen.PosBilling"/> is knowingly NOT covered, for the same reason
    /// <see cref="OpenVoucherFromTypeKey"/> does not cover it.</para>
    /// </summary>
    public bool HasUnsavedEntryWork =>
        (CurrentScreen == Screen.VoucherEntry && VoucherEntry is { HasUnsavedWork: true })
        || IsMasterAcceptScreen;

    // ------------------------------------------------------------- 14.2 Switch To (Ctrl+G)

    /// <summary>
    /// <b>Ctrl+G — Switch To</b> (census 14.2). Vendor, verbatim
    /// (help.tallysolutions.com/tally-prime/keyboard-shortcuts-tally/): <i>"To switch to a different report,
    /// and create masters and vouchers in the flow of work."</i>
    ///
    /// <para>Opens the destination list as an overlay column. A no-op unless the shell is live
    /// (<see cref="HasLiveCompanyShell"/>) and a no-op if the list is already up — re-pressing must
    /// not stack a second, the same re-entrancy guard <see cref="OpenSavedViews"/> carries.</para>
    ///
    /// <para>🔴 <b>The guard is <see cref="HasLiveCompanyShell"/> and NOT <c>Company is not null</c>, and that
    /// difference is a measured defect rather than a tidy-up.</b> On Company Select the company is still loaded
    /// while the cascade region is hidden and empty, so the weaker test let Ctrl+G push this panel into a region
    /// nothing draws — a blank window that owned the keyboard, two keystrokes from the Gateway. See the property
    /// for the full measurement.</para>
    ///
    /// <para>🔴 <b>It CLOSES Go To rather than opening underneath it.</b> Go To is a floating overlay drawn over
    /// the whole shell, and the window's Go To arm owns only Up/Down/Enter/Escape while it is up — every other
    /// key falls through. So Ctrl+G with Go To open used to leave TWO jump lists on screen at once, with the
    /// visible one (Go To) on top and the invisible one (this panel) taking the typing, because the Switch To
    /// key arm sits below Go To's in the chain and claims printable characters. Replacing one jump list with the
    /// other is the behaviour a second jump chord should have; the alternative — declining the chord — would
    /// leave Ctrl+G a dead key with no arm anywhere below to take it.</para>
    /// </summary>
    public void OpenSwitchTo()
    {
        if (!HasLiveCompanyShell) return;
        if (SwitchTo is not null) return;

        CloseGoTo();

        var panel = new SwitchToViewModel(ShellDestinations.Build(this), d => NavigateTo(d));
        SwitchTo = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.SwitchTo;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    // =============================================================== 14.4 — More Details (Ctrl+I)

    /// <summary>
    /// True while More Details has a voucher to stand on. The panel edits the OPEN voucher, so a voucher-entry
    /// screen is the whole precondition.
    ///
    /// <para>🔴 <b>DELIBERATELY NOT NARROWED TO "has at least one row to show".</b> The tempting stricter gate
    /// is to refuse the chord when the voucher hides no optional field — on a Journal, say. It was rejected:
    /// a chord that silently does nothing on a screen where the operator pressed it is the EXACT defect that
    /// got census 14.4 graded unreachable in the first place (the old Ctrl+I arm consumed the key on ~156
    /// screens and did nothing on all of them). The panel opens and SAYS there is nothing to reveal — see
    /// <see cref="MoreDetailsViewModel.Status"/>. An honest empty answer beats a dead key.</para>
    ///
    /// <para><b>This ALSO is what refuses a re-press</b>, and it is the only thing that does. While the panel is
    /// up <see cref="CurrentScreen"/> is <see cref="Screen.MoreDetails"/>, so a second Ctrl+I is refused right
    /// here and the cascade cannot grow a column per keystroke. See <see cref="OpenMoreDetails"/> for the dead
    /// second guard that used to claim this job, and the mutation that proved it never did it.</para>
    /// </summary>
    public bool CanOpenMoreDetails =>
        (CurrentScreen == Screen.VoucherEntry && VoucherEntry is not null) || CanOpenRateHistory;

    /// <summary>
    /// Census 6.28 clause (ii) / 6.36 (wave 14, track jc) — Ctrl+I on a Nature of Payment / Nature of Goods
    /// ALTERATION screen is the vendor's <i>TDS Details (History)</i> / <i>TCS Details (History)</i>
    /// (help.tallysolutions.com/create-tds-masters/: <i>"press Ctrl+I (More Details) &gt; type or select TDS Details
    /// (History)"</i>; help.tallysolutions.com/tcs-faq-tally/: <i>"Press Ctrl+I (More Details) &gt; TCS Details
    /// (History)."</i>). The panel toggles inline on the master's own screen, so a second Ctrl+I closes it.
    /// </summary>
    public bool CanOpenRateHistory =>
        (CurrentScreen == Screen.NatureOfPaymentMaster && NatureOfPaymentMaster is { IsAltering: true })
        || (CurrentScreen == Screen.NatureOfGoodsMaster && NatureOfGoodsMaster is { IsAltering: true });

    /// <summary>
    /// Ctrl+I — pushes the More Details column over the live voucher (census 14.4). The vendor's own framing is
    /// that this reaches option-gated fields "for the current instance", so the panel writes per-instance
    /// override flags on <see cref="VoucherEntryViewModel"/> and never the screen options themselves.
    ///
    /// <para>The voucher's own column stays in <see cref="Columns"/> beneath this one, which is what makes
    /// Escape land back on the half-keyed voucher with every line intact: <c>BindPageColumn</c> re-binds the
    /// SAME <see cref="VoucherEntryViewModel"/> instance the column has held all along.</para>
    /// </summary>
    public void OpenMoreDetails()
    {
        // 🔴 ONE GATE, AND IT IS THIS ONE. A second line reading `if (MoreDetails is not null) return;` stood
        // here, commented "a re-press must not stack a second column". IT COULD NEVER FIRE, and deleting it and
        // re-running the file's own twelve tests — all twelve still green — is what proved it: OpenMoreDetails
        // sets MoreDetails and CurrentScreen = Screen.MoreDetails together, and BackFromPage's ClearSubScreens
        // nulls MoreDetails on the same pop that rebinds CurrentScreen to VoucherEntry, so the two move in
        // lockstep and `MoreDetails is not null` implies `CurrentScreen != Screen.VoucherEntry`, which
        // CanOpenMoreDetails has already refused on the line above. The re-press IS still refused — that
        // behaviour is real and is locked by PressingTheChordTwice... — but it is refused HERE, by the screen
        // test, and a dead second guard only advertised a protection the shell was not getting from it.
        // Census 6.28 (ii) / 6.36: on a statutory master's Alteration screen Ctrl+I is the dated rate history.
        if (CanOpenRateHistory)
        {
            if (CurrentScreen == Screen.NatureOfPaymentMaster) NatureOfPaymentMaster?.ToggleRateHistory();
            else NatureOfGoodsMaster?.ToggleRateHistory();
            return;
        }
        if (!CanOpenMoreDetails || VoucherEntry is not { } entry) return;

        var panel = new MoreDetailsViewModel(entry);
        MoreDetails = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.MoreDetails;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Down arrow on the More Details list.</summary>
    public void MoreDetailsMoveDown() => MoreDetails?.MoveDown();

    /// <summary>Up arrow on the More Details list.</summary>
    public void MoreDetailsMoveUp() => MoreDetails?.MoveUp();

    /// <summary>
    /// Enter / Ctrl+A on the More Details list — reveals the highlighted field group on THIS voucher, then pops
    /// the panel so the operator lands back on the voucher with the field now showing, rather than on a spent
    /// column. Mirrors <see cref="ApplyBasisOfValues"/>, the other "apply then return" panel.
    /// <para>A no-op row (nothing highlighted, i.e. an empty panel) leaves the column up; there is nothing to
    /// apply and popping would make Enter indistinguishable from Escape.</para>
    /// </summary>
    public void TakeMoreDetailsRow()
    {
        if (MoreDetails is null) return;
        if (!MoreDetails.Activate()) return;
        if (CurrentScreen == Screen.MoreDetails) Back();
    }

    /// <summary>Down arrow on the Switch To list.</summary>
    public void SwitchToMoveDown() => SwitchTo?.MoveDown();

    /// <summary>Up arrow on the Switch To list.</summary>
    public void SwitchToMoveUp() => SwitchTo?.MoveUp();

    /// <summary>A typed character on the Switch To list — appended to the PREFIX filter, never a menu hotkey.</summary>
    public void SwitchToType(char c) => SwitchTo?.TypePrefix(c);

    /// <summary>Backspace on the Switch To list — removes one character of the prefix.</summary>
    public void SwitchToBackspace() => SwitchTo?.BackspacePrefix();

    /// <summary>Enter / Ctrl+A on the Switch To list — takes the highlighted destination.</summary>
    public void TakeSwitchToDestination() => SwitchTo?.Open();

    /// <summary>
    /// Walks the cascade to <paramref name="destination"/> <b>by replaying the operator's own keystrokes</b> —
    /// highlight the Group row, drill in, repeat, then highlight the Page row and drill in.
    ///
    /// <para>🔴 <b>Replaying the menus, rather than calling the destination's opener directly, is the whole
    /// point.</b> A jump list that calls openers directly can reach a screen the menus no longer offer, and it
    /// keeps working after the route rots — which is how this project has twice shipped a capability with no
    /// door (<c>CostReports.BuildLedgerBreakup</c>, <c>MultiAccountPrintViewModel</c>). Here a destination is
    /// openable if and only if a user with a keyboard could have opened it.</para>
    ///
    /// <para><b>Switch To leaves NO return path</b>, and that is its one documented difference from Go To
    /// (vendor: Go To <i>"takes you back to where you left"</i>). <see cref="ShowGateway"/> clears the cascade
    /// before the walk, so the pre-jump page is gone rather than buried.</para>
    /// </summary>
    /// <returns>True when the walk reached the destination.</returns>
    public bool NavigateTo(ShellDestination destination)
    {
        if (destination is null || Company is null) return false;

        ShowGateway();  // no return path — see the remarks

        foreach (var groupLabel in destination.Path)
        {
            if (!HighlightAndDrill(groupLabel, MenuItemKind.Group)) return false;
        }

        return HighlightAndDrill(destination.Label, destination.OpensSubmenu ? MenuItemKind.Group : MenuItemKind.Page);
    }

    /// <summary>
    /// Puts the active menu column's highlight on the row named <paramref name="label"/> of kind
    /// <paramref name="kind"/> and drills into it, exactly as Down-arrow-then-Enter would. False when the row
    /// is not there — which is a rotted route, and the reachability test is what reports it.
    /// </summary>
    private bool HighlightAndDrill(string label, MenuItemKind kind)
    {
        if (ActiveColumn is not { IsMenu: true } column) return false;

        for (var i = 0; i < column.Items.Count; i++)
        {
            var row = column.Items[i];
            if (!row.IsSelectable || row.Kind != kind || !string.Equals(row.Label, label, StringComparison.Ordinal))
                continue;

            column.SetSelected(i);
            SyncActiveColumn();
            DrillIn();
            return true;
        }

        return false;
    }

    // ------------------------------------------------------------- 14.9 Company menu (Alt+K)

    /// <summary>
    /// <b>Alt+K — the company menu</b> (census 14.9). Vendor, verbatim
    /// (help.tallysolutions.com/tally-prime/keyboard-shortcuts-tally/): <i>"To open the company menu with the
    /// list of actions related to managing your company."</i>
    ///
    /// <para>🔴 <b>A MENU COLUMN, not a bespoke panel.</b> The vendor's Alt+K IS a menu, and this application
    /// already renders, arrow-navigates, hot-keys and Escape-pops menu columns. Building it as one means the
    /// row is reachable by keyboard the moment it exists, with no new view code that could quietly fail to
    /// render — the failure mode behind <c>MultiAccountPrintViewModel</c>. See <see cref="CompanyMenu"/> for
    /// the verbs and for what is deliberately withheld.</para>
    ///
    /// <para>🔴 <b>IT REFUSES OVER UNSAVED KEYING, and that guard is what makes <see cref="ShutCompany"/>'s own
    /// refusal real rather than decorative.</b> This method calls <c>ClearSubScreens</c> on the way in, which
    /// nulls <see cref="VoucherEntry"/> and every master view model unconditionally. Without this arm, Alt+K on a
    /// half-keyed voucher destroyed it BEFORE the Shut row was ever reached — so the guard on the Shut verb would
    /// have seen a screen that was already empty and passed. The refusal names both exits, exactly as
    /// <see cref="OpenVoucherFromTypeKey"/> does; see <see cref="HasUnsavedEntryWork"/> for the scope and for
    /// what it knowingly does not cover.</para>
    ///
    /// <para><b>Guarded on <see cref="HasLiveCompanyShell"/>, not on <c>Company is not null</c></b> — the same
    /// blank-window defect Ctrl+G had, reached by Alt+F3 then Alt+K.</para>
    /// </summary>
    public void OpenCompanyMenu()
    {
        if (!HasLiveCompanyShell || Company is not { } company) return;
        if (CurrentScreen == Screen.CompanyMenu) return;  // re-press must not stack a second

        if (HasUnsavedEntryWork)
        {
            RaiseLifecycleNotice(
                "Opening the company menu would discard what you are keying on this screen. Press Esc to abandon "
                + "it, or Ctrl+A to accept it, and then press Alt+K again.");
            return;
        }

        CloseGoTo();
        ClearSubScreens();
        var column = CompanyMenu.BuildColumn(
            company.Name,
            create: ShowCreateCompany,
            alter: ShowAlterCompany,
            select: ShowCompanySelect,
            shut: ShutCompany,
            // Census 16.2 — the vendor reaches both of these from exactly here.
            usersAndPasswords: OpenSecurityUsers,
            passwordPolicy: OpenPasswordPolicy,
            // Census 16.1 — the vendor reaches its data vault from exactly here too.
            dataVault: OpenDataVault);

        Columns.Add(column);
        column.SelectFirstSelectable();
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.CompanyMenu;
        ScreenTitle = column.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// <b>Ctrl+F3 — Shut Company</b>. Vendor, verbatim: <i>"To shut the currently loaded companies."</i>
    ///
    /// <para>🔴 <b>This is the ONE behavioural change in the navigation-shell work, and it is only correct
    /// because this slice ships a reachable caller for it.</b> <see cref="ReleaseOpenCompany"/> was
    /// deliberately kept private — its own doc-comment records that leaving it public would have left "a method
    /// no operator could reach", the exact defect class this project keeps catching. It now has two doors: the
    /// company menu's Shut row and the vendor's Ctrl+F3.</para>
    ///
    /// <para><b>The vendor's plural is not reachable here and the menu says so.</b> This application holds
    /// exactly one company open (<see cref="Company"/> is a single nullable field, and
    /// <see cref="OpenCompany"/> replaces it), so Shut is the degenerate singular.</para>
    ///
    /// <para>🔴 <b>IT REFUSES OVER UNSAVED KEYING — a review finding, and the exact work-loss class this
    /// codebase spent a campaign closing.</b> Shut runs <see cref="ReleaseOpenCompany"/> →
    /// <see cref="ShowCompanySelect"/> → <c>ClearSubScreens</c>, which nulls <see cref="VoucherEntry"/> and every
    /// master view model unconditionally. As first written, Ctrl+F3 was predicated on <c>Company is not null</c>
    /// alone — no screen guard of any kind — so ONE keystroke on a half-keyed voucher destroyed it with no
    /// prompt, no <see cref="Notice"/> and no <c>Message</c>. See <see cref="HasUnsavedEntryWork"/> for the scope,
    /// and <see cref="OpenVoucherFromTypeKey"/> for the precedent this copies verbatim, including why the answer
    /// is a REFUSAL that names both exits and not a Y/N discard prompt (that channel,
    /// <see cref="IsAcceptPromptOpen"/>, is scoped to master screens and cannot be answered on a voucher).</para>
    ///
    /// <para>🔴 <b>WHY THE GUARD IS HERE AND NOT IN THE CHORD'S <c>CanFire</c>.</b> A false <c>CanFire</c> means
    /// the table does not CLAIM the keystroke, and an unclaimed Ctrl+F3 falls through to <c>case Key.F3:</c> in
    /// the window's trailing switch — an arm with no modifier guard, which fires the button bar's Company action,
    /// which is <see cref="ShowCompanySelect"/>, which calls the very <c>ClearSubScreens</c> this guard exists to
    /// prevent. Declining the chord would therefore have DESTROYED THE SAME VOUCHER by a longer route. The chord
    /// stays claimed and the verb refuses; the keystroke is consumed and the operator gets a sentence.</para>
    /// </summary>
    public void ShutCompany()
    {
        if (Company is null) return;

        if (HasUnsavedEntryWork)
        {
            RaiseLifecycleNotice(
                "Shutting the company would discard what you are keying on this screen. Press Esc to abandon it, "
                + "or Ctrl+A to accept it, and then shut the company again.");
            return;
        }

        ReleaseOpenCompany();
        Message = "Company shut. Select or create a company to continue.";
    }

    /// <summary>
    /// Applies a saved view (RQ-8): resolves its stable kind token to a Desktop <see cref="ReportKind"/>, opens a
    /// FRESH report of that kind as a page column, then re-applies the config so the projection recomputes — the
    /// on-screen figures are identical to configuring the same options by hand (ER-9; figures are never loaded).
    /// An unknown token (a view saved by a newer build) is ignored. Opening the report replaces the Saved-Views
    /// panel column (it is a page-open), so the report becomes the active pane with the applied view.
    /// </summary>
    public void ApplySavedView(SavedReportView view)
    {
        if (view is null || Company is null) return;
        if (ReportsViewModel.KindFor(view.ReportKind) is not { } kind) return; // token this build cannot map

        // 🔴🔴 A SAVED VIEW IS A SECOND DOOR TO EVERY REPORT KIND. A saved view stores a kind TOKEN, and this
        // method opened that kind directly — so Alt+K on a company whose Payroll Statutory had been switched off
        // still rendered every employee's wage base and accrued gratuity liability, and the register's own Ctrl+A
        // still posted a real Journal voucher into the books. MEASURED on the realised window, twice:
        // "opened=True, rows=2, vouchers 0 -> 1" through this door, while OpenGratuityProvisionReport refused
        // correctly in the same fixture seconds earlier. A gate a second door walks around is not a gate.
        //
        // 🔴 AND THE FIRST ATTEMPT AT THIS GUARD DID NOT CLOSE THE CLASS, WHICH IS WHY THE PREDICATE IS SHAPED
        // THE WAY IT IS NOW. That attempt enumerated the kinds whose OPENERS already carried a guard — FIFTEEN
        // of ninety-three, counted from its own arms, not the eighteen the review's prose said — and permitted
        // everything else, and a comment here claimed the door was shut on every
        // company-feature gate in the product. It was not: the product gates most report kinds on the MENU ROW,
        // not on an opener, so a review then measured a saved view opening the PAY SHEET (every employee's gross,
        // deductions and net pay) on a company with F11 Payroll switched OFF, screen=Report kind=PaySheet
        // payrollEnabled=False Message empty. ReportKindIsPermitted now DENIES a kind that carries no explicit
        // gate decision, and the decision table is total over ReportKind with a test that fails when a new kind
        // is added without one — see MainWindowViewModel.ReportFeatureGates.cs.
        if (!ReportKindIsPermitted(kind))
        {
            Message = "That saved view is for a report this company has switched off. "
                    + "Enable it under F11 (Features) to open it again.";
            return;
        }

        OpenReport(kind);
        Reports?.ApplySavedView(view);
    }

    // ReportKindIsPermitted and the total ReportKind → ReportFeatureGate decision table now live in
    // MainWindowViewModel.ReportFeatureGates.cs, alongside the named menu-gate properties the menu builders
    // branch on. They were moved out of this file BECAUSE the predicate that used to sit here permitted every
    // kind it did not name, and reading it here made that look like a complete gate.

    // =============================================================== screen: Print Preview (RQ-9 / DP-8)

    /// <summary>
    /// P / Ctrl+P — opens the "Print Preview" of the CURRENT report (RQ-9) as its own cascading column to the
    /// RIGHT of the open report, never a stacked overlay, mirroring <see cref="OpenReportConfig"/>. The report
    /// stays live beneath the preview; the report's on-screen rows/config are projected into a de-branded PDF
    /// (via <c>Apex.Ledger.Io</c>) and shown paginated. A no-op unless a report is open; re-pressing while the
    /// preview is open is a no-op (there is already a preview column). All IO stays in the Io project (ER-12).
    /// </summary>
    public void OpenPrintPreview()
    {
        if (PrintPreview is not null) return;     // preview already open — don't stack a second one

        // On a drilled voucher (RQ-7 detail) Print renders THAT voucher — a GST tax invoice for a Sales
        // item-invoice (RQ-11), else the plain Dr/Cr voucher (RQ-10). Otherwise it prints the open report (RQ-9).
        PrintPreviewViewModel preview;
        if (CurrentScreen == Screen.VoucherDetail && VoucherDetail is { } vd)
        {
            // Census 8.4: once a bank HAS cheque dimensions, a cheque this product cannot ink must SAY so —
            // falling through would print the Dr/Cr voucher onto the cheque leaf loaded in the printer. A bank
            // with NO dimensions raises nothing at all: that is an unconfigured feature, not a failure, and its
            // payments print the ordinary voucher (see VoucherDetailViewModel.ChequePrintRefusal for why that
            // distinction is load-bearing rather than pedantic).
            if (vd.ChequePrintRefusal is { } refusal)
            {
                RaiseLifecycleNotice(refusal);
                return;
            }
            preview = vd.BuildPrintPreview();
        }
        // 🔴 CENSUS 12.7 — the DELIVERY CHALLAN, and the wrong document that stood where it should have been.
        //
        // This arm did not exist. Screen.InventoryVoucherDetail is a drill column raised FROM a register (the
        // Day Book, the Delivery Note Register), so `Reports` is still live underneath it — and with no arm of
        // its own, Ctrl+P on a drilled stock voucher fell through to the `Reports is not null` arm below and
        // printed THE WHOLE REGISTER: every other party's goods movements, on a sheet the operator raised from
        // one voucher and would hand to one consignee. That is the same class as the Day Book that once shared
        // itself to a third party instead of exporting one invoice. Measured on emitted bytes, then fixed here.
        //
        // The arm is deliberately narrow (DeliveryChallanPrintProjector.PrintsAChallan): a Delivery Note is
        // "an inventory document/challan sent with the goods to be delivered to the customer"
        // (help.tallysolutions.com/tally-prime/sales-process/faq-sales/), and no TallyPrime page we opened gives
        // any other pure-stock kind a printed document. So every other kind now gets a NOTICE saying it has
        // none — which is what InventoryVoucherDetailViewModel's own note always asked for — instead of
        // somebody else's data.
        else if (CurrentScreen == Screen.InventoryVoucherDetail && InventoryVoucherDetail is { } ivd)
        {
            if (ivd.BuildPrintPreview() is not { } challan)
            {
                RaiseLifecycleNotice(ivd.ChallanProjection.Refusal ?? DeliveryChallanPrintProjector.NotAChallan);
                return;
            }
            preview = challan;
        }
        // A Payslip prints the dedicated de-branded PayslipPdf (RQ-16) — the same PDF pipeline as the tax invoice /
        // TDS certificates — rather than the generic report grid; a payslip with no employee/structure is a no-op.
        else if (Reports is { IsPayslipReport: true, CurrentPayslip: { } slip })
            preview = new PrintPreviewViewModel(slip, Reports.Title);
        else if (Reports is { IsPayslipReport: true })
            return;                               // payslip with no employee/structure — nothing to print
        // The supplier Payment Advice prints the LETTERS (help.tallysolutions.com/payment-advice/), not the grid
        // that lists them: the document the supplier receives is a letter, and printing the list instead would
        // hand the operator a report they cannot post.
        else if (Reports is { IsSupplierPaymentAdvice: true } advice)
            preview = new PrintPreviewViewModel(
                advice.CurrentSupplierAdvices, Company?.Name ?? string.Empty, Company?.Address, advice.Title);
        else if (Reports is not null)
            preview = new PrintPreviewViewModel(Reports);
        // Census 6.31 / 6.38 — a page that can snapshot its own grid prints that snapshot, laid out by the SAME
        // ExportViewModel.TabularToPrint the Export → PDF path uses, so Print and Export yield one document and
        // cannot drift. Tested LAST so a live report always wins: a master column can sit on top of a stale
        // Reports, and BuildExportPanel resolves that collision the other way round (master first) because E
        // acts on the top column while P has always meant "print the report I am looking at".
        else if (TopMasterExportSource() is { } printable)
        {
            var snapshot = MasterListTabularProjector.ProjectSource(printable);
            preview = new PrintPreviewViewModel(ExportViewModel.TabularToPrint(snapshot), snapshot.Title);
        }
        else
            return;                               // nothing to print

        PrintPreview = preview;
        Columns.Add(new GatewayColumn(preview.Title, preview));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.PrintPreview;
        ScreenTitle = preview.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// Ctrl+A / the Save button on the Print-Preview panel: writes the rendered PDF bytes to <paramref name="path"/>
    /// (chosen by the Avalonia layer, or a temp path). The renderer never touches disk — this is the only place
    /// the bytes are written. A no-op when no preview is open. Returns whether the file was written.
    /// </summary>
    public bool SavePrintPreview(string path) => PrintPreview?.SavePdf(path) ?? false;

    /// <summary>
    /// F12 on an open voucher/invoice print-preview (RQ-12) — opens the print Configuration panel (title override,
    /// narration on/off, copy marking) as its own cascading column to the RIGHT of the preview, never a stacked
    /// overlay, mirroring <see cref="OpenReportConfig"/>. The preview stays live beneath; applying re-renders it in
    /// place. A no-op unless a config-capable preview (voucher/invoice) is open; re-pressing while the panel is
    /// open is a no-op (there is already a config column).
    /// </summary>
    public void OpenPrintConfig()
    {
        // W2-31 (census 12.4): the panel now opens over ANY preview, not just a voucher/invoice. The F8 format,
        // F9 paper, F5 copies and F10 range/starting-number knobs apply to every document kind — and a report is
        // the surface most prints come from, so gating the whole panel on the RQ-12 document knobs left the F8/F9/
        // F5/F10 half unreachable from the screen that needs it most. The document knobs themselves are still
        // voucher/invoice-only; the panel hides them via PrintConfigViewModel.SupportsDocumentKnobs.
        if (PrintPreview is not { } preview) return;              // nothing being previewed
        if (PrintConfigPanel is not null) return;                 // panel already open — don't stack

        var panel = new PrintConfigViewModel(preview);
        PrintConfigPanel = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.PrintConfig;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Apply button on the print-config panel: push the knobs and re-render the preview.</summary>
    public void ApplyPrintConfig() => PrintConfigPanel?.Apply();

    /// <summary>
    /// <b>Ctrl+P on an open Print Preview (census row 12.5) — the Printer panel.</b> Opens the physical-printer
    /// column to the RIGHT of the preview: the machine's print queues, a copy count, a plain statement of what
    /// this platform will do with the bytes, and Ctrl+A to spool. The preview stays live beneath it, so Esc pops
    /// back to the document the operator is about to print.
    ///
    /// <para><b>Why Ctrl+P and not P.</b> The vendor's own print chord is Ctrl+P
    /// (help.tallysolutions.com, "How to Print Invoices/Reports in TallyPrime"). In this app the bare P already
    /// opens the <i>preview</i> from a report and Ctrl+P was falling into that same handler, where it did
    /// nothing at all because a preview was already open. So P keeps its meaning everywhere it has one, and
    /// Ctrl+P — only once a preview is open — means print. No existing binding changes.</para>
    ///
    /// <para>A no-op unless a preview is open; re-pressing while the panel is open is a no-op (there is already
    /// a printer column). Enumeration happens once, in the panel's constructor.</para>
    /// </summary>
    public void OpenPrinter()
    {
        if (PrintPreview is not { } preview) return;              // nothing being previewed
        if (PrinterPanel is not null) return;                     // panel already open — don't stack

        var panel = new PrinterSelectionViewModel(preview, PrinterDevices, PrintJobSubmitter);
        PrinterPanel = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.Printer;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    // =============================================================== screen: Multi-Account Printing (W2-32)

    /// <summary>
    /// Opens the <b>Multi-Account Printing</b> panel (W2-32 / census 12.6) as a page column under
    /// Reports → Statements of Accounts: every account in the company, each selectable with Space, plus the
    /// document kind the job produces (Ledger Account / Reminder Letter / Confirmation of Accounts).
    ///
    /// <para>🔴 <b>This method is what row 12.6 was missing.</b> <c>MultiAccountPrintViewModel</c> and
    /// <c>MultiAccountPrintProjector</c> shipped complete and correct with <b>zero references</b> — no shell
    /// member, no menu route, no template — and were rightly refused as unreachable (<c>T2-40</c>). A projection
    /// with no opener is not a feature.</para>
    ///
    /// <para><b>No clock (ER-12).</b> The period is the company's own books-begin date through
    /// <see cref="AccountBooksAsOf"/> — the same bound every Account Book uses — so the panel is deterministic
    /// in tests and matches what the on-screen ledger reports cover.</para>
    /// </summary>
    public void OpenMultiAccountPrint()
    {
        if (Company is null) { ShowCompanySelect(); return; }

        var vm = new MultiAccountPrintViewModel(Company, Company.BooksBeginFrom, AccountBooksAsOf());
        OpenPageColumn(new GatewayColumn(vm.Title, vm), Screen.MultiAccountPrint, vm.Title,
            () => MultiAccountPrint = vm);
    }

    /// <summary>
    /// Ctrl+A / the Print button on the Multi-Account Printing panel: projects the selected accounts into a
    /// document SET and opens the ordinary <see cref="PrintPreviewViewModel"/> over the whole job, so the F12
    /// config, the page range and the Ctrl+A Save-PDF arm all work on it exactly as they do on one report.
    ///
    /// <para>An empty selection opens NOTHING: the panel's own <c>BuildJob</c> returns an empty list and sets its
    /// status line to say so. Previewing a blank sheet would present a mistake as output.</para>
    ///
    /// <para>🔴 <b>The existing preview is REPLACED, and this method has to do that itself.</b> It cannot go
    /// through <see cref="OpenPageColumn"/> — that trims back to the last MENU column, which would take the
    /// PANEL away with the old preview, and the operator's selection has to survive so a second Print reprints
    /// it. So the preview is appended beside the panel, exactly as <see cref="OpenPrintPreview"/> appends beside
    /// a report; and because the one-page-column invariant is therefore not applied for us, it is applied HERE:
    /// everything to the right of the panel column — a preview from a previous Print, and any F12 config column
    /// stacked over it — is trimmed before the new preview goes on.</para>
    ///
    /// <para><b>This paragraph used to claim the replacement happened and it did not.</b> The method did a bare
    /// <c>Columns.Add</c> with no trim, and <see cref="OpenPrintPreview"/>'s own <c>if (PrintPreview is not null)
    /// return;</c> guard was not copied either, so pressing the panel's Print button three times left THREE Print
    /// Preview columns, each needing its own Escape. (The Ctrl+A key path did not reproduce it — its arm matches
    /// <see cref="Screen.PrintPreview"/> first and saves the PDF — so the button and the accelerator did
    /// different things under the same caption, which is why a viewmodel-only test would not have found it.)</para>
    /// </summary>
    public void PrintMultiAccountJob()
    {
        if (MultiAccountPrint is not { } panel) return;

        var documents = panel.BuildJob();
        if (documents.Count == 0) return;              // panel.Status already says why

        // Replace, never stack — see the remarks above. Guarded on the index rather than on `PrintPreview` being
        // non-null, because the column is the thing that stacks: the shell member is only its shadow.
        var panelIndex = IndexOfColumnHosting(panel);
        if (panelIndex >= 0) TrimColumnsAfter(panelIndex);
        PrintConfigPanel = null;                       // an F12 config column over the old preview went with it

        var preview = new PrintPreviewViewModel(documents, panel.JobTitle);
        PrintPreview = preview;
        Columns.Add(new GatewayColumn(preview.Title, preview));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.PrintPreview;
        ScreenTitle = preview.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    // =============================================================== screen: Multi-Voucher Printing (12.6)

    /// <summary>
    /// Opens the <b>Multi-Voucher Printing</b> panel (census 12.6, the multi-VOUCHER half) as a page column
    /// under Reports → Statements of Accounts: a voucher type, a party and a period, and every voucher in that
    /// RANGE printed as one collated job.
    ///
    /// <para>🔴 <b>This method is the other half of what row 12.6 was missing.</b> The multi-ACCOUNT panel
    /// closed the account half in PR #56 and its own remarks have said ever since that nothing iterates
    /// VOUCHERS into one job. This is that route. Vendor grounding is quoted on
    /// <see cref="MultiVoucherPrintViewModel"/>.</para>
    ///
    /// <para><b>No clock (ER-12).</b> The opening period is the company's own books-begin date through
    /// <see cref="AccountBooksAsOf"/> — the same bound every Account Book uses — so the panel is deterministic
    /// in tests and opens on the range the on-screen registers already cover. The operator may type any other
    /// period over it.</para>
    /// </summary>
    public void OpenMultiVoucherPrint()
    {
        if (Company is null) { ShowCompanySelect(); return; }

        var vm = new MultiVoucherPrintViewModel(Company, Company.BooksBeginFrom, AccountBooksAsOf());
        OpenPageColumn(new GatewayColumn(vm.Title, vm), Screen.MultiVoucherPrint, vm.Title,
            () => MultiVoucherPrint = vm);
    }

    /// <summary>
    /// Ctrl+A / the Print button on the Multi-Voucher Printing panel: projects the chosen RANGE of vouchers
    /// into a job — each voucher in its own single-print model — and opens the ordinary
    /// <see cref="PrintPreviewViewModel"/> over the whole job, so the F12 document knobs apply to every voucher
    /// as they apply to one, and the F10 page range and the Ctrl+A Save-PDF arm work on the job.
    ///
    /// <para>An empty range opens NOTHING — the panel's own <c>BuildJob</c> returns an empty list and its
    /// status line already says why. Previewing a blank sheet would present a mistake as output.</para>
    ///
    /// <para>🔴 <b>Replace, never stack</b> — the same rule, and for the same measured reason, as
    /// <see cref="PrintMultiAccountJob"/>: that method shipped with a bare <c>Columns.Add</c> and three presses
    /// of its Print button left three preview columns, each needing its own Escape. The trim is on the column
    /// index rather than on <c>PrintPreview</c> being non-null, because the column is the thing that stacks and
    /// the shell member is only its shadow.</para>
    /// </summary>
    public void PrintMultiVoucherJob()
    {
        if (MultiVoucherPrint is not { } panel) return;

        var documents = panel.BuildJob();
        if (documents.Count == 0) return;              // panel.Status already says why

        var panelIndex = IndexOfColumnHosting(panel);
        if (panelIndex >= 0) TrimColumnsAfter(panelIndex);
        PrintConfigPanel = null;                       // an F12 config column over the old preview went with it

        var preview = new PrintPreviewViewModel(documents, MultiVoucherPrintProjector.JobTitle);
        PrintPreview = preview;
        Columns.Add(new GatewayColumn(preview.Title, preview));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.PrintPreview;
        ScreenTitle = preview.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// <b>Ctrl+E / the Export button on the Multi-Account Printing panel</b> - census row 12.7's EXPORT ARM.
    /// Projects the selected accounts into one document PER ACCOUNT and opens
    /// <see cref="MultiAccountExportViewModel"/> beside the panel, so the operator picks the folder and Ctrl+A
    /// writes one PDF per party.
    ///
    /// <para><b>GROUNDED, BY CONTENT (R7).</b> help.tallysolutions.com/printing-multi-account-reports, under
    /// <i>Configure multi-account reports</i>: <i>"For Export: <b>Alt+E</b> (Export) &gt; <b>Others</b> &gt;
    /// select a report from the List of Reports."</i> That sentence is the whole fidelity claim; the file-shape
    /// and PDF-only decisions below it are OURS and are recorded in docs/invented-vs-cloned.md (IV-162, IV-163).</para>
    ///
    /// <para>🔴 <b>THE COLUMN HANDLING IS COPIED FROM <see cref="PrintMultiAccountJob"/> DELIBERATELY, INCLUDING
    /// THE TRIM.</b> That method's own remarks record the defect it had to fix: a bare <c>Columns.Add</c> with no
    /// trim left THREE preview columns after three presses. The same bug is available here for the same reason -
    /// the operator's selection has to survive so a second Export re-exports it, so this cannot go through
    /// <see cref="OpenPageColumn"/>, so the one-page-column invariant is not applied for us and must be applied
    /// HERE. Everything right of the panel column goes first.</para>
    ///
    /// <para>An empty selection opens NOTHING: <c>BuildExportJob</c> sets the panel's status line to say whether
    /// the operator has not chosen or there was nothing to choose. An export panel over an empty job would offer
    /// an Apply that writes no files and says nothing.</para>
    /// </summary>
    public void ExportMultiAccountJob()
    {
        if (MultiAccountPrint is not { } panel) return;

        var documents = panel.BuildExportJob();
        if (documents.Count == 0) return;              // panel.Status already says why

        var panelIndex = IndexOfColumnHosting(panel);
        if (panelIndex >= 0) TrimColumnsAfter(panelIndex);
        PrintConfigPanel = null;                       // an F12 config column over an old preview went with it
        PrintPreview = null;                           // ... and so did the preview it was stacked on

        // The documents are projected ONCE, here, and the panel is handed a closure over that fixed list rather
        // than a re-projection: between opening this column and pressing Ctrl+A the operator can walk back to the
        // selection list and change it, and an Apply that silently exported a DIFFERENT set from the one the file
        // list previewed is the class of surprise this project keeps finding in print paths.
        var export = new MultiAccountExportViewModel(
            panel.JobTitle, () => documents, ExportDefaultFolder(), System.DateTime.Now, writeBytes: null);

        MultiAccountExportPanel = export;
        Columns.Add(new GatewayColumn(export.Title, export));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.MultiAccountExport;
        ScreenTitle = export.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Export button on the multi-account export panel: write the files. Returns success.</summary>
    public bool ApplyMultiAccountExport() => MultiAccountExportPanel?.Apply() ?? false;

    /// <summary>
    /// Ctrl+A / the Print button on the printer panel: build the job from the previewed bytes and hand it to the
    /// spooler. Returns the task so a test can await the outcome deterministically; the shell fires and forgets,
    /// because the panel reports the result on its own status line.
    /// </summary>
    public Task PrintCurrentJobAsync() => PrinterPanel?.PrintAsync() ?? Task.CompletedTask;

    // =============================================================== screen: export

    /// <summary>
    /// True on a screen the E / Alt+E Export action can act on: a live report OR a master-list screen
    /// (Chart of Accounts, the ledger-creation list, the stock-item-creation list; RQ-14/16, slice 13). Master
    /// lists project through <see cref="MasterListTabularProjector"/>; reports through
    /// <see cref="ReportTabularProjector"/>.
    ///
    /// <para>🔴 <b><c>!IsActionMenuColumn</c> for the same reason <see cref="IsPrintablePage"/> carries it.</b>
    /// This is the predicate the bare <b>E</b> arm is gated on, and the Export menu's own first row is painted
    /// with <b>E</b>. Without the clause that letter would be swallowed by the bare arm and run
    /// <c>OpenExport()</c> with the menu column still on top — where <c>TopMasterExportSource()</c> reads the
    /// MENU as the top column and a master list would export as whatever report was last bound. See
    /// <see cref="IsActionMenuColumn"/>.</para>
    /// </summary>
    public bool IsExportablePage =>
        !IsActionMenuColumn
        && (IsReportContext
            // T2-159: the drilled pure-stock voucher exports ITSELF (BuildExportPanel's first arm), never the
            // register still bound beneath it.
            || (CurrentScreen == Screen.InventoryVoucherDetail && InventoryVoucherDetail is not null)
            || TopMasterExportSource() is not null);

    /// <summary>
    /// The master-list export source on top of the cascade, if any: the currently-displayed master-list page
    /// column whose VM implements <see cref="IMasterListExportSource"/> (Chart of Accounts, Ledgers, Stock
    /// Items, Groups, Cost Centres / Categories, Godowns, Units, Currencies, Scenarios, Budgets, Stock Groups /
    /// Categories, …). Generalises slice-13 export from the original three bespoke screens to EVERY master list
    /// (audit Fix 1). Returns <c>null</c> when the top column is not a master list.
    /// </summary>
    private IMasterListExportSource? TopMasterExportSource()
        => Columns.Count > 0 ? Columns[^1].Page as IMasterListExportSource : null;

    /// <summary>
    /// E / Alt+E (RQ-14/16) — opens the "Export" panel for the CURRENT report OR master list as its own
    /// cascading column to the RIGHT of the open page, never a stacked overlay, mirroring
    /// <see cref="OpenReportConfig"/>. The page stays live beneath; applying projects it into a
    /// <see cref="Apex.Ledger.Io.TabularExport"/> (money as exact Number cells) and writes the chosen
    /// CSV/XLSX/PDF via <c>Apex.Ledger.Io</c>. A no-op unless an exportable page is open; re-pressing while the
    /// panel is open is a no-op (there is already an export column). All IO stays in the Io project (ER-12).
    /// </summary>
    public void OpenExport()
    {
        if (ExportPanel is not null) return;   // panel already open — don't stack a second one

        var panel = BuildExportPanel();
        if (panel is null) return;             // nothing exportable on screen

        ExportPanel = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.Export;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// Builds the export panel for whatever exportable page is on top: a report (rich CSV/XLSX/PDF via the
    /// report projectors) or a master list (Chart of Accounts / ledgers / stock items via
    /// <see cref="MasterListTabularProjector"/>, with a generic tabular PDF). Returns <c>null</c> when nothing
    /// on screen is exportable. The master-list branch is checked before the report branch so a master column
    /// on top of a stale <see cref="Reports"/> still exports the master list.
    /// </summary>
    private ExportViewModel? BuildExportPanel()
    {
        // 🔴 T2-159 — the drilled pure-stock voucher exports ITSELF. Without this arm the report branch at the
        // bottom answered (IsReportContext was TRUE on this pane) and the operator who pressed Ctrl+E on one
        // Delivery Note wrote the whole Day Book — every other consignee's goods — to disk.
        if (CurrentScreen == Screen.InventoryVoucherDetail && InventoryVoucherDetail is { } ivd)
            return ivd.BuildExportPanel(ExportDefaultFolder(), System.DateTime.Now);

        // Chart of Accounts keeps its bespoke tree projector (indented names + a group's nature).
        if (CurrentScreen == Screen.ChartOfAccounts && ChartOfAccounts is { } coa)
            return new ExportViewModel(coa.Title,
                () => MasterListTabularProjector.ProjectChartOfAccounts(coa),
                projectPrint: null, ExportDefaultFolder(), System.DateTime.Now, writeBytes: null);

        // Ledgers keeps its bespoke projector (it also splits the Dr/Cr side into its own column).
        if (CurrentScreen == Screen.LedgerMaster && LedgerMaster is { } lm)
            return new ExportViewModel("Ledgers",
                () => MasterListTabularProjector.ProjectLedgers(lm),
                projectPrint: null, ExportDefaultFolder(), System.DateTime.Now, writeBytes: null);

        // Stock Items keeps its bespoke projector (exact Opening-Value column).
        if (CurrentScreen == Screen.StockItemMaster && StockItemMaster is { } sim)
            return new ExportViewModel("Stock Items",
                () => MasterListTabularProjector.ProjectStockItems(sim),
                projectPrint: null, ExportDefaultFolder(), System.DateTime.Now, writeBytes: null);

        // EVERY other master-list screen (Groups, Cost Centres/Categories, Godowns, Units, Currencies,
        // Scenarios, Budgets, Stock Groups/Categories, …) exports uniformly through the GENERIC source path
        // (audit Fix 1): its VM implements IMasterListExportSource, so a snapshot of the on-screen grid becomes
        // a TabularExport with numeric columns as summable Number cells.
        if (TopMasterExportSource() is { } source)
        {
            var snapshotTitle = source.ToMasterListSnapshot().Title;
            return new ExportViewModel(snapshotTitle,
                () => MasterListTabularProjector.ProjectSource(source),
                projectPrint: null, ExportDefaultFolder(), System.DateTime.Now, writeBytes: null);
        }

        if (IsReportContext && Reports is { } report)
            return new ExportViewModel(report);

        return null;
    }

    /// <summary>The default export folder (the user's Documents), matching the report export ctor.</summary>
    private static string ExportDefaultFolder()
    {
        // W2-03 bonus fix: ONE seam, so the empty-string failure mode cannot be re-introduced per screen.
        // Environment.GetFolderPath returns "" when the platform has no such folder (a Linux CI container
        // with no HOME), and an empty folder makes Path.Combine collapse to a bare file name - the file
        // lands in the process working directory, unfindable. See Services.ExportFolderDefault.
        return Apex.Desktop.Services.ExportFolderDefault.Resolve();
    }

    /// <summary>Ctrl+A / the Export button on the export panel: project + write the chosen file. Returns success.</summary>
    public bool ApplyExport() => ExportPanel?.Apply() ?? false;

    // =============================================================== screen: e-mail compose (RQ-25/26)

    /// <summary>
    /// 🔴 <b>The sentence a share channel says instead of doing nothing at all.</b> Both channels can build a
    /// panel from exactly two things — a drilled voucher and a live report — and returned SILENTLY from anything
    /// else. The keys that reach them are gated on <see cref="IsPrintablePage"/>, which carries a third arm
    /// (<c>TopMasterExportSource()</c>), so on every screen in that gap the handler matched, set
    /// <c>e.Handled = true</c>, called one of these two methods and returned: <b>no panel, no refusal, no status
    /// line.</b> An operator pressing <b>M</b> on the DRC-03 panel or the ITC Gate got nothing and could not
    /// learn why.
    ///
    /// <para><b>THE SURFACE, MEASURED RATHER THAN ESTIMATED.</b> The gap is exactly the set of screens on which
    /// <c>IsPrintablePage</c> is true and <see cref="IsShareablePage"/> is false — i.e. pages that are printable
    /// only through the third arm. That arm tests the top cascade column's page for
    /// <see cref="IMasterListExportSource"/>, and <b>45</b> view models in this assembly implement it (counted by
    /// grep over <c>src/Apex.Desktop/ViewModels/</c> for <c>MasterListSnapshot ToMasterListSnapshot</c>, excluding
    /// the interface's own declaration). None of them is a <c>Screen.Report</c>, so <c>IsReportContext</c> is
    /// false on all 45 and every one of them could reach the silent no-op. The ten screens this wave's cluster
    /// fix added are members of that 45, not a new class: the hole is pre-existing and was WIDENED, not created.
    /// </para>
    ///
    /// <para>🔴 <b>WHY THE FIX IS HERE AND NOT ON THE KEY'S GUARD — AND WHAT IS DELIBERATELY NOT DONE.</b> The
    /// obvious repair is to re-gate the bare <b>M</b> / <b>W</b> arms onto <see cref="IsShareablePage"/>. That is
    /// REFUSED, for the reason <see cref="IsShareablePage"/> already records: those are shipped doors, and moving
    /// the guard changes what an unclaimed letter falls through to — type-ahead on a data-driven column — on all
    /// 45 screens. The letter <c>M</c> is a plausible first character of a ledger, a stock item, a godown and an
    /// employee, so that is a live behaviour change across 45 grids, and NOTHING in this project has measured it.
    /// Half-fixing a key route is worse than leaving it. This fix changes no guard and no fall-through: the key is
    /// swallowed exactly where it was swallowed before, and the only difference is that the operator is now TOLD.
    /// Re-gating remains the right end state and is reported as a follow-up, not smuggled in here.</para>
    ///
    /// <para><b>It is on the METHOD, not on the key handler, so every caller inherits it</b> — the bare letter,
    /// <c>Ctrl</c>+letter, the Alt+M Share menu's two rows and the button-bar badges all route through these two
    /// methods. Gating the message on the key would have left the menu rows silent.</para>
    ///
    /// <para>🔴 <b>IT IS RAISED ON <see cref="Notice"/>, AND WRITING IT TO <see cref="Message"/> ALONE WAS THE
    /// FIRST ATTEMPT'S DEFECT — MEASURED, NOT SUSPECTED.</b> A refusal on <see cref="Message"/> renders on NONE of
    /// these 45 screens: the one shell-level <c>{Binding Message}</c> in <c>MainWindow.axaml</c> sits inside the
    /// grid whose <c>IsVisible</c> is <see cref="IsMenuScreen"/>, and all 45 are cascade PAGE COLUMNS opened through
    /// <c>OpenPageColumn</c> — so <see cref="IsMenuScreen"/> is false on 100% of the surface and the sentence
    /// painted nowhere. Every other <c>{Binding Message}</c> in the window sits in a page <c>DataTemplate</c> and
    /// binds THAT page's own <c>Message</c>, not this one. <see cref="Notice"/> is the window-level bar (declared
    /// outside every template, <c>MainWindow.axaml</c> <c>Grid.Row="3"</c>, wrapping to four lines and never hidden
    /// with the status bar) that <see cref="RaiseLifecycleNotice"/> was added for after the SAME trap swallowed the
    /// Alt+X refusals. <see cref="Message"/> is still set alongside it, so the routes that DO render it keep
    /// working; what changed is that the operator can now SEE the refusal.</para>
    /// </summary>
    private static string ShareChannelUnavailableMessage(string key, string channel) =>
        $"{key}: {channel} acts on an open REPORT or a drilled voucher, and this screen is neither. "
        + "Press E to export this screen, or P to print it.";

    /// <summary>
    /// M / Ctrl+M — opens the "E-Mail" compose panel for the CURRENT report (RQ-25) or a drilled voucher / tax
    /// invoice (RQ-11 attachment), as its own cascading column to the RIGHT of the page, never a stacked overlay,
    /// mirroring <see cref="OpenExport"/>. The report/invoice stays live beneath; the attachment defaults to its
    /// exported PDF (rendered via <c>Apex.Ledger.Io</c>). The hand-off is OFFLINE (RQ-26) — Save writes a
    /// byte-stable <c>.eml</c> (carrying the attachment), or a <c>mailto:</c> opens the OS mail client for a quick
    /// body — <b>nothing is sent</b>; no socket/SMTP path exists. A no-op unless a report or voucher-detail is on
    /// screen; re-pressing while the panel is open is a no-op (there is already a compose column).
    /// 🔴 On a screen neither channel can act on it now raises a refusal on the window-level <see cref="Notice"/>
    /// bar rather than returning silently — see <c>ShareChannelUnavailableMessage</c>.
    /// </summary>
    public void OpenEmailCompose()
    {
        if (EmailCompose is not null) return;   // panel already open — don't stack a second one

        EmailComposeViewModel panel;
        if (CurrentScreen == Screen.VoucherDetail && VoucherDetail is { } vd)
            panel = new EmailComposeViewModel(vd);       // e-mail the drilled voucher / tax invoice
        // 🔴 T2-159 — the drilled pure-stock voucher attaches ITS delivery challan (the bytes Print renders), or
        // the panel is refused BY NAME. It never falls through to the report arm below, which is what attached
        // the whole Day Book to the draft before this arm existed.
        else if (CurrentScreen == Screen.InventoryVoucherDetail && InventoryVoucherDetail is { } ivd)
        {
            if (ivd.RenderSharedDocument() is not { } challan)
            {
                Notice = Message = "M: E-Mail — " + ivd.ShareRefusal;
                return;
            }
            panel = EmailComposeViewModel.ForDocument(ivd.ExportTitle, challan);
        }
        else if (IsReportContext && Reports is { } r)
            panel = new EmailComposeViewModel(r);        // e-mail the open report
        else
        {
            // 🔴 A REFUSAL, NOT A SILENT return — on Notice, the WINDOW-LEVEL bar, because Message renders on none
            // of these 45 screens. See ShareChannelUnavailableMessage for both measurements.
            Notice = Message = ShareChannelUnavailableMessage("M", "E-Mail");
            return;
        }

        panel.Launcher = Launcher;      // the OS hand-off seam (a test substitutes a recording double)
        EmailCompose = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.EmailCompose;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Save button on the compose panel: write the byte-stable <c>.eml</c> (with the
    /// attachment) to <paramref name="path"/>. The composer never touches disk — this is the only write. A no-op
    /// when no compose panel is open. Returns whether the file was written. Nothing is sent.</summary>
    public bool SaveEmail(string path) => EmailCompose?.SaveEml(path) ?? false;

    /// <summary>
    /// The OS hand-off seam shared by every panel that opens something outside the application (the e-mail
    /// panel's <c>mailto:</c>, the WhatsApp share panel's <c>wa.me</c> link). Settable so a test can supply a
    /// recording double — no CI runner has a mail client, a browser or an <c>xdg-open</c>.
    /// </summary>
    public Apex.Desktop.Services.IExternalLauncher Launcher { get; set; }
        = Apex.Desktop.Services.ShellExternalLauncher.Default;

    /// <summary>
    /// Alt+O / the "Open in Mail Client" button on the compose panel: hand the composed <c>mailto:</c> to the
    /// OS default mail client. A no-op returning false when no compose panel is open. Nothing is sent — the
    /// mail client opens a DRAFT, and (RFC 6068) no attachment can ride a mailto.
    /// </summary>
    public bool OpenMailtoInMailClient() => EmailCompose?.OpenInMailClient() ?? false;

    // ================================================== screen: share via WhatsApp (census row 14.10)

    /// <summary>
    /// W / the "WhatsApp" badge — opens the "Share via WhatsApp" panel for the CURRENT report or the drilled
    /// voucher / tax invoice, as its own cascading column to the RIGHT of the page, never a stacked overlay.
    /// It is the SECOND CHANNEL on the same share seam as <see cref="OpenEmailCompose"/> and carries the same
    /// guard (<see cref="IsPrintablePage"/>), the same "no-op if already open" rule, and the same offline
    /// contract.
    ///
    /// <para>🔴 <b>What it deliberately is NOT.</b> The reference product's WhatsApp feature is a WhatsApp
    /// Business API integration through a commercial BSP: a WABA is mandatory, a personal number cannot be
    /// used, and there is no account-free path. We have no WABA and no credentials, and an outbound call to a
    /// third-party commercial API would break this application's offline-by-construction posture. So this
    /// panel SAVES the document and hands over a prepared <c>wa.me</c> link — see
    /// <see cref="WhatsAppShareViewModel"/> for the full reasoning and the operator-facing notice.</para>
    /// </summary>
    public void OpenWhatsAppShare()
    {
        if (WhatsAppShare is not null) return;   // panel already open — don't stack a second one

        WhatsAppShareViewModel panel;
        if (CurrentScreen == Screen.VoucherDetail && VoucherDetail is { } vd)
            panel = new WhatsAppShareViewModel(vd);      // share the drilled voucher / tax invoice
        // 🔴 T2-159 — same rule as OpenEmailCompose: the drilled pure-stock voucher's own challan, or a refusal
        // by name. Never the register beneath it.
        else if (CurrentScreen == Screen.InventoryVoucherDetail && InventoryVoucherDetail is { } ivd)
        {
            if (ivd.RenderSharedDocument() is not { } challan)
            {
                Notice = Message = "W: WhatsApp — " + ivd.ShareRefusal;
                return;
            }
            panel = new WhatsAppShareViewModel(ivd.ExportTitle, challan, writeBytes: null);
        }
        else if (IsReportContext && Reports is { } r)
            panel = new WhatsAppShareViewModel(r);       // share the open report
        else
        {
            // 🔴 A REFUSAL, NOT A SILENT return — the same correction as OpenEmailCompose, on the same window-level
            // channel, stated once in ShareChannelUnavailableMessage so the two cannot come to answer differently.
            Notice = Message = ShareChannelUnavailableMessage("W", "WhatsApp");
            return;
        }

        panel.Launcher = Launcher;
        WhatsAppShare = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.WhatsAppShare;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Save button on the share panel: write the rendered document to
    /// <paramref name="path"/>. This is step ONE — <see cref="ShareViaWhatsApp"/> refuses until it succeeds.</summary>
    public bool SaveWhatsAppDocument(string path) => WhatsAppShare?.SaveDocument(path) ?? false;

    /// <summary>Alt+O / the "Open in WhatsApp" button: hand the prepared <c>wa.me</c> link to the OS. Sends
    /// nothing, and attaches nothing — the panel's status line says so.</summary>
    public bool ShareViaWhatsApp() => WhatsAppShare?.Share() ?? false;

    // =============================================================== screen: SMTP settings (RQ-27)

    /// <summary>
    /// Opens the "SMTP Settings" panel (RQ-27) for the open company as its own cascading column, mirroring
    /// <see cref="OpenExport"/>. It captures the outgoing-mail server profile (host / port / TLS / from-address /
    /// from-name) and round-trips it through the per-company store. <b>No password is captured (R13)</b> and
    /// nothing is sent — the profile is for a later phase to wire live transport. A no-op unless a company is
    /// open; re-pressing while the panel is open is a no-op.
    /// </summary>
    public void OpenSmtpSettings()
    {
        if (SmtpSettings is not null) return;   // panel already open — don't stack a second one
        if (Company is null) return;            // no company — nothing to configure

        var panel = new SmtpSettingsViewModel(_storage, Company);
        SmtpSettings = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.SmtpSettings;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Save button on the SMTP settings panel: upsert the captured profile. Returns success.</summary>
    public bool SaveSmtpSettings() => SmtpSettings?.Save() ?? false;

    // =============================================================== screen: F1 (Help) > Settings (census 1.8)

    /// <summary>
    /// <b>F1 — the application-wide Settings page</b> (census row 1.8, user ruling 21). Vendor, verbatim:
    /// <i>"the items in the General Configuration have now been placed in the Popup Menu, F1: Help invoked from
    /// the top buttons (F1: Help &gt; Settings)"</i>
    /// (help.tallysolutions.com/developer-reference/release-notes-whats-new-in-tdl/working-of-tally-erp-9-customisations-with-tallyprime/).
    ///
    /// <para>Pushed as its own cascade column, mirroring <see cref="OpenSmtpSettings"/> and
    /// <see cref="OpenReportConfig"/>: arrow-reachable, Escape pops back to whatever it opened over, and nothing
    /// beneath it is torn down. Re-pressing F1 while it is open is a no-op (there is already a settings column).</para>
    ///
    /// <para>🔴 <b>Why it needs the cascade, and why the F1 badge is dimmed before there is one.</b> The column
    /// strip only renders under <see cref="IsGatewayCascade"/>; before a company is opened the shell shows the
    /// centred pre-company menu instead, and a column pushed there would exist in the view model and be invisible
    /// on screen — the dead-feature shape this project has filed three times. <b>This is a DIVERGENCE and it is
    /// recorded as one:</b> the vendor's F1 popup opens from anywhere, including its company-select screen.</para>
    /// </summary>
    public void OpenAppSettings()
    {
        if (AppSettings is not null) return;   // already open — don't stack a second column
        if (!IsGatewayCascade) return;         // nothing to push a column onto (see the note above)

        var page = new AppSettingsViewModel(ShowBottomBar, shown => ShowBottomBar = shown);
        AppSettings = page;
        Columns.Add(new GatewayColumn(page.Title, page));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.AppSettings;
        ScreenTitle = page.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Apply button on the Settings page: push both settings into the application.</summary>
    public void ApplyAppSettings() => AppSettings?.Apply();

    /// <summary>
    /// True where the <b>F1</b> badge can actually open the Settings page — i.e. the cascade is live. Dimmed
    /// elsewhere rather than enabled-and-inert, the same IV-31 rule every other conditional badge on the bar
    /// follows.
    /// </summary>
    public bool CanOpenAppSettings => IsGatewayCascade && AppSettings is null;

    /// <summary>
    /// 🔴 <b>The contexts in which the F12 badge actually does something</b> — user ruling 21's dead-knob gate.
    ///
    /// <para><b>The defect.</b> The bar carried <c>ButtonBarItem("F12", "Configure", F12Configure)</c> with no
    /// enable predicate at all, so on the Gateway, on every master screen except the Ledger, and on every page
    /// with no <c>Reports</c> object, an operator read an ENABLED badge captioned "Configure", pressed it, and
    /// got a stub sentence claiming "display options (Phase 1 defaults)" that configured nothing. A shipped
    /// button that does nothing is a DEAD KNOB, and this project has filed several.</para>
    ///
    /// <para><b>The predicate is the union of the five arms that really fire, and every one of them is an arm of
    /// <see cref="F12Configure"/>.</b> That one-for-one correspondence is load-bearing and was NOT true when this
    /// gate was first written: the badge lit on <c>IsReportContext</c> and <see cref="Screen.PrintPreview"/>
    /// because the window's key tunnel (<c>MainWindow.axaml.cs</c>) handles those two BEFORE the bar, but the bar
    /// does not go through the tunnel — <see cref="ButtonBarItem.Invoke"/> calls the action directly — so a mouse
    /// click on the lit badge fell through to the "this screen has no configuration" sentence on a report. Both
    /// arms now exist in <see cref="F12Configure"/>; keep the two lists in step.</para>
    ///
    /// <para>Disabling the row disables the KEY too, because <c>Fire</c> skips a disabled row — so where the badge
    /// is dim the bare F12 keystroke is inert as well, which is exactly the truth the badge is telling.</para>
    ///
    /// <para>F12 remains CONTEXTUAL and is not touched otherwise: ruling 21 changes where it is ADVERTISED, not
    /// what it does. The global layer it never carried lives at F1 (<see cref="OpenAppSettings"/>).</para>
    /// </summary>
    public bool CanConfigureCurrentScreen =>
        IsReportContext                                                        // report F12 (RQ-6), via the tunnel
        || (CurrentScreen == Screen.PrintPreview && PrintPreview is not null)  // print-config F12 (RQ-12), via the tunnel
        || CurrentScreen == Screen.VoucherNumberingConfig                      // F12 pops the open numbering column
        || (CurrentScreen == Screen.LedgerMaster && LedgerMaster is not null)  // the ledger master's own config block
        || (Company is not null && IsVoucherNumberingContext(out _));          // per-type voucher numbering

    // =============================================================== screens: Security Control (census 16.2)

    /// <summary>
    /// <b>Alt+K (Company) &gt; Users and Passwords</b> — the vendor's "Users for Company" screen (census row
    /// 16.2). Vendor, verbatim (help.tallysolutions.com/manage-users-in-tallyprime/): <i>"Press Alt+K (Company)
    /// &gt; Users and Passwords. The Users for Company screen will appear."</i>
    ///
    /// <para>Pushed as its own cascade column over the Alt+K menu that opened it, exactly like
    /// <see cref="OpenSmtpSettings"/> — so it is arrow-reachable, Escape pops back to the menu, and no new
    /// navigation mechanism is introduced that could quietly fail to render.</para>
    ///
    /// <para>🔴 <b>R13.</b> This screen sets passwords; it can never show one. See
    /// <see cref="SecurityUsersViewModel"/> for the storage contract and for the two notices it is obliged to
    /// put in front of the operator.</para>
    /// </summary>
    public void OpenSecurityUsers()
    {
        if (SecurityUsers is not null) return;   // already open — don't stack a second
        if (Company is null) return;

        var panel = new SecurityUsersViewModel(_storage, Company);
        SecurityUsers = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.SecurityUsers;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// <b>Alt+K (Company) &gt; Password Policy</b> (census row 16.2). Vendor, verbatim: <i>"Press Alt+K
    /// (Company) &gt; Password Policy"</i>. A sibling of <see cref="OpenSecurityUsers"/> on the same Alt+K family
    /// and the same cascade-column shape.
    /// </summary>
    public void OpenPasswordPolicy()
    {
        if (PasswordPolicy is not null) return;
        if (Company is null) return;

        var panel = new PasswordPolicyViewModel(_storage, Company);
        PasswordPolicy = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.PasswordPolicy;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A on the Users for Company screen: persist the company. Returns success.</summary>
    public bool SaveSecurityUsers() => SecurityUsers?.Save() ?? false;

    /// <summary>Ctrl+A on the Password Policy screen: write the policy and persist. Returns success.</summary>
    public bool SavePasswordPolicy() => PasswordPolicy?.Save() ?? false;

    // =============================================================== screen: Data Vault (census row 16.1)

    /// <summary>
    /// 🔴 <b>Alt+K (Company) &gt; Data Vault</b> (census row 16.1) — set, change or remove the passphrase that
    /// encrypts the open company's whole book. A third sibling of <see cref="OpenSecurityUsers"/> and
    /// <see cref="OpenPasswordPolicy"/> on the same Alt+K family and the same cascade-column shape.
    ///
    /// <para><b>It needs the company's ENTRY, not just its aggregate</b>, because the vault operates on the
    /// FILE — and after census 16.1 the file is no longer derivable from the name. <see cref="OpenEntry"/> is
    /// what the open path records for exactly this.</para>
    /// </summary>
    public void OpenDataVault()
    {
        if (DataVault is not null) return;
        if (Company is null) return;
        if (OpenEntry is null)
        {
            // A demo company loaded into memory has never been written to a file, so there is nothing to
            // encrypt. Saying so is better than opening a screen whose every action would fail.
            RaiseLifecycleNotice(
                "This company has not been saved to disk yet, so there is nothing to encrypt. Save it first.");
            return;
        }

        var panel = new CompanyVaultViewModel(_storage, Company, OpenEntry);
        DataVault = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.DataVault;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// Ctrl+A on the Data Vault screen: set or change the passphrase. 🔴 On success the company's FILE has
    /// moved, so <see cref="OpenEntry"/> is re-pointed — without that the next save would look for the book at
    /// the path it no longer occupies.
    /// </summary>
    public bool ApplyDataVault()
    {
        var ok = DataVault?.Apply() ?? false;
        if (ok && DataVault?.UpdatedEntry is not null)
        {
            OpenEntry = DataVault.UpdatedEntry;
            Message = DataVault.Message;
        }
        return ok;
    }

    /// <summary>Alt+D on the Data Vault screen: take the company back out of the vault. Same re-point.</summary>
    public bool RemoveDataVault()
    {
        var ok = DataVault?.Remove() ?? false;
        if (ok && DataVault?.UpdatedEntry is not null)
        {
            OpenEntry = DataVault.UpdatedEntry;
            Message = DataVault.Message;
        }
        return ok;
    }

    /// <summary>
    /// Ctrl+A on the passphrase prompt: open the vaulted company. A wrong passphrase leaves the prompt up with
    /// its refusal showing, because there is nothing else the operator can usefully do.
    /// </summary>
    public bool UnlockCompany()
    {
        var prompt = CompanyUnlock;
        if (prompt is null) return false;

        try
        {
            var company = _storage.Load(prompt.Entry, prompt.Passphrase);
            CompanyUnlock = null;
            OpenCompany(company, prompt.Entry);
            return true;
        }
        catch (Exception ex)
        {
            prompt.Message = ex.Message;
            return false;
        }
    }

    // =============================================================== screen: export data (canonical backup)

    /// <summary>
    /// Y (Gateway → Export Data; RQ-19/DP-4) — opens the "Export Data" panel that serialises the WHOLE open company
    /// (masters + vouchers, money as integer paisa, deterministic order) to a canonical JSON/XML backup, as its own
    /// cascading column to the RIGHT of the Gateway. This complements the report/master-list export (E); it exports
    /// the entire company so it can be re-imported into a fresh company and reconcile to the paisa (PR-4). A no-op
    /// unless a company is open; re-pressing while the panel is open is a no-op (there is already one column).
    /// </summary>
    public void OpenExportData()
    {
        if (ExportDataPanel is not null) return;   // panel already open — don't stack a second one
        if (Company is null) return;               // nothing to export

        var panel = new ExportDataViewModel(Company);
        ExportDataPanel = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.ExportData;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Export button on the Export-Data panel: serialise + write the canonical file.</summary>
    public bool ApplyExportData() => ExportDataPanel?.Apply() ?? false;

    // =============================================================== screen: import data

    /// <summary>
    /// O / Alt+O (Gateway → Import; RQ-20..24) — opens the "Import" panel that reads a canonical JSON/XML backup (or
    /// a flat CSV) and applies it INTO the open company through the engine-routed <see cref="ImportDataViewModel"/>
    /// (validate-before-apply, transactional, engine-routed). Opens as its own cascading column to the RIGHT of the
    /// Gateway. A no-op unless a company is open; re-pressing while the panel is open is a no-op.
    /// </summary>
    public void OpenImport()
    {
        if (ImportDataPanel is not null) return;   // panel already open — don't stack a second one
        if (Company is null) return;               // nothing to import into

        // The open Company aggregate is mutated in place by the import (and persisted by the panel), so any report
        // opened afterwards reads the fresh figures. We refresh the button bar but keep the panel open so its
        // success summary stays visible; the user steps back (Esc) to the Gateway when done.
        var panel = new ImportDataViewModel(Company, _storage, onImported: BuildButtonBar);
        ImportDataPanel = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.ImportData;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Import button on the Import panel: read + parse + engine-routed apply. Returns success.</summary>
    public bool ApplyImport() => ImportDataPanel?.Apply() ?? false;

    // =============================================================== screen: backup / restore company (R-7)

    /// <summary>
    /// T2-173: the folder the Backup panel opens on, when set. Null in the shell, where the panel keeps its production
    /// default (<see cref="Services.ExportFolderDefault"/>, i.e. My Documents). It exists so the test suite can point
    /// the panel at a per-test temp directory: on a OneDrive-redirected Documents folder the old tests wrote real
    /// archives into the user's synced cloud storage, and the sync lock made the local gate non-deterministic.
    /// </summary>
    internal string? BackupFolderOverride { get; set; }

    /// <summary>
    /// Gateway → Data → Backup / Restore → <b>Backup Company</b>: opens the panel that writes a consistent,
    /// version-stamped snapshot of the open company's DATABASE to a single <c>.apexbak</c> archive. A no-op
    /// unless a company is open; re-opening while the panel is up is a no-op (one column, not a stack).
    /// </summary>
    public void OpenBackupCompany()
    {
        if (BackupCompanyPanel is not null) return;
        if (Company is null) return;

        var panel = BackupFolderOverride is { } folder
            ? new BackupCompanyViewModel(Company, _storage, folder, DateTime.Now)
            : new BackupCompanyViewModel(Company, _storage);
        BackupCompanyPanel = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.BackupCompany;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Backup button on the Backup panel: take the snapshot. Returns success.</summary>
    public bool ApplyBackup() => BackupCompanyPanel?.Apply() ?? false;

    /// <summary>
    /// Opens the "Data → Backup / Restore" submenu column directly (Alt+Y, and the button-bar quick button).
    /// Rebuilds the cascade to [root → Backup / Restore] and focuses the submenu, exactly as drilling would.
    /// </summary>
    public void ShowDataMenu()
    {
        // 🔴 NO LONGER BOUNCES TO COMPANY SELECT WHEN NOTHING IS OPEN — census row 13.2 / T1-7 / T1-20.
        // This early return was one of the two locks that made Restore unreachable on a fresh install: with
        // zero companies on the machine, Company Select offers Create and the demo and nothing else, so an
        // operator holding a backup of his only book had NO route to it at all. The vendor puts restore on this
        // very menu — "Press Alt+Y (Data) > Backup & Restore > Restore"
        // (help.tallysolutions.com/restore-company-data/) — and says nothing anywhere about needing a company
        // open first. BuildDataColumn now decides what the column OFFERS; this method only opens it.
        //
        // 🔴 WITH NO COMPANY THE DATA COLUMN IS THE ROOT OF A CASCADE, AND IT MUST BE A CASCADE TO BE SEEN.
        // There is no Gateway to hang it off, and the first cut of this branch appended it to an EMPTY column
        // list while the shell was still in the pre-company centred-menu mode (IsGatewayCascade false). The view
        // model then reported the column open — the tests that called this method directly passed — while the
        // realised window drew the centred menu (now holding the column's rows as dead Action-less items) and
        // Enter on "Restore Company" did nothing. Measured through the real key handler (A12 review w6, F4).
        // Esc from this root column returns to Company Select (BackFromPage's one-column rule).
        if (Company is null)
        {
            LeaveCascade();
            EnterCascade();
            OpenSubmenuColumn(BuildDataColumn(), GatewayMenu.Data, "Backup / Restore");
            return;
        }

        SelectRootItem("Backup / Restore");
        OpenSubmenuColumn(BuildDataColumn(), GatewayMenu.Data,
            "Gateway of Apex Solutions — Backup / Restore");
    }

    /// <summary>
    /// Gateway → Data → Backup / Restore → <b>Restore Company</b>: opens the panel that puts an archive back over
    /// a company's database. The panel is two-step (Examine, then a confirmed Restore) — restore is the one
    /// genuinely destructive operation here (NFR-8). A no-op unless a company is open.
    /// </summary>
    public void OpenRestoreCompany()
    {
        if (RestoreCompanyPanel is not null) return;

        // 🔴 THE SECOND LOCK, REMOVED — census 13.2 / T1-7 / T1-20. This method used to read
        // `if (Company is null) return;`, so even once the Data menu let an operator through, the panel refused
        // to open on a machine with no company. With nothing open the panel takes the disaster-recovery ctor:
        // the operator names the target himself and the restore CREATES it. The engine always allowed this
        // (CompanyBackup.Restore takes any target path); only the screen forbade it.
        var panel = Company is { } open
            ? new RestoreCompanyViewModel(open, _storage, onRestored: ReopenRestoredCompany)
            : new RestoreCompanyViewModel(_storage, onRestored: ReopenRestoredCompany);

        // 🔴 A PANEL COLUMN IS ONLY DRAWN INSIDE THE CASCADE. Opened from Company Select (the IV-140 row) the shell
        // is still in its pre-company centred-menu mode, so this column was added to a list the window does not
        // show and IsMenuScreen hid the centred menu as well: the operator who chose "Restore Company" on a machine
        // with no books was left looking at an EMPTY work area. Every test of that route asserted on
        // RestoreCompanyPanel, which was set, and none on the realised window. Entering the cascade here makes the
        // panel the root column; Esc returns to Company Select.
        if (!IsGatewayCascade)
        {
            LeaveCascade();
            EnterCascade();
        }

        RestoreCompanyPanel = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.RestoreCompany;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    // =============================================================== screen: verify / split company data (16.5)

    /// <summary>
    /// Gateway → Data → Split → <b>Verify Data</b>: opens the read-only integrity check on the open company's
    /// database (<i>"Alt+Y (Data) &gt; Split &gt; Verify Data"</i>). A no-op unless a company is open;
    /// re-opening while the panel is up is a no-op (one column, not a stack).
    /// </summary>
    public void OpenVerifyData()
    {
        if (VerifyDataPanel is not null) return;
        if (Company is null) return;

        var panel = new VerifyDataViewModel(Company, _storage);
        VerifyDataPanel = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.VerifyData;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Verify button on the Verify Data panel: run the check. Returns "no errors found".</summary>
    public bool ApplyVerifyData() => VerifyDataPanel?.Apply() ?? false;

    /// <summary>
    /// Gateway → Data → Split → <b>Split Data</b>: opens the panel that writes one or two NEW companies from the
    /// open company's book (<i>"Alt+Y (Data) &gt; Split &gt; Split Data"</i>). The open company is not switched
    /// and not modified — <i>"the original company will remain as it is"</i>.
    /// </summary>
    public void OpenSplitCompany()
    {
        if (SplitCompanyPanel is not null) return;
        if (Company is null) return;

        var panel = new SplitCompanyViewModel(Company, _storage);
        SplitCompanyPanel = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.SplitCompany;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>Ctrl+A / the Split button on the Split Data panel: write the new book(s). Returns success.</summary>
    public bool ApplySplitCompany() => SplitCompanyPanel?.Apply() ?? false;

    // =============================================================== the file / folder chooser (census 13.10, T1-20)

    /// <summary>
    /// What the operator should be asked to point at, for whichever path-carrying screen is open — or
    /// <c>null</c> when the current screen carries no data path, which makes the browse chord a safe no-op
    /// everywhere else.
    ///
    /// <para><b>Why the decision lives here and not in the view.</b> Which screen needs a folder and which needs
    /// a file is product behaviour, not shell plumbing: the backup destination and the export destination are
    /// FOLDERS (the file name is composed from the company/report name and a timestamp on the panel itself),
    /// while the restore source and the import source are existing FILES, and the <c>.eml</c> hand-off and the
    /// print-preview PDF are files being SAVED. Putting that in the view model is what lets a headless test
    /// prove we ask the operating system for the right shape of thing.</para>
    ///
    /// <para><b>Divergence, labelled as ours (R7 silence rule).</b> The vendor documents that these paths are
    /// configurable and that a backup path is set from the Data menu, but does not attest a browse control or a
    /// chord for one on these screens. The chord <b>Alt+B</b> and the wording below are OURS. Ctrl+B was not
    /// available and must not be taken — it is the vendor's "Basis of Values" and is reserved unbound.</para>
    /// </summary>
    public FilePathPickRequest? BrowseRequest() => CurrentScreen switch
    {
        Screen.BackupCompany when BackupCompanyPanel is { } backup =>
            FilePathPickRequest.Folder("Choose the folder to save the backup into", backup.Folder),

        Screen.RestoreCompany when RestoreCompanyPanel is { } restore =>
            FilePathPickRequest.OpenFile("Choose the backup archive to restore from",
                FolderOf(restore.FilePath),
                new FilePathFileType("Apex Solutions backup",
                    new[] { "*" + Apex.Persistence.Sqlite.CompanyBackup.ArchiveExtension }),
                AnyFile),

        Screen.ImportData when ImportDataPanel is { } import =>
            FilePathPickRequest.OpenFile("Choose the file to import",
                FolderOf(import.FilePath),
                ImportFileType(import.Format),
                AnyFile),

        Screen.ExportData when ExportDataPanel is { } exportData =>
            FilePathPickRequest.Folder("Choose the folder to export into", exportData.Folder),

        Screen.Export when ExportPanel is { } export =>
            FilePathPickRequest.Folder("Choose the folder to export into", export.Folder),

        Screen.MultiAccountExport when MultiAccountExportPanel is { } multiExport =>
            FilePathPickRequest.Folder("Choose the folder to export into", multiExport.Folder),

        Screen.EmailCompose when EmailCompose is { } email =>
            FilePathPickRequest.SaveFile("Save the e-mail message as", string.Empty,
                SafePathStem(email.DocumentTitle) + ".eml",
                new FilePathFileType("E-mail message", new[] { "*.eml" })),

        Screen.WhatsAppShare when WhatsAppShare is { } share =>
            FilePathPickRequest.SaveFile("Save the document to share as", string.Empty,
                share.SuggestedFileName,
                new FilePathFileType("PDF document", new[] { "*.pdf" })),

        Screen.PrintPreview when PrintPreview is { } preview =>
            FilePathPickRequest.SaveFile("Save the PDF as", string.Empty,
                SafePathStem(preview.ReportTitle) + ".pdf",
                new FilePathFileType("PDF document", new[] { "*.pdf" })),

        _ => null,
    };

    private static readonly FilePathFileType AnyFile = new("All files", new[] { "*" });

    private static FilePathFileType ImportFileType(ImportDataFormat format) => format switch
    {
        ImportDataFormat.Xml => new FilePathFileType("Canonical XML", new[] { "*.xml" }),
        ImportDataFormat.Csv => new FilePathFileType("Comma-separated values", new[] { "*.csv" }),
        _ => new FilePathFileType("Canonical JSON", new[] { "*.json" }),
    };

    /// <summary>The folder a typed path already points into, so the dialog opens where the operator already is.</summary>
    private static string FolderOf(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try { return System.IO.Path.GetDirectoryName(path) ?? string.Empty; }
        catch (ArgumentException) { return string.Empty; }   // a malformed typed path just means "no start folder"
    }

    /// <summary>Turns a document title into a safe file-name stem (invalid path chars → '_'; blank → "Apex").</summary>
    private static string SafePathStem(string? title)
    {
        var stem = string.IsNullOrWhiteSpace(title) ? "Apex" : title.Trim();
        foreach (var c in System.IO.Path.GetInvalidFileNameChars())
            stem = stem.Replace(c, '_');
        return stem;
    }

    /// <summary>
    /// Takes the operator's answer from the chooser and puts it where the open screen keeps its path.
    ///
    /// <para><b><c>null</c> means the dialog was cancelled and MUST change nothing</b> — the typed value stays
    /// exactly as it was. That is not a nicety: on the Restore panel the path in the box is the archive that is
    /// about to overwrite a whole company, and a cancelled dialog silently blanking it (or worse, half-setting
    /// it) would be a data-loss trap of exactly the kind this feature exists to remove.</para>
    ///
    /// <para>On the two SAVE screens the answer is a destination for bytes that are already rendered, so applying
    /// it writes the file there and then — that is what "Save as" means. Everywhere else it fills a field and the
    /// operator still presses the screen's own accept key.</para>
    ///
    /// <para>Returns true when a path was applied.</para>
    /// </summary>
    public bool ApplyBrowsedPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        switch (CurrentScreen)
        {
            case Screen.BackupCompany when BackupCompanyPanel is { } backup:
                backup.Folder = path;
                return true;

            case Screen.RestoreCompany when RestoreCompanyPanel is { } restore:
                restore.FilePath = path;
                return true;

            case Screen.ImportData when ImportDataPanel is { } import:
                import.FilePath = path;
                return true;

            case Screen.ExportData when ExportDataPanel is { } exportData:
                exportData.Folder = path;
                return true;

            case Screen.Export when ExportPanel is { } export:
                export.Folder = path;
                return true;

            case Screen.MultiAccountExport when MultiAccountExportPanel is { } multiExport:
                multiExport.Folder = path;
                return true;

            case Screen.EmailCompose:
                return SaveEmail(path);

            // Alt+B on the share panel: the operator says WHERE the shared document goes. Writing it is step ONE
            // of the two-step share; the wa.me hand-off refuses until this has succeeded.
            case Screen.WhatsAppShare:
                return SaveWhatsAppDocument(path);

            case Screen.PrintPreview:
                return SavePrintPreview(path);

            default:
                return false;
        }
    }

    /// <summary>Ctrl+E / the Examine button on the Restore panel: read the manifest, arm nothing. Returns success.</summary>
    public bool ExamineRestore() => RestoreCompanyPanel?.Examine() ?? false;

    /// <summary>Ctrl+A / the Restore button on the Restore panel: replace the company database. Returns success.</summary>
    public bool ApplyRestore() => RestoreCompanyPanel?.Apply() ?? false;

    /// <summary>
    /// After a successful restore the in-memory aggregate is the one that was just REPLACED, so every report and
    /// every button-bar gate would still be answering from the overwritten data. Swap in the reloaded company and
    /// refresh the derived shell state, keeping the panel visible so its success line stays readable.
    /// </summary>
    private void ReopenRestoredCompany(Company restored)
    {
        // 🔴 A12 re-review w6, N1 — THE OPEN ENTRY AND THE VAULT SESSION MOVE WITH THE BOOK. The panel can now
        // restore onto a book OTHER than the one open (IV-139: the target is redirected from the open book onto the
        // archive's own), so the book on screen after this call need not be the file OpenEntry names. Leaving the
        // old entry here meant Alt+K > Data Vault on the restored, displayed book vaulted the PREVIOUSLY open book
        // instead, and the next save wrote the displayed company into that vault beside it — measured: the other
        // book's vault then held two company rows and could no longer be opened at all. The restore lands as a
        // PLAIN book at its name-derived file (Apply's post-load check proves that), so the entry is derived exactly
        // as OpenCompany derives it for a plain book, and a held vault passphrase is forgotten exactly as
        // ReleaseOpenCompany forgets it: it belongs to a book that is no longer open.
        _storage.CloseVault();
        OpenEntry = new CompanyEntry(restored.Name, _storage.PathForName(restored.Name));
        Company = restored;
        StatusCompany = restored.Name;
        StatusDate = ApexDate.Format(restored.FinancialYearStart);
        // The ruling-26 banner describes the book on screen, and OpenCompany is its only other setter: without this
        // a restore redirected off the open book left that book's closing-stock warning up over the restored one
        // (A12 verify of d930b00).
        ValuationRemediationWarning = ValuationRemediationNotice.For(restored);
        Message = $"Restored '{restored.Name}' from backup.";
        BuildButtonBar();
    }

    // =============================================================== screen: voucher entry

    /// <summary>
    /// Opens the reusable voucher-entry screen for the given base type as a page column on the right of
    /// the cascade, resolving the seeded voucher type on the current company.
    /// <para>WI-12: the optional <paramref name="date"/> seeds the new voucher's date (used by the Day-Book
    /// Alt+A "Add Voucher" flow so the entry lands on the highlighted row's date); when null the entry keeps its
    /// own default (last voucher date, else books-begin). The optional <paramref name="onSaved"/> overrides the
    /// post-save action — defaulting to <see cref="ShowGateway"/> so every existing single-argument call site is
    /// byte-identical — letting the Day-Book flow return to a REFRESHED Day Book instead of the Gateway.</para>
    /// </summary>
    public void OpenVoucher(VoucherBaseType baseType, DateOnly? date = null, Action? onSaved = null)
    {
        if (Company is null) return;

        // Resolve by RULE (active only, seeded series first, never a specialised variant) — not by "whatever came
        // first, and if nothing is active open a deactivated one anyway". See VoucherTypeResolver for why that
        // shape was wrong three ways.
        var type = VoucherTypeResolver.ResolveForEntry(Company, baseType);
        if (type is null)
        {
            Message = VoucherTypeResolver.NoActiveTypeMessage(Company, baseType);
            return;
        }

        OpenVoucher(type, date, onSaved);
    }

    /// <summary>
    /// Opens the voucher-entry screen for an EXACT voucher type — the identity-preserving overload. A caller that
    /// knows which series the operator chose (the Day-Book Alt+A picker row, a report drill-down) must come
    /// through here: resolving that choice back down to its base kind would silently substitute a different
    /// series, with a different name and a different number sequence.
    /// </summary>
    public void OpenVoucher(VoucherType type, DateOnly? date = null, Action? onSaved = null)
    {
        if (Company is null) return;
        ArgumentNullException.ThrowIfNull(type);

        // 🔴 CENSUS 5.11 — "Print voucher after saving" STOPS BEING A DEAD CHECKBOX HERE.
        // help.tallysolutions.com/voucher-types-tally/ (re-fetched by content 2026-10-22): "Enable Print voucher
        // after saving to automatically open the Voucher Printing screen for the voucher, once it is saved."
        // The flag had setters, persistence (v53) and canonical export but NOT ONE reader that changed behaviour.
        //
        // 🔴 WHY THE EXISTING onSaved IS WRAPPED RATHER THAN REPLACED. Each caller's own post-save navigation is
        // load-bearing — ShowGateway for the Vouchers menu, a REFRESHED Day Book for the Alt+A flow — and
        // ClearSubScreens (which ShowGateway runs) nulls PrintPreview. So the caller's action must run FIRST and
        // the printing column is appended on top of wherever it landed; appending first would have the navigation
        // immediately discard it.
        //
        // 🔴 THIS IS THE ONLY SAVE PATH THAT READS THE FLAG, AND THE NARROWING IS OURS — NOT THE VENDOR'S WORDING.
        // ⚠️ CORRECTED BY REVIEW 2026-10-22: this comment used to say the page "scopes the option to the
        // vouchers/invoices created using that particular voucher type". THAT QUOTE IS NOT ON THE PAGE — the
        // substring "created using" does not occur on help.tallysolutions.com/voucher-types-tally/ (three content
        // fetches plus a web search for the exact phrase). Of the three options in that group only "Generate
        // Payment link/QR code" carries a voucher-kind restriction; this one carries none.
        //
        // The alteration door (ShowVoucherAlteration) is deliberately NOT wired, on OUR reasoning: re-printing on
        // every re-save would put a second document under one live number. ShowVoucherDuplicate (Alt+2),
        // OpenInventoryVoucher and the POS bill — each of which posts a NEW voucher of the type — ARE wired (wave 7,
        // IV-195); see each door. Only the alteration door stays unwired (IV-117).
        var afterSaved = onSaved ?? ShowGateway;
        VoucherEntryViewModel? opened = null;

        var entry = new VoucherEntryViewModel(
            Company, type, _storage,
            onSaved: () =>
            {
                afterSaved();
                // Read off the SCREEN's committed id, which is written only after _storage.Save returned — so a
                // refused save that rolled the voucher back off the aggregate prints nothing at all.
                if (type.PrintAfterSaving && opened?.SavedVoucherId is { } saved && saved != Guid.Empty)
                    OpenVoucherPrintingAfterSave(saved);
            },
            onCancelled: BackFromPage,
            date: date);
        opened = entry;
        // G-5 (BOOK pp.130–132): a batch-tracked line on a Purchase/Sales ITEM INVOICE opens the same real
        // batch-allocation sub-screen the stock screens use — as a cascade column to the right, so the invoice
        // stays beneath it and comes back intact on Esc. Wired here (not inside the entry VM) because the shell
        // owns the cascade, exactly as OpenInventoryVoucher does.
        entry.BatchAllocationRequested += (item, godown, qty, isOutward, onCommitted) =>
            ShowBatchAllocation(item, godown, qty, isOutward, onCommitted);
        var title = $"Accounting Voucher Creation — {type.Name}";
        OpenPageColumn(new GatewayColumn(type.Name + " Voucher", entry), Screen.VoucherEntry, title,
            () => VoucherEntry = entry);
    }

    /// <summary>
    /// 🔴 <b>Opens the Voucher Printing screen for the voucher just committed</b> — the one reader that makes the
    /// voucher type's <c>Print voucher after saving</c> flag mean something (census 5.11).
    ///
    /// <para><b>Fidelity (R7, ruling 14).</b> help.tallysolutions.com/voucher-types-tally/, verified by content:
    /// <i>"Enable Print voucher after saving to automatically open the Voucher Printing screen for the voucher,
    /// once it is saved."</i> The screen it opens is this product's print preview — the same column
    /// <see cref="OpenPrintPreview"/> raises on <see cref="Screen.VoucherDetail"/>, with the same Configure /
    /// Preview / Save arms — so the flag routes to the EXISTING printing surface and invents no second one.</para>
    ///
    /// <para><b>🔴 It re-resolves the voucher out of the BOOK rather than trusting a captured instance.</b> The
    /// post-save navigation has already run by the time this is called (it may have rebuilt the cascade and
    /// reloaded the report beneath), so the voucher is looked up by id on <see cref="Company"/>. A voucher that is
    /// no longer there prints nothing — the same rule <c>ResolveInventoryVoucherForAlteration</c> states for a
    /// stale row id.</para>
    ///
    /// <para><b>🔴 The cheque refusal is honoured, not bypassed.</b> Census 8.4: a payment drawn by cheque on a
    /// cheque-enabled bank whose leaf this product cannot ink must SAY so rather than ink the Dr/Cr voucher onto
    /// the cheque stationery loaded in the printer. <see cref="OpenPrintPreview"/> carries that guard, and an
    /// automatic door that walked around it would re-open the very defect that guard exists for — "a gate a second
    /// door walks around is not a gate", in this file's own words.</para>
    /// </summary>
    private void OpenVoucherPrintingAfterSave(Guid voucherId)
    {
        if (Company?.FindVoucher(voucherId) is not { } voucher) return;
        if (PrintPreview is not null) return;        // a preview is already up — don't stack a second one

        var detail = new VoucherDetailViewModel(Company, voucher);
        if (detail.ChequePrintRefusal is { } refusal)
        {
            RaiseLifecycleNotice(refusal);
            return;
        }

        // The tail is OpenPrintPreview's verbatim — the shape that APPENDS a column without trimming the pane
        // beneath, so the report or Gateway the save returned to survives and Esc pops straight back to it.
        var preview = detail.BuildPrintPreview();
        preview.SourceVoucherId = voucher.Id;
        AppendAfterSavePreview(preview);
    }

    /// <summary>The tail <see cref="OpenPrintPreview"/> uses, verbatim: APPENDS the printing column without trimming
    /// the pane beneath, so the screen the save returned to survives and Esc pops straight back to it.</summary>
    private void AppendAfterSavePreview(PrintPreviewViewModel preview)
    {
        PrintPreview = preview;
        Columns.Add(new GatewayColumn(preview.Title, preview));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.PrintPreview;
        ScreenTitle = preview.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// 🔴 <b>Census 5.11 — the INVENTORY sibling of <see cref="OpenVoucherPrintingAfterSave"/></b>, for a stock or
    /// order voucher created through <see cref="OpenInventoryVoucher(VoucherType, DateOnly?, Action?)"/> whose type
    /// has <i>Print voucher after saving</i> on. It reuses the drilled-voucher print door's own projection
    /// (<see cref="InventoryVoucherDetailViewModel.BuildPrintPreview"/>), so what opens is exactly what Ctrl+P on
    /// the drilled voucher prints: the delivery challan for a Delivery Note.
    ///
    /// <para>🔴 <b>Every other stock kind has NO printed document in this product</b> (see the Ctrl+P arm in
    /// <see cref="OpenPrintPreview"/> and IV-195), so for those the flag raises that arm's own NAMED notice instead
    /// of silently printing nothing — the operator ticked an option and is told why no document opened.</para>
    /// </summary>
    private void OpenInventoryVoucherPrintingAfterSave(Guid voucherId)
    {
        if (Company?.FindInventoryVoucher(voucherId) is not { } voucher) return;
        if (PrintPreview is not null) return;

        var detail = new InventoryVoucherDetailViewModel(Company, voucher);
        if (detail.BuildPrintPreview() is not { } preview)
        {
            RaiseLifecycleNotice(detail.ChallanProjection.Refusal ?? DeliveryChallanPrintProjector.NotAChallan);
            return;
        }
        preview.SourceVoucherId = voucher.Id;
        AppendAfterSavePreview(preview);
    }

    // =============================================================== screen: inventory voucher entry

    /// <summary>
    /// Opens the reusable stock/order voucher-entry screen for the given inventory base type (Purchase Order,
    /// Sales Order, Receipt Note/GRN, Delivery Note, Rejection In/Out, Stock Journal, Physical Stock) as a
    /// page column on the right of the cascade, resolving the seeded voucher type on the current company. The
    /// screen posts to the separate <see cref="InventoryVoucher"/> aggregate via
    /// <see cref="InventoryPostingService"/> — no Dr/Cr balancing.
    /// </summary>
    public void OpenInventoryVoucher(VoucherBaseType baseType, DateOnly? date = null, Action? onSaved = null)
    {
        if (Company is null) return;

        if (!VoucherEffects.IsInventoryBaseType(baseType))
        {
            Message = $"'{baseType}' is not a stock or order voucher.";
            return;
        }

        var type = VoucherTypeResolver.ResolveForEntry(Company, baseType);
        if (type is null)
        {
            Message = VoucherTypeResolver.NoActiveTypeMessage(Company, baseType);
            return;
        }

        OpenInventoryVoucher(type, date, onSaved);
    }

    /// <summary>
    /// Opens the stock/order voucher-entry screen for an EXACT voucher type — the identity-preserving overload
    /// (see <see cref="OpenVoucher(VoucherType, DateOnly?, Action?)"/> for why base-kind resolution is not good
    /// enough for a caller that already knows the series).
    /// </summary>
    public void OpenInventoryVoucher(VoucherType type, DateOnly? date = null, Action? onSaved = null)
    {
        if (Company is null) return;
        ArgumentNullException.ThrowIfNull(type);

        // 🔴 CENSUS 5.11 — the same wrap OpenVoucher uses: the caller's own navigation runs FIRST (ShowGateway's
        // ClearSubScreens would discard a preview opened before it), then the printing screen is appended for the
        // voucher THIS screen committed, read off its SavedVoucherId.
        var afterSaved = onSaved ?? ShowGateway;
        InventoryVoucherEntryViewModel? opened = null;
        var entry = new InventoryVoucherEntryViewModel(
            Company, type, _storage,
            onSaved: () =>
            {
                afterSaved();
                if (type.PrintAfterSaving && opened?.SavedVoucherId is { } saved && saved != Guid.Empty)
                    OpenInventoryVoucherPrintingAfterSave(saved);
            },
            onCancelled: BackFromPage,
            date: date);
        opened = entry;
        // RQ-3: a batch-tracked line opens the batch-allocation sub-screen as a cascade column to the right.
        entry.BatchAllocationRequested += (item, godown, qty, isOutward, onCommitted) =>
            ShowBatchAllocation(item, godown, qty, isOutward, onCommitted);
        var title = $"Inventory Voucher Creation — {type.Name}";
        OpenPageColumn(new GatewayColumn(type.Name + " Voucher", entry), Screen.InventoryVoucherEntry, title,
            () => InventoryVoucherEntry = entry);
    }

    // =============================================================== screen: WI-12 Day-Book "Add Voucher" picker

    /// <summary>
    /// WI-12 — Alt+A on the Day Book: opens a voucher-type PICKER listing EVERY active voucher type ("Entering any
    /// type of voucher … from the day book"; Book p.431 "Alt+A → Add a voucher in a report"). The picker is a menu
    /// column appended to the RIGHT of the live Day Book, mirroring <see cref="OpenReportConfig"/>: it does NOT
    /// <see cref="ClearSubScreens"/>, so <see cref="Reports"/> stays bound beneath it (the report is NOT destroyed)
    /// and Esc/Back pops the picker straight back to the same live Day Book. Picking a type opens that voucher over
    /// the Day Book and, on save, returns to a REFRESHED Day Book so the new entry is visible. A no-op unless the
    /// live report is the Day Book. Reusing the cascade's own menu column (not a bespoke page/DataTemplate) keeps
    /// the arrow/Enter navigation and rendering identical to every other submenu — and adds no new layout surface.
    /// </summary>
    public void OpenAddVoucherFromReport()
    {
        if (Company is null || !IsDayBookReport) return;
        // Refuses under ANY column drawn over the Day Book, not just its own (see IsDayBookRowHidden): with the
        // Ctrl+J Exception Reports column — or an Alt+P / Alt+E / Alt+M / Ctrl+H action menu, or the F12 config
        // panel — on top, the seed date would be read off a row the operator cannot see.
        if (IsDayBookRowHidden) return;

        // Seed the new voucher's date from the highlighted Day-Book row (its own voucher's date); resolve it NOW
        // while the report is still bound, before the picker column takes focus.
        var seedDate = ResolveAddVoucherSeedDate();

        // WI-2/WI-9 conflict rule: these rows are the COMPANY'S voucher types (Company.VoucherTypes), including
        // any the user created — not an authored menu. A computed hotkey over user data would paint an arbitrary
        // mid-word red letter on a name nobody at build time has seen, so a bare letter FILTERS here instead.
        var picker = new GatewayColumn("Add Voucher") { Kind = GatewayColumnKind.DataDriven };
        FillAddVoucherPicker(picker, seedDate);

        // Append WITHOUT ClearSubScreens/OpenPageColumn — the Day Book page column survives beneath (Reports stays
        // bound), exactly like the F12 config column sits beside its live report.
        Columns.Add(picker);
        picker.SelectFirstSelectable();
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.AddVoucherPicker;
        ScreenTitle = "Add Voucher";
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// <b>Ctrl+J on the Day Book — open the EXCEPTION REPORTS picker</b> (census 5.2(c), 5.7(c), 5.8).
    ///
    /// <para>Fidelity (R7 / ruling 14). The vendor names both the chord and the whole set: "The Exception Reports
    /// available in the Day Book in TallyPrime are of <b>Optional Vouchers</b>, <b>Cancelled Vouchers</b>, and
    /// <b>Post-Dated Vouchers</b>", reached with <b>Ctrl+J (Exception Reports)</b>
    /// (<c>help.tallysolutions.com/tally-prime/accounting-financial-reports/day-book-tally/</c>). Exactly three
    /// rows are offered and no fourth is invented.</para>
    ///
    /// <para><b>The gap this closes is visibility, not storage.</b> Optional, Cancelled and Post-Dated were all
    /// already settable and already persisted — and all three were invisible: the only surface that listed a
    /// flagged voucher was the Day Book itself, mixed in with every ordinary voucher of the same day. An operator
    /// who marked a voucher Optional and moved on had no screen that would ever tell them it was still Optional,
    /// i.e. still outside the books.</para>
    ///
    /// <para>The picker is APPENDED beside the live Day Book rather than replacing it (the same shape as the
    /// Alt+A Add-Voucher picker and the F12 config column), so <see cref="Reports"/> stays bound beneath and Esc
    /// pops straight back to the book the operator came from.</para>
    /// </summary>
    public void OpenExceptionReportsPicker()
    {
        if (Company is null || !IsDayBookReport) return;
        // Refuses under ANY column drawn over the Day Book (see IsDayBookRowHidden) — its own, so a second one is
        // never stacked; the Alt+A/Alt+I one; and the four action menus, over which this used to fire on a row
        // hidden behind a modal column.
        if (IsDayBookRowHidden) return;

        // The report's OWN period, resolved while the Day Book is still bound, so each register covers exactly
        // the window the operator was looking at. Re-deriving it after the picker takes focus would read the
        // default period instead and silently list a different span than the book beside it.
        var period = Reports!.Period;
        var from = period?.From;
        var to = period?.To;

        var picker = new GatewayColumn("Exception Reports");
        picker.Add(MenuItemViewModel.Header("Exception Reports"));
        foreach (var (label, kind) in new (string, ReportKind)[]
        {
            ("Optional Vouchers", ReportKind.OptionalVouchersRegister),
            ("Cancelled Vouchers", ReportKind.CancelledVouchersRegister),
            ("Post-Dated Vouchers", ReportKind.PostDatedVouchersRegister),
        })
        {
            var chosen = kind;
            picker.Add(new MenuItemViewModel(
                label,
                () => OpenExceptionRegister(chosen, from, to),
                string.Empty,
                isSubItem: true,
                kind: MenuItemKind.Action));
        }

        Columns.Add(picker);
        picker.SelectFirstSelectable();
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.ExceptionReportsPicker;
        ScreenTitle = "Exception Reports";
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// 🔴 <b>True while the live report is one of the FOUR that render a Day-Book row</b> — the Day Book and its
    /// three Ctrl+J exception registers — which is the scope the F4 (Voucher Type) filter is offered in.
    ///
    /// <para>Deliberately NOT <see cref="IsDayBookReport"/>, which is <c>Kind == DayBook</c> only. The three
    /// registers are built by <c>ExceptionVouchers</c> FILTERING <c>DayBook.Build</c>, so the control applies to
    /// them identically — see <see cref="ReportsViewModel.IsDayBookFamily"/> for the whole argument. The two drill
    /// screens are excluded by the same clause <see cref="IsDayBookReport"/> uses, so the chord is inert on a
    /// drilled voucher the way every other report parameter is.</para>
    /// </summary>
    public bool IsDayBookFamilyReport => Reports is { IsDayBookFamily: true }
        && CurrentScreen is not (Screen.LedgerVouchers or Screen.VoucherDetail);

    /// <summary>
    /// <b>F4 (Voucher Type) on the Day-Book family — open the voucher-type FILTER picker</b> (census 11.4 gap (a),
    /// "no voucher-kind filter").
    ///
    /// <para><b>Fidelity (R7 / ruling 14).</b> The vendor names the chord, the button label and the gesture.
    /// Opened by content on 2026-10-09,
    /// <c>help.tallysolutions.com/tally-prime/accounting-financial-reports/day-book-tally/</c>:
    /// <i>"<b>Day Book</b> &gt; <b>F4</b> (Voucher Type), and select the <b>Debit Note</b> voucher type."</i> and
    /// <i>"Press <b>F4</b> (Voucher Type) &gt; <b>Purchase</b>."</i> The vendor's generic report page agrees that
    /// F4 is the per-report context key — <i>"F4 — This button name differs based on the report you are
    /// viewing"</i> (<c>help.tallysolutions.com/working-with-reports/</c>) — so this is F4 being given its
    /// documented meaning on this report, not F4 being taken from somewhere.</para>
    ///
    /// <para>🔴 <b>IT DOES NOT DISPLACE "F4 Contra", AND THE SETTLED KEYBOARD CONTRACT IS THE REASON THAT
    /// MATTERS.</b> F4 is the Contra voucher everywhere else and stays so; <see cref="BuildButtonBar"/> emits
    /// EXACTLY ONE F4 row and branches on <see cref="IsDayBookFamilyReport"/>, which is the identical shape the
    /// F6 Receipt/Monthly split already ships under <see cref="IsLedgerBookPage"/> — and for the identical
    /// mechanical reason stated there: the shell's <c>Fire()</c>/hint lookup takes the FIRST key match, so a
    /// second F4 row would shadow one of the two and the badge would fire the wrong verb. The two contexts are
    /// disjoint (a live report has <see cref="Reports"/> bound; opening a voucher runs <c>ClearSubScreens</c>,
    /// which nulls it), so neither side is rebound.</para>
    ///
    /// <para><b>No row in this column carries a computed hotkey</b> (<c>DataDriven</c>), for the reason the Alt+A
    /// picker records: these rows are the COMPANY'S own voucher types, so a computed hotkey would paint an
    /// arbitrary mid-word letter on a name nobody at build time has seen.</para>
    ///
    /// <para>🔴 <b>CORRECTED 2026-10-09 (A12, wave 45) — THE ORIGINAL SENTENCE CLAIMED "a bare letter FILTERS in
    /// this column rather than activating a row", AND THAT IS FALSE FOR <c>P</c>, <c>E</c>, <c>M</c> AND
    /// <c>W</c>.</b> Measured: with this picker open, <c>P</c> lands on <see cref="Screen.PrintPreview"/>, not on
    /// the filter box. The mechanism, read end to end: this column is pushed by <c>PushMenuColumn</c>, the path
    /// that deliberately does NOT null <see cref="Reports"/>, so <c>IsPrintablePage</c> /
    /// <c>IsExportablePage</c> / <c>IsShareablePage</c> stay TRUE — and
    /// <see cref="IsActionMenuColumn"/> (<c>:3630</c>) names only <c>ChangeViewMenu</c>, <c>PrintMenu</c>,
    /// <c>ExportMenu</c> and <c>ShareMenu</c>, so it does NOT cover this screen. The bare P/E/M/W arms in
    /// <c>MainWindow.axaml.cs</c> therefore match FIRST and swallow the letter — including the initials of
    /// <b>Payment</b> and <b>Purchase</b>, the vendor's own two F4 examples.
    /// <b>NOT FIXED HERE:</b> the repair belongs in that shared predicate, whose NAME would become wrong, and
    /// <c>GatewayColumn.ReservedLetters</c>' own remarks already say "Adding letters to this array is therefore
    /// NOT the fix" — a design call, not a comment fix. The same hole exists on all THREE <c>DataDriven</c>
    /// pickers that sit over a live report (<c>AddVoucherPicker</c>, this one, <c>InsertVoucher</c>), none of
    /// which is in <see cref="IsActionMenuColumn"/>.</para>
    /// </summary>
    public void OpenVoucherTypeFilterPicker()
    {
        if (Company is null || !IsDayBookFamilyReport) return;
        // Refuses under ANY column drawn over the book, for the reason IsDayBookRowHidden gives: with a picker,
        // an F12 panel or one of the four action menus on top, the operator cannot see the list the filter acts on.
        if (IsDayBookRowHidden) return;

        var picker = new GatewayColumn("Voucher Type") { Kind = GatewayColumnKind.DataDriven };
        picker.Add(MenuItemViewModel.Header("Select Voucher Type"));

        // "All Vouchers" is the vendor's own WORDING for the unfiltered book, not an invented label: the Day Book
        // page carries "All Vouchers" — "displays Day Book for all the vouchers, irrespective of the type of
        // voucher" — and DayBook.cs's class summary already cites it. Without a row back to it an F4 press would
        // be a ONE-WAY narrowing, which is the dead-end class, so it is listed FIRST and is where the column's
        // highlight lands.
        // 🔴 CORRECTED 2026-10-09 (A12, wave 45) — MIS-CITATION, RIGHT SUBSTANCE, WRONG CONTROL. This comment used
        // to assert that label is "THE VENDOR'S OWN LABEL" for THIS picker. The words are verbatim on the page but
        // they belong to a DIFFERENT control: Ctrl+B (Basis of Values) > Type of Voucher entries, a three-way of
        // Accounting Entries Only / All Vouchers / Inventory Entries Only ("In Day Book, press Ctrl + B (Basis of
        // Values)"). DayBook.cs cites them correctly as "its view knob"; this comment repurposed them. The F4
        // picker's own vendor grounding is the two F4 sentences quoted on Screen.VoucherTypeFilterPicker; the
        // clear-row itself is OURS, kept for the one-way-narrowing reason above and labelled as ours here.
        picker.Add(new MenuItemViewModel(
            "All Vouchers",
            () => PickVoucherTypeFilter(null, null),
            string.Empty,
            isSubItem: true,
            kind: MenuItemKind.Action));

        // Capture the TYPE, not its base kind — two types can share a base (a second Sales series, a
        // Manufacturing Journal over Stock Journal, a POS till), and the narrowing is per type. This is the same
        // correction PickAddVoucherType records against the Alt+A picker.
        foreach (var type in Company.VoucherTypes.Where(t => t.IsActive).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var chosen = type;
            picker.Add(new MenuItemViewModel(
                type.Name,
                () => PickVoucherTypeFilter(chosen.Id, chosen.Name),
                string.Empty,
                isSubItem: true,
                kind: MenuItemKind.Action));
        }

        PushMenuColumn(picker, Screen.VoucherTypeFilterPicker);
    }

    /// <summary>
    /// A row of the F4 picker was taken: pops the picker column FIRST, then narrows the live report and
    /// re-projects it.
    ///
    /// <para>🔴 <b>The pop comes first on purpose</b>, through the same <see cref="PopMenuColumn"/> path the four
    /// action menus use. <see cref="ReportsViewModel.SetVoucherTypeFilter"/> re-runs the projection, and
    /// <see cref="BuildButtonBar"/> is rebuilt by the pop — so applying while the picker was still on top would
    /// leave the operator reading a re-filtered book from behind a spent column, which is the shape
    /// <c>PopMenuColumn</c>'s own remarks record as a wrong-target defect.</para>
    /// </summary>
    private void PickVoucherTypeFilter(Guid? voucherTypeId, string? voucherTypeName)
    {
        var report = Reports;
        PopMenuColumn(Screen.VoucherTypeFilterPicker);
        report?.SetVoucherTypeFilter(voucherTypeId, voucherTypeName);

        // The column's own caption carries the report title, and the title does not change — but the SUBTITLE
        // does ("— Purchase only"), and the button-bar hint names the active filter, so both are re-synced.
        BuildButtonBar();
    }

    /// <summary>
    /// <b>F6 — Ageing Method</b> (census 11.13 / 11.9, T2-24) over a live Bills Receivable / Payable or Overdue
    /// Receivables / Payables report. Vendor (help.tallysolutions.com/tally-prime/analysis-verification/
    /// outstandings-tally/, opened by content 2026-10-29): <i>"Press F6 (Ageing Method)."</i> then <i>"Select the
    /// appropriate Ageing Methods from Ageing by Bill Date or Ageing by Due Date and press Enter."</i> The two rows
    /// carry those words; the highlight lands on the basis in force. The vendor's next step, <i>"Specify the required
    /// ageing criteria and press Enter."</i>, is built since wave 10 (track gc, IV-305): Enter on a basis opens the
    /// <see cref="OpenAgeingCriteria"/> page column, and Enter there applies basis and windows together.
    /// </summary>
    public void OpenAgeingMethodPicker()
    {
        if (!IsReportContext) return;
        if (Reports is not { SupportsAgeingMethod: true } report) return;
        if (CurrentScreen == Screen.AgeingMethodPicker) return;
        // IV-305: the criteria column is a page over the report, so IsReportContext holds there; a second F6 must not
        // stack a picker over the criteria the operator is still typing.
        if (CurrentScreen == Screen.AgeingCriteria || AgeingCriteria is not null) return;

        var picker = new GatewayColumn("Ageing Method") { Kind = GatewayColumnKind.DataDriven };
        picker.Add(MenuItemViewModel.Header("Select Ageing Method"));
        foreach (var method in new[] { Apex.Ledger.Reports.AgeingMethod.ByBillDate, Apex.Ledger.Reports.AgeingMethod.ByDueDate })
        {
            var chosen = method;
            picker.Add(new MenuItemViewModel(
                ReportsViewModel.AgeingMethodLabel(method),
                () => PickAgeingMethod(chosen),
                string.Empty,
                isSubItem: true,
                kind: MenuItemKind.Action));
        }

        PushMenuColumn(picker, Screen.AgeingMethodPicker);
        // Land on the basis in force, so Enter straight away is a no-change re-apply rather than a silent switch.
        var current = ReportsViewModel.AgeingMethodLabel(report.AgeingMethod);
        for (var i = 0; i < picker.Items.Count; i++)
            if (picker.Items[i].Label == current) { picker.SetSelected(i); break; }
        SyncActiveColumn();
    }

    /// <summary>A row of the F6 picker was taken: pop the picker FIRST (see <see cref="PickVoucherTypeFilter"/>),
    /// then open the ageing criteria for the chosen basis. Nothing re-projects until the criteria are accepted, so
    /// Esc on the criteria leaves both the basis and the windows as they were (IV-305).</summary>
    private void PickAgeingMethod(Apex.Ledger.Reports.AgeingMethod method)
    {
        PopMenuColumn(Screen.AgeingMethodPicker);
        OpenAgeingCriteria(method);
    }

    /// <summary>
    /// <b>F6, step two — the ageing criteria</b> (census 11.13 / 11.9, T2-24; IV-305). Vendor (TallyPrime,
    /// help.tallysolutions.com/tally-prime/analysis-verification/outstandings-tally/, opened by content 2026-11-02):
    /// <i>"Specify the required ageing criteria and press Enter."</i> Pushed as its own page column to the right of
    /// the live report (the Ctrl+B shape), seeded with the windows in force. Refused, with nothing pushed, off the
    /// four F6 views or while another column is drawn over the report.
    /// </summary>
    public void OpenAgeingCriteria(Apex.Ledger.Reports.AgeingMethod method)
    {
        if (!IsReportContext) return;
        if (Reports is not { SupportsAgeingMethod: true } report) return;
        if (AgeingCriteria is not null) return;

        var panel = new AgeingCriteriaViewModel(report, method);
        AgeingCriteria = panel;
        Columns.Add(new GatewayColumn(panel.Title, panel));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.AgeingCriteria;
        ScreenTitle = panel.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// Enter / Ctrl+A on the ageing criteria: hand basis and windows to the report and pop back to it re-aged. A
    /// refused set stays on the panel with the reason, and the report is untouched.
    /// </summary>
    public void ApplyAgeingCriteria()
    {
        if (AgeingCriteria is null) return;
        if (!AgeingCriteria.Accept()) return;
        if (CurrentScreen == Screen.AgeingCriteria) Back();
        BuildButtonBar();
    }

    /// <summary>
    /// Opens one of the three exception registers over the Day Book's own window (census 5.2 / 5.7 / 5.8). The
    /// register's rows carry the Day Book's drill ids, so Enter opens the voucher exactly as it does on the book.
    /// </summary>
    public void OpenExceptionRegister(ReportKind kind, DateOnly? from, DateOnly? to)
    {
        if (Company is null) return;

        var vm = from is { } f && to is { } t
            ? new ReportsViewModel(Company, kind, period: new Apex.Ledger.Reports.PeriodRange(f, t))
            : new ReportsViewModel(Company, kind);
        WireReportDrills(vm);
        OpenPageColumn(new GatewayColumn(vm.Title, vm), Screen.Report, vm.Title, () => Reports = vm);
    }

    /// <summary>
    /// WI-12 — whether a voucher type can be offered as something to ADD from the Day Book, i.e. whether choosing
    /// it actually produces a voucher on the screen the operator is looking at.
    /// <list type="bullet">
    /// <item><b>Attendance</b> never can. Nothing in the product posts a <c>Voucher</c> of that base kind — the
    /// Attendance / Production screen writes <c>AttendanceEntry</c> rows — so offering it would advertise an entry
    /// that cannot be made. The seed row is gone (see <c>SeedVoucherTypes</c>), but a company created before that
    /// still carries a stored Attendance row that a data migration has not removed, so the guard stays.</item>
    /// <item>A <b>Manufacturing Journal</b> type is offered only while the F12 "Set Components (BOM)" config is
    /// on, exactly like its menu row — its screen is gated on that config and would silently not open.</item>
    /// </list>
    /// </summary>
    private bool CanAddFromDayBook(VoucherType type) =>
        type.BaseType != VoucherBaseType.Attendance
        && (!type.IsManufacturingJournal || Company is { SetComponentsBom: true });

    /// <summary>Suffix on an inactive voucher type's row in the Alt+A picker (census 5.6(b), IV-239). Ours.</summary>
    internal const string InactiveTypeSuffix = " (Inactive)";

    /// <summary>
    /// (Re)fills the Alt+A picker column with the company's voucher types. 🔴 <b>Census 5.6(b), wave 8 (IV-239)</b>:
    /// INACTIVE types are now listed too, after the active ones and marked <see cref="InactiveTypeSuffix"/>, and
    /// choosing one asks to activate it (<see cref="AskToActivateAddVoucherType"/>). Vendor, opened by content:
    /// help.tallysolutions.com/accounting-entry-tally/ — <i>"In case the voucher is inactive, you will be prompted to
    /// activate the Memorandum voucher type"</i>; help.tallysolutions.com/tally-prime/accounting/accounting-faq/ —
    /// <i>"TallyPrime prompts you to activate the voucher types"</i>. An inactive type whose own screen is
    /// feature-gated (Job Work / Material with job-order processing off; Payroll with payroll off) is NOT offered:
    /// activating it would open nothing.
    /// </summary>
    private void FillAddVoucherPicker(GatewayColumn picker, DateOnly? seedDate)
    {
        picker.Items.Clear();
        picker.Add(MenuItemViewModel.Header("Select Voucher Type"));
        foreach (var type in Company!.VoucherTypes.Where(t => t.IsActive && CanAddFromDayBook(t)))
        {
            // Capture the TYPE, not its base kind: these rows are the company's own voucher types, and two of
            // them can share a base (a second Sales series, a Manufacturing Journal over Stock Journal, a POS
            // till). Passing the base kind sent the choice through resolution again and opened a DIFFERENT type
            // than the row the operator was standing on.
            var chosen = type;
            picker.Add(new MenuItemViewModel(
                type.Name,
                () => PickAddVoucherType(chosen, seedDate),
                type.DefaultShortcut ?? string.Empty,
                isSubItem: true,
                kind: MenuItemKind.Action));
        }
        foreach (var type in Company.VoucherTypes.Where(t => !t.IsActive && CanAddFromDayBook(t)
                                                              && InactiveTypeScreenIsReachable(t)))
        {
            var chosen = type;
            picker.Add(new MenuItemViewModel(
                type.Name + InactiveTypeSuffix,
                () => AskToActivateAddVoucherType(picker, chosen, seedDate),
                string.Empty,
                isSubItem: true,
                kind: MenuItemKind.Action));
        }
        picker.SelectFirstSelectable();
        // The shell's Menu is a COPY of the active column's rows (SyncActiveColumn), so a refill in place must re-sync
        // or the keys would walk the stale rows.
        if (ReferenceEquals(ActiveColumn, picker)) SyncActiveColumn();
    }

    /// <summary>Whether the screen an inactive type opens is reachable once the type is activated (its family's own
    /// F11 feature is on) — see <see cref="FillAddVoucherPicker"/>.</summary>
    private bool InactiveTypeScreenIsReachable(VoucherType type) => type.BaseType switch
    {
        VoucherBaseType.JobWorkInOrder or VoucherBaseType.JobWorkOutOrder
            or VoucherBaseType.MaterialIn or VoucherBaseType.MaterialOut => Company is { EnableJobOrderProcessing: true },
        VoucherBaseType.Payroll => Company is { PayrollEnabled: true },
        _ => true,
    };

    /// <summary>
    /// 🔴 <b>Census 5.6(b), wave 8 (IV-239) — the activation PROMPT.</b> The picker column is turned, in place, into
    /// a two-row question: <i>Yes - activate and enter</i> activates the type through
    /// <see cref="Apex.Ledger.Services.VoucherTypeService.SetActive"/>, SAVES (rolling the flag back if the save fails), and opens that
    /// type's entry exactly as an active row would; <i>No</i> restores the list. Esc closes the picker as before.
    /// The prompt's wording and its in-column shape are ours; the vendor attests only that a prompt is raised.
    /// </summary>
    private void AskToActivateAddVoucherType(GatewayColumn picker, VoucherType type, DateOnly? seedDate)
    {
        picker.Items.Clear();
        picker.Add(MenuItemViewModel.Header($"'{type.Name}' is inactive. Activate it?"));
        picker.Add(new MenuItemViewModel(
            "Yes - activate and enter",
            () =>
            {
                new Apex.Ledger.Services.VoucherTypeService(Company!).SetActive(type.Id, true);
                try
                {
                    _storage.Save(Company!);
                }
                catch (Exception ex) when (SaveFailure.IsReportable(ex))
                {
                    new Apex.Ledger.Services.VoucherTypeService(Company!).SetActive(type.Id, false);
                    RaiseLifecycleNotice($"Could not activate '{type.Name}': {ex.Message} Nothing was changed.");
                    FillAddVoucherPicker(picker, seedDate);
                    return;
                }
                PickAddVoucherType(type, seedDate);
            },
            string.Empty,
            isSubItem: true,
            kind: MenuItemKind.Action));
        picker.Add(new MenuItemViewModel(
            "No",
            () => FillAddVoucherPicker(picker, seedDate),
            string.Empty,
            isSubItem: true,
            kind: MenuItemKind.Action));
        picker.SelectFirstSelectable();
        // The shell's Menu is a COPY of the active column's rows (SyncActiveColumn), so a refill in place must re-sync
        // or the keys would walk the stale rows.
        if (ReferenceEquals(ActiveColumn, picker)) SyncActiveColumn();
    }

    /// <summary>
    /// WI-12 — a voucher type was chosen in the Day-Book Alt+A picker. Pops the picker column (so the entry opens in
    /// the Day Book's place — one page column, honouring the cascade invariant) and opens THAT TYPE's entry seeded
    /// with <paramref name="seedDate"/>, wiring the post-save action to re-run the Day Book so the new voucher
    /// appears. Routes inventory/order kinds to the inventory entry and the Job-Work / Material / Payroll /
    /// Manufacturing-Journal / POS kinds to their own dedicated screens (those carry no date/refresh override,
    /// matching their existing menu route).
    /// <para>The parameter is the chosen <see cref="VoucherType"/>, not its base kind: two types can share a base
    /// (a second Sales series; a Manufacturing Journal over Stock Journal; a POS Sales type), and re-resolving the
    /// base opened whichever one the resolver preferred rather than the row the operator picked.</para>
    /// </summary>
    private void PickAddVoucherType(VoucherType type, DateOnly? seedDate)
    {
        // Drop the picker menu column so OpenPageColumn's trim leaves exactly one page column (the new voucher,
        // in the Day Book's place). Without this the picker (a menu column) would survive the trim.
        if (CurrentScreen == Screen.AddVoucherPicker && Columns.Count > 0)
            Columns.RemoveAt(Columns.Count - 1);

        // On save, return to a freshly-built Day Book (its projection now includes the just-posted voucher).
        Action refreshDayBook = () => OpenReport(ReportKind.DayBook);

        // Types whose identity means a DIFFERENT SCREEN, not just a different series — checked before the base
        // switch, because each of these shares its base kind with an ordinary type.
        // w8 fix (review ec LOW-1): each dedicated door is handed THE CHOSEN TYPE, so "Yes - activate and enter" on
        // a second series opens that series (its numbering, its flags), not the one the resolver prefers.
        if (type.IsManufacturingJournal) { OpenManufacturingJournal(type); return; }
        if (type.IsPosSales) { OpenPosBilling(type); return; }

        switch (type.BaseType)
        {
            case VoucherBaseType.JobWorkInOrder: OpenJobWorkOrder(JobWorkDirection.In, type); break;
            case VoucherBaseType.JobWorkOutOrder: OpenJobWorkOrder(JobWorkDirection.Out, type); break;
            case VoucherBaseType.MaterialIn: OpenMaterialMovement(VoucherBaseType.MaterialIn, type); break;
            case VoucherBaseType.MaterialOut: OpenMaterialMovement(VoucherBaseType.MaterialOut, type); break;
            // A Payroll voucher is computed on its own screen (period + employees + Compute), never keyed as a
            // bare Dr/Cr grid — which is what routing it through the accounting entry would have given.
            case VoucherBaseType.Payroll: ShowPayrollVoucher(); break;
            default:
                if (VoucherEffects.IsInventoryBaseType(type.BaseType))
                    OpenInventoryVoucher(type, seedDate, refreshDayBook);
                else
                    OpenVoucher(type, seedDate, refreshDayBook);
                break;
        }
    }

    /// <summary>
    /// w8 fix (review ec LOW-1): <paramref name="chosen"/> when it is an ACTIVE type of <paramref name="baseType"/>,
    /// else <c>null</c> (the caller then resolves the base as before). An inactive or mismatched type is never opened.
    /// </summary>
    private static VoucherType? ChosenOfBase(VoucherType? chosen, VoucherBaseType baseType) =>
        chosen is { IsActive: true } && chosen.BaseType == baseType ? chosen : null;

    /// <summary>
    /// WI-12 — the date the Day-Book Alt+A entry defaults to: the highlighted Day-Book row's own voucher date (so an
    /// added voucher lands in the visible period, beside the row the user was on). Falls back to null when no
    /// drillable row is highlighted — the entry VM then keeps its default (last voucher date, else books-begin).
    /// </summary>
    private DateOnly? ResolveAddVoucherSeedDate()
    {
        var row = Reports?.SelectedRow;
        if (row is not null && row.DrillVoucherId != Guid.Empty)
            return Company?.FindVoucher(row.DrillVoucherId)?.Date;
        return null;
    }

    // ==================================== census row 5.5: Alt+I — INSERT a voucher at the highlighted position

    /// <summary>
    /// The anchor an in-flight <b>Insert Voucher</b> is positioned above — the voucher that was highlighted when
    /// Alt+I was pressed. <c>null</c> whenever the picker is an ordinary Alt+A <i>Add</i>, which is exactly what
    /// makes one picker serve both verbs without a second Screen member or a second column shape.
    /// </summary>
    private Guid? _insertAnchorId;

    /// <summary>
    /// <b>Alt+I — insert a voucher into the number series at the highlighted position</b> (census row 5.5).
    ///
    /// <para><b>Fidelity (R7; RULING 14 tier 1).</b> The chord and the verb are the vendor's, verbatim:
    /// <i>"To insert a voucher in a report"</i>
    /// (<c>help.tallysolutions.com/tally-prime/keyboard-shortcuts-tally/</c>), and the Day Book page gives the
    /// gesture — <i>"Select the entry above which you want to insert the transaction, press <b>Alt</b>+<b>I</b>
    /// (Insert Vch)"</i> (<c>help.tallysolutions.com/tally-prime/accounting-financial-reports/day-book-tally/</c>).
    /// What the inserted voucher does to the series is computed by <see cref="VoucherInsertion"/>, whose own
    /// remarks carry the vendor's worked example and the per-method scoping.</para>
    ///
    /// <para>🔴 <b>THE Alt+I COLLISION (owed ruling U-6) IS RESOLVED BY DISJOINT SCOPE, AND NEITHER SIDE IS
    /// REBOUND.</b> The incumbent Alt+I arm is the POS tender-mode toggle, and it is already scoped
    /// <c>&amp;&amp; vm.CurrentScreen == Screen.PosBilling</c> in <c>MainWindow.OnKeyDown</c>. This door is scoped to
    /// the Day Book report. A POS Billing entry screen is not a report and the Day Book is not a POS till, so the
    /// two predicates cannot both be true and no keystroke is taken from a shipped feature. This is EXACTLY the
    /// arbitration already shipped for Alt+A, which serves three different verbs on three disjoint surfaces
    /// (Outstandings settle / Day Book add / POS tax analysis). The chord is claimed in
    /// <see cref="ShellChordTable"/> rather than as a new arm in the key chain, so if the user's ruling lands
    /// differently it is a one-line edit to that predicate. <b>Nothing here pre-empts the ruling</b> — it removes
    /// the reason the ruling was blocking, because there is no longer a contested keystroke.</para>
    ///
    /// <para><b>Returns</b> the same three-valued <see cref="VoucherAlterationRequest"/> as the Alt+2 duplicate
    /// door, for the identical reason: <c>NoVoucherHere</c> must fall through (nothing was chosen, so there is
    /// nothing to say) while <c>Refused</c> must be consumed, because a named sentence is already on the notice
    /// bar and <c>OnCurrentScreenChanged</c> would wipe it on the way past.</para>
    /// </summary>
    public VoucherAlterationRequest RequestInsertVoucherAtHighlight()
    {
        if (Company is null || !IsDayBookReport) return VoucherAlterationRequest.NoVoucherHere;
        // 🔴 ANY column drawn over the Day Book, not just this verb's own (see IsDayBookRowHidden). This
        // exclusion used to name Screen.AddVoucherPicker alone; the Ctrl+J Exception Reports column also leaves
        // Reports bound, so Alt+I under it opened an Insert picker anchored on a row hidden BEHIND the column —
        // and an insert renumbers every voucher after its anchor. It then named two screens and was missed a
        // SECOND time by the four action menus, which is why it now names none: see IsDayBookRowHidden.
        if (IsDayBookRowHidden) return VoucherAlterationRequest.NoVoucherHere;

        // The armed-confirmation gate, copied in effect from the Alt+2 door: an armed Alt+X / Alt+D question
        // names a voucher and is answered by a bare Y, and opening a picker over it would carry the arming into
        // a column that cannot show the question.
        if (IsAcceptPromptOpen)
        {
            RaiseLifecycleNotice(
                "Answer the question on screen first (Y or N) — Alt+I does nothing while it is up.");
            return VoucherAlterationRequest.Refused;
        }

        var row = Reports?.SelectedRow;
        if (row is null || row.DrillVoucherId == Guid.Empty) return VoucherAlterationRequest.NoVoucherHere;
        if (Company.FindVoucher(row.DrillVoucherId) is not { } anchor) return VoucherAlterationRequest.NoVoucherHere;

        OpenInsertVoucherPicker(anchor);
        return VoucherAlterationRequest.Opened;
    }

    /// <summary>
    /// Opens the voucher-type picker for an INSERT above <paramref name="anchor"/> — the same cascade menu column
    /// the Alt+A add picker uses (same Screen member, same column shape, same arrow/Enter navigation), differing
    /// only in its title, the anchor it remembers, and the rows it offers.
    ///
    /// <para>🔴 <b>WHY THE ROW SET IS NARROWER THAN Alt+A's, AND WHY THAT IS A CORRECTNESS GUARD RATHER THAN A
    /// SHORTCUT.</b> <see cref="VoucherInsertion.Plan"/> reasons over <c>Company.Vouchers</c> — the ACCOUNTING
    /// book. Pure-inventory documents (Delivery Note, Stock Journal, Physical Stock, the orders, Material In/Out)
    /// live in the separate <c>Company.InventoryVouchers</c> collection with their own independent number series,
    /// so planning one of those against the accounting book would compute a renumbering from the wrong sequence
    /// and write it onto the wrong documents. They are therefore NOT OFFERED, rather than offered and silently
    /// mis-numbered. The screens that are their own entry flow (POS, Job Work, Material movement, Payroll,
    /// Manufacturing Journal) are excluded for the second reason below. <b>This is a declared gap, labelled as
    /// ours:</b> the vendor's Insert reaches every type its Day Book lists; this build's reaches the accounting
    /// series only, and offering no row is how that is made visible instead of hidden.</para>
    ///
    /// <para>The second reason is the post-save hook. Renumbering must be applied AFTER the newcomer is posted
    /// and only if it is posted at all — an operator who presses Esc must leave the series untouched — so the
    /// insert is carried by the entry screen's <c>onSaved</c> callback. Only <see cref="OpenVoucher"/> takes one;
    /// the dedicated screens do not, and a type routed there would open normally and then quietly fail to
    /// renumber, which is the dead-knob shape this project files as a defect.</para>
    /// </summary>
    private void OpenInsertVoucherPicker(Voucher anchor)
    {
        if (Company is null) return;

        _insertAnchorId = anchor.Id;

        var picker = new GatewayColumn("Insert Voucher") { Kind = GatewayColumnKind.DataDriven };
        picker.Add(MenuItemViewModel.Header("Select Voucher Type"));
        foreach (var type in Company.VoucherTypes.Where(t => t.IsActive && CanInsertFromDayBook(t)))
        {
            var chosen = type;
            picker.Add(new MenuItemViewModel(
                type.Name,
                () => PickInsertVoucherType(chosen, anchor),
                type.DefaultShortcut ?? string.Empty,
                isSubItem: true,
                kind: MenuItemKind.Action));
        }

        // Appended WITHOUT ClearSubScreens/OpenPageColumn so the Day Book survives beneath and Esc pops straight
        // back to the row the operator was standing on — identical to OpenAddVoucherFromReport.
        Columns.Add(picker);
        picker.SelectFirstSelectable();
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.AddVoucherPicker;
        ScreenTitle = "Insert Voucher";
        SyncActiveColumn();
        BuildButtonBar();
    }

    // =============================================================== F3 — Company/Tax Registration (census 6.23)

    /// <summary>The voucher screen's own <see cref="ScreenTitle"/>, held while the F3 registration picker sits
    /// over it so taking a row restores the title the voucher had rather than a reconstruction of it.</summary>
    private string? _voucherTitleBeforeRegistrationPicker;

    /// <summary>
    /// 🔴 <b>Whether the voucher screen's F3 means <i>Tax Registration</i> rather than <i>Change Company</i></b>
    /// — true only on a LIVE voucher-entry screen belonging to a company that actually holds more than one GST
    /// registration (census row 6.23; gap register <b>T2-121(i)</b>).
    ///
    /// <para><b>R7, opened BY CONTENT 2026-10-13.</b> The vendor scopes the instruction itself:
    /// <i>"if you have multiple registrations, press F3 (Company/Tax Registration) and select the registration
    /// under which you want to create the voucher"</i>
    /// (<c>help.tallysolutions.com/tally-prime/gst-regular-sales/gst-sales-tally/</c>). So a
    /// single-registration book keeps F3 = Change Company exactly as it has always been, sees no new
    /// affordance, and is byte-identical (ER-13) — which is also why there is no "All registrations" row here:
    /// a voucher is recorded under ONE registration, and offering "all" would be a number nobody can file.</para>
    ///
    /// <para>⚠️ <b>Scoped to <see cref="Screen.VoucherEntry"/> and NOT to the stock / order / payroll / POS
    /// entry screens, deliberately and as a declared narrowing.</b> Those screens post through
    /// <c>InventoryPostingService</c> / <c>PosBillingViewModel</c> into collections whose own entry paths this
    /// change does not touch, so advertising F3 there would paint a caption over a key that stamps nothing —
    /// the dead-knob shape this project files as a defect. The accounting book is where the GST returns are
    /// folded from, which is why it is the half that ships first.</para>
    /// </summary>
    /// <para>🔴 <b>IT STAYS TRUE WHILE THE PICKER ITSELF IS UP, AND THAT CLAUSE IS A WORK-LOSS GUARD RATHER
    /// THAN A COSMETIC ONE (adversarial review, 2026-10-16).</b> Without
    /// <c>Screen.GstRegistrationPicker</c> here, the button bar rebuilt by
    /// <see cref="OpenVoucherRegistrationPicker"/> fell to the <c>else</c> arm and re-advertised F3 as
    /// <i>Company</i> — so a SECOND press of the very key that opened the picker reached
    /// <see cref="ShowCompanySelect"/>, which runs <c>ClearSubScreens</c> + <c>LeaveCascade</c> and
    /// <b>DESTROYED the half-keyed voucher with no confirmation</b> (measured: <c>VoucherEntry</c> null,
    /// <c>Columns</c> 0). Every other menu column in this shell is INERT on re-press — <c>OpenChangeViewMenu</c>
    /// returns early for exactly that reason — and this one now is too.</para>
    public bool IsVoucherRegistrationSelectable =>
        CurrentScreen is Screen.VoucherEntry or Screen.GstRegistrationPicker
        && VoucherEntry is { CanSelectGstRegistration: true };

    /// <summary>
    /// F3 on a live voucher-entry screen — pushes the <i>Company/Tax Registration</i> picker over the voucher
    /// (census 6.23). The entry column stays in <see cref="Columns"/> beneath it, so Escape lands back on the
    /// half-keyed voucher with every line intact, exactly as the Alt+I picker leaves its Day Book.
    ///
    /// <para>The row set is <c>GstConfig.AllRegistrations</c> — the primary plus the additional ones — and the
    /// currently-selected one is marked, so the operator can see which GSTIN the voucher is about to be issued
    /// under before they commit it.</para>
    /// </summary>
    public void OpenVoucherRegistrationPicker()
    {
        // Re-press is INERT, never a second column and never a route out of the voucher — the same rule
        // OpenChangeViewMenu states. Tested first, because IsVoucherRegistrationSelectable is deliberately true
        // on this screen so the button bar keeps saying "Tax Regn" while the picker is up.
        if (CurrentScreen == Screen.GstRegistrationPicker) return;
        if (Company is null || !IsVoucherRegistrationSelectable || VoucherEntry is not { } entry) return;

        // An ALTERATION cannot move between registrations (the attribution belongs to a filed return). Say so
        // instead of opening a picker whose every row would then be refused one keystroke later.
        if (entry.IsAltering)
        {
            RaiseLifecycleNotice(VoucherEntryViewModel.RegistrationLockedOnAlterationRefusal);
            return;
        }

        // The voucher's OWN title, remembered rather than reconstructed. PickVoucherRegistration used to rebuild
        // it as $"Accounting Voucher Creation — {type.Name}", which is exactly what OpenVoucher sets and so was
        // right for every surface reachable today — but it would silently rewrite the title of any FUTURE door
        // that opens Screen.VoucherEntry under a different one. Remembering it cannot drift.
        _voucherTitleBeforeRegistrationPicker = ScreenTitle;

        var picker = new GatewayColumn("Company/Tax Registration") { Kind = GatewayColumnKind.DataDriven };
        picker.Add(MenuItemViewModel.Header("Select Registration"));
        foreach (var registration in entry.AvailableGstRegistrations)
        {
            var chosen = registration;
            var selected = chosen.Id == entry.SelectedGstRegistrationId;
            picker.Add(new MenuItemViewModel(
                (selected ? "▸ " : "  ") + chosen.Name,
                () => PickVoucherRegistration(chosen),
                chosen.Gstin ?? string.Empty,
                isSubItem: true,
                kind: MenuItemKind.Action));
        }

        // Appended WITHOUT ClearSubScreens/OpenPageColumn so the voucher survives beneath — identical to
        // OpenMoreDetails and OpenInsertVoucherPicker.
        Columns.Add(picker);
        picker.SelectFirstSelectable();
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.GstRegistrationPicker;
        ScreenTitle = "Company/Tax Registration";
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// A registration row was taken in the F3 picker: apply it to the live voucher, drop the column, and land
    /// back on the voucher with the chosen GSTIN named on the notice bar — so the operator is told which
    /// registration the document they are keying will be issued under rather than having to infer it.
    /// </summary>
    private void PickVoucherRegistration(GstRegistration registration)
    {
        if (VoucherEntry is not { } entry) return;

        var refusal = entry.SelectGstRegistration(registration.Id);

        // Drop the picker either way, so a refusal is read against the live voucher rather than over a menu
        // column the operator would then have to dismiss themselves (the Alt+I arm's own rule).
        if (CurrentScreen == Screen.GstRegistrationPicker && Columns.Count > 0)
            Columns.RemoveAt(Columns.Count - 1);
        CurrentScreen = Screen.VoucherEntry;
        ScreenTitle = _voucherTitleBeforeRegistrationPicker ?? ScreenTitle;
        _voucherTitleBeforeRegistrationPicker = null;
        ActiveColumnIndex = Columns.Count - 1;
        SyncActiveColumn();

        // RaiseLifecycleNotice, not Message: the notice bar is what survives the screen change above.
        RaiseLifecycleNotice(refusal ?? $"Recording under {entry.GstRegistrationCaption}.");
        BuildButtonBar();
    }

    /// <summary>
    /// Whether a voucher type can be INSERTED from the Day Book — i.e. whether it posts through the accounting book
    /// that <see cref="VoucherInsertion"/> plans over AND opens through <see cref="OpenVoucher"/>, which is the
    /// only entry door carrying the post-save hook the renumbering needs. See
    /// <see cref="OpenInsertVoucherPicker"/> for why each exclusion is a correctness guard.
    /// </summary>
    private bool CanInsertFromDayBook(VoucherType type) =>
        CanAddFromDayBook(type)
        && !VoucherEffects.IsInventoryBaseType(type.BaseType)
        && type.BaseType != VoucherBaseType.Payroll
        && !type.IsManufacturingJournal
        && !type.IsPosSales;

    /// <summary>
    /// A voucher type was chosen in the Alt+I picker: plan the insertion, refuse it by name if the plan is
    /// refused, otherwise open that type's entry seeded with the anchor's date and apply the renumbering on save.
    ///
    /// <para>🔴 <b>THE PLAN IS COMPUTED HERE AND RE-COMPUTED NOWHERE.</b> Every target and every new number is
    /// read from the immutable plan inside <see cref="VoucherInsertion.Apply"/>; see that method's remarks for
    /// why re-deriving <c>n → n+1</c> in place would cascade an earlier write into a later read.</para>
    ///
    /// <para>🔴 <b>ORDER OF THE TWO WRITES, AND THE TRANSIENT DUPLICATE IT AVOIDS.</b> The newcomer is posted by
    /// the entry screen first and takes <c>max + 1</c> from the ordinary numbering path. The successors are then
    /// shifted up, which would move the topmost of them onto <c>max + 1</c> — the number the newcomer is holding
    /// — so the newcomer is moved DOWN onto its planned number BEFORE the shift is applied, never after. The book
    /// therefore never holds two vouchers of the type on one number, not even between two statements.</para>
    /// </summary>
    private void PickInsertVoucherType(VoucherType type, Voucher anchor)
    {
        if (Company is null) return;

        var plan = VoucherInsertion.Plan(Company, type, anchor);

        // Drop the picker column either way, so the refusal is read against the live Day Book rather than over a
        // menu column the operator would then have to dismiss themselves.
        if (CurrentScreen == Screen.AddVoucherPicker && Columns.Count > 0)
            Columns.RemoveAt(Columns.Count - 1);

        if (!plan.IsAllowed)
        {
            _insertAnchorId = null;
            CurrentScreen = Screen.Report;
            ScreenTitle = Reports?.Title ?? ScreenTitle;
            ActiveColumnIndex = Columns.Count - 1;
            SyncActiveColumn();
            // RaiseLifecycleNotice, not Message: the notice bar is what survives the screen change above, and the
            // refusal is the whole point of the keystroke.
            RaiseLifecycleNotice(plan.Refusal!);
            BuildButtonBar();
            return;
        }

        // The ids of this series BEFORE the newcomer is posted. The newcomer is then the one id that is not in
        // this set — exact, and independent of what number the ordinary numbering path chose for it. Resolving it
        // by "highest number of the type" instead would be wrong the moment the shift below moves an existing
        // voucher onto that same number.
        var before = Company.Vouchers.Where(v => v.TypeId == type.Id).Select(v => v.Id).ToHashSet();

        OpenVoucher(type, anchor.Date, onSaved: () =>
        {
            ApplyPendingInsertion(plan, type.Id, before);
            OpenReport(ReportKind.DayBook);
        });
    }

    /// <summary>
    /// Applies a computed insertion to the book the moment its voucher has been posted: moves the newcomer onto
    /// its planned number, shifts the successors, and persists. A no-op for a plan that rewrites nothing (an
    /// append, or a method that does not renumber), so the ordinary Add path is untouched.
    ///
    /// <para><b>The newcomer is identified by set difference against <paramref name="idsBefore"/></b> — the ids
    /// of the series captured before the entry screen opened — rather than by "the highest number of the type".
    /// The latter is wrong precisely when this method does its work, because the shift lands an existing voucher
    /// on that same number.</para>
    /// </summary>
    /// <param name="plan">The insertion computed before the entry screen opened. Never re-derived.</param>
    /// <param name="typeId">The inserted voucher's type — the series the newcomer belongs to.</param>
    /// <param name="idsBefore">Ids of that series before the newcomer was posted.</param>
    private void ApplyPendingInsertion(VoucherInsertionPlan plan, Guid typeId, HashSet<Guid> idsBefore)
    {
        _insertAnchorId = null;
        if (Company is null || !plan.RewritesExistingNumbers) return;

        var newcomer = Company.Vouchers
            .FirstOrDefault(v => v.TypeId == typeId && !idsBefore.Contains(v.Id));

        // Nothing was actually posted (the save was abandoned in a way that still ran the hook): leave the series
        // exactly as it was. Renumbering to make room for a voucher that does not exist would open a real GAP in
        // a statutory series, which is the defect this row exists to avoid.
        if (newcomer is null) return;

        newcomer.Number = plan.InsertedNumber;
        VoucherInsertion.Apply(Company, plan);
        _storage.Save(Company);
    }

    // =============================================================== screen: ledger master

    /// <summary>Opens the Ledger-creation master (Create → Ledger / Alt+C) as a page column.</summary>
    public void ShowLedgerMaster()
    {
        if (Company is null) return;

        var master = new LedgerMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Ledger Creation", master), Screen.LedgerMaster,
            "Ledger Creation", () => LedgerMaster = master);
    }

    /// <summary>
    /// Opens the accounting-Group creation master (Masters → Create → Group; WI-7) as a page column: create a
    /// custom group (e.g. "Salary Payable") under a chosen parent, with the nature derived read-only from that
    /// parent. This is what "Create → Group" opens — it previously mis-routed to Ledger Creation.
    /// </summary>
    public void ShowAccountGroupMaster()
    {
        if (Company is null) return;

        var master = new AccountGroupMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Group Creation", master), Screen.AccountGroupMaster,
            "Group Creation", () => AccountGroupMaster = master);
    }

    // =============================================================== screen: multi-master create (W2-20)

    /// <summary>
    /// W2-20 (census 2.12) — opens the <b>Multi Ledger Creation</b> grid (Masters → Create → Multi Masters →
    /// Multi Ledger): many ledgers typed into one grid and created in a single all-or-nothing pass, instead of
    /// one screen per ledger. See <see cref="MultiMasterCreateViewModel"/> for the vendor grounding and for the
    /// two divergences labelled as ours.
    /// </summary>
    public void ShowMultiLedgerCreate() => ShowMultiMaster(MultiMasterKind.Ledger, MultiMasterMode.Create);

    /// <summary>W2-20 — opens the <b>Multi Group Creation</b> grid (Masters → Create → Multi Masters → Multi Group).</summary>
    public void ShowMultiGroupCreate() => ShowMultiMaster(MultiMasterKind.AccountGroup, MultiMasterMode.Create);

    /// <summary>
    /// WBB-1 (the multi-stock-item clause of census row 3.3) — opens the <b>Multi Stock Item Creation</b> grid.
    /// The vendor's own screen name, quoted on <see cref="MultiMasterKind"/>.
    /// </summary>
    public void ShowMultiStockItemCreate() => ShowMultiMaster(MultiMasterKind.StockItem, MultiMasterMode.Create);

    /// <summary>WBB-1 (census 2.12) — opens the <b>Multi Godown Creation</b> grid.</summary>
    public void ShowMultiGodownCreate() => ShowMultiMaster(MultiMasterKind.Godown, MultiMasterMode.Create);

    /// <summary>WBB-1 (census 2.12) — opens the <b>Multi Cost Centre Creation</b> grid.</summary>
    public void ShowMultiCostCentreCreate() => ShowMultiMaster(MultiMasterKind.CostCentre, MultiMasterMode.Create);

    /// <summary>WBB-1 (census 2.12) — opens the <b>Multi Ledger Alteration</b> grid.</summary>
    public void ShowMultiLedgerAlter() => ShowMultiMaster(MultiMasterKind.Ledger, MultiMasterMode.Alter);

    /// <summary>WBB-1 (census 2.12) — opens the <b>Multi Group Alteration</b> grid.</summary>
    public void ShowMultiGroupAlter() => ShowMultiMaster(MultiMasterKind.AccountGroup, MultiMasterMode.Alter);

    /// <summary>WBB-1 (census 2.12) — opens the <b>Multi Stock Item Alteration</b> grid.</summary>
    public void ShowMultiStockItemAlter() => ShowMultiMaster(MultiMasterKind.StockItem, MultiMasterMode.Alter);

    /// <summary>WBB-1 (census 2.12) — opens the <b>Multi Godown Alteration</b> grid.</summary>
    public void ShowMultiGodownAlter() => ShowMultiMaster(MultiMasterKind.Godown, MultiMasterMode.Alter);

    /// <summary>WBB-1 (census 2.12) — opens the <b>Multi Cost Centre Alteration</b> grid.</summary>
    public void ShowMultiCostCentreAlter() => ShowMultiMaster(MultiMasterKind.CostCentre, MultiMasterMode.Alter);

    /// <summary>
    /// Opens one Multi Masters grid in a new cascade column.
    ///
    /// <para>The tree INSTANCE is captured and refreshed, the same shape <see cref="ShowLedgerAlter"/> and
    /// <see cref="ShowAccountGroupAlter"/> use. <c>ChartOfAccounts</c> is read into a local BEFORE
    /// <c>OpenPageColumn</c>, which runs <c>ClearSubScreens</c> and nulls the property; a
    /// <c>() =&gt; ChartOfAccounts?.Refresh()</c> closure would silently never fire. It is null when the grid was
    /// opened from the Create cascade instead, and the null-conditional makes that the no-op it should be.</para>
    ///
    /// <para>🔴 <b>AND THE REPORTED SYMPTOM THIS REPLACED <c>onChanged: () =&gt; { }</c> FOR DOES NOT ACTUALLY
    /// REPRODUCE — measured, and recorded here rather than claimed as a fix.</b> A wave-1 review read this as a
    /// live defect: escape back from the grid to a Chart of Accounts still showing the OLD names, "which reads
    /// as a failed save". It cannot happen on the current column model. <c>OpenPageColumn</c> keeps <b>at most
    /// one page column, always the rightmost</b>, and the Chart of Accounts IS a page column — so opening this
    /// grid trims it away entirely rather than leaving it beneath. Escape therefore returns to the root menu,
    /// not to a stale tree, and the next Chart of Accounts is a fresh view model read off the live company.
    /// Proved by mutation: reverting this argument to <c>() =&gt; { }</c> leaves
    /// <c>MultiMasterAlterRollbackTests</c> wholly green. The wiring is kept because it matches the two sibling
    /// routes exactly and is the right behaviour the moment a page column is ever allowed to survive beneath
    /// another — but it is <b>consistency, not a repaired defect</b>, and saying otherwise would be the kind of
    /// overstated closure this project has had to strike before.</para>
    /// </summary>
    private void ShowMultiMaster(MultiMasterKind kind, MultiMasterMode mode)
    {
        if (Company is null) return;

        var tree = ChartOfAccounts;
        var grid = new MultiMasterCreateViewModel(
            kind, mode, Company, _storage, onChanged: () => tree?.Refresh());
        OpenPageColumn(new GatewayColumn(grid.Title, grid), Screen.MultiMasterCreate,
            grid.Title, () => MultiMasterCreate = grid);
    }

    /// <summary>
    /// 🔴 <b>Alt+H — Multi-Masters</b>, the vendor's own door, which this application left unbound.
    ///
    /// <para><b>R7 — ATTESTED.</b> <c>help.tallysolutions.com/tally-prime/charts-of-accounts-tally/</c>: "<i>press
    /// <b>Alt+H</b> (Multi-Masters) &gt; <b>Multi Create</b> and press <b>Enter</b></i>", and "<i>press <b>Alt+H</b>
    /// (Multi-Masters) &gt; <b>Multi Alter</b> &gt; press <b>Enter</b></i>". The godowns page uses the identical
    /// wording from the same screen. Census row 2.12 recorded the chord as unbound and it was: the only
    /// <c>Key.H</c> arms in the shell were Ctrl+H change-mode.</para>
    ///
    /// <para><b>Scoped to the Chart of Accounts</b> — the one screen the vendor documents it on — and a quiet
    /// no-op everywhere else, exactly like <see cref="OpenExceptionReports"/>. Opening the grids stays possible
    /// through the Create cascade too, so the chord ADDS the vendor's route rather than replacing ours.</para>
    ///
    /// <para><b>Our divergence, labelled:</b> the vendor's menu offers two rows and takes the master FAMILY from
    /// whichever Chart of Accounts the operator is standing in. Our Chart of Accounts is one accounting tree
    /// holding groups and ledgers together, so there is no single family to infer — the column therefore names the
    /// family on every row, under a header per verb. Payroll families (Employees, Employee Groups) are attested on
    /// the vendor's page and deliberately absent: Area 7 is out of scope by user rulings 29+30.</para>
    /// </summary>
    public void OpenMultiMasters()
    {
        if (!IsChartOfAccountsScreen) return;
        if (CurrentScreen == Screen.MultiMastersMenu) return;   // a re-press must not stack a second column

        var column = new GatewayColumn("Multi Masters");

        column.Add(MenuItemViewModel.Header("Multi Create"));
        column.Add(Row("Multi Ledger Creation", ShowMultiLedgerCreate));
        column.Add(Row("Multi Group Creation", ShowMultiGroupCreate));
        column.Add(Row("Multi Stock Item Creation", ShowMultiStockItemCreate));
        column.Add(Row("Multi Godown Creation", ShowMultiGodownCreate));
        if (CostCentresFeatureOn) column.Add(Row("Multi Cost Centre Creation", ShowMultiCostCentreCreate));

        column.Add(MenuItemViewModel.Header("Multi Alter"));
        column.Add(Row("Multi Ledger Alteration", ShowMultiLedgerAlter));
        column.Add(Row("Multi Group Alteration", ShowMultiGroupAlter));
        column.Add(Row("Multi Stock Item Alteration", ShowMultiStockItemAlter));
        column.Add(Row("Multi Godown Alteration", ShowMultiGodownAlter));
        if (CostCentresFeatureOn) column.Add(Row("Multi Cost Centre Alteration", ShowMultiCostCentreAlter));

        PushMenuColumn(column, Screen.MultiMastersMenu);

        // Each row POPS this menu before opening its grid, for the reason PopMenuColumn documents: the grid is
        // opened by OpenPageColumn, which binds the page to the TOP column, and leaving the menu on top would
        // bind it under a spent column the operator can never get back to.
        MenuItemViewModel Row(string label, Action open) => new(
            label,
            () => { PopMenuColumn(Screen.MultiMastersMenu); open(); },
            string.Empty,
            isSubItem: true,
            kind: MenuItemKind.Action);
    }

    // =============================================================== screen: chart of accounts

    /// <summary>
    /// Opens the Ledger master in <b>Alter</b> mode over an existing ledger (WI-3) — the same form as Create,
    /// pre-filled, saving against the ledger's stable Guid so a rename applies retroactively to all history.
    /// Reached by Enter on a ledger row of the Chart of Accounts. A no-op if the id does not resolve.
    /// </summary>
    /// <summary>
    /// WI-3 — Enter on the Chart of Accounts: opens the highlighted row's master for <b>alteration</b>. A ledger
    /// row opens Ledger Alteration; a group row opens Group Alteration. A no-op when nothing is highlighted, so
    /// Enter on an untouched tree does nothing rather than opening an arbitrary account.
    /// </summary>
    public void AlterHighlightedChartRow()
    {
        if (ChartOfAccounts?.HighlightedRow is not { } row) return;

        if (row.LedgerId is { } ledgerId) ShowLedgerAlter(ledgerId);
        else if (row.GroupId is { } groupId) ShowAccountGroupAlter(groupId);
    }

    public void ShowLedgerAlter(Guid ledgerId)
    {
        if (Company is null) return;

        // Capture the tree INSTANCE, not the property: OpenPageColumn below runs ClearSubScreens, which nulls
        // ChartOfAccounts, so a `() => ChartOfAccounts?.Refresh()` closure would silently never fire and the tree
        // would keep showing the OLD name — which reads as a failed save.
        var tree = ChartOfAccounts;
        var master = LedgerMasterViewModel.ForAlter(
            Company, _storage, ledgerId, onChanged: () => tree?.Refresh());
        if (master is null) return;

        OpenPageColumn(new GatewayColumn("Ledger Alteration", master), Screen.LedgerMaster,
            "Ledger Alteration", () => LedgerMaster = master);
    }

    /// <summary>
    /// Opens the accounting-Group master in <b>Alter</b> mode over an existing group (WI-3): rename, re-alias or
    /// re-parent, with the nature re-derived and cascaded to every descendant. Reached by Enter on a group row of
    /// the Chart of Accounts. A no-op if the id does not resolve.
    /// </summary>
    public void ShowAccountGroupAlter(Guid groupId)
    {
        if (Company is null) return;

        var tree = ChartOfAccounts;   // captured for the same reason as ShowLedgerAlter — see the note there.
        var master = AccountGroupMasterViewModel.ForAlter(
            Company, _storage, groupId, onChanged: () => tree?.Refresh());
        if (master is null) return;

        OpenPageColumn(new GatewayColumn("Group Alteration", master), Screen.AccountGroupMaster,
            "Group Alteration", () => AccountGroupMaster = master);
    }

    /// <summary>
    /// Opens the Chart of Accounts (Masters → Chart of Accounts) as a page column: the group hierarchy with
    /// sub-groups nested/indented under their primary parent and ledgers under their group.
    /// <para>WI-3: the tree is no longer read-only. Up/Down move a row highlight and Enter drills into the
    /// highlighted master's <b>Alteration</b> screen — a ledger row opens Ledger Alteration, a group row opens
    /// Group Alteration. This is the entry point CA audit point 5 asked for ("Editing in Ledger should be allowed
    /// in the chart of accounts after the creation of Ledger … keyboard logic for the chart of accounts").</para>
    /// </summary>
    public void ShowChartOfAccounts()
    {
        if (Company is null) return;

        var chart = new ChartOfAccountsViewModel(Company);
        OpenPageColumn(new GatewayColumn("Chart of Accounts", chart), Screen.ChartOfAccounts,
            "Chart of Accounts", () => ChartOfAccounts = chart);
    }

    // =============================================================== screen: cost masters

    /// <summary>Opens the Cost-Category creation master (Masters → Create → Cost Category) as a page column.</summary>
    public void ShowCostCategoryMaster()
    {
        if (Company is null) return;

        var master = new CostCategoryMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Cost Category Creation", master), Screen.CostCategoryMaster,
            "Cost Category Creation", () => CostCategoryMaster = master);
    }

    /// <summary>Opens the Cost-Centre creation master (Masters → Create → Cost Centre) as a page column.</summary>
    public void ShowCostCentreMaster()
    {
        if (Company is null) return;

        var master = new CostCentreMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Cost Centre Creation", master), Screen.CostCentreMaster,
            "Cost Centre Creation", () => CostCentreMaster = master);
    }

    /// <summary>Opens the Budget creation master (Masters → Create → Budget) as a page column.</summary>
    public void ShowBudgetMaster()
    {
        if (Company is null) return;

        var master = new BudgetMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Budget Creation", master), Screen.BudgetMaster,
            "Budget Creation", () => BudgetMaster = master);
    }

    /// <summary>Opens the Scenario creation master (Masters → Create → Scenario) as a page column.</summary>
    public void ShowScenarioMaster()
    {
        if (Company is null) return;

        var master = new ScenarioMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Scenario Creation", master), Screen.ScenarioMaster,
            "Scenario Creation", () => ScenarioMaster = master);
    }

    /// <summary>
    /// Opens the Currency creation master (Masters → Create → Currency) as a page column: create a foreign
    /// <b>Currency</b> (symbol / formal name / decimals) and dated <b>Rates of Exchange</b> (standard /
    /// selling / buying) for it, both persisted (catalog §2/§20 Multi-currency).
    /// </summary>
    public void ShowCurrencyMaster()
    {
        if (Company is null) return;

        var master = new CurrencyMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Currency Creation", master), Screen.CurrencyMaster,
            "Currency Creation", () => CurrencyMaster = master);
    }

    // =============================================================== screen: inventory masters

    /// <summary>Opens the Stock-Group creation master (Masters → Create → Inventory Masters → Stock Group).</summary>
    public void ShowStockGroupMaster()
    {
        if (Company is null) return;

        var master = new StockGroupMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Stock Group Creation", master), Screen.StockGroupMaster,
            "Stock Group Creation", () => StockGroupMaster = master);
    }

    /// <summary>Opens the Stock-Category creation master (Masters → Create → Inventory Masters → Stock Category).</summary>
    public void ShowStockCategoryMaster()
    {
        if (Company is null) return;

        var master = new StockCategoryMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Stock Category Creation", master), Screen.StockCategoryMaster,
            "Stock Category Creation", () => StockCategoryMaster = master);
    }

    /// <summary>Opens the Unit-of-Measure creation master (Masters → Create → Inventory Masters → Unit).</summary>
    /// <summary>
    /// Opens the <b>Voucher Type</b> master (W2-03; census 2.4) as a page column over the cascade — the route
    /// Masters → Create → Voucher Type takes, and the only route in this application that can reconfigure a
    /// voucher type or flip its <see cref="Apex.Ledger.Domain.VoucherType.IsActive"/> flag.
    /// </summary>
    public void ShowVoucherTypeMaster()
    {
        if (Company is null) return;
        var master = new VoucherTypeMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Voucher Type Creation", master), Screen.VoucherTypeMaster,
            "Voucher Type Creation", () => VoucherTypeMaster = master);
    }

    public void ShowUnitMaster()
    {
        if (Company is null) return;

        var master = new UnitMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Unit Creation", master), Screen.UnitMaster,
            "Unit Creation", () => UnitMaster = master);
    }

    /// <summary>Opens the Godown creation master (Masters → Create → Inventory Masters → Godown).</summary>
    public void ShowGodownMaster()
    {
        if (Company is null) return;

        var master = new GodownMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Godown Creation", master), Screen.GodownMaster,
            "Godown Creation", () => GodownMaster = master);
    }

    /// <summary>Opens the Stock-Item creation master (Masters → Create → Inventory Masters → Stock Item).</summary>
    /// <summary>
    /// WI-3 — Ctrl+Enter on the Stock Item master's <b>existing-items</b> list: opens the highlighted item for
    /// <b>alteration</b>. Returns false (and does nothing) on any other screen, or when no row is highlighted, so
    /// the key stays free everywhere else.
    ///
    /// <para>This is the ENTRY POINT <see cref="StockItemMasterViewModel.ForAlter"/> was missing. The Chart of
    /// Accounts is an accounts surface — its rows carry a LedgerId or a GroupId and nothing else — so the natural
    /// home for altering an inventory master is the inventory master's own list of what already exists, which is
    /// the surface the operator is already looking at after creating an item.</para>
    /// </summary>
    public bool AlterHighlightedStockItemRow()
    {
        if (!IsStockItemMasterScreen) return false;
        if (StockItemMaster!.HighlightedRow is not { } row) return false;

        ShowStockItemAlter(row.StockItemId);
        return true;
    }

    /// <summary>
    /// Census 3.13 — Ctrl+Enter on the Stock Group master's <b>existing-groups</b> list opens the highlighted
    /// group for <b>alteration</b>. Returns false (and does nothing) on any other screen, or when no row is
    /// highlighted, so the chord stays free everywhere else.
    ///
    /// <para>This route did not exist in any form: the Stock Group master shipped Create-only, so a stock group's
    /// name, parent and — now — its GST rung could be set once and never corrected. That mattered the moment the
    /// GST block became capturable, because <c>MasterAncestry.NearestStockGroupGst</c> reads that rung at
    /// transaction time.</para>
    /// </summary>
    public bool AlterHighlightedStockGroupRow()
    {
        if (!IsStockGroupMasterScreen) return false;
        if (StockGroupMaster!.HighlightedRow is not { } row) return false;

        ShowStockGroupAlter(row.StockGroupId);
        return true;
    }

    /// <summary>
    /// Opens the Stock Group master in <b>Alter</b> mode over an existing group (census 3.13): the same form
    /// pre-filled, saving against the group's stable Guid so a rename follows every item and child group that
    /// references it. A no-op if the id does not resolve.
    /// </summary>
    public void ShowStockGroupAlter(Guid groupId)
    {
        if (Company is null) return;

        var master = StockGroupMasterViewModel.ForAlter(Company, _storage, groupId, onChanged: () => { });
        if (master is null) return;

        OpenPageColumn(new GatewayColumn("Stock Group Alteration", master), Screen.StockGroupMaster,
            "Stock Group Alteration", () => StockGroupMaster = master);
    }

    /// <summary>
    /// Opens the Stock Item master in <b>Alter</b> mode over an existing item (WI-3): the same form pre-filled,
    /// saving against the item's stable Guid so a rename follows every historical inventory entry. A no-op if the
    /// id does not resolve.
    /// </summary>
    public void ShowStockItemAlter(Guid itemId)
    {
        if (Company is null) return;

        var master = StockItemMasterViewModel.ForAlter(Company, _storage, itemId, onChanged: () => { });
        if (master is null) return;
        master.OpenComponentsBom = ShowComponentsBomForItem;   // census 3.9: "Alter Components (BOM)"

        OpenPageColumn(new GatewayColumn("Stock Item Alteration", master), Screen.StockItemMaster,
            "Stock Item Alteration", () => StockItemMaster = master);
    }

    public void ShowStockItemMaster()
    {
        if (Company is null) return;

        var master = new StockItemMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Stock Item Creation", master), Screen.StockItemMaster,
            "Stock Item Creation", () => StockItemMaster = master);
    }

    /// <summary>
    /// Opens the Batch / Lot creation master (Masters → Create → Inventory Masters → Batch; Phase 6 Cluster 1)
    /// as a page column. A no-op unless the company flag "Maintain Batch-wise details" is on (RQ-52), so the
    /// screen can never be reached on a non-batch company.
    /// </summary>
    public void ShowBatchMaster()
    {
        if (Company is null) return;
        if (!Company.MaintainBatchwiseDetails) return;   // gated by the F11 company flag (RQ-52)

        var master = new BatchMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Batch Creation", master), Screen.BatchMaster,
            "Batch / Lot Creation", () => BatchMaster = master);
    }

    /// <summary>
    /// Opens the batch-allocation sub-screen (Phase 6 Cluster 1; RQ-3) for an inventory-voucher line as a page
    /// column to the right of the voucher screen. Called after item + godown + qty are known on a line whose
    /// item Maintains-in-Batches. The sub-screen defaults its selection via the engine's FEFO/FIFO
    /// <see cref="Apex.Ledger.Services.BatchStockService.DefaultIssueSelection"/> for an outward line and warns
    /// (never blocks) on an expired/near-expiry batch. A no-op unless the company flag is on.
    /// </summary>
    public void ShowBatchAllocation(
        StockItem item, Godown godown, decimal quantity, bool isOutward,
        Action<System.Collections.Generic.IReadOnlyList<BatchAllocation>>? onCommitted = null)
    {
        if (Company is null || item is null || godown is null) return;
        if (!Company.MaintainBatchwiseDetails || !item.MaintainInBatches) return;

        var asOf = AccountBooksAsOf();
        var sub = new BatchAllocationViewModel(Company, item, godown, quantity, asOf, isOutward,
            onCommitted: onCommitted);
        // The sub-screen sits to the RIGHT of the live voucher column (do NOT trim the voucher page): push it as
        // its own cascading column, mirroring the F12-panel-over-report pattern, so the voucher stays beneath.
        ClearSubScreens();
        BatchAllocation = sub;
        Columns.Add(new GatewayColumn(sub.Title, sub));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.BatchAllocation;
        ScreenTitle = sub.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// Opens the Bill-of-Materials creation master (Masters → Create → Inventory Masters → Bill of Materials;
    /// Phase 6 Cluster 2; RQ-9) as a page column. A no-op unless the F12 config "Set Components (BOM)" is on
    /// (RQ-10/RQ-52), so the screen can never be reached on a non-BOM company.
    /// </summary>
    public void ShowBomMaster()
    {
        if (Company is null) return;
        if (!Company.SetComponentsBom) return;   // gated by the F12 config (RQ-10/RQ-52)

        var master = new BomMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Bill of Materials Creation", master), Screen.BomMaster,
            "Bill of Materials Creation", () => BomMaster = master);
    }

    /// <summary>
    /// Census 3.9 — the target of the Stock Item Alteration screen's <i>Alter Components (BOM)</i> option. Opens the
    /// <b>Stock Item Multi Components (M BOM)</b> name list for the item (<see cref="BomNameListViewModel"/>):
    /// <i>"In the Stock Item Multi Components (M BOM) screen, enter the name of the new BOM and press Enter."</i>
    /// (help.tallysolutions.com/tally-prime/inventory-in-manufacturing/manage-inventory-in-manufacturing-tally/,
    /// opened BY CONTENT 2026-10-26). Enter there goes on to the components screen through
    /// <see cref="OpenBomFromNameList"/>.
    /// <para>🔴 This used to open the item's FIRST BOM by name directly (the old IV-186 shape), which left an item's
    /// second and later BOMs unalterable anywhere and gave no way to add a further BOM from the item.</para>
    /// A no-op while the BOM feature is off.
    /// </summary>
    public void ShowComponentsBomForItem(Guid itemId)
    {
        if (Company is null) return;
        if (!Company.SetComponentsBom) return;   // gated by the same F12 config as every BOM surface
        if (Company.FindStockItem(itemId) is null) return;

        var list = new BomNameListViewModel(Company, itemId);
        OpenPageColumn(new GatewayColumn(list.Caption, list), Screen.BomNameList, list.Caption,
            () => BomNameList = list);
    }

    /// <summary>
    /// Census 3.9 — Enter (or Ctrl+A) on the M BOM name list. A listed or typed EXISTING name opens the components
    /// screen over THAT BOM for an in-place alteration (<see cref="BomMasterViewModel.ForAlter"/>, id kept; saved
    /// through <c>BomService.AlterBom</c>); a new name opens the creation screen with the item fixed as the
    /// finished good and the name filled in. Returns false (leaving the list up, its message set) when there is
    /// nothing to open.
    /// </summary>
    public bool OpenBomFromNameList()
    {
        if (Company is null || CurrentScreen != Screen.BomNameList || BomNameList is not { } list) return false;
        if (list.Choose() is not { } choice) return false;

        BomMasterViewModel master;
        switch (choice)
        {
            case BomNameChoice.AlterExisting alter:
                if (BomMasterViewModel.ForAlter(Company, _storage, alter.BomId, onChanged: () => { }) is not { } m)
                {
                    list.Message = "That BOM no longer exists.";
                    return false;
                }
                master = m;
                break;
            case BomNameChoice.CreateNew create:
                if (BomMasterViewModel.ForNewBomOfItem(Company, _storage, list.StockItemId, create.Name,
                        onChanged: () => { }) is not { } fresh)
                {
                    list.Message = "That stock item no longer exists.";
                    return false;
                }
                master = fresh;
                break;
            default:
                return false;
        }

        // 🔴 Census 3.9 (IV-227): the components screen is STACKED beside the list rather than replacing it, the
        // shape the batch-allocation sub-screen uses beside its voucher, so Escape after a create or an alteration
        // returns to the M BOM list (BindPageColumn re-binds and re-reads it) instead of dropping to the menu.
        StackPageColumn(list, new GatewayColumn(master.Caption, master), Screen.BomMaster, master.Caption,
            () => { BomNameList = list; BomMaster = master; });
        return true;
    }

    /// <summary>
    /// Census 3.9 — appends <paramref name="pageColumn"/> to the RIGHT of the live page <paramref name="beneath"/>
    /// instead of replacing it, trimming only what sat to the right of that page. <paramref name="bind"/> must bind
    /// EVERY page that stays in the cascade (the invariant <see cref="RehydratePageFromRightmostColumn"/> states:
    /// a column still in <see cref="Columns"/> is bound). Escape pops back to <paramref name="beneath"/>.
    /// </summary>
    private void StackPageColumn(object beneath, GatewayColumn pageColumn, Screen screen, string title, Action bind)
    {
        var at = IndexOfColumnHosting(beneath);
        if (at < 0) return;
        TrimColumnsAfter(at);
        ClearSubScreens();
        bind();
        Columns.Add(pageColumn);
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = screen;
        ScreenTitle = title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// Census 3.9 — <b>Ctrl+C (Copy BoM)</b> on the Stock Item Components (BOM) screen: <i>"In the Stock Item
    /// Components (BOM) screen, press Ctrl+C (Copy BoM)."</i>, then <i>"In the Copy BoM Details screen, select the
    /// stock item and component of BoM."</i> (help.tallysolutions.com/tally-prime/inventory-in-manufacturing/manage-inventory-in-manufacturing-tally/,
    /// opened BY CONTENT 2026-10-29). Stacks the Copy BoM Details screen beside the components screen; Escape there
    /// returns to it with nothing copied. Returns false when not on the components screen.
    /// </summary>
    public bool OpenCopyBom()
    {
        if (Company is null || CurrentScreen != Screen.BomMaster || BomMaster is not { } master) return false;
        var copy = new CopyBomDetailsViewModel(Company, master.EditingBomId, master.SelectedFinishedGood?.Id);
        var list = BomNameList;
        StackPageColumn(master, new GatewayColumn(copy.Title, copy), Screen.CopyBomDetails, copy.Title, () =>
        {
            if (list is not null && IndexOfColumnHosting(list) >= 0) BomNameList = list;
            BomMaster = master;
            CopyBomDetails = copy;
        });
        return true;
    }

    /// <summary>
    /// Census 3.9 — Enter / Ctrl+A on the Copy BoM Details screen. Enter on the Stock Item field moves to Component
    /// of BOM; Enter there (or Ctrl+A from either field) copies the chosen BOM's lines into the components screen
    /// beneath (<see cref="BomMasterViewModel.CopyComponentsFrom"/>) and pops back to it. Nothing is saved here.
    /// </summary>
    public bool ApplyCopyBom(bool viaAcceptChord = false)
    {
        if (CurrentScreen != Screen.CopyBomDetails || CopyBomDetails is not { } copy || BomMaster is not { } master)
            return false;
        var source = viaAcceptChord ? copy.AcceptAsIs() : copy.Accept();
        if (source is null) return false;
        master.CopyComponentsFrom(source);
        BackFromPage();
        return true;
    }

    /// <summary>
    /// Opens the Price Level creation master (Masters → Create → Inventory Masters → Price Level; Phase 6 slice 5;
    /// RQ-26) as a page column. A no-op unless the F11 flag "Enable multiple Price Levels" is on (RQ-52), so the
    /// screen can never be reached on a non-price-level company.
    /// </summary>
    public void ShowPriceLevelsMaster()
    {
        if (Company is null) return;
        if (!Company.EnableMultiplePriceLevels) return;   // gated by the F11 company flag (RQ-52)

        var master = new PriceLevelsViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Price Level Creation", master), Screen.PriceLevelsMaster,
            "Price Level Creation", () => PriceLevels = master);
    }

    /// <summary>
    /// Opens the Price List creation master (Masters → Create → Inventory Masters → Price List; Phase 6 slice 5;
    /// RQ-27) as a page column. A no-op unless the F11 flag "Enable multiple Price Levels" is on (RQ-52).
    /// </summary>
    public void ShowPriceListsMaster()
    {
        if (Company is null) return;
        if (!Company.EnableMultiplePriceLevels) return;   // gated by the F11 company flag (RQ-52)

        var master = new PriceListsViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Price List Creation", master), Screen.PriceListsMaster,
            "Price List Creation", () => PriceLists = master);
    }

    /// <summary>
    /// Opens the Reorder Levels master (Masters → Create → Inventory Masters → Reorder Levels; Phase 6 slice 6;
    /// RQ-32..RQ-35) as a page column: define a reorder level + minimum order quantity per Stock Item / Group /
    /// Category, each figure Simple or Advanced (Alt+S / Alt+V). Always available (no F11 gate — a company with no
    /// definitions falls back to the legacy per-item fields, ER-13).
    /// </summary>
    public void ShowReorderLevelsMaster()
    {
        if (Company is null) return;

        var master = new ReorderLevelsViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Reorder Levels", master), Screen.ReorderLevelsMaster,
            "Reorder Levels", () => ReorderLevels = master);
    }

    // =============================================================== screen: manufacturing journal

    /// <summary>
    /// Opens the Manufacturing-Journal voucher-entry screen (Vouchers → Inventory Vouchers → Manufacturing
    /// Journal; Alt+F7; Phase 6 Cluster 2; RQ-11/RQ-12/RQ-13/RQ-15) as a page column. Resolves the company's
    /// Manufacturing-Journal voucher type — creating one via
    /// <see cref="Apex.Ledger.Services.ManufacturingJournalService.CreateManufacturingJournalType"/> if none
    /// exists yet (RQ-11) — then hosts the entry screen that posts through the engine. A no-op unless the F12
    /// config "Set Components (BOM)" is on (RQ-10/RQ-52).
    /// </summary>
    public void OpenManufacturingJournal(VoucherType? chosen = null)
    {
        if (Company is null) return;
        if (!Company.SetComponentsBom) return;   // gated by the F12 config (RQ-10/RQ-52)

        var service = new Apex.Ledger.Services.ManufacturingJournalService(Company);
        // w8 fix (review ec LOW-1): the Alt+A picker's chosen Manufacturing Journal type wins over the first one.
        var type = (chosen is { IsManufacturingJournal: true, IsActive: true } ? chosen : null)
                   ?? Company.VoucherTypes.FirstOrDefault(t => t.IsManufacturingJournal);
        if (type is null)
        {
            // Create the Manufacturing-Journal voucher type on first use (RQ-11), avoiding a name clash.
            var name = "Manufacturing Journal";
            var n = 1;
            while (Company.VoucherTypes.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
                name = $"Manufacturing Journal {++n}";
            try
            {
                type = service.CreateManufacturingJournalType(name);
                _storage.Save(Company);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                Message = ex.Message;
                return;
            }
        }

        var entry = new ManufacturingJournalEntryViewModel(
            Company, type, _storage,
            onSaved: ShowGateway,
            onCancelled: BackFromPage);
        var title = $"Manufacturing Journal — {type.Name}";
        OpenPageColumn(new GatewayColumn(type.Name + " Voucher", entry), Screen.ManufacturingJournalEntry, title,
            () => ManufacturingJournalEntry = entry);
    }

    // =============================================================== screen: job work (slice 8)

    /// <summary>
    /// Opens the Job Work In/Out Order voucher-entry screen (Vouchers → Other Vouchers → Job Work In/Out Order;
    /// F10; Phase 6 slice 8; RQ-45/RQ-47/RQ-50) as a page column. Resolves the seeded Job Work In/Out Order
    /// voucher type on the current company (activated by the F11 feature). A no-op unless the F11 feature
    /// "Enable Job Order Processing" is on (RQ-45/RQ-52), so the screen can never be reached with the feature off.
    /// </summary>
    public void OpenJobWorkOrder(JobWorkDirection direction, VoucherType? chosen = null)
    {
        if (Company is null) return;
        if (!Company.EnableJobOrderProcessing) return;   // gated by the F11 feature (RQ-45/RQ-52)

        var baseType = direction == JobWorkDirection.In
            ? VoucherBaseType.JobWorkInOrder
            : VoucherBaseType.JobWorkOutOrder;
        // w8 fix (review ec LOW-1): the Day-Book Alt+A picker passes the ROW the operator chose (and may just have
        // activated); re-resolving the base would open whichever series the resolver prefers instead.
        var type = ChosenOfBase(chosen, baseType) ?? VoucherTypeResolver.ResolveForEntry(Company, baseType);
        if (type is null)
        {
            Message = VoucherTypeResolver.NoActiveTypeMessage(Company, baseType);
            return;
        }

        // 🔴 CENSUS 5.11 wave 8 (IV-238) — "Print voucher after saving" was IGNORED on this creation door. The
        // same wrap OpenInventoryVoucher uses: navigate first, then route the voucher THIS screen committed through
        // the inventory printing door (which states by name that a job work order has no printed document here).
        JobWorkOrderEntryViewModel? openedOrder = null;
        var entry = new JobWorkOrderEntryViewModel(
            Company, type, direction, _storage,
            onSaved: () =>
            {
                ShowGateway();
                if (type.PrintAfterSaving && openedOrder?.SavedVoucherId is { } saved && saved != Guid.Empty)
                    OpenInventoryVoucherPrintingAfterSave(saved);
            },
            onCancelled: BackFromPage);
        openedOrder = entry;
        var title = $"Job Work Order Creation — {type.Name}";
        OpenPageColumn(new GatewayColumn(type.Name + " Voucher", entry), Screen.JobWorkOrderEntry, title,
            () => JobWorkOrderEntry = entry);
    }

    /// <summary>
    /// Opens the Material In/Out movement voucher-entry screen (Vouchers → Other Vouchers → Material In/Out; F10;
    /// Phase 6 slice 8; RQ-46/RQ-48/RQ-49/RQ-50) as a page column. Resolves the seeded Material In/Out voucher
    /// type (activated by the F11 feature, carrying "Use for Job Work" and — for Material In — "Allow
    /// Consumption"). A no-op unless the F11 feature "Enable Job Order Processing" is on (RQ-45/RQ-52).
    /// </summary>
    public void OpenMaterialMovement(VoucherBaseType baseType, VoucherType? chosen = null)
    {
        if (Company is null) return;
        if (!Company.EnableJobOrderProcessing) return;   // gated by the F11 feature (RQ-45/RQ-52)
        if (baseType is not (VoucherBaseType.MaterialIn or VoucherBaseType.MaterialOut)) return;

        var type = ChosenOfBase(chosen, baseType) ?? VoucherTypeResolver.ResolveForEntry(Company, baseType);
        if (type is null)
        {
            Message = VoucherTypeResolver.NoActiveTypeMessage(Company, baseType);
            return;
        }

        // 🔴 CENSUS 5.11 wave 8 (IV-238) — the Material In / Material Out creation door, wired as above.
        MaterialMovementEntryViewModel? openedMovement = null;
        var entry = new MaterialMovementEntryViewModel(
            Company, type, _storage,
            onSaved: () =>
            {
                ShowGateway();
                if (type.PrintAfterSaving && openedMovement?.SavedVoucherId is { } saved && saved != Guid.Empty)
                    OpenInventoryVoucherPrintingAfterSave(saved);
            },
            onCancelled: BackFromPage);
        openedMovement = entry;
        var title = $"Material Movement Creation — {type.Name}";
        OpenPageColumn(new GatewayColumn(type.Name + " Voucher", entry), Screen.MaterialMovementEntry, title,
            () => MaterialMovementEntry = entry);
    }

    // =============================================================== screen: POS billing (slice 7)

    /// <summary>
    /// Opens the POS Billing voucher-entry screen (Vouchers → Other Vouchers → POS Billing; catalog §11; Phase 6
    /// slice 7 RQ-38..RQ-44) as a page column. A POS bill is a Sales item-invoice with a tender split — it posts
    /// through a <b>POS-flagged Sales</b> voucher type (RQ-38). Resolves that type, creating a user-defined
    /// "Sales (POS)" type on first use (POS types are user-created, not seeded — mirroring the Manufacturing
    /// Journal), then hosts the entry that posts through the engine. When the POS config's print-after-save is on
    /// the retail receipt opens in a Print-Preview column after Accept (RQ-44).
    /// </summary>
    public void OpenPosBilling(VoucherType? chosen = null)
    {
        if (Company is null) return;

        // w8 fix (review ec LOW-1): the Alt+A picker's chosen POS type wins over "the first active one".
        var type = (chosen is { IsPosSales: true, IsActive: true } ? chosen : null)
                   ?? Company.VoucherTypes.FirstOrDefault(t => t.IsPosSales && t.IsActive)
                   ?? Company.VoucherTypes.FirstOrDefault(t => t.IsPosSales);
        if (type is null)
        {
            var name = "Sales (POS)";
            var n = 1;
            while (Company.VoucherTypes.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
                name = $"Sales (POS) {++n}";
            type = new VoucherType(Guid.NewGuid(), name, VoucherBaseType.Sales, useForPos: true,
                posConfig: new PosConfig
                {
                    DefaultTitle = "Retail Invoice",
                    Message1 = "Thank you for shopping with us!",
                    Declaration = "Goods once sold are subject to the store's return policy.",
                });
            Company.AddVoucherType(type);
            _storage.Save(Company);
        }

        PosReceiptData? pending = null;
        var entry = new PosBillingViewModel(
            Company, type, _storage,
            onSaved: () =>
            {
                if (pending is { } r) { var rr = r; pending = null; OpenPosReceiptPreview(rr); }
                else ShowGateway();
            },
            onCancelled: BackFromPage);
        entry.PrintReceiptRequested += r => pending = r;

        var title = $"POS Billing — {type.Name}";
        OpenPageColumn(new GatewayColumn(type.Name + " — POS", entry), Screen.PosBilling, title,
            () => PosBilling = entry);
    }

    /// <summary>Replaces the POS entry column with a Print-Preview column showing the just-posted retail receipt (RQ-44).</summary>
    private void OpenPosReceiptPreview(PosReceiptData receipt)
    {
        ClearSubScreens();
        if (Columns.Count > 0 && !Columns[^1].IsMenu) Columns.RemoveAt(Columns.Count - 1);
        var preview = new PrintPreviewViewModel(receipt);
        PrintPreview = preview;
        Columns.Add(new GatewayColumn(preview.Title, preview));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.PrintPreview;
        ScreenTitle = preview.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>True while the POS Billing entry page is active (drives the Alt+I / Alt+A button-bar actions).</summary>
    public bool IsPosBillingEntry => CurrentScreen == Screen.PosBilling;

    /// <summary>Alt+I — toggles the in-progress POS bill between Single and Multi tender mode (both ways, RQ-42).</summary>
    public void TogglePosPaymentMode()
    {
        if (CurrentScreen == Screen.PosBilling) PosBilling?.TogglePaymentMode();
    }

    /// <summary>Alt+A — surfaces the per-rate tax analysis for the in-progress POS bill (RQ-53).</summary>
    public void ShowPosTaxAnalysis()
    {
        if (CurrentScreen == Screen.PosBilling) PosBilling?.ShowTaxAnalysis();
    }

    // =============================================================== screen: statutory (GST config)

    /// <summary>
    /// Opens the company GST-configuration page (F11 Features → GST; Masters → Statutory → GST) as a page
    /// column: an Enable-GST toggle, the GSTIN (validated, auto-filling the Home State), Home State/UT,
    /// registration type and return periodicity. Enabling calls the engine (seeds slabs + creates the six
    /// tax ledgers) and persists (catalog §12; phase4 slice 4c).
    /// </summary>
    public void ShowGstConfig()
    {
        if (Company is null) return;

        var page = new GstConfigViewModel(Company, _storage, onChanged: BuildButtonBar);
        OpenPageColumn(new GatewayColumn("GST — Statutory", page), Screen.GstConfig,
            "GST — Statutory Configuration", () => GstConfig = page);
    }

    /// <summary>
    /// Opens the <b>GST Rate Setup</b> bulk-maintenance page (Statutory → GST Rate Setup; Phase 9 slice 1;
    /// plan.md C-6 / DP-24 / RQ-24) as a page column: the dated GST 2.0 rate-history + Compensation-Cess windows,
    /// a one-click "seed the GST 2.0 defaults" action, and add-a-window forms for mass HSN/rate maintenance. A no-op
    /// unless GST is enabled (the menu item is itself gated on <see cref="Company.GstEnabled"/>).
    /// </summary>
    public void ShowGstRateSetup()
    {
        if (Company is not { GstEnabled: true }) return;

        var page = new GstRateSetupViewModel(Company, _storage, onChanged: BuildButtonBar);
        OpenPageColumn(new GatewayColumn("GST Rate Setup", page), Screen.GstRateSetup,
            "GST Rate Setup — Dated Rates & Cess", () => GstRateSetup = page);
    }

    /// <summary>
    /// Opens the <b>CMP-08</b> composition quarterly-statement report (Reports → Statutory Reports → Composition
    /// Returns → CMP-08; Phase 9 slice 3; RQ-16) as a page column: a read-only projection over the pure
    /// <see cref="Cmp08"/> engine for a chosen FY + quarter. A no-op unless the company is a Composition dealer (the
    /// menu item + open path are gated on <see cref="IsCompositionDealer"/>), so a Regular company never reaches it
    /// (ER-13).
    /// </summary>
    public void OpenCmp08Report()
    {
        if (Company is null || !IsCompositionDealer) return;

        var page = new Cmp08ReportViewModel(Company);
        OpenPageColumn(new GatewayColumn("CMP-08", page), Screen.Cmp08Report,
            "Form CMP-08 — Composition Quarterly Statement", () => Cmp08Report = page);
    }

    /// <summary>
    /// Opens the <b>GSTR-4</b> composition annual-return report (Reports → Statutory Reports → Composition Returns →
    /// GSTR-4; Phase 9 slice 3; RQ-16) as a page column: a read-only projection over the pure <see cref="Gstr4"/>
    /// engine for a chosen financial year. A no-op unless the company is a Composition dealer (ER-13).
    /// </summary>
    public void OpenGstr4Report()
    {
        if (Company is null || !IsCompositionDealer) return;

        var page = new Gstr4ReportViewModel(Company);
        OpenPageColumn(new GatewayColumn("GSTR-4", page), Screen.Gstr4Report,
            "Form GSTR-4 — Composition Annual Return", () => Gstr4Report = page);
    }

    // ---- Advanced-GST report screens (Phase 9 UI-1; RQ-17). Each opens a read-only page column projecting its pure
    // engine; all are gated on a Regular GST dealer (a Composition / GST-off company never reaches them, ER-13). ----

    /// <summary>
    /// Opens the <b>GSTR-9</b> annual return (Reports → Statutory Reports → Annual Returns → GSTR-9).
    /// A no-op unless the company is a Regular GST dealer.
    ///
    /// <para>🔴 <b>W-BJ — RE-HOMED off <c>Screen.Gstr9Report</c> (since removed) onto
    /// <see cref="ReportKind.Gstr9AnnualReturn"/>, and this opener is the ONE door, so the menu row, any
    /// button and the Ctrl+H saved view all land on the same surface.</b> A page <c>Screen</c> leaves
    /// <see cref="Reports"/> null, and that switches off F2 as-of, Alt+F2 period, the F12 configuration panel,
    /// Alt+F12 sort/filter, Ctrl+H saved views and the report's own Enter-drill simultaneously.
    /// <b>Vendor-attested, opened by content 2026-10-18:</b>
    /// <c>help.tallysolutions.com/tally-prime/gstr-9-9c/file-gstr-9-tally/</c> says
    /// <i>"Press F2 (Period) and set it to the relevant financial year."</i> — so the period control is the
    /// reference product's own gesture on this report, and the dedicated page had no F2 at all.</para>
    ///
    /// <para>⚠️ <b>What this does NOT hand back, stated so the claim is not overstated: print and export.</b>
    /// Those were never off here — <see cref="Gstr9ReportViewModel"/> implements
    /// <c>IMasterListExportSource</c>, which <c>IsPrintablePage</c>'s third arm already reached. The page's own
    /// financial-year ComboBox is what LEAVES, replaced by F2 / Alt+F2.</para>
    /// </summary>
    public void OpenGstr9Report()
    {
        if (Company is null || !RegularGstDealerFeatureOn) return;
        OpenReport(ReportKind.Gstr9AnnualReturn);
    }

    /// <summary>
    /// Opens the <b>GSTR-9C</b> reconciliation statement (Reports → Statutory Reports → Annual Returns →
    /// GSTR-9C). A no-op unless the company is a Regular GST dealer.
    ///
    /// <para>🔴 <b>W-BJ — RE-HOMED off <c>Screen.Gstr9cReport</c> (since removed) onto
    /// <see cref="ReportKind.Gstr9cReconciliation"/>, for the reason <see cref="OpenGstr9Report"/> gives.
    /// Vendor-attested on its own page, opened by content 2026-10-18:</b>
    /// <c>help.tallysolutions.com/file-gstr-9c-tally/</c> carries the identical sentence
    /// <i>"Press F2 (Period) and set it to the relevant financial year."</i></para>
    /// </summary>
    public void OpenGstr9cReport()
    {
        if (Company is null || !RegularGstDealerFeatureOn) return;
        OpenReport(ReportKind.Gstr9cReconciliation);
    }

    /// <summary>
    /// Opens the <b>GSTR-6</b> Input Service Distributor return (Reports → Statutory Reports → GST Returns (Advanced)
    /// → GSTR-6 (ISD); census row 6.24). A no-op unless the company actually holds a registration of type
    /// <see cref="GstRegistrationType.InputServiceDistributor"/> — GSTR-6 is filed by an ISD and by nobody else
    /// (§39(4) of the CGST Act), so a company that has never created one never reaches this page and its Gateway is
    /// byte-identical to before the slice (ER-13).
    /// </summary>
    public void OpenGstr6Report()
    {
        if (Company is null || !HasIsdRegistration) return;
        var page = new Gstr6ReportViewModel(Company);
        OpenPageColumn(new GatewayColumn("GSTR-6 (ISD)", page), Screen.Gstr6Report,
            "Form GSTR-6 — Input Service Distributor Return", () => Gstr6Report = page);
    }

    /// <summary>
    /// Opens the <b>GST offline return files</b> page (Reports → Statutory Reports → GST Returns (Advanced) → Offline
    /// Return Files (JSON) for a Regular dealer; → Composition Returns → Offline Return Files (JSON) for a Composition
    /// dealer). This is the ONLY route to <see cref="Apex.Ledger.Io.GstReturnJson"/> — before W2-06 that writer had zero
    /// production callers, so the file a dealer uploads could not be produced at all (census row 6.10 / T1-11).
    /// <paramref name="preselect"/> opens the page already on one form. That is how the "GSTR-9A" menu row reaches
    /// census row 6.13 — and it is all it does: a menu row that dispatches onto this shared page, NOT a GSTR-9A report
    /// page of its own. Row 6.13 therefore moves ABSENT → <b>PARTIAL</b>; it is not closed.
    /// A no-op unless GST is enabled — a GST-off company has no return to file (ER-13).
    /// </summary>
    public void OpenGstOfflineReturns(GstOfflineReturnKind? preselect = null)
    {
        if (Company is null || Company.Gst is not { Enabled: true }) return;
        var page = new GstOfflineReturnsViewModel(Company, preselect);
        if (page.Returns.Count == 0) return;   // no return form applies to this registration type
        OpenPageColumn(new GatewayColumn("Offline Return Files", page), Screen.GstOfflineReturns,
            "GST Offline Return Files (JSON)", () => GstOfflineReturns = page);
    }

    /// <summary>
    /// Opens the <b>Electronic Ledgers</b> report (Reports -> Statutory Reports -> GST Returns (Advanced) -> Electronic Ledgers).
    /// A no-op unless the company is a Regular GST dealer (ER-13).
    ///
    /// <para>🔴 <b>W-BJ2 — RE-HOMED off <see cref="Screen.ElectronicLedgersReport"/> onto
    /// <see cref="ReportKind.ElectronicLedgers"/>, and this opener is the ONE door, so the menu row and the Ctrl+H
    /// saved view land on the same surface.</b> A page <c>Screen</c> leaves <see cref="Reports"/> null, and
    /// that switches off F2 as-of, Alt+F2 period, the F12 configuration panel, Ctrl+H saved views and the
    /// report's own Enter-drill simultaneously; this page offered a financial-year ComboBox in place of the
    /// period control. <b>Grounded on the vendor's general report contract, opened by content 2026-10-20:</b>
    /// <c>help.tallysolutions.com/tally-prime/keyboard-shortcuts/keyboard-shortcuts-tally-prime/</c> gives
    /// <c>F2</c> as <i>"To change the date of voucher entry or date/period for reports"</i>. No vendor page we
    /// have opened names this report's period gesture specifically, so the claim is the general one and is
    /// written that way deliberately.</para>
    ///
    /// <para>⚠️ <b>What this does NOT hand back: print and export.</b> Those were never off here —
    /// <see cref="ElectronicLedgersReportViewModel"/> already implements <c>IMasterListExportSource</c>, which
    /// <c>IsPrintablePage</c>'s third arm reached. What LEAVES is the page's financial-year ComboBox,
    /// replaced by F2 / Alt+F2 — and the re-homed report is built FROM this page's own snapshot, so it is
    /// cell-for-cell what the page showed.</para>
    /// </summary>
    public void OpenElectronicLedgersReport()
    {
        if (Company is null || !RegularGstDealerFeatureOn) return;
        OpenReport(ReportKind.ElectronicLedgers);
    }

    /// <summary>
    /// Opens the <b>ITC Set-Off (Rule 88A) projection</b> report (Reports -> Statutory Reports -> GST Returns (Advanced) -> ITC Set-Off).
    /// A no-op unless the company is a Regular GST dealer (ER-13).
    ///
    /// <para>🔴 <b>W-BJ2 — RE-HOMED off <see cref="Screen.ItcSetOffReport"/> onto
    /// <see cref="ReportKind.ItcSetOffProjection"/>, and this opener is the ONE door, so the menu row and the Ctrl+H
    /// saved view land on the same surface.</b> A page <c>Screen</c> leaves <see cref="Reports"/> null, and
    /// that switches off F2 as-of, Alt+F2 period, the F12 configuration panel, Ctrl+H saved views and the
    /// report's own Enter-drill simultaneously; this page offered a financial-year ComboBox in place of the
    /// period control. <b>Grounded on the vendor's general report contract, opened by content 2026-10-20:</b>
    /// <c>help.tallysolutions.com/tally-prime/keyboard-shortcuts/keyboard-shortcuts-tally-prime/</c> gives
    /// <c>F2</c> as <i>"To change the date of voucher entry or date/period for reports"</i>. No vendor page we
    /// have opened names this report's period gesture specifically, so the claim is the general one and is
    /// written that way deliberately.</para>
    ///
    /// <para>⚠️ <b>What this does NOT hand back: print and export.</b> Those were never off here —
    /// <see cref="ItcSetOffReportViewModel"/> already implements <c>IMasterListExportSource</c>, which
    /// <c>IsPrintablePage</c>'s third arm reached. What LEAVES is the page's financial-year ComboBox,
    /// replaced by F2 / Alt+F2 — and the re-homed report is built FROM this page's own snapshot, so it is
    /// cell-for-cell what the page showed.</para>
    /// </summary>
    public void OpenItcSetOffReport()
    {
        if (Company is null || !RegularGstDealerFeatureOn) return;
        OpenReport(ReportKind.ItcSetOffProjection);
    }

    /// <summary>Opens the <b>ITC Reversal</b> display-only view (Reports → Statutory Reports → GST Returns (Advanced) →
    /// ITC Reversal; Phase 9 UI-1). A no-op unless the company is a Regular GST dealer.</summary>
    public void OpenItcReversalReport()
    {
        if (Company is null || !IsRegularGstDealer) return;
        var page = new ItcReversalReportViewModel(Company);
        OpenPageColumn(new GatewayColumn("ITC Reversal", page), Screen.ItcReversalReport,
            "ITC Reversal — outstanding balance & candidates", () => ItcReversalReport = page);
    }

    /// <summary>Opens the <b>GSTR-2B Reconciliation</b> report (Reports → Statutory Reports → GST Returns (Advanced) →
    /// GSTR-2B Reconciliation; Phase 9 UI-1). A no-op unless the company is a Regular GST dealer.</summary>
    public void OpenGstr2bReconReport()
    {
        if (Company is null || !IsRegularGstDealer) return;
        var page = new Gstr2bReconReportViewModel(Company);
        OpenPageColumn(new GatewayColumn("GSTR-2B Reconciliation", page), Screen.Gstr2bReconReport,
            "GSTR-2B Reconciliation", () => Gstr2bReconReport = page);
    }

    /// <summary>Opens the <b>ITC Gate</b> advisory report (Reports → Statutory Reports → GST Returns (Advanced) → ITC
    /// Gate; Phase 9 UI-1). A no-op unless the company is a Regular GST dealer.</summary>
    public void OpenItcGateReport()
    {
        if (Company is null || !IsRegularGstDealer) return;
        var page = new ItcGateReportViewModel(Company);
        OpenPageColumn(new GatewayColumn("ITC Gate", page), Screen.ItcGateReport,
            "ITC Gate — §16(2)(aa) / §17(5)", () => ItcGateReport = page);
    }

    /// <summary>
    /// Opens the <b>QRMP / IFF Cadence</b> report (Reports -> Statutory Reports -> GST Returns (Advanced) -> QRMP / IFF).
    /// A no-op unless the company is a Regular GST dealer (ER-13).
    ///
    /// <para>🔴 <b>W-BJ2 — RE-HOMED off <see cref="Screen.QrmpReport"/> onto
    /// <see cref="ReportKind.QrmpIffCadence"/>, and this opener is the ONE door, so the menu row and the Ctrl+H
    /// saved view land on the same surface.</b> A page <c>Screen</c> leaves <see cref="Reports"/> null, and
    /// that switches off F2 as-of, Alt+F2 period, the F12 configuration panel, Ctrl+H saved views and the
    /// report's own Enter-drill simultaneously; this page offered a financial-year ComboBox in place of the
    /// period control. <b>Grounded on the vendor's general report contract, opened by content 2026-10-20:</b>
    /// <c>help.tallysolutions.com/tally-prime/keyboard-shortcuts/keyboard-shortcuts-tally-prime/</c> gives
    /// <c>F2</c> as <i>"To change the date of voucher entry or date/period for reports"</i>. No vendor page we
    /// have opened names this report's period gesture specifically, so the claim is the general one and is
    /// written that way deliberately.</para>
    ///
    /// <para>⚠️ <b>What this does NOT hand back: print and export.</b> Those were never off here —
    /// <see cref="QrmpReportViewModel"/> already implements <c>IMasterListExportSource</c>, which
    /// <c>IsPrintablePage</c>'s third arm reached. What LEAVES is the page's financial-year ComboBox,
    /// replaced by F2 / Alt+F2 — and the re-homed report is built FROM this page's own snapshot, so it is
    /// cell-for-cell what the page showed.</para>
    /// </summary>
    public void OpenQrmpReport()
    {
        if (Company is null || !RegularGstDealerFeatureOn) return;
        OpenReport(ReportKind.QrmpIffCadence);
    }

    /// <summary>Opens the <b>GST Amendments</b> (GSTR-1/3B) report (Reports → Statutory Reports → GST Returns
    /// (Advanced) → GST Amendments; Phase 9 UI-1). A no-op unless the company is a Regular GST dealer.</summary>
    public void OpenGstAmendmentsReport()
    {
        if (Company is null || !IsRegularGstDealer) return;
        var page = new GstAmendmentsReportViewModel(Company);
        OpenPageColumn(new GatewayColumn("GST Amendments", page), Screen.GstAmendmentsReport,
            "GSTR-1 / 3B Amendments", () => GstAmendmentsReport = page);
    }

    /// <summary>Opens the <b>e-Invoice / e-Way Status</b> listing (Reports → Statutory Reports → GST Returns
    /// (Advanced) → e-Invoice / e-Way Status; Phase 9 UI-1). A no-op unless the company is a Regular GST dealer.</summary>
    public void OpenEInvoiceEWayStatusReport()
    {
        if (Company is null || !IsRegularGstDealer) return;
        var page = new EInvoiceEWayStatusReportViewModel(Company);
        OpenPageColumn(new GatewayColumn("e-Invoice / e-Way Status", page), Screen.EInvoiceEWayStatusReport,
            "e-Invoice / e-Way Status", () => EInvoiceEWayStatusReport = page);
    }

    /// <summary>Opens the <b>IMS — Accept / Reject / Pending</b> action screen (Reports → Statutory Reports → GST
    /// Actions → IMS; Phase 9 UI-2). Opening it posts NOTHING — only an explicit Accept/Reject/Pending/Clear on the
    /// page records an IMS action. A no-op unless the company is a Regular GST dealer (ER-13).</summary>
    public void OpenImsActions()
    {
        if (Company is null || !IsRegularGstDealer) return;
        var page = new ImsActionsViewModel(Company, _storage, onChanged: BuildButtonBar);
        OpenPageColumn(new GatewayColumn("IMS", page), Screen.ImsActions,
            "IMS — Accept / Reject / Pending", () => ImsActions = page);
    }

    /// <summary>True while the IMS action screen is the active screen (drives its arrow-key row nav).</summary>
    public bool IsImsActionsScreen =>
        CurrentScreen == Screen.ImsActions && ImsActions is not null;

    /// <summary>Opens the <b>Run Set-Off (Rule 88A) &amp; Pay</b> action screen (Reports → Statutory Reports → GST
    /// Actions → Run Set-Off &amp; Pay; Phase 9 UI-2). Opening it only PREVIEWS the allocation — nothing is posted
    /// until the explicit Run / Deposit / Pay action. A no-op unless the company is a Regular GST dealer (ER-13).</summary>
    public void OpenRunSetOff()
    {
        if (Company is null || !IsRegularGstDealer) return;
        var page = new RunSetOffViewModel(Company, _storage, onChanged: BuildButtonBar);
        OpenPageColumn(new GatewayColumn("Run Set-Off", page), Screen.RunSetOff,
            "Run Set-Off (Rule 88A) & Pay", () => RunSetOff = page);
    }

    /// <summary>Opens the <b>Post ITC Reversal</b> action screen (Reports → Statutory Reports → GST Actions → Post ITC
    /// Reversal; Phase 9 UI-2). Opening it only projects the ECRS balance / candidates / history — nothing is posted
    /// until the explicit Post / Reclaim action. A no-op unless the company is a Regular GST dealer (ER-13).</summary>
    public void OpenPostItcReversal()
    {
        if (Company is null || !IsRegularGstDealer) return;
        var page = new PostItcReversalViewModel(Company, _storage, onChanged: BuildButtonBar);
        OpenPageColumn(new GatewayColumn("Post ITC Reversal", page), Screen.PostItcReversal,
            "Post ITC Reversal", () => PostItcReversal = page);
    }

    /// <summary>True while the Post-ITC-Reversal screen is the active screen (drives its arrow-key row nav).</summary>
    public bool IsPostItcReversalScreen =>
        CurrentScreen == Screen.PostItcReversal && PostItcReversal is not null;

    /// <summary>Opens the <b>Record ISD Credit</b> action screen (Reports → Statutory Reports → GST Actions →
    /// Record ISD Credit; census row 6.24). A branch recording Input Tax Credit distributed to it by the head
    /// office against an ISD invoice / debit note, which files in GSTR-3B Table 4(A)(4). Opening it only projects
    /// the receipts already recorded — nothing is posted until the explicit Record action (Ctrl+A). A no-op
    /// unless the company is a Regular GST dealer (ER-13).</summary>
    public void OpenRecordIsdCredit()
    {
        if (Company is null || !IsRegularGstDealer) return;
        var page = new RecordIsdCreditViewModel(Company, _storage, onChanged: BuildButtonBar);
        OpenPageColumn(new GatewayColumn("Record ISD Credit", page), Screen.RecordIsdCredit,
            "Record ISD Credit", () => RecordIsdCredit = page);
    }

    /// <summary>True while the Record-ISD-Credit screen is the active screen (drives its arrow-key row nav).</summary>
    public bool IsRecordIsdCreditScreen =>
        CurrentScreen == Screen.RecordIsdCredit && RecordIsdCredit is not null;

    /// <summary>Opens the <b>DRC-03 — Voluntary / Self-Ascertained Payment</b> action screen (Reports → Statutory
    /// Reports → GST Actions → DRC-03 Voluntary Payment; census row 6.20). Rule 142(2) / 142(3). Opening it only
    /// projects the per-cell cash availability and the DRC-03s already filed — nothing is posted until the explicit
    /// Post action (Ctrl+A). A no-op unless the company is a Regular GST dealer (ER-13).</summary>
    public void OpenDrc03Payment()
    {
        if (Company is null || !IsRegularGstDealer) return;
        var page = new Drc03PaymentViewModel(Company, _storage, onChanged: BuildButtonBar);
        OpenPageColumn(new GatewayColumn("DRC-03 Voluntary Payment", page), Screen.Drc03Payment,
            "DRC-03 — Voluntary / Self-Ascertained Payment", () => Drc03Payment = page);
    }

    /// <summary>True while the DRC-03 screen is the active screen (drives its arrow-key row nav).</summary>
    public bool IsDrc03PaymentScreen =>
        CurrentScreen == Screen.Drc03Payment && Drc03Payment is not null;

    /// <summary>Opens the <b>Import GSTR-2B</b> action screen (Reports → Statutory Reports → GST Actions → Import
    /// GSTR-2B; Phase 9 UI-2). Opening it imports nothing — only the explicit Import reads + materialises the file.
    /// A no-op unless the company is a Regular GST dealer (ER-13).</summary>
    public void OpenImportGstr2b()
    {
        if (Company is null || !IsRegularGstDealer) return;
        var page = new ImportGstr2bViewModel(Company, _storage, onChanged: BuildButtonBar);
        OpenPageColumn(new GatewayColumn("Import GSTR-2B", page), Screen.ImportGstr2b,
            "Import GSTR-2B", () => ImportGstr2b = page);
    }

    /// <summary>Opens the <b>Generate e-Invoice</b> action screen (Reports → Statutory Reports → GST Actions →
    /// Generate e-Invoice; Phase 9 UI-2). Opening it prepares nothing — only the explicit Prepare / Record / Cancel
    /// acts. Offline INV-01 mode: no portal credentials. A no-op unless the company is a Regular GST dealer (ER-13).</summary>
    public void OpenGenerateEInvoice()
    {
        if (Company is null || !IsRegularGstDealer) return;
        var page = new GenerateEInvoiceViewModel(Company, _storage, onChanged: BuildButtonBar);
        OpenPageColumn(new GatewayColumn("Generate e-Invoice", page), Screen.GenerateEInvoice,
            "Generate e-Invoice", () => GenerateEInvoice = page);
    }

    /// <summary>True while the Generate-e-Invoice screen is the active screen (drives its arrow-key row nav).</summary>
    public bool IsGenerateEInvoiceScreen =>
        CurrentScreen == Screen.GenerateEInvoice && GenerateEInvoice is not null;

    /// <summary>Opens the <b>Generate e-Way Bill</b> action screen (Reports → Statutory Reports → GST Actions →
    /// Generate e-Way Bill; Phase 9 UI-2). Opening it prepares nothing — only the explicit Prepare / Part-B / Record /
    /// Cancel / Extend / Close acts. Offline EWB-01 mode. A no-op unless a Regular GST dealer (ER-13).</summary>
    public void OpenGenerateEWayBill()
    {
        if (Company is null || !IsRegularGstDealer) return;
        var page = new GenerateEWayBillViewModel(Company, _storage, onChanged: BuildButtonBar);
        OpenPageColumn(new GatewayColumn("Generate e-Way Bill", page), Screen.GenerateEWayBill,
            "Generate e-Way Bill", () => GenerateEWayBill = page);
    }

    /// <summary>True while the Generate-e-Way-Bill screen is the active screen (drives its arrow-key row nav).</summary>
    public bool IsGenerateEWayBillScreen =>
        CurrentScreen == Screen.GenerateEWayBill && GenerateEWayBill is not null;

    /// <summary>
    /// Opens the Nature-of-Payment (TDS section) master (Masters → Create → Statutory Masters → Nature of
    /// Payment; Phase 7 slice 1) as a page column: lists the seeded predefined TDS sections and creates customs.
    /// A no-op unless TDS is enabled (the menu item is itself gated on <see cref="Company.TdsEnabled"/>).
    /// </summary>
    public void ShowNatureOfPaymentMaster()
    {
        if (Company is not { TdsEnabled: true }) return;

        var master = new NatureOfPaymentMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Nature of Payment", master), Screen.NatureOfPaymentMaster,
            "Nature of Payment (TDS)", () => NatureOfPaymentMaster = master);
    }

    /// <summary>
    /// Opens the Nature-of-Goods (§206C TCS) master (Masters → Create → Statutory Masters → Nature of Goods;
    /// Phase 7 slice 1) as a page column: lists the seeded predefined §206C set and creates customs. A no-op
    /// unless TCS is enabled (the menu item is itself gated on <see cref="Company.TcsEnabled"/>).
    /// </summary>
    public void ShowNatureOfGoodsMaster()
    {
        if (Company is not { TcsEnabled: true }) return;

        var master = new NatureOfGoodsMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Nature of Goods", master), Screen.NatureOfGoodsMaster,
            "Nature of Goods (§206C TCS)", () => NatureOfGoodsMaster = master);
    }

    // ===================================== census 6.28 (iii) / 6.36 (wave 13, track ic): Masters → Alter Master

    /// <summary>The Alter Master row that lists the company's Natures of Payment (the vendor spells it "TDS Nature
    /// of Payments"; ours is singular, matching the Create row).</summary>
    internal const string AlterNatureOfPaymentLabel = "TDS Nature of Payment";

    /// <summary>The Alter Master row that lists the company's Natures of Goods ("TCS Nature of Goods", as the
    /// vendor spells it).</summary>
    internal const string AlterNatureOfGoodsLabel = "TCS Nature of Goods";

    /// <summary>A Nature of Payment's row label in the Alter Master picker — the section code first, so type-ahead
    /// on the data-driven column filters by the code the operator knows. Section codes are unique per company.</summary>
    internal static string NatureOfPaymentPickerLabel(Apex.Ledger.Domain.NatureOfPayment n) => $"{n.SectionCode} - {n.Name}";

    /// <summary>A Nature of Goods' row label in the Alter Master picker (collection codes are unique per company).</summary>
    internal static string NatureOfGoodsPickerLabel(Apex.Ledger.Domain.NatureOfGoods n) => $"{n.CollectionCode} - {n.Name}";

    /// <summary>Masters → Alter Master: one row per statutory master the operator has switched on.</summary>
    private GatewayColumn BuildAlterMasterColumn()
    {
        var col = new GatewayColumn("Alter Master");
        col.Add(MenuItemViewModel.Header("Statutory Masters"));
        if (TdsFeatureOn)
            col.Add(new MenuItemViewModel(AlterNatureOfPaymentLabel, () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        if (TcsFeatureOn)
            col.Add(new MenuItemViewModel(AlterNatureOfGoodsLabel, () => { }, "▸", isSubItem: true, kind: MenuItemKind.Group));
        return col;
    }

    /// <summary>The DATA-DRIVEN picker of the company's Natures of Payment (a bare letter filters, as on every picker
    /// over company data), ordered by section code as the master's own list is.</summary>
    private GatewayColumn BuildNatureOfPaymentAlterPickerColumn()
    {
        var col = new GatewayColumn(AlterNatureOfPaymentLabel) { Kind = GatewayColumnKind.DataDriven };
        col.Add(MenuItemViewModel.Header(AlterNatureOfPaymentLabel));
        var natures = Company?.NaturesOfPayment
                          .OrderBy(n => n.SectionCode, System.StringComparer.OrdinalIgnoreCase).ToArray()
                      ?? System.Array.Empty<Apex.Ledger.Domain.NatureOfPayment>();
        if (natures.Length == 0)
            col.Add(MenuItemViewModel.Header("(no natures of payment)"));
        foreach (var n in natures)
            col.Add(new MenuItemViewModel(NatureOfPaymentPickerLabel(n), () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>The DATA-DRIVEN picker of the company's Natures of Goods, ordered by collection code.</summary>
    private GatewayColumn BuildNatureOfGoodsAlterPickerColumn()
    {
        var col = new GatewayColumn(AlterNatureOfGoodsLabel) { Kind = GatewayColumnKind.DataDriven };
        col.Add(MenuItemViewModel.Header(AlterNatureOfGoodsLabel));
        var natures = Company?.NaturesOfGoods
                          .OrderBy(n => n.CollectionCode, System.StringComparer.OrdinalIgnoreCase).ToArray()
                      ?? System.Array.Empty<Apex.Ledger.Domain.NatureOfGoods>();
        if (natures.Length == 0)
            col.Add(MenuItemViewModel.Header("(no natures of goods)"));
        foreach (var n in natures)
            col.Add(new MenuItemViewModel(NatureOfGoodsPickerLabel(n), () => { }, "", isSubItem: true, kind: MenuItemKind.Page));
        return col;
    }

    /// <summary>Opens <paramref name="natureId"/> on the Nature of Payment master in ALTER mode. The ONE opener the
    /// master's own list (Ctrl+Enter) and the Alter Master picker both call, so the two routes cannot diverge.</summary>
    private bool OpenNatureOfPaymentAlteration(Guid natureId)
    {
        if (Company is not { TdsEnabled: true }) return false;
        if (NatureOfPaymentMasterViewModel.ForAlter(Company, _storage, natureId, onChanged: () => { })
            is not { } m) return false;
        OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.NatureOfPaymentMaster, m.Caption,
            () => NatureOfPaymentMaster = m);
        return true;
    }

    /// <summary>Opens <paramref name="natureId"/> on the Nature of Goods master in ALTER mode — the one opener for
    /// both routes, as <see cref="OpenNatureOfPaymentAlteration"/>.</summary>
    private bool OpenNatureOfGoodsAlteration(Guid natureId)
    {
        if (Company is not { TcsEnabled: true }) return false;
        if (NatureOfGoodsMasterViewModel.ForAlter(Company, _storage, natureId, onChanged: () => { })
            is not { } m) return false;
        OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.NatureOfGoodsMaster, m.Caption,
            () => NatureOfGoodsMaster = m);
        return true;
    }

    // ======================================================= screen: GST masters (census 6.23 / 6.25; schema v61)

    /// <summary>
    /// Opens the GST Registrations master (Masters → Create → Statutory Masters → GST Registration; census 6.23)
    /// as a page column — the vendor's "Create another GST Registration for the Company". A no-op unless GST is
    /// enabled (the menu item is itself gated on <see cref="Company.GstEnabled"/>), so a non-GST company never
    /// reaches it (ER-13).
    /// </summary>
    public void ShowGstRegistrationsMaster()
    {
        if (Company is not { GstEnabled: true }) return;

        var master = new GstRegistrationsMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("GST Registration", master), Screen.GstRegistrationsMaster,
            "GST Registrations", () => GstRegistrationsMaster = master);
    }

    /// <summary>
    /// Opens the GST Classification master (Masters → Create → Statutory Masters → GST Classification;
    /// census 6.25) as a page column. A no-op unless GST is enabled (ER-13).
    /// </summary>
    public void ShowGstClassificationMaster()
    {
        if (Company is not { GstEnabled: true }) return;

        var master = new GstClassificationMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("GST Classification", master), Screen.GstClassificationMaster,
            "GST Classifications", () => GstClassificationMaster = master);
    }

    // =============================================================== screen: payroll masters (Phase 8 slice 1)

    /// <summary>
    /// Opens the Employee-Category master (Masters → Create → Payroll Masters → Employee Category; Phase 8 slice 1)
    /// as a page column. A no-op unless Payroll is enabled (the menu item is itself gated on
    /// <see cref="Company.PayrollEnabled"/>), so a non-payroll company never reaches it (ER-13).
    /// </summary>
    public void ShowEmployeeCategoryMaster()
    {
        if (Company is not { PayrollEnabled: true }) return;

        var master = new EmployeeCategoryMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Employee Category Creation", master), Screen.EmployeeCategoryMaster,
            "Employee Category Creation", () => EmployeeCategoryMaster = master);
    }

    /// <summary>
    /// Opens the Employee-Group master (Masters → Create → Payroll Masters → Employee Group; Phase 8 slice 1) as a
    /// page column. A no-op unless Payroll is enabled.
    /// </summary>
    public void ShowEmployeeGroupMaster()
    {
        if (Company is not { PayrollEnabled: true }) return;

        var master = new EmployeeGroupMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Employee Group Creation", master), Screen.EmployeeGroupMaster,
            "Employee Group Creation", () => EmployeeGroupMaster = master);
    }

    /// <summary>
    /// Opens the Employee master (Masters → Create → Payroll Masters → Employee; Phase 8 slice 1) as a page column.
    /// A no-op unless Payroll is enabled.
    /// </summary>
    public void ShowEmployeeMaster()
    {
        if (Company is not { PayrollEnabled: true }) return;

        var master = new EmployeeMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Employee Creation", master), Screen.EmployeeMaster,
            "Employee Creation", () => EmployeeMaster = master);
    }

    /// <summary>
    /// Opens the Payroll-Unit master (Masters → Create → Payroll Masters → Payroll Unit; Phase 8 slice 1) as a page
    /// column. A no-op unless Payroll is enabled.
    /// </summary>
    public void ShowPayrollUnitMaster()
    {
        if (Company is not { PayrollEnabled: true }) return;

        var master = new PayrollUnitMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Payroll Unit Creation", master), Screen.PayrollUnitMaster,
            "Payroll Unit Creation", () => PayrollUnitMaster = master);
    }

    /// <summary>
    /// Opens the Attendance/Production-Type master (Masters → Create → Payroll Masters → Attendance / Production
    /// Type; Phase 8 slice 1) as a page column. A no-op unless Payroll is enabled.
    /// </summary>
    public void ShowAttendanceTypeMaster()
    {
        if (Company is not { PayrollEnabled: true }) return;

        var master = new AttendanceTypeMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Attendance Type Creation", master), Screen.AttendanceTypeMaster,
            "Attendance / Production Type Creation", () => AttendanceTypeMaster = master);
    }

    /// <summary>
    /// Opens the Pay Head master (Masters → Create → Payroll Masters → Pay Head; Phase 8 slice 2; RQ-4) as a page
    /// column. A no-op unless Payroll is enabled (ER-13).
    /// </summary>
    public void ShowPayHeadMaster()
    {
        if (Company is not { PayrollEnabled: true }) return;

        var master = new PayHeadMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Pay Head Creation", master), Screen.PayHeadMaster,
            "Pay Head Creation", () => PayHeadMaster = master);
    }

    /// <summary>
    /// Opens the Salary Details / structure master (Masters → Create → Payroll Masters → Salary Details; Phase 8
    /// slice 2; RQ-5) as a page column. A no-op unless Payroll is enabled (ER-13).
    /// </summary>
    public void ShowSalaryStructureMaster()
    {
        if (Company is not { PayrollEnabled: true }) return;

        var master = new SalaryStructureMasterViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Salary Details", master), Screen.SalaryStructureMaster,
            "Salary Details", () => SalaryDetails = master);
    }

    /// <summary>
    /// Opens the <b>Attendance / Production voucher</b> entry page (Transactions → Vouchers → Payroll → Attendance /
    /// Production; Phase 8 slice 3; RQ-6) as a page column: records per-employee attendance / leave / production
    /// values for a period (a non-accounting voucher). A no-op unless Payroll is enabled (ER-13).
    /// </summary>
    public void ShowAttendanceVoucher()
    {
        if (Company is not { PayrollEnabled: true }) return;

        var page = new AttendanceVoucherEntryViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Attendance / Production", page), Screen.AttendanceVoucherEntry,
            "Attendance / Production Voucher", () => AttendanceVoucher = page);
    }

    /// <summary>
    /// Opens the <b>Payroll voucher</b> entry page (Transactions → Vouchers → Payroll → Payroll · Ctrl+F4; Phase 8
    /// slice 3; RQ-7) as a page column: pick a period + employees, Compute the salary breakdown, and post the
    /// balanced integrated accounting voucher. A no-op unless Payroll is enabled (ER-13).
    /// </summary>
    public void ShowPayrollVoucher()
    {
        if (Company is not { PayrollEnabled: true }) return;

        var page = new PayrollVoucherEntryViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Payroll", page), Screen.PayrollVoucherEntry,
            "Payroll Voucher", () => PayrollVoucher = page);
    }

    /// <summary>
    /// Opens the <b>TDS Stat Payment</b> deposit page (Transactions → Vouchers → TDS Stat Payment, the Payment
    /// "Ctrl+F"; Phase 7 slice 3) as a page column: deposits the accrued TDS Payable into the bank and records the
    /// ITNS-281 challan. A no-op unless TDS is enabled (the menu item is itself gated on
    /// <see cref="Company.TdsEnabled"/>), so a non-TDS company never reaches it (ER-13).
    /// </summary>
    public void ShowTdsStatPayment()
    {
        if (Company is not { TdsEnabled: true }) return;

        var page = new TdsStatPaymentViewModel(Company, _storage, onChanged: BuildButtonBar);
        OpenPageColumn(new GatewayColumn("TDS Stat Payment", page), Screen.TdsStatPayment,
            "TDS Stat Payment (Deposit)", () => TdsStatPayment = page);
    }

    /// <summary>
    /// Opens the <b>Challan Reconciliation (Alt+R)</b> report page (Reports → GST Reports → TDS → Challan
    /// Reconciliation; Phase 7 slice 3) as a page column: the per-section deposited-vs-deducted match and remaining
    /// payable over the financial year. A no-op unless TDS is enabled (the menu item + Alt+R are gated on
    /// <see cref="Company.TdsEnabled"/>), so a non-TDS company never reaches it (ER-13).
    ///
    /// <para>🔴🔴 <b>SUPERSEDED BY W-Y4 AND CURRENTLY UNREACHABLE FROM THE PRODUCT — DELETE IT, DO NOT WIRE IT
    /// BACK UP.</b> The reconciliation was re-homed onto <see cref="ReportKind.TdsChallanReconciliation"/>
    /// (<see cref="OpenTdsChallanReconciliationReport"/>), and <b>BOTH</b> doors that used to land here now call
    /// it: the "Challan Reconciliation" menu row and the <b>Alt+R</b> accelerator in
    /// <c>MainWindow.axaml.cs</c>. This method, <see cref="ChallanReconciliationViewModel"/> as a PAGE,
    /// <see cref="Screen.ChallanReconciliation"/> and <see cref="IsChallanReconciliationScreen"/> therefore have
    /// <b>zero production callers</b>. (The view model's own
    /// <see cref="ChallanReconciliationViewModel.ToMasterListSnapshot"/> and
    /// <see cref="ChallanReconciliationViewModel.CashBasisNote"/> are still live — the latter is read by the
    /// re-homed builder, which is the whole point of its being a const.)</para>
    ///
    /// <para>Left standing for one wave under this banner, exactly as the W-V2 re-homes were and for the same
    /// stated reason: the wave that re-homes is told not to delete a screen until its replacement route is
    /// PROVEN, and the proof is the test suite that ships with the re-home rather than this method. Removing
    /// these is a named follow-up. The banner is the point — unreachable code with no notice on it is this
    /// repository's own filed defect.</para>
    /// </summary>
    public void OpenChallanReconciliation()
    {
        if (Company is not { TdsEnabled: true }) return;

        var page = new ChallanReconciliationViewModel(Company);
        OpenPageColumn(new GatewayColumn(page.Title, page), Screen.ChallanReconciliation,
            "Challan Reconciliation", () => ChallanReconciliation = page);
    }

    /// <summary>True while the GSTR-2B Reconciliation report page is the active screen (drives its arrow-key row nav).</summary>
    public bool IsGstr2bReconScreen =>
        CurrentScreen == Screen.Gstr2bReconReport && Gstr2bReconReport is not null;

    /// <summary>True while the Challan Reconciliation report page is the active screen (drives its arrow-key nav).</summary>
    public bool IsChallanReconciliationScreen =>
        CurrentScreen == Screen.ChallanReconciliation && ChallanReconciliation is not null;

    /// <summary>
    /// Opens the <b>Form 26Q</b> quarterly-TDS-return report page (Reports → GST Reports → TDS → Form 26Q; Phase 7
    /// slice 4) as a page column: the deductor / challan / deductee blocks + control totals for a chosen FY + quarter,
    /// with a Ctrl+A FVU export and an Alt+B save-return. A no-op unless TDS is enabled (the menu item + the open path
    /// are gated on <see cref="Company.TdsEnabled"/>), so a non-TDS company never reaches it (ER-13).
    /// </summary>
    public void OpenForm26Q()
    {
        if (Company is not { TdsEnabled: true }) return;

        var page = new Form26QViewModel(Company);
        var form26Q = FormMenuLabel("26Q");
        OpenPageColumn(new GatewayColumn(form26Q, page), Screen.Form26Q,
            $"{form26Q} (Quarterly TDS Return)", () => Form26Q = page);
    }

    /// <summary>True while the Form 26Q return report page is the active screen (drives its arrow-key nav).</summary>
    public bool IsForm26QScreen => CurrentScreen == Screen.Form26Q && Form26Q is not null;

    /// <summary>
    /// Alt+B on the Form 26Q screen — <b>save &amp; return</b>: writes the FVU-compatible flat file for the current
    /// return to the export folder (the "save") then pops back to the menu (the "return"). A no-op off that screen.
    /// </summary>
    public void SaveReturnForm26Q()
    {
        if (!IsForm26QScreen || Form26Q is null) return;
        Form26Q.ExportFvu();
        BackFromPage();
    }

    /// <summary>
    /// Opens the <b>PF ECR / Challan</b> report page (Reports → Statutory Reports → Payroll (PF) → PF ECR / Challan;
    /// Phase 8 slice 4; RQ-9) as a page column: the member-wise ECR 2.0 rows + the A/c 1/2/10/21/22 challan totals
    /// for a chosen FY + wage month, with a Ctrl+A ECR export and an Alt+B save-return. A no-op unless Payroll
    /// Statutory is enabled (the menu item + the open path are gated on <see cref="Company.PayrollStatutoryEnabled"/>),
    /// so a non-payroll company never reaches it (ER-13).
    /// </summary>
    public void OpenPfEcrReport()
    {
        if (Company is not { PayrollStatutoryEnabled: true }) return;

        var page = new PfEcrReportViewModel(Company);
        OpenPageColumn(new GatewayColumn("PF ECR / Challan", page), Screen.PfEcrReport,
            "PF ECR / Challan (EPFO)", () => PfEcrReport = page);
    }

    /// <summary>True while the PF ECR / Challan report page is the active screen (drives its keyboard actions).</summary>
    public bool IsPfEcrReportScreen => CurrentScreen == Screen.PfEcrReport && PfEcrReport is not null;

    /// <summary>
    /// Alt+B on the PF ECR / Challan screen — <b>save &amp; return</b>: writes the ECR 2.0 flat file for the current
    /// return to the export folder (the "save") then pops back to the menu (the "return"). A no-op off that screen.
    /// </summary>
    public void SaveReturnPfEcr()
    {
        if (!IsPfEcrReportScreen || PfEcrReport is null) return;
        PfEcrReport.ExportEcr();
        BackFromPage();
    }

    /// <summary>
    /// Opens the <b>ESI Monthly Contribution</b> report page (Reports → Statutory Reports → Payroll → ESI Monthly
    /// Contribution; Phase 8 slice 5; RQ-10) as a page column: the per-IP rows (IP number, name, days, ESI wages,
    /// EE 0.75% / ER 3.25% contributions) + the EE / ER / total footings for a chosen FY + wage month, with a Ctrl+A
    /// contribution-file export and an Alt+B save-return. A no-op unless Payroll Statutory is enabled (the menu item
    /// + the open path are gated on <see cref="Company.PayrollStatutoryEnabled"/>), so a non-payroll company never
    /// reaches it (ER-13).
    /// </summary>
    public void OpenEsiContributionReport()
    {
        if (Company is not { PayrollStatutoryEnabled: true }) return;

        var page = new EsiContributionReportViewModel(Company);
        OpenPageColumn(new GatewayColumn("ESI Monthly Contribution", page), Screen.EsiContributionReport,
            "ESI Monthly Contribution (ESIC)", () => EsiContributionReport = page);
    }

    /// <summary>True while the ESI Monthly Contribution report page is the active screen (drives its keyboard
    /// actions).</summary>
    public bool IsEsiContributionReportScreen => CurrentScreen == Screen.EsiContributionReport && EsiContributionReport is not null;

    /// <summary>
    /// Alt+B on the ESI Monthly Contribution screen — <b>save &amp; return</b>: writes the ESIC monthly-contribution
    /// offline file for the current return to the export folder (the "save") then pops back to the menu (the
    /// "return"). A no-op off that screen.
    /// </summary>
    public void SaveReturnEsiContribution()
    {
        if (!IsEsiContributionReportScreen || EsiContributionReport is null) return;
        EsiContributionReport.ExportReturn();
        BackFromPage();
    }

    /// <summary>
    /// Opens the <b>PT Deduction Register</b> report page (Reports → Statutory Reports → Payroll → PT Deduction
    /// Register; Phase 8 slice 6; RQ-11) as a page column: the per-employee rows (name, number, PT wages, the month's
    /// PT and the FY-to-date cumulative bounded by the ₹2,500 cap) + the PT-wages / PT footings for a chosen FY + wage
    /// month, with a Ctrl+A CSV export and an Alt+B save-return. A no-op unless Payroll Statutory is enabled (the menu
    /// item + the open path are gated on <see cref="Company.PayrollStatutoryEnabled"/>), so a non-payroll company never
    /// reaches it (ER-13).
    /// </summary>
    public void OpenProfessionalTaxRegister()
    {
        if (Company is not { PayrollStatutoryEnabled: true }) return;

        var page = new ProfessionalTaxRegisterViewModel(Company);
        OpenPageColumn(new GatewayColumn("PT Deduction Register", page), Screen.ProfessionalTaxRegister,
            "PT Deduction Register", () => ProfessionalTaxRegister = page);
    }

    /// <summary>
    /// Opens the <b>Kerala Flood Cess</b> return page (Reports → Statutory Reports → Kerala Flood Cess; census row
    /// 6.26) as a page column: the outward turnover leviable to the cess for one of the levy's own return periods,
    /// grouped by GST rate, with the cess payable, the remittance due date and the two figures the projection
    /// excluded. <b>Ctrl+A</b> exports the return as CSV; <b>Alt+B</b> saves it and returns to the menu.
    ///
    /// <para>A no-op unless <see cref="IsKeralaFloodCessRelevant"/> — the same gate the menu item carries, so the
    /// page cannot be reached by any route (menu, hotkey or test) for a company that could never have a return to
    /// file (ER-13).</para>
    /// </summary>
    public void OpenKeralaFloodCessReturn()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        if (!IsKeralaFloodCessRelevant) return;

        var page = new KeralaFloodCessReturnViewModel(Company);
        OpenPageColumn(new GatewayColumn("Kerala Flood Cess", page), Screen.KeralaFloodCessReturn,
            "Kerala Flood Cess Return", () => KeralaFloodCessPage = page);
    }

    /// <summary>True while the Kerala Flood Cess return page is the active screen (drives its keyboard actions).</summary>
    public bool IsKeralaFloodCessScreen =>
        CurrentScreen == Screen.KeralaFloodCessReturn && KeralaFloodCessPage is not null;

    /// <summary>Ctrl+A on the Kerala Flood Cess screen — writes the period's return CSV to the export folder. A no-op
    /// off that screen.</summary>
    public void ExportKeralaFloodCessReturn()
    {
        if (!IsKeralaFloodCessScreen || KeralaFloodCessPage is null) return;
        KeralaFloodCessPage.ExportReturn();
    }

    /// <summary>Alt+B on the Kerala Flood Cess screen — <b>save &amp; return</b>: writes the return CSV then pops back
    /// to the menu. A no-op off that screen.</summary>
    public void SaveReturnKeralaFloodCess()
    {
        if (!IsKeralaFloodCessScreen || KeralaFloodCessPage is null) return;
        KeralaFloodCessPage.ExportReturn();
        BackFromPage();
    }

    /// <summary>True while the PT Deduction Register report page is the active screen (drives its keyboard actions).</summary>
    public bool IsProfessionalTaxRegisterScreen => CurrentScreen == Screen.ProfessionalTaxRegister && ProfessionalTaxRegister is not null;

    /// <summary>
    /// Alt+B on the PT Deduction Register screen — <b>save &amp; return</b>: writes the register CSV for the current
    /// wage month to the export folder (the "save") then pops back to the menu (the "return"). A no-op off that screen.
    /// </summary>
    public void SaveReturnProfessionalTax()
    {
        if (!IsProfessionalTaxRegisterScreen || ProfessionalTaxRegister is null) return;
        ProfessionalTaxRegister.ExportRegister();
        BackFromPage();
    }

    /// <summary>
    /// Opens the <b>Gratuity Provision</b> register page (Reports → Statutory Reports → Payroll → Gratuity Provision;
    /// Phase 8 slice 9; RQ-14) as a page column: the per-employee accrual as-on a chosen provision date (completed
    /// years, vested flag, Basic + DA, accrued gratuity) + the total liability / prior balance / delta, with a
    /// <b>Post Provision</b> action (Ctrl+A) that posts the delta voucher. A no-op unless the establishment is enrolled
    /// for gratuity (the menu item + the open path are gated on <see cref="Company.GratuityConfig"/>), so a non-gratuity
    /// company never reaches it (ER-13).
    ///
    /// <para>🔴🔴 <b>SUPERSEDED BY W-V2 AND CURRENTLY UNREACHABLE — DELETE IT, DO NOT WIRE IT BACK UP.</b>
    /// Census row 7.13 was re-homed onto <see cref="ReportKind.GratuityProvisionRegister"/>
    /// (<see cref="OpenGratuityProvisionReport"/>), and the Ctrl+A Post Provision action went with it
    /// (<see cref="PostGratuityProvisionFromReport"/>). The "Gratuity Provision" menu row now calls the report
    /// opener and nothing else ever called this. See the banner on <see cref="OpenCostReport"/>.</para>
    /// </summary>
    public void OpenGratuityProvisionRegister()
    {
        if (Company is not { PayrollStatutoryEnabled: true, GratuityConfig: not null }) return;

        var page = new GratuityProvisionRegisterViewModel(Company, _storage, onChanged: BuildButtonBar);
        OpenPageColumn(new GatewayColumn("Gratuity Provision", page), Screen.GratuityProvisionRegister,
            "Gratuity Provision Register", () => GratuityProvisionRegister = page);
    }

    /// <summary>True while the Gratuity Provision register page is the active screen (drives its keyboard actions).</summary>
    public bool IsGratuityProvisionRegisterScreen => CurrentScreen == Screen.GratuityProvisionRegister && GratuityProvisionRegister is not null;

    /// <summary>Ctrl+A on the Gratuity Provision screen — posts the period-end provision voucher for the delta over the
    /// prior balance (the screen's primary command). A no-op off that screen.</summary>
    public void PostGratuityProvision()
    {
        if (!IsGratuityProvisionRegisterScreen || GratuityProvisionRegister is null) return;
        GratuityProvisionRegister.PostProvision();
    }

    /// <summary>
    /// Opens the <b>Bonus</b> register page (Reports → Statutory Reports → Payroll → Bonus Register; Phase 8 slice 9;
    /// RQ-15) as a page column: the per-employee statutory-bonus figures for a chosen accounting year (eligibility,
    /// actual Basic + DA, capped base, rate, annual bonus) + the total bonus. A no-op unless the establishment is
    /// enrolled for statutory bonus (the menu item + the open path are gated on <see cref="Company.BonusConfig"/>), so a
    /// non-bonus company never reaches it (ER-13).
    ///
    /// <para>🔴🔴 <b>SUPERSEDED BY W-V2 AND CURRENTLY UNREACHABLE — DELETE IT, DO NOT WIRE IT BACK UP.</b>
    /// Census row 7.14 was re-homed onto <see cref="ReportKind.BonusRegister"/>
    /// (<see cref="OpenBonusRegisterReport"/>); the "Bonus Register" menu row now calls that and nothing else
    /// ever called this. See the banner on <see cref="OpenCostReport"/>.</para>
    /// </summary>
    public void OpenBonusRegister()
    {
        if (Company is not { PayrollStatutoryEnabled: true, BonusConfig: not null }) return;

        var page = new BonusRegisterViewModel(Company);
        OpenPageColumn(new GatewayColumn("Bonus Register", page), Screen.BonusRegister,
            "Statutory Bonus Register", () => BonusRegister = page);
    }

    /// <summary>True while the Bonus register page is the active screen.</summary>
    public bool IsBonusRegisterScreen => CurrentScreen == Screen.BonusRegister && BonusRegister is not null;

    // ---------------------------------------------------------- W-V2: the two payroll registers, re-homed
    //
    // Census rows 7.13 and 7.14. Both shipped as dedicated page Screens with correct arithmetic and — measured,
    // not assumed — ZERO Export/Print/Pdf hits in either view model, because a page Screen leaves the report
    // context null and that single fact switches off Ctrl+P, Ctrl+E, F2/Alt+F2, F12, Alt+F12 and Alt+K at once.
    // The two openers below route the SAME projections through the report surface instead. The gates are
    // unchanged and are still two-part (PayrollStatutoryEnabled AND the establishment's own enrolment), so a
    // company enrolled for neither statute reaches neither report (ER-13).

    /// <summary>
    /// Opens the re-homed <b>Gratuity Provision</b> register (census 7.13) as a report. Gated exactly as
    /// <see cref="OpenGratuityProvisionRegister"/> is; the Ctrl+A <b>Post Provision</b> action travels with it
    /// (<see cref="PostGratuityProvisionFromReport"/>) rather than being left behind on the old page.
    /// </summary>
    public void OpenGratuityProvisionReport()
    {
        if (!GratuityRegisterFeatureOn) return;
        OpenReport(ReportKind.GratuityProvisionRegister);
    }

    /// <summary>Opens the re-homed <b>Statutory Bonus</b> register (census 7.14) as a report. Read-only — the
    /// register has no action of its own, which is why nothing had to be carried across with it.</summary>
    public void OpenBonusRegisterReport()
    {
        if (!BonusRegisterFeatureOn) return;
        OpenReport(ReportKind.BonusRegister);
    }

    // ---------------------------------------------------------- W-Y4: three MORE re-homes (census 11.11 + area 6)
    //
    // The same three facts as the W-V2 block above: the projections already shipped and are unchanged, the page
    // Screen was what switched the gestures off, and each opener keeps its page's own ER-13 guard so re-homing
    // cannot widen reachability. Each guard is the named feature property, which is also what
    // ReportFeatureGates maps the kind to — so the menu row, this opener and the Alt+K saved view ask ONE
    // question.

    /// <summary>
    /// Opens the re-homed <b>Interest Calculation</b> report (census 11.11, gap 1). Gated exactly as the menu row
    /// is, on F11 → Accounting → Enable Interest Calculation.
    /// </summary>
    public void OpenInterestCalculationReport()
    {
        if (!InterestCalculationFeatureOn) return;
        OpenReport(ReportKind.InterestCalculation);
    }

    /// <summary>
    /// Opens the re-homed <b>TDS Challan Reconciliation</b> (area 6). Gated on F11 → Enable TDS, which is the
    /// condition its menu row's enclosing <c>if</c> already carried and which the dedicated page's opener also
    /// checked — so a non-TDS company reaches it by no door, exactly as before.
    /// </summary>
    public void OpenTdsChallanReconciliationReport()
    {
        if (!TdsFeatureOn) return;
        OpenReport(ReportKind.TdsChallanReconciliation);
    }

    /// <summary>Opens the re-homed <b>TCS Challan Reconciliation</b> (area 6). Gated on F11 → Enable TCS.</summary>
    public void OpenTcsChallanReconciliationReport()
    {
        if (!TcsFeatureOn) return;
        OpenReport(ReportKind.TcsChallanReconciliation);
    }

    /// <summary>
    /// <b>Ctrl+A on the re-homed Gratuity Provision report</b> — posts the period-end provision voucher for the
    /// delta over the prior posted balance (Dr Gratuity Expense / Cr Gratuity Provision, or the reverse
    /// write-back for a fall) and persists the company, then refreshes the report so the movement band shows the
    /// new prior balance and a ₹0 delta.
    ///
    /// <para>🔴 <b>THE POST LIVES HERE, NOT ON <see cref="ReportsViewModel"/>, AND THAT IS DELIBERATE.</b> That
    /// class's whole contract is that it is a pure projection holding no storage and writing nothing — the same
    /// contract the Outstandings page had to be rewritten to honour after a Ctrl+B on it silently posted a
    /// settlement voucher through a hard-coded ledger. The shell owns <c>_storage</c>; the report stays
    /// read-only and simply displays what the shell reports back.</para>
    ///
    /// <para>The duplicate-post refusal is carried across verbatim in intent from the page: the engine's prior
    /// balance is strictly-before the as-on date, so an INCLUSIVE prior (as-on + 1 day) is what makes a second
    /// Ctrl+A on an already-provisioned date a friendly no-op instead of a double posting.</para>
    /// </summary>
    public void PostGratuityProvisionFromReport()
    {
        if (Company is null || Reports is not { Kind: ReportKind.GratuityProvisionRegister } reports) return;

        // 🔴 THE WRITE GUARD MUST MATCH ITS OWN OPENER'S GUARD, AND FOR ONE WAVE IT DID NOT.
        // OpenGratuityProvisionReport refuses unless BOTH halves of the ER-13 gate hold
        // (PayrollStatutoryEnabled AND GratuityConfig); this method checked only the second half. That is not a
        // theoretical mismatch: ApplySavedView opens a report kind directly, so a saved view restored the
        // register on a company whose Payroll Statutory had since been switched OFF, and this method then posted
        // a real Journal voucher into its books — measured, vouchers 0 -> 1. OnPayrollStatutoryEnabledChanged
        // clears the flag and LEAVES GratuityConfig in place, so that state is one F11 tick away on any company
        // that ever enrolled. The saved-view door is now gated as well (see ReportKindIsPermitted), and this
        // guard is the second lock: a write path is the wrong place to rely on the reachability of its opener.
        // The two halves are checked SEPARATELY rather than through GratuityRegisterFeatureOn so each can name
        // the switch the operator has to go and change; the opener asks the composite question.
        if (!PayrollStatutoryFeatureOn)
        {
            reports.ReportActionStatus =
                "Payroll Statutory is not enabled for this company (F11 → Payroll Statutory) — nothing was posted.";
            return;
        }
        if (Company.GratuityConfig is null)
        {
            reports.ReportActionStatus = "Gratuity is not enabled for this company.";
            return;
        }

        var asOn = reports.AsOf;
        var employeeIds = Company.Employees.Select(e => e.Id).ToList();
        var service = new Apex.Ledger.Services.PayrollVoucherService(Company);

        var accrued = Apex.Ledger.Services.GratuityProvision.TotalLiability(Company, employeeIds, asOn);
        var inclusivePrior = service.PriorGratuityProvisionBalance(asOn.AddDays(1));
        if (accrued.Amount - inclusivePrior.Amount == 0m)
        {
            reports.ReportActionStatus =
                "The gratuity provision is unchanged from the posted balance — nothing to post.";
            return;
        }

        Voucher posted;
        try
        {
            posted = service.PostGratuityProvision(asOn, employeeIds, voucherDate: asOn);
            _storage.Save(Company);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            reports.ReportActionStatus = $"Could not post the gratuity provision: {ex.Message}";
            return;
        }

        BuildButtonBar();
        // Refresh FIRST, then set the message: Show() clears ReportActionStatus, so the other order would
        // post the voucher correctly and then silently throw away the only confirmation the operator gets.
        reports.Show(ReportKind.GratuityProvisionRegister);
        reports.ReportActionStatus =
            $"Posted gratuity provision as-on {ApexDate.Format(asOn)}: "
            + $"Dr {IndianFormat.AmountAlways(posted.TotalDebit)} = Cr {IndianFormat.AmountAlways(posted.TotalCredit)}.";
    }

    /// <summary>
    /// <b>Alt+A on the re-homed Outstandings report</b> (census 11.9) — opens the bill-settlement helper for the
    /// side being viewed.
    ///
    /// <para>🔴 <b>THIS IS WHAT KEEPS THE SETTLE WORKFLOW REACHABLE AFTER THE RE-HOME.</b> Re-homing moved
    /// Bills Receivable / Bills Payable onto the report surface so they gain print, export and the report
    /// parameters. Alt+A is the door to the settlement page, on the same keystroke it already had, which is why
    /// routing the menu rows to the reports does not strand it.</para>
    ///
    /// <para>🔴🔴 <b>SETTLEMENT SHIPS IN THE REFERENCE PRODUCT. WHAT DIVERGES IS THE CHORD AND THE SURFACE, NOT
    /// THE CAPABILITY — AND AN EARLIER DRAFT OF THIS VERY COMMENT SAID OTHERWISE, WHICH IS WHY THE CORRECTION IS
    /// WRITTEN OUT IN FULL RATHER THAN QUIETLY APPLIED.</b> ~~"the vendor's Bills Outstanding carries no
    /// settlement action at all"~~ is FALSE. Verified by content on the page this feature already cites,
    /// help.tallysolutions.com/tally-prime/analysis-verification/outstandings-tally/, which lists among that
    /// report's own buttons, verbatim: <i>"Alt+B (Settle Bills): to settle the bills in your account once your
    /// party has made the due payment."</i> <c>docs/full-clone-census.md</c> row 11.9 had already caught and
    /// corrected this exact sentence once ("It is a chord divergence, not a missing capability"), so the claim
    /// was a REGRESSION of a recorded correction, not a fresh mistake.</para>
    ///
    /// <para>The two divergences that are real, stated as divergences: (1) <b>the chord</b> — the vendor settles
    /// on <c>Alt+B</c> and we settle on <c>Alt+A</c>, because Alt+B is not free on our report surface; that
    /// belongs to the single chord-map ruling <b>U-6</b> and must not be resolved one report at a time.
    /// (2) <b>the surface</b> — the vendor settles ON the outstandings report, and ours opens a separate
    /// settlement page, because the matrix surface these eight kinds render through has no row-selection model
    /// to hang a spacebar multi-select on. Both are ours to close; neither is a missing vendor feature.</para>
    /// </summary>
    public void OpenSettlementPageFromOutstandingsReport()
    {
        if (Company is null || Reports is not { } reports) return;
        switch (reports.Kind)
        {
            case ReportKind.ReceivablesOutstanding: OpenOutstandings(OutstandingsKind.Receivables); break;
            case ReportKind.PayablesOutstanding: OpenOutstandings(OutstandingsKind.Payables); break;
        }
        // 🔴 NO `default:` ARM, DELIBERATELY. This switch is the SECOND of the two guards that keep Alt+A from
        // navigating off an unrelated report, and measurement showed it is the one actually load-bearing: with
        // the window's own Kind guard widened to `Reports is not null`, the negative chord test stayed GREEN
        // because this switch still fell through to nothing. Only removing BOTH reddened it. Adding a default
        // here would make Alt+A open the settlement page from every report in the app and steal the key from the
        // Day Book's "Add voucher in a report".
    }

    // =============================================================== §192 salary TDS (Phase 8 slice 7)

    /// <summary>
    /// Opens the per-employee <b>Income Tax Declaration (Form 12BB)</b> master (Masters → Create → Payroll Masters →
    /// Income Tax Declaration; Phase 8 slice 7; RQ-12) as a page column: pick an employee, capture the declared
    /// investments / exemptions / prior-income the §192 engine estimates the salary TDS from, and Save (Ctrl+A). A
    /// no-op unless §192 salary TDS is enabled (the menu item + the open path are gated on
    /// <see cref="Company.SalaryTdsEnabled"/>), so a non-salary-TDS company never reaches it (ER-13).
    /// </summary>
    public void ShowTaxDeclarationMaster()
    {
        if (Company is not { SalaryTdsEnabled: true }) return;

        var master = new TaxDeclarationViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn("Income Tax Declaration", master), Screen.TaxDeclarationMaster,
            $"Income Tax Declaration ({FormMenuLabel("12BB")})", () => TaxDeclarationMaster = master);
    }

    /// <summary>True while the Income-Tax-Declaration master is the active screen (drives its arrow-key nav).</summary>
    public bool IsTaxDeclarationMasterScreen => CurrentScreen == Screen.TaxDeclarationMaster && TaxDeclarationMaster is not null;

    /// <summary>
    /// Opens the <b>Form 24Q</b> quarterly salary-TDS-return report page (Reports → Statutory Reports → Payroll →
    /// Form 24Q; Phase 8 slice 7; RQ-13) as a page column: the Annexure I deductee rows + the Q4 Annexure II annual
    /// computation + control totals for a chosen FY / quarter / section code, with a Ctrl+A flat-file export and an
    /// Alt+B save-return. A no-op unless §192 salary TDS is enabled (ER-13).
    /// </summary>
    public void OpenForm24Q()
    {
        if (Company is not { SalaryTdsEnabled: true }) return;

        var page = new Form24QViewModel(Company);
        var form24Q = FormMenuLabel("24Q");
        OpenPageColumn(new GatewayColumn(form24Q, page), Screen.Form24Q,
            $"{form24Q} (Quarterly Salary-TDS Return)", () => Form24Q = page);
    }

    /// <summary>True while the Form 24Q return report page is the active screen (drives its arrow-key nav).</summary>
    public bool IsForm24QScreen => CurrentScreen == Screen.Form24Q && Form24Q is not null;

    /// <summary>Alt+B on the Form 24Q screen — <b>save &amp; return</b>: writes the return flat file then pops back to the menu.</summary>
    public void SaveReturnForm24Q()
    {
        if (!IsForm24QScreen || Form24Q is null) return;
        Form24Q.ExportFvu();
        BackFromPage();
    }

    /// <summary>
    /// Opens the <b>Form 16</b> salary-TDS-certificate report page (Reports → Statutory Reports → Payroll → Form 16;
    /// Phase 8 slice 7; RQ-13) as a page column: per-employee Part A (quarter-wise TDS) + Part B (salary/tax
    /// computation), with a Ctrl+A PDF export and an Alt+B save-return. A no-op unless §192 salary TDS is enabled (ER-13).
    /// </summary>
    public void OpenForm16()
    {
        if (Company is not { SalaryTdsEnabled: true }) return;

        var page = new Form16ViewModel(Company);
        var form16 = FormMenuLabel("16");
        OpenPageColumn(new GatewayColumn(form16, page), Screen.Form16,
            $"{form16} (Salary-TDS Certificate)", () => Form16 = page);
    }

    /// <summary>True while the Form 16 certificate page is the active screen (drives its arrow-key nav).</summary>
    public bool IsForm16Screen => CurrentScreen == Screen.Form16 && Form16 is not null;

    /// <summary>Opens the <b>Form 12BA / 123</b> statement-of-perquisites page (Reports → Statutory Reports → Payroll
    /// → Form 12BA; census row 6.42) — the Form 16 annexure, rule 26A(2)(b). Gated on the same
    /// <see cref="Company.SalaryTdsEnabled"/> feature as the Form 16 row it sits beside (ER-13). Read-only.</summary>
    public void OpenForm12Ba()
    {
        if (Company is not { SalaryTdsEnabled: true }) return;

        var page = new Form12BaViewModel(Company);
        var label = FormMenuLabel("12BA");
        OpenPageColumn(new GatewayColumn(label, page), Screen.Form12Ba,
            $"{label} (Statement of Perquisites)", () => Form12Ba = page);
    }

    /// <summary>True while the Form 12BA annexure page is the active screen (drives its arrow-key nav).</summary>
    public bool IsForm12BaScreen => CurrentScreen == Screen.Form12Ba && Form12Ba is not null;

    /// <summary>Alt+B on the Form 16 screen — <b>save &amp; return</b>: writes the certificate PDF then pops back to the menu.</summary>
    public void SaveReturnForm16()
    {
        if (!IsForm16Screen || Form16 is null) return;
        Form16.ExportPdf();
        BackFromPage();
    }

    /// <summary>
    /// Opens the <b>TCS Stat Payment</b> deposit page (Transactions → Vouchers → Statutory → TCS Stat Payment, the
    /// Payment "Ctrl+F" family; Phase 7 slice 6) as a page column: deposits the collected TCS Payable into the bank and
    /// records the ITNS-281 challan. A no-op unless TCS is enabled (the menu item is itself gated on
    /// <see cref="Company.TcsEnabled"/>), so a non-TCS company never reaches it (ER-13).
    /// </summary>
    public void ShowTcsStatPayment()
    {
        if (Company is not { TcsEnabled: true }) return;

        var page = new TcsStatPaymentViewModel(Company, _storage, onChanged: BuildButtonBar);
        OpenPageColumn(new GatewayColumn("TCS Stat Payment", page), Screen.TcsStatPayment,
            "TCS Stat Payment (Deposit)", () => TcsStatPayment = page);
    }

    /// <summary>
    /// Opens the <b>TCS Challan Reconciliation</b> report page (Reports → GST Reports → TCS → TCS Challan
    /// Reconciliation; Phase 7 slice 6) as a page column: the per-code deposited-vs-collected match and remaining
    /// payable over the financial year. A no-op unless TCS is enabled (the menu item is gated on
    /// <see cref="Company.TcsEnabled"/>), so a non-TCS company never reaches it (ER-13).
    ///
    /// <para>🔴🔴 <b>SUPERSEDED BY W-Y4 AND CURRENTLY UNREACHABLE FROM THE PRODUCT — DELETE IT, DO NOT WIRE IT
    /// BACK UP.</b> Re-homed onto <see cref="ReportKind.TcsChallanReconciliation"/>
    /// (<see cref="OpenTcsChallanReconciliationReport"/>). This report had exactly ONE door — the "TCS Challan
    /// Reconciliation" menu row, with no accelerator of its own by deliberate choice (Alt+R stays the TDS recon
    /// even when both taxes are on) — and that row now calls the report opener. See the identical banner on
    /// <see cref="OpenChallanReconciliation"/>.</para>
    /// </summary>
    public void OpenTcsChallanReconciliation()
    {
        if (Company is not { TcsEnabled: true }) return;

        var page = new TcsChallanReconciliationViewModel(Company);
        OpenPageColumn(new GatewayColumn(page.Title, page), Screen.TcsChallanReconciliation,
            "TCS Challan Reconciliation", () => TcsChallanReconciliation = page);
    }

    /// <summary>True while the TCS Challan Reconciliation report page is the active screen (drives its arrow-key nav).</summary>
    public bool IsTcsChallanReconciliationScreen =>
        CurrentScreen == Screen.TcsChallanReconciliation && TcsChallanReconciliation is not null;

    /// <summary>
    /// Opens the <b>Form 27EQ</b> quarterly-TCS-return report page (Reports → GST Reports → TCS → Form 27EQ; Phase 7
    /// slice 6) as a page column: the collector / challan / collectee blocks + control totals for a chosen FY + quarter,
    /// with a Ctrl+A FVU export and an Alt+B save-return. A no-op unless TCS is enabled (the menu item + the open path
    /// are gated on <see cref="Company.TcsEnabled"/>), so a non-TCS company never reaches it (ER-13).
    /// </summary>
    public void OpenForm27EQ()
    {
        if (Company is not { TcsEnabled: true }) return;

        var page = new Form27EQViewModel(Company);
        var form27EQ = FormMenuLabel("27EQ");
        OpenPageColumn(new GatewayColumn(form27EQ, page), Screen.Form27EQ,
            $"{form27EQ} (Quarterly TCS Return)", () => Form27EQ = page);
    }

    /// <summary>True while the Form 27EQ return report page is the active screen (drives its arrow-key nav).</summary>
    public bool IsForm27EQScreen => CurrentScreen == Screen.Form27EQ && Form27EQ is not null;

    /// <summary>
    /// Alt+B on the Form 27EQ screen — <b>save &amp; return</b>: writes the FVU-compatible flat file for the current
    /// return to the export folder (the "save") then pops back to the menu (the "return"). A no-op off that screen.
    /// </summary>
    public void SaveReturnForm27EQ()
    {
        if (!IsForm27EQScreen || Form27EQ is null) return;
        Form27EQ.ExportFvu();
        BackFromPage();
    }

    // =============================================================== screen: TDS/TCS certificates & control chart (slice 7)

    /// <summary>
    /// Opens the <b>Form 16A</b> TDS-certificate report page (Reports → GST Reports → TDS → Form 16A; Phase 7 slice 7;
    /// catalog §13). Pick a deductee + FY/quarter and export the deterministic, de-branded certificate PDF (Ctrl+A) or
    /// save-and-return (Alt+B). A no-op unless TDS is enabled (the menu item + open path are gated on
    /// <see cref="Company.TdsEnabled"/>), so a non-TDS company never reaches it (ER-13).
    /// </summary>
    public void OpenForm16A()
    {
        if (Company is not { TdsEnabled: true }) return;

        var page = new Form16AViewModel(Company);
        var form16A = FormMenuLabel("16A");
        OpenPageColumn(new GatewayColumn(form16A, page), Screen.Form16A,
            $"{form16A} (TDS Certificate)", () => Form16A = page);
    }

    /// <summary>True while the Form 16A certificate page is the active screen (drives its arrow-key nav).</summary>
    public bool IsForm16AScreen => CurrentScreen == Screen.Form16A && Form16A is not null;

    /// <summary>Alt+B on the Form 16A screen — <b>save &amp; return</b>: writes the certificate PDF then pops back to the menu.</summary>
    public void SaveReturnForm16A()
    {
        if (!IsForm16AScreen || Form16A is null) return;
        Form16A.ExportPdf();
        BackFromPage();
    }

    /// <summary>
    /// Opens the <b>Form 27D</b> TCS-certificate report page (Reports → GST Reports → TCS → Form 27D; Phase 7 slice 7;
    /// catalog §13) — the collector's mirror of Form 16A. Pick a collectee + FY/quarter and export the certificate PDF
    /// (Ctrl+A) or save-and-return (Alt+B). A no-op unless TCS is enabled (gated on <see cref="Company.TcsEnabled"/>, ER-13).
    /// </summary>
    public void OpenForm27D()
    {
        if (Company is not { TcsEnabled: true }) return;

        var page = new Form27DViewModel(Company);
        var form27D = FormMenuLabel("27D");
        OpenPageColumn(new GatewayColumn(form27D, page), Screen.Form27D,
            $"{form27D} (TCS Certificate)", () => Form27D = page);
    }

    /// <summary>True while the Form 27D certificate page is the active screen (drives its arrow-key nav).</summary>
    public bool IsForm27DScreen => CurrentScreen == Screen.Form27D && Form27D is not null;

    /// <summary>Alt+B on the Form 27D screen — <b>save &amp; return</b>: writes the certificate PDF then pops back to the menu.</summary>
    public void SaveReturnForm27D()
    {
        if (!IsForm27DScreen || Form27D is null) return;
        Form27D.ExportPdf();
        BackFromPage();
    }

    /// <summary>
    /// Opens the <b>Form 27A</b> return-control-chart report page (Reports → GST Reports → TDS/TCS → Form 27A; Phase 7
    /// slice 7; catalog §13). Pick a return (26Q/27EQ) + FY/quarter and export the deterministic, de-branded control
    /// chart PDF (Ctrl+A) or save-and-return (Alt+B). <paramref name="initialForm"/> ("26Q"/"27EQ") pre-selects the
    /// return the menu entry represents. A no-op unless the corresponding tax is enabled (ER-13).
    /// </summary>
    public void OpenForm27A(string initialForm)
    {
        bool available = initialForm switch
        {
            "27EQ" => Company is { TcsEnabled: true },
            _ => Company is { TdsEnabled: true },
        };
        if (!available) return;

        var page = new Form27AViewModel(Company!, initialForm);
        OpenPageColumn(new GatewayColumn("Form 27A", page), Screen.Form27A,
            "Form 27A (Return Control Chart)", () => Form27A = page);
    }

    /// <summary>True while the Form 27A control-chart page is the active screen (drives its arrow-key nav).</summary>
    public bool IsForm27AScreen => CurrentScreen == Screen.Form27A && Form27A is not null;

    /// <summary>Alt+B on the Form 27A screen — <b>save &amp; return</b>: writes the control-chart PDF then pops back to the menu.</summary>
    public void SaveReturnForm27A()
    {
        if (!IsForm27AScreen || Form27A is null) return;
        Form27A.ExportPdf();
        BackFromPage();
    }

    // =============================================================== screen: cost reports

    /// <summary>
    /// Opens a cost-centre report (Reports → Statements of Accounts → Cost Centres → Category Summary /
    /// Cost Centre Break-up) as a page column on the right of the cascade.
    ///
    /// <para>🔴🔴 <b>SUPERSEDED BY W-V2 AND CURRENTLY UNREACHABLE — DELETE IT, DO NOT WIRE IT BACK UP.</b>
    /// Census row 11.10 was re-homed onto <see cref="ReportKind.CostCategorySummary"/> /
    /// <see cref="ReportKind.CostCentreBreakup"/> / <see cref="ReportKind.CostCentreLedgerBreakup"/>, and BOTH
    /// doors that used to land here — the "Cost Centres" menu column and the "C" quick-button — now call
    /// <c>OpenReport</c>. This method, <see cref="CostReportsViewModel"/>, <see cref="CostReportKind"/> and
    /// <see cref="Screen.CostReport"/> therefore have <b>zero production callers</b>.</para>
    ///
    /// <para>They are left standing for exactly one wave, under this banner, because the wave that re-homed
    /// them was told not to delete a screen until its replacement route was proven — and the proof is the test
    /// suite that ships with the re-home, not this method. The banner is the whole point: unreachable code with
    /// NO notice on it is this repository's own filed defect (<c>CostReports.BuildLedgerBreakup</c> sat that way
    /// for months, which is the reason its route is in the list above). Removing these is a named follow-up.</para>
    /// </summary>
    public void OpenCostReport(CostReportKind kind)
    {
        if (Company is null) return;

        var vm = new CostReportsViewModel(Company, kind);
        OpenPageColumn(new GatewayColumn(vm.Title, vm), Screen.CostReport, vm.Title, () => CostReports = vm);
    }

    // =============================================================== screen: interest calculation

    /// <summary>
    /// Opens the Interest Calculation report (Reports → Statements of Accounts → Interest Calculation) as a
    /// page column: each interest-enabled ledger's accrued interest (principal / rate / days / interest,
    /// right-aligned) over the company period, plus the total. A projection over the posted vouchers.
    ///
    /// <para>🔴🔴 <b>SUPERSEDED BY W-Y4 AND CURRENTLY UNREACHABLE FROM THE PRODUCT — DELETE IT, DO NOT WIRE IT
    /// BACK UP.</b> Census row 11.11's first gap was re-homed onto <see cref="ReportKind.InterestCalculation"/>
    /// (<see cref="OpenInterestCalculationReport"/>), and <b>both</b> doors that used to land here now call it:
    /// the "Interest Calculation" menu row and the <b>"Int"</b> quick-button on the button bar. This method,
    /// <see cref="InterestReportViewModel"/> and <see cref="Screen.InterestReport"/> therefore have <b>zero
    /// production callers</b>. See the identical banner on <see cref="OpenChallanReconciliation"/>.</para>
    ///
    /// <para>The re-home changes no figure by default: this page computed its window as books-begin → last
    /// voucher date (or the financial-year end on an empty book), which is the SAME expression
    /// <c>ReportsViewModel.ComputeAsOf</c> evaluates for the report's default as-of.</para>
    /// </summary>
    public void OpenInterestReport()
    {
        if (Company is null) return;

        var vm = new InterestReportViewModel(Company);
        OpenPageColumn(new GatewayColumn(vm.Title, vm), Screen.InterestReport, vm.Title,
            () => InterestReport = vm);
    }

    // =============================================================== screen: forex gain/loss

    /// <summary>
    /// Opens the Forex Gain/Loss report (Reports → Statements of Accounts → Forex Gain/Loss) as a page
    /// column: every open foreign-currency ledger balance revalued at an editable as-of rate, with the
    /// per-ledger and net unrealized gain/loss; "Book adjustment" posts the balanced revaluation Journal.
    /// </summary>
    public void OpenForexReport()
    {
        if (Company is null) return;

        var vm = new ForexReportViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn(vm.Title, vm), Screen.ForexReport, vm.Title,
            () => ForexReport = vm);
    }

    // =============================================================== screen: budget variance

    /// <summary>
    /// Opens the Budget Variance report (Reports → Statements of Accounts → Budgets → Budget Variance) as a
    /// page column: for the chosen budget, each target's Budget / Actual / Variance over the budget period.
    ///
    /// <para>🔴🔴 <b>SUPERSEDED BY W-V2 AND CURRENTLY UNREACHABLE — DELETE IT, DO NOT WIRE IT BACK UP.</b>
    /// Census row 11.11 was re-homed onto <see cref="ReportKind.BudgetVariance"/>; the "Budget Variance" menu
    /// row now calls <c>OpenReport</c> and nothing else ever called this. See the identical banner on
    /// <see cref="OpenCostReport"/> for why it is left standing for one wave rather than deleted in the same
    /// change that stopped calling it.</para>
    /// </summary>
    public void OpenBudgetVariance()
    {
        if (Company is null) return;

        var vm = new BudgetVarianceViewModel(Company);
        OpenPageColumn(new GatewayColumn(vm.Title, vm), Screen.BudgetVariance, vm.Title,
            () => BudgetVariance = vm);
    }

    /// <summary>
    /// Opens the "Statements of Accounts → Budgets" submenu column directly (the public entry a hotkey/test
    /// uses). Rebuilds the cascade to [root → Budgets] and focuses the submenu.
    /// </summary>
    public void ShowBudgetsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Statements of Accounts");
        OpenSubmenuColumn(BuildBudgetsColumn(), GatewayMenu.Budgets,
            "Gateway of Apex Solutions — Budgets");
    }

    // =============================================================== screen: banking

    /// <summary>
    /// Opens the Bank Reconciliation page (Transactions → Banking → Bank Reconciliation) as a page column:
    /// pick a bank ledger, edit each transaction's Bank Date, and see Balance-as-per-Books vs -Bank.
    /// </summary>
    public void OpenBankReconciliation()
    {
        if (Company is null) return;

        var vm = new BankReconciliationViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn(vm.Title, vm), Screen.BankReconciliation, vm.Title,
            () => BankReconciliation = vm);
    }

    /// <summary>
    /// Opens the Import Bank Statement page (Transactions → Banking → Import Bank Statement) as a page
    /// column: point to a CSV, run the engine auto-match, and review matched/unmatched rows.
    /// </summary>
    public void OpenBankStatementImport()
    {
        if (Company is null) return;

        var vm = new BankStatementImportViewModel(Company, _storage, onChanged: () => { });
        OpenPageColumn(new GatewayColumn(vm.Title, vm), Screen.BankStatementImport, vm.Title,
            () => BankStatementImport = vm);
    }

    /// <summary>
    /// Opens the "Transactions → Banking" submenu column directly (the public entry a hotkey/test uses).
    /// Rebuilds the cascade to [root → Banking] and focuses the submenu.
    /// </summary>
    public void ShowBankingMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Banking");
        OpenSubmenuColumn(BuildBankingColumn(), GatewayMenu.Banking,
            "Gateway of Apex Solutions — Banking");
    }

    /// <summary>Reconciles the current BRS page (page "Reconcile" button).</summary>
    public void ReconcileBank()
    {
        if (CurrentScreen == Screen.BankReconciliation)
            BankReconciliation?.Reconcile();
    }

    /// <summary>Runs the statement import on the current page (page "Import" button).</summary>
    public void ImportBankStatement()
    {
        if (CurrentScreen == Screen.BankStatementImport)
            BankStatementImport?.Import();
    }

    // =============================================================== screen: outstandings

    /// <summary>
    /// Opens the Outstandings page (Reports → Statements of Accounts → Outstandings → Receivables/Payables)
    /// as a page column: the open bill-wise bills for the chosen side with due date, pending amount and
    /// ageing. Spacebar multi-selects bills and Alt+A opens a settlement voucher pre-loaded with them; the page
    /// itself posts nothing.
    /// </summary>
    public void OpenOutstandings(OutstandingsKind kind)
    {
        if (Company is null) return;

        var vm = new OutstandingsViewModel(Company, kind);
        var title = kind == OutstandingsKind.Receivables ? "Outstandings — Receivables" : "Outstandings — Payables";
        OpenPageColumn(new GatewayColumn(vm.Title, vm), Screen.Outstandings, title,
            () => Outstandings = vm);
    }

    /// <summary>
    /// Opens the "Statements of Accounts → Outstandings" submenu column directly (the public entry a
    /// hotkey/test uses). Rebuilds the cascade to [root → Outstandings] and focuses the submenu.
    /// </summary>
    public void ShowOutstandingsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Statements of Accounts");
        OpenSubmenuColumn(BuildOutstandingsColumn(), GatewayMenu.Outstandings,
            "Gateway of Apex Solutions — Outstandings");
    }

    /// <summary>
    /// Opens the "Statements of Accounts" hub submenu column directly (Reports → Statements of Accounts).
    /// Rebuilds the cascade to [root → Statements of Accounts] and focuses the hub.
    /// </summary>
    public void ShowStatementsOfAccountsMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Statements of Accounts");
        OpenSubmenuColumn(BuildStatementsOfAccountsColumn(), GatewayMenu.StatementsOfAccounts,
            "Gateway of Apex Solutions — Statements of Accounts");
    }

    /// <summary>
    /// Opens the "Statements of Accounts → Cost Centres" submenu column directly (the public entry a
    /// hotkey/test uses). Rebuilds the cascade to [root → Cost Centres] and focuses the submenu.
    /// </summary>
    public void ShowCostCentresMenu()
    {
        if (Company is null) { ShowCompanySelect(); return; }
        SelectRootItem("Statements of Accounts");
        OpenSubmenuColumn(BuildCostCentresColumn(), GatewayMenu.CostCentres,
            "Gateway of Apex Solutions — Cost Centres");
    }

    /// <summary>
    /// Adds a page column to the right of the cascade (replacing any existing rightmost page/submenu of
    /// the active column), sets the matching sub-screen property + <see cref="CurrentScreen"/>, and
    /// leaves the menu columns to its left visible. Falls back to a lone cascade if none exists yet.
    /// </summary>
    private void OpenPageColumn(GatewayColumn pageColumn, Screen screen, string title, Action setPage)
    {
        EnterCascade();

        // Ensure there is at least a root column to sit the page beside.
        if (Columns.Count == 0 || Columns.All(c => c.IsPage))
        {
            Columns.Clear();
            var root = BuildRootColumn();
            Columns.Add(root);
            root.SelectFirstSelectable();
            ActiveColumnIndex = 0;
        }

        // Trim after the LAST MENU column — this removes any page column that is already open (whether
        // it is the active column or sits to the right of it), so a page is REPLACED, never stacked.
        // There is therefore AT MOST ONE page column, always the rightmost.
        TrimColumnsAfter(LastMenuColumnIndex());
        ClearSubScreens();
        setPage();
        Columns.Add(pageColumn);
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = screen;
        ScreenTitle = title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// Index of the rightmost MENU column (the deepest submenu). Used to trim away any existing page
    /// column before appending a new one so opening a page always REPLACES the current page.
    /// </summary>
    private int LastMenuColumnIndex()
    {
        for (var i = Columns.Count - 1; i >= 0; i--)
            if (Columns[i].IsMenu) return i;
        return -1;
    }

    /// <summary>
    /// Index of the column hosting <paramref name="page"/> (reference identity), or -1.
    /// <para>Used by a route that appends a column BESIDE a live page instead of replacing it — the print
    /// preview over the Multi-Account Printing panel — so that route can trim its own previous output without
    /// trimming the page it was launched from. <see cref="TrimColumnsAfter"/> with
    /// <see cref="LastMenuColumnIndex"/> would take that page away too.</para>
    /// </summary>
    private int IndexOfColumnHosting(object page)
    {
        for (var i = 0; i < Columns.Count; i++)
            if (ReferenceEquals(Columns[i].Page, page)) return i;
        return -1;
    }

    /// <summary>
    /// Removes every column after <paramref name="index"/> (keeps [0..index]).
    /// <para>WI-1 (DEFECT 2) — this is the single choke point every page-REPLACING route funnels through, so an
    /// armed Alt+C create-on-the-fly is disarmed HERE the moment its column is trimmed away. Clearing it only in
    /// <see cref="BackFromPage"/> left the request armed after any navigation and soft-locked Alt+C for the rest
    /// of the session.</para>
    /// </summary>
    private void TrimColumnsAfter(int index)
    {
        for (var i = Columns.Count - 1; i > index; i--)
            Columns.RemoveAt(i);

        AbandonCreateOnTheFlyIfColumnGone();
    }

    /// <summary>Nulls every page view model (they are mutually exclusive — at most one page column open).</summary>
    private void ClearSubScreens()
    {
        // WI-11: the open master is going away with its page view model — the Accept confirmation goes with it.
        ResetMasterAcceptPrompt();

        Reports = null;
        VoucherEntry = null;
        InventoryVoucherEntry = null;
        LedgerMaster = null;
        AccountGroupMaster = null;
        MultiMasterCreate = null;
        ChartOfAccounts = null;
        Outstandings = null;
        CostCategoryMaster = null;
        CostCentreMaster = null;
        CostReports = null;
        BudgetMaster = null;
        BudgetVariance = null;
        BankReconciliation = null;
        BankStatementImport = null;
        ScenarioMaster = null;
        InterestReport = null;
        CurrencyMaster = null;
        ForexReport = null;
        StockGroupMaster = null;
        StockCategoryMaster = null;
        UnitMaster = null;
        VoucherTypeMaster = null;
        GodownMaster = null;
        StockItemMaster = null;
        BatchMaster = null;
        BatchAllocation = null;
        BomMaster = null;
        BomNameList = null;
        CopyBomDetails = null;
        ManufacturingJournalEntry = null;
        JobWorkOrderEntry = null;
        MaterialMovementEntry = null;
        PosBilling = null;
        AlterCompany = null;
        GstConfig = null;
        VoucherNumberingConfig = null;
        GstRateSetup = null;
        Cmp08Report = null;
        Gstr4Report = null;
        Gstr6Report = null;
        GstOfflineReturns = null;
        ElectronicLedgersReport = null;
        ItcSetOffReport = null;
        ItcReversalReport = null;
        Gstr2bReconReport = null;
        ItcGateReport = null;
        QrmpReport = null;
        GstAmendmentsReport = null;
        EInvoiceEWayStatusReport = null;
        ImsActions = null;
        RunSetOff = null;
        PostItcReversal = null;
        RecordIsdCredit = null;
        Drc03Payment = null;
        ImportGstr2b = null;
        GenerateEInvoice = null;
        GenerateEWayBill = null;
        NatureOfPaymentMaster = null;
        NatureOfGoodsMaster = null;
        GstRegistrationsMaster = null;
        GstClassificationMaster = null;
        TdsStatPayment = null;
        ChallanReconciliation = null;
        Form26Q = null;
        TcsStatPayment = null;
        TcsChallanReconciliation = null;
        Form27EQ = null;
        Form16A = null;
        Form27D = null;
        Form27A = null;
        PriceLevels = null;
        PriceLists = null;
        ReorderLevels = null;
        EmployeeCategoryMaster = null;
        EmployeeGroupMaster = null;
        EmployeeMaster = null;
        PayrollUnitMaster = null;
        AttendanceTypeMaster = null;
        PayHeadMaster = null;
        SalaryDetails = null;
        AttendanceVoucher = null;
        PayrollVoucher = null;
        PfEcrReport = null;
        EsiContributionReport = null;
        ProfessionalTaxRegister = null;
        GratuityProvisionRegister = null;
        BonusRegister = null;
        KeralaFloodCessPage = null;
        TaxDeclarationMaster = null;
        Form24Q = null;
        Form16 = null;
        Form12Ba = null;
        ReportConfig = null;
        BasisOfValues = null;
        AgeingCriteria = null;
        ExceptionReports = null;
        ReportSortFilter = null;
        AddComparisonColumn = null;
        AutoColumns = null;
        SaveView = null;
        SavedViews = null;
        SwitchTo = null;
        MoreDetails = null;
        PrintPreview = null;
        PrintConfigPanel = null;
        PrinterPanel = null;
        MultiAccountPrint = null;
        MultiAccountExportPanel = null;
        ExportPanel = null;
        ExportDataPanel = null;
        ImportDataPanel = null;
        BackupCompanyPanel = null;
        RestoreCompanyPanel = null;
        VerifyDataPanel = null;
        SplitCompanyPanel = null;
        EmailCompose = null;
        SmtpSettings = null;
        AppSettings = null;
        // Census 16.2 — the two Security Control panels. Cleared like every other sub-screen so a re-open
        // re-reads the aggregate rather than showing a stale user list.
        SecurityUsers = null;
        PasswordPolicy = null;
        DataVault = null;
        CompanyUnlock = null;
        WhatsAppShare = null;
        Dashboard = null;
        LedgerVouchers = null;
        VoucherDetail = null;
        InventoryVoucherDetail = null;
    }

    /// <summary>Enters cascade mode (Gateway) — the centred pre-company menu is hidden.</summary>
    private void EnterCascade()
    {
        Menu.Clear();
        IsGatewayCascade = true;
    }

    /// <summary>Leaves cascade mode — the centred menu is shown again (pre-company screens).</summary>
    private void LeaveCascade()
    {
        Columns.Clear();
        // WI-1 (DEFECT 2) — leaving the cascade takes any create column with it; disarm so Alt+C is not soft-locked.
        AbandonCreateOnTheFlyIfColumnGone();
        IsGatewayCascade = false;
    }

    // =============================================================== form key helpers

    /// <summary>Ctrl+A on a form page: accept the current voucher / create the current ledger.</summary>
    public void AcceptCurrent() => ActivateSelected();

    /// <summary>
    /// ABANDONS the in-progress entry screen — discards what is being keyed (no save) and pops its page column.
    /// This is the <b>Escape</b> verb and the verb behind the six on-screen "Cancel" buttons.
    ///
    /// <para><b>🔴 It is NOT voucher cancellation, and it used to be called <c>CancelVoucher</c>.</b> Under that
    /// name it was bound to Alt+X app-wide, which spent the reference product's voucher-CANCEL accelerator on
    /// throwing away the screen. Phase 10.11 S3 took Alt+X back for
    /// <see cref="RequestCancelHighlightedVoucher"/> and renamed this method to what it actually does, so the two
    /// verbs can never again be confused by their names. Renamed rather than deleted <b>deliberately</b>: the
    /// plan's wording ("delete it so the compile breaks") would have destroyed a live feature — the rename breaks
    /// the compile at every stale caller just the same, and the behaviour survives.</para>
    /// </summary>
    public void AbandonEntry()
    {
        if (CurrentScreen == Screen.VoucherEntry)
            VoucherEntry?.Cancel();
        else if (CurrentScreen == Screen.InventoryVoucherEntry)
            InventoryVoucherEntry?.Cancel();
        else if (CurrentScreen == Screen.ManufacturingJournalEntry)
            ManufacturingJournalEntry?.Cancel();
        else if (CurrentScreen == Screen.JobWorkOrderEntry)
            JobWorkOrderEntry?.Cancel();
        else if (CurrentScreen == Screen.MaterialMovementEntry)
            MaterialMovementEntry?.Cancel();
        else if (CurrentScreen == Screen.PosBilling)
            PosBilling?.Cancel();
        else if (CurrentScreen is Screen.LedgerMaster or Screen.AccountGroupMaster or Screen.CostCategoryMaster
                 or Screen.CostCentreMaster or Screen.BudgetMaster or Screen.ScenarioMaster
                 or Screen.CurrencyMaster or Screen.StockGroupMaster or Screen.StockCategoryMaster
                 or Screen.UnitMaster or Screen.GodownMaster or Screen.StockItemMaster
                 or Screen.VoucherTypeMaster
                 or Screen.BatchMaster or Screen.BatchAllocation
                 or Screen.BomMaster or Screen.ReorderLevelsMaster
                 or Screen.GstConfig or Screen.GstRateSetup
                 or Screen.NatureOfPaymentMaster or Screen.NatureOfGoodsMaster
                 or Screen.GstRegistrationsMaster or Screen.GstClassificationMaster
                 or Screen.TdsStatPayment or Screen.TcsStatPayment
                 or Screen.EmployeeCategoryMaster or Screen.EmployeeGroupMaster or Screen.EmployeeMaster
                 or Screen.PayrollUnitMaster or Screen.AttendanceTypeMaster
                 or Screen.PayHeadMaster or Screen.SalaryStructureMaster
                 or Screen.MultiMasterCreate)
            BackFromPage();
    }

    // ====================================================== Phase 10.11 S3: Alt+X — cancel a POSTED voucher

    /// <summary>
    /// The voucher a raised cancellation confirmation will act on, or <see cref="Guid.Empty"/> when the
    /// confirmation currently up (if any) is the ordinary master Accept.
    ///
    /// <para>This is what makes the WI-11 confirmation ONE channel rather than two. A second flag + a second
    /// pair of Y/N key arms would have to be inserted somewhere in the window's first-match-wins chain, and the
    /// Alt+Y hole S1 closed (a stray accelerator answering a confirmation nobody read) is exactly the class of
    /// defect that duplication produces. Arming this id re-points the SAME prompt at a different action;
    /// <see cref="ConfirmMasterAccept"/> branches on it and <see cref="ResetMasterAcceptPrompt"/> disarms it.</para>
    /// </summary>
    private Guid _pendingCancelVoucherId;

    /// <summary>
    /// <b>Alt+X — raise the single Y/N confirmation for cancelling the voucher highlighted in the live report.</b>
    /// Returns <c>true</c> when the prompt was raised; <c>false</c> (a quiet no-op, or a named message) otherwise.
    ///
    /// <para><b>🔴 FIDELITY — UNVERIFIED-BY-DESIGN, our choice, corpus silent.</b> The source corpus says only
    /// that Alt+X cancels a voucher (Book PDF p.437); it nowhere describes what cancelling MEANS. Retaining the
    /// voucher's number, leaving the books unaffected, greying the row, over-printing "CANCELLED" and <b>this
    /// prompt's wording</b> are all OURS. The confirmation is deliberately a <b>SINGLE</b> prompt: the corpus's
    /// published double confirmation ("… Yes or No?" then "Are you sure Yes or No?") is attested for a master and
    /// for a group company, not for a voucher, and we decline to copy it across by analogy.</para>
    ///
    /// <para><b>The four gates, and why each is here rather than in the key handler.</b> The window's Alt+X arm
    /// decides only that the keystroke is ours (report context, not typing, no open picker, no Ctrl). Everything
    /// that depends on DATA is decided here so the on-screen route and any future button route cannot diverge
    /// from the accelerator:
    /// <list type="bullet">
    ///   <item>no company open, or no live report — inert;</item>
    ///   <item>a confirmation is already up — inert, so Alt+X cannot stack a second prompt over the first;</item>
    ///   <item>the highlighted row resolves to no voucher — a header, a total, an empty-state note, or no
    ///         selection at all. One lookup answers all of them, including the <see cref="Guid.Empty"/> a
    ///         non-drillable row carries, because no posted voucher can ever hold that id. A separate
    ///         <c>id == Guid.Empty</c> clause stood here and was REMOVED after a mutation run showed nothing
    ///         could distinguish it from the lookup: a guard no test can fail is dead code wearing the costume
    ///         of safety;</item>
    ///   <item>the voucher is ALREADY cancelled — refused with a named message rather than silently re-armed.
    ///         Re-cancelling is harmless to the books, but a prompt that asks a question whose answer changes
    ///         nothing trains an operator to answer prompts without reading them;</item>
    ///   <item>🔴 the voucher still holds a LIVE IRN or a LIVE e-Way Bill — refused, naming the portal document,
    ///         because cancelling it locally is a ONE-WAY DOOR that strands the statutory one. See
    ///         <see cref="LiveStatutoryDocumentBlocker"/>.</item>
    /// </list></para>
    /// </summary>
    public bool RequestCancelHighlightedVoucher()
    {
        if (Company is null || Reports is null) return false;
        if (IsAcceptPromptOpen) return false;

        // A previous outcome's notice goes before a new question is asked: the two bars share the status-bar row,
        // so leaving a stale notice up would paint it underneath the confirmation the operator is being asked.
        Notice = string.Empty;

        if (Reports.SelectedRow is not { } selected) return false;

        // Census rows 4.9–4.16 — the Day Book lists the pure-stock aggregate too, and Alt+X is attested on this
        // report for it (help.tallysolutions.com day-book page: "Press Alt+X to cancel", on a Day Book that
        // covers "all the vouchers, irrespective of the type of voucher"). Asked BEFORE the accounting lookup
        // because the two slots are mutually exclusive and this one is the cheaper test; either order is correct.
        if (selected.DrillInventoryVoucherId != Guid.Empty)
            return RequestCancelInventoryVoucher(selected.DrillInventoryVoucherId);

        var id = selected.DrillVoucherId;
        if (Company.FindVoucher(id) is not { } voucher) return false;

        if (voucher.Cancelled)
        {
            RaiseLifecycleNotice($"{VoucherLabel(voucher)} is already cancelled.");
            return false;
        }

        if (LiveStatutoryDocumentBlocker(voucher) is { } blocker)
        {
            RaiseLifecycleNotice($"Cannot cancel {VoucherLabel(voucher)}: it carries {blocker}. "
                              + "Cancel that at the portal first, then cancel the voucher.");
            return false;
        }

        _pendingCancelVoucherId = id;
        // 🔴 UNVERIFIED-BY-DESIGN — ours, corpus silent (the corpus says only "To cancel a voucher", Book p.437).
        // WHAT THIS SENTENCE MUST NOT SAY, and did: "the books are unaffected". It is the exact opposite of what
        // cancelling does — every balance the voucher touched MOVES, which is the whole point of the verb and is
        // what the design's own T-5 requires ("every balance moves by exactly the invoice"). There is no un-cancel
        // (ORCHESTRATOR RULING 3) and no alteration route yet (S5), so an operator who read the old wording as "my
        // figures will not move" and pressed Y had no way back. `The_prompt_tells_the_truth_about_the_books` now
        // asserts the wording AND the balance movement in one case so the two cannot drift apart again.
        AcceptPromptText = $"Cancel {VoucherLabel(voucher)}? "
                           + "The number is kept, but the entry stops counting — every balance it touched will "
                           + "move. This cannot be undone. (Y/N)";
        IsAcceptPromptOpen = true;
        return true;
    }

    /// <summary>
    /// The live portal document that makes cancelling <paramref name="voucher"/> a one-way door, or <c>null</c>
    /// when there is none.
    ///
    /// <para>🔴 <b>Why Cancel refuses instead of proceeding.</b> <c>LedgerService.Cancel</c> sets a flag and
    /// nothing else, so a <c>Generated</c> <c>EInvoiceRecord</c> keeps its IRP-issued IRN, AckNo and AckDate. But
    /// the ONLY route in the app to cancel that IRN at the IRP is the Generate E-Invoice screen, and its
    /// <c>Rebuild()</c> lists <c>Vouchers.Where(v =&gt; !v.Cancelled)</c> — so the moment the voucher is cancelled
    /// locally it LEAVES that screen and the IRN can never be cancelled from here again. The app would be holding
    /// a live IRN for a document that is void in its own books, with no way back.
    /// <c>GenerateEWayBillViewModel.Rebuild()</c> carries the identical filter, so the e-Way Bill has the identical
    /// trap.</para>
    ///
    /// <para><b>Refusing is not a dead end — it is an ORDER.</b> The voucher is still live, so it is still listed
    /// on both portal screens: cancel the IRN / EWB there (24-hour window), which moves the record to
    /// <c>Cancelled</c>, and this gate lifts. The alternative — admitting locally-cancelled vouchers back into
    /// those screens — would leave the two states drifting apart in every report meanwhile. This mirrors the
    /// refusal §6.4 item 3 already specifies for Delete on a voucher carrying an e-invoice/e-Way record.</para>
    ///
    /// <para><b>Scope.</b> Only <c>Generated</c> blocks. <c>Pending</c> was never sent to the portal, and
    /// <c>Cancelled</c> / <c>Failed</c> / <c>NotApplicable</c> hold nothing that can be stranded.</para>
    /// </summary>
    private string? LiveStatutoryDocumentBlocker(Voucher voucher)
    {
        if (Company is null) return null;

        var irn = Company.EInvoiceRecords.FirstOrDefault(
            r => r.SourceVoucherId == voucher.Id && r.Status == EInvoiceStatus.Generated);
        var ewb = Company.EWayBillRecords.FirstOrDefault(
            r => r.SourceVoucherId == voucher.Id && r.Status == EWayStatus.Generated);

        return (irn, ewb) switch
        {
            (not null, not null) => "a live IRN and a live e-Way Bill",
            (not null, null)     => "a live IRN",
            (null, not null)     => "a live e-Way Bill",
            _                    => null,
        };
    }

    /// <summary>"Sales No. 3 dated 15-Apr-2024" — the operator-facing identity of a voucher, used in the
    /// cancellation prompt and its result message so both name the same document the report row shows.</summary>
    private string VoucherLabel(Voucher voucher)
    {
        var typeName = Company?.FindVoucherType(voucher.TypeId)?.Name ?? "Voucher";
        var number = Company?.FormatVoucherNumber(voucher) ?? string.Empty;
        var numberPart = string.IsNullOrWhiteSpace(number) ? string.Empty : $" No. {number}";
        return $"{typeName}{numberPart} dated {voucher.Date:dd-MMM-yyyy}";
    }

    /// <summary>
    /// <b>Alt+X on a Day Book row standing for a PURE-STOCK voucher</b> — census rows 4.9–4.16. Raises the SAME
    /// single Y/N confirmation the accounting verb raises, on the SAME one channel.
    ///
    /// <para><b>FIDELITY (R7; RULING 14).</b> <i>help.tallysolutions.com/tally-prime/accounting-reports-tally/
    /// day-book-tally/</i> (fetched 2026-09-14) attests both halves of this route on this report: the Day Book's
    /// "All Vouchers" view <i>"displays Day Book for all the vouchers, irrespective of the type of voucher"</i>,
    /// including <i>"Delivery Note, Physical Stock Voucher, and others"</i>, and <i>"Press Alt+X to cancel"</i>.
    /// The prompt WORDING is ours and unverified-by-design, as the accounting one is.</para>
    ///
    /// <para>🔴 <b>THERE IS NO <c>LiveStatutoryDocumentBlocker</c> CHECK HERE, and that is measured rather than
    /// forgotten.</b> That blocker exists because cancelling an accounting voucher that holds a live IRN or
    /// e-Way Bill is a one-way door — the voucher leaves the Generate E-Invoice screen (which filters
    /// <c>!v.Cancelled</c>) and the portal document can never be cancelled from the app again. A pure-stock
    /// voucher cannot hold either: both records key on the ACCOUNTING aggregate, and neither generate screen
    /// lists inventory vouchers at all. Running the blocker here would be a guard no test could ever fail.</para>
    ///
    /// <para><b>Already-cancelled is refused with a named message</b>, not silently re-armed — the same reason
    /// the accounting arm gives: a prompt whose answer changes nothing trains an operator to answer prompts
    /// without reading them.</para>
    /// </summary>
    private bool RequestCancelInventoryVoucher(Guid voucherId)
    {
        if (Company!.FindInventoryVoucher(voucherId) is not { } voucher) return false;

        if (voucher.Cancelled)
        {
            RaiseLifecycleNotice($"{InventoryVoucherLabel(voucher)} is already cancelled.");
            return false;
        }

        _pendingCancelInventoryVoucherId = voucherId;
        AcceptPromptText = $"Cancel {InventoryVoucherLabel(voucher)}? "
                           + "The number is kept, but the entry stops counting — the stock it moved will move "
                           + "back. This cannot be undone. (Y/N)";
        IsAcceptPromptOpen = true;
        return true;
    }

    /// <summary>
    /// The armed PURE-STOCK cancellation (census 4.9–4.16) — a third slot on the ONE confirmation channel,
    /// beside <see cref="_pendingCancelVoucherId"/> and <see cref="_pendingDeleteKind"/>.
    ///
    /// <para><b>Why a separate field rather than reusing <see cref="_pendingCancelVoucherId"/> with a kind
    /// flag.</b> A shared id slot would make <see cref="ConfirmMasterAccept"/> resolve the aggregate by asking
    /// the screen, and the screen can change between arming and answering. Two typed slots make the armed
    /// action self-describing: whichever is non-empty says both what to do and which book to do it in. It is
    /// torn down in <see cref="ResetMasterAcceptPrompt"/> with the other two, which is the invariant that stops
    /// a plain "Y" on an unrelated later prompt executing it.</para>
    /// </summary>
    private Guid _pendingCancelInventoryVoucherId;

    /// <summary>
    /// "Y" on a pure-stock cancellation: runs the engine verb, saves, and reports. The mirror of
    /// <see cref="CancelPendingVoucher"/>, including its rollback discipline — the edit-log entry the engine
    /// appends is held so a failed save can discard BOTH halves of the verb, or the log would keep a line
    /// saying this voucher was cancelled when it was not.
    ///
    /// <para>🔴 <b>The negative-stock consequence is SURFACED, not swallowed.</b> Un-doing an inward movement
    /// can retro-drive a later outward one below zero; the engine no longer blocks that (NS-3) and reports it
    /// through <c>DetectNegativeStock</c>. Saying nothing would leave an operator with a silently negative
    /// on-hand, so the shortfall count is appended to the success notice. The cancel still stands — refusing it
    /// here would re-introduce the hard block NS-3 deliberately removed.</para>
    /// </summary>
    private void CancelPendingInventoryVoucher(Guid voucherId)
    {
        if (Company is null) return;

        var voucher = Company.FindInventoryVoucher(voucherId);
        var service = new Apex.Ledger.Services.InventoryPostingService(Company);

        Apex.Ledger.Domain.VoucherEditLogEntry? logEntry = null;
        try
        {
            logEntry = service.Cancel(voucherId);
            _storage.Save(Company);
        }
        catch (Exception ex) when (SaveFailure.IsReportable(ex))
        {
            // `logEntry` is null only when Cancel itself threw (an unknown voucher — also reportable), in which
            // case nothing was flagged and nothing was logged, so there is nothing to undo.
            if (logEntry is not null) service.DiscardUncommittedCancel(voucherId, logEntry);
            RaiseLifecycleNotice($"Cannot cancel: {ex.Message}");
            return;
        }

        var label = voucher is null ? "Voucher" : InventoryVoucherLabel(voucher);
        var notice = $"{label} cancelled — the number is kept and the stock it moved has moved back.";

        var shortfalls = service.NegativeStockWarnings();
        if (shortfalls.Count > 0)
            notice += $" ⚠ {shortfalls.Count} stock balance(s) are now negative — see the negative-stock report.";

        RaiseLifecycleNotice(notice);

        // Rebuild the live report in place so the cancelled row greys where the operator is standing, and
        // re-project the drill column beneath it when that column is showing this very voucher.
        Reports?.Show(Reports.Kind);
        if (InventoryVoucherDetail is { } pane && pane.VoucherId == voucherId) pane.Refresh();
    }

    /// <summary>
    /// "Y" on the cancellation confirmation: marks the armed voucher cancelled through the engine, persists, and
    /// rebuilds the live report so the row greys immediately.
    ///
    /// <para>⚠️ <b>THIS DOC COMMENT WAS RE-ATTACHED, NOT REWRITTEN.</b> The wave-29 inventory slice inserted a new
    /// member between this block and its method, leaving the text below describing
    /// <see cref="RequestCancelInventoryVoucher"/> — an unrelated method — while this one carried no
    /// documentation at all. The words are the original author's; only their position changed.</para>
    ///
    /// <para>The engine call is <c>LedgerService.Cancel</c> and NOTHING else — S3 adds no engine semantics. The
    /// voucher keeps its number (the engine sets a flag and never touches <c>Number</c>) and drops out of every
    /// balance because <c>LedgerBalances.CountsAsOf</c> and <c>ItemInvoiceStock.Counts</c> already exclude
    /// cancelled vouchers. Persisting through <c>_storage.Save</c> is the same route
    /// <see cref="ConvertMemorandum"/> takes; the store is a snapshot, so a save is how the flag survives.</para>
    ///
    /// <para>🔴 <b>A FAILED SAVE ROLLS THE FLAG BACK.</b> The engine mutates the in-memory aggregate and the save
    /// happens after it, so a save that throws used to leave the books cancelled in memory, nothing on disk, the
    /// report un-rebuilt and the row still black — the aggregate silently AHEAD of the store, which is the state
    /// every later save then carries. Two things were wrong and both are fixed here: the flag is restored in the
    /// catch, and the catch actually catches what <c>_storage.Save</c> throws. <c>CompanyStorage.Save</c> opens
    /// with <c>company.EnsureValid()</c>, and <c>Company.EnsureValid</c> throws <b>ArgumentException</b> (a bad
    /// PIN, or books-begin before the year start — its own doc says such a book "loads without complaint … and
    /// then the next save on any screen throws"). The old <c>catch (InvalidOperationException)</c> never saw it, so
    /// the one genuinely reachable failure on this path was an unhandled exception out of the window's key handler
    /// with the voucher already flagged. Restoring <c>Cancelled = false</c> is a ROLLBACK of a transaction that did
    /// not commit — it is NOT an un-cancel feature (ORCHESTRATOR RULING 3 ships none) and no UI route reaches
    /// it.</para>
    ///
    /// <para>🔴 <b>v52 — THE ROLLBACK NOW UNDOES BOTH HALVES.</b> <c>LedgerService.Cancel</c> also appends a
    /// <c>VoucherEditLogEntry</c>, and a rollback that put the flag back while leaving the log line standing would
    /// have left this company asserting a cancellation that never reached disk — which the NEXT successful save on
    /// any screen would then persist. So the failure arm calls <c>LedgerService.DiscardUncommittedCancel</c>,
    /// which clears the flag and drops that one entry together. It is also now the ONLY way this screen can clear
    /// the flag at all: <c>Voucher.Cancelled</c>'s setter is <c>internal</c>.</para>
    /// </summary>
    private void CancelPendingVoucher(Guid voucherId)
    {
        if (Company is null) return;

        var voucher = Company.FindVoucher(voucherId);
        var service = new Apex.Ledger.Services.LedgerService(Company);

        // v52 — the edit-log entry Cancel appends. Held so the failure arm can discard it: the rollback has to
        // undo BOTH halves of the verb, or the log keeps a line saying this voucher was cancelled when it was not.
        Apex.Ledger.Domain.VoucherEditLogEntry? logEntry = null;
        try
        {
            logEntry = service.Cancel(voucherId);
            _storage.Save(Company);
        }
        // 🔴 W0-13's shared predicate, NOT the narrow `is InvalidOperationException or ArgumentException` filter
        // this line used to carry. `SaveFailure.IsReportable` exists precisely to replace that shape: it also
        // admits DbException (SqliteException — BUSY from a second instance, READONLY, FULL), IOException,
        // UnauthorizedAccessException and OverflowException, none of which the old filter saw. With the narrow
        // filter a locked or read-only `.db` threw straight out of the window's key handler with the voucher
        // already flagged in memory and NOTHING on the notice bar. The rollback above runs either way; only the
        // report-vs-crash decision consults the predicate, which is the separation SaveFailure's own doc requires.
        catch (Exception ex) when (SaveFailure.IsReportable(ex))
        {
            // `logEntry` is null only when Cancel itself threw (an unknown voucher — also reportable), in which
            // case nothing was flagged and nothing was logged, so there is nothing to undo.
            if (logEntry is not null) service.DiscardUncommittedCancel(voucherId, logEntry);
            RaiseLifecycleNotice($"Cannot cancel: {ex.Message}");
            return;
        }

        RaiseLifecycleNotice(voucher is null
            ? "Voucher cancelled."
            : $"{VoucherLabel(voucher)} cancelled — the number is kept and every balance it touched has moved.");

        // Rebuild the live report in place so the cancelled row greys and its amount leaves the running figures
        // without the operator having to re-open the report.
        Reports?.Show(Reports.Kind);
    }

    /// <summary>
    /// 🔴 <b>The one surface the lifecycle verbs can actually be SEEN on.</b> Every outcome of Alt+X (cancel) and
    /// Alt+D (delete) — the refusals, a failed write and the success — reports through here.
    ///
    /// <para><b>Why not <see cref="Message"/>.</b> Alt+X works on exactly one screen, the live report page, and
    /// that page CANNOT RENDER <see cref="Message"/>: the report <c>DataTemplate</c> is typed
    /// <c>x:DataType="vm:ReportsViewModel"</c>, which has no <c>Message</c> property at all, and every
    /// <c>{Binding Message}</c> in the window sits in a master/entry/action panel. So the "already cancelled"
    /// refusal, the live-IRN refusal and — worst — a FAILED cancel were all indistinguishable from a dead key:
    /// no bar, no text, nothing. This bar is declared at window level beside the WI-11 confirmation, so it is
    /// visible on every screen including the report.</para>
    ///
    /// <para><b>Why not the WI-11 amber bar itself.</b> That bar is a QUESTION channel — while it is up the Y/N
    /// arms are live. Painting a notice there would leave a bare <c>Y</c> answering a statement, which is the Alt+Y
    /// hole S1 closed. <see cref="Message"/> is still set alongside, so the routes that DO render it keep
    /// working and nothing that reads it changes.</para>
    /// </summary>
    private void RaiseLifecycleNotice(string text)
    {
        Message = text;
        Notice = text;
    }

    /// <summary>
    /// A window-level notice line, rendered in the status-bar row beside the WI-11 confirmation, and cleared on any
    /// change of screen because a notice belongs to the screen it was raised on. Raised by the Phase 10.11 lifecycle
    /// verbs — S3 cancel and S4 delete (<see cref="RaiseLifecycleNotice"/>) — by the cheque-status / CST-form routes
    /// above, and by the two share-channel refusals (<c>ShareChannelUnavailableMessage</c>): every one of them
    /// speaks from a screen that cannot render <see cref="Message"/>, which is the whole reason this bar exists.
    /// </summary>
    [ObservableProperty] private string _notice = string.Empty;

    // ====================================================== Phase 10.11 S4: Alt+D — DELETE a posted voucher/master

    /// <summary>What an armed Alt+D confirmation is about to delete. <see cref="None"/> means the confirmation
    /// currently up (if any) belongs to another verb.</summary>
    /// <summary>
    /// What an armed confirmation would delete. <b><see cref="Company"/> is the odd one out and deliberately so:</b>
    /// every other member — <see cref="Voucher"/>, <see cref="Ledger"/>, <see cref="Group"/>,
    /// <see cref="StockItem"/> and <see cref="PayrollMaster"/> — names a row INSIDE the open book, keyed by
    /// <see cref="_pendingDeleteId"/> and finished by a <c>_storage.Save(Company)</c>. A company deletion removes
    /// the <c>.db</c> FILE, carries no Guid (<c>Guid.Empty</c> is armed), and must never save — saving the
    /// aggregate it is deleting would re-create the book it just removed.
    /// <see cref="PerformPendingDeletion"/> branches it out before the shared machinery.
    ///
    /// <para>🔴 <b><see cref="PayrollMaster"/> and <see cref="Company"/> were added by two different branches that
    /// merged clean.</b> Git took one side of this enum and would have DROPPED the other silently; both were
    /// restored by hand at the merge. Neither is redundant: <see cref="PayrollMaster"/> is the payroll-master
    /// arm of census row 7.16, and <see cref="Company"/> is the delete half of row 1.4. If a later merge ever
    /// presents this line as a conflict again, the answer is to keep EVERY member, never to pick a side.</para>
    ///
    /// <para><see cref="InventoryVoucher"/> is census 4.9–4.16's pure-stock aggregate — its own member rather
    /// than a reuse of <see cref="Voucher"/> because <see cref="PerformPendingDeletion"/> must resolve the id
    /// through a different lookup and call a different service, and a shared member would make that a guess from
    /// the current screen. (Folded into this block rather than left as the SECOND <c>&lt;summary&gt;</c> the
    /// interrupted wave-29 write left stacked here: two summary elements on one member is malformed doc XML, and
    /// the paragraph above — which exists precisely to stop members being lost — would have been the one a tool
    /// dropped.)</para>
    /// </summary>
    private enum DeletionTarget
    {
        None, Voucher, Ledger, Group, StockItem, PayrollMaster, Company, InventoryVoucher,

        /// <summary>Census 3.11 — EVERY dated version of the price list for one (level, item) pair, as against
        /// <see cref="PayrollMaster"/>, which on that screen withdraws the ONE highlighted version. The two are
        /// different acts on the same screen and must be different armed kinds, or the confirmation the operator
        /// reads would not match the act that runs.</summary>
        WholePriceList,
    }

    /// <summary>
    /// The armed deletion — ONE slot, on the ONE confirmation channel, exactly as S3's
    /// <see cref="_pendingCancelVoucherId"/> is. A second flag plus a second pair of Y/N key arms would have to be
    /// inserted into the window's first-match-wins chain, and the Alt+Y hole S1 closed (a stray accelerator
    /// answering a confirmation nobody read) is the class of defect that duplication produces — with a
    /// DESTRUCTIVE verb behind it this time. <see cref="ConfirmMasterAccept"/> branches on the kind and
    /// <see cref="ResetMasterAcceptPrompt"/> disarms it.
    /// </summary>
    private DeletionTarget _pendingDeleteKind;
    private Guid _pendingDeleteId;

    /// <summary>
    /// Census 3.11 — the SECOND half of the armed key for <see cref="DeletionTarget.WholePriceList"/>, whose
    /// subject is a (price level, stock item) PAIR rather than a single master id. <see cref="_pendingDeleteId"/>
    /// holds the level; this holds the item. Unused — and cleared — by every other kind.
    ///
    /// <para>🔴 <b>Both halves are re-checked against the live pickers when the operator answers Y</b>, exactly as
    /// the master arm re-checks the highlighted row's id. The pickers on that screen are free to move while a
    /// confirmation is up, and a question read over "Wholesale / Widget" must never execute against "Retail /
    /// Hinge".</para>
    /// </summary>
    private Guid _pendingDeletePriceListItemId;

    /// <summary>
    /// The five surfaces Alt+D is offered on (design §6.4 item 6): the live report page (the Day Book carries the
    /// voucher rows), the register drill and the voucher-detail column beneath it, the Chart of Accounts, and the
    /// Stock Item master's existing-items list.
    ///
    /// <para>🔴 <b>Why the report clause is <see cref="IsLiveReportPage"/> and not <see cref="IsReportContext"/>.</b>
    /// Inherited straight from the S3 review finding: <c>IsReportContext</c> is deliberately TRUE while an F12
    /// config, an Alt+F12 sort/filter, an Alt+A add-voucher picker, an Alt+K saved-views panel or a Print Preview
    /// column is stacked over the report, because the report-PARAMETER shortcuts must keep acting on the report
    /// underneath. A destructive verb written on it fires for the row BEHIND whichever column the operator is
    /// standing in. <c>IsPickerOpen</c> cannot see that — it looks for an open ComboBox popup, not a Miller
    /// column.</para>
    ///
    /// <para>The two drill columns are named EXPLICITLY rather than covered by a "report is bound" test, for the
    /// same reason: <see cref="Screen.LedgerVouchers"/> and <see cref="Screen.VoucherDetail"/> are the two screens
    /// that ARE the active column and DO own a voucher, and nothing stacks over them today.</para>
    ///
    /// <para>🔴 <b>THE STOCK ITEM CLAUSE EXCLUDES AN OPEN ALTERATION, and that is a fix.</b>
    /// <c>ShowStockItemAlter</c> opens the alteration column under the SAME <see cref="Screen.StockItemMaster"/>
    /// value, so <see cref="IsStockItemMasterScreen"/> cannot tell Creation from Alteration — and Alt+D therefore
    /// deleted the very master the open form was editing. Measured: the item went, the caption still read "Stock
    /// Item Alteration", the operator's keyed changes were still in the form, and the Ctrl+A that would have saved
    /// them was afterwards a completely silent no-op. §6.4 item 6 offers Alt+D on "the Stock Item master's
    /// existing-items LIST", not on an open alteration of a row in it, so the narrower reading is also the one the
    /// design asked for.</para>
    ///
    /// <para><b>The <c>Company is not null</c> clause is a precondition, honestly labelled.</b> It is not
    /// independently falsifiable — every screen below requires an open company to reach, and nothing in the
    /// application ever sets <c>Company</c> back to null — and <see cref="RequestDeleteHighlighted"/> re-tests it
    /// anyway. It is KEPT rather than deleted for a mutation score: this property gates the app's one destructive
    /// accelerator, and a null-safety precondition is not the same category as a guard whose comment claims a
    /// mechanism it cannot deliver.</para>
    /// </summary>
    public bool IsDeleteTargetPage =>
        Company is not null
        && (IsLiveReportPage
            || (CurrentScreen == Screen.LedgerVouchers && LedgerVouchers is not null)
            || (CurrentScreen == Screen.VoucherDetail && VoucherDetail is not null)
            // Census 4.9–4.16 — the PURE-STOCK drill column, named explicitly on the same rule the two clauses
            // above are named on: it IS the active column, it DOES own a voucher, and nothing stacks over it.
            || (CurrentScreen == Screen.InventoryVoucherDetail && InventoryVoucherDetail is not null)
            || IsChartOfAccountsScreen
            || (IsStockItemMasterScreen && StockItemMaster is { IsAltering: false })
            // 7.16 (the payroll masters) + W2-03 (census 2.4, the Voucher Type master) + W29 U1 (cluster C2, the
            // Godown, Unit, Stock Group, Stock Category, Cost Category and Cost Centre masters) — every screen the
            // shared IMasterListScreen arm resolves, on the SAME rule as the Stock Item master above: the
            // existing-list IS a delete surface, an OPEN ALTERATION of one of its rows is not.
            //
            // 🔴 ONE CLAUSE, NOT THREE, AND THAT IS THE POINT. Until W29 this read as two separate clauses — a
            // payroll one and a voucher-type one — each naming its own screens; adding a third would have made
            // this predicate and RequestDeleteHighlighted two hand-maintained lists of the same screens, which is
            // precisely how one master ends up gated differently from its siblings. Both now ask the SAME
            // property the SAME question, so a screen added to MasterListScreen cannot arrive with the
            // accelerator half-wired. The collapse is behaviour-preserving: MasterListScreen falls back to
            // PayrollMasterScreen, so it is a strict superset of what the two clauses matched.
            //
            // 🔴 The `IsAltering: false` half is load-bearing exactly as it is for the Stock Item master —
            // ForAlter opens the alteration column under the SAME Screen value, so without it Alt+D would delete
            // the very master the open form is editing, discard the operator's unsaved keystrokes, and leave the
            // caption still reading "… Alteration" over a master that no longer exists.
            || MasterListScreen is { IsAltering: false });

    /// <summary>
    /// <b>Alt+D — raise the single Y/N confirmation for deleting whatever the current surface has highlighted.</b>
    /// Returns <c>true</c> when the prompt was raised; <c>false</c> (a quiet no-op, or a named refusal on the
    /// notice bar) otherwise.
    ///
    /// <para><b>🔴 FIDELITY (R7) — THE PROMPT COUNT IS A CONFLICT, NOT A SILENCE. THIS RECORD WAS WRONG AND IS
    /// REWRITTEN.</b> The corpus settles that Alt+D is Delete and that a ledger carrying transactions cannot be
    /// deleted (STUDY-GUIDE PDF p.67). The referential guard, the numbering guard, the bill-wise guard, offering
    /// Cancel as the remedy, the five surfaces and every string below remain
    /// <b>UNVERIFIED-BY-DESIGN — ours, corpus silent</b>.
    /// <br/><b>The number of confirmations is NOT one of them.</b> This comment used to say the published DOUBLE
    /// confirmation "is attested for a MASTER and for a GROUP COMPANY and is <i>not attested for a voucher</i>",
    /// and filed the whole slice's SINGLE prompt — including the three MASTER routes below — under a
    /// decline-to-extend from that silence. Re-extracted first-hand with <c>pdftotext -raw</c>, both halves of that
    /// sentence are wrong:
    /// <list type="bullet">
    ///   <item><b>A MASTER is attested BOTH ways, in conflict.</b> BOOK PDF p.21 gives the ledger recipe as
    ///     <i>"… &gt; Alt+D &gt; Press Two times Enter"</i> (double); STUDY-GUIDE PDF p.67 gives the same object as
    ///     <i>"Press Alt+D supply Yes to confirm Deletion"</i> (single). So the three master routes are a DIVERGENCE
    ///     FROM AN ATTESTED SCOPE, not a decline-to-extend from silence.</item>
    ///   <item><b>A voucher is NOT silent either.</b> BOOK PDF pp.22-23 carries a heading that reads
    ///     <i>"How to Delete Voucher …?"</i> over the same <i>"Alt+D &gt; Press Two times Enter"</i> recipe — under
    ///     a path that then says <c>Alter &gt; Voucher type</c>, so the source contradicts itself within one entry.
    ///     Low-quality attestation is still attestation; "not attested" was not supportable.</item>
    ///   <item>The GROUP COMPANY double IS attested, unambiguously and with its wording (STUDY-GUIDE PDF p.277:
    ///     <i>"Delete Yes or No?"</i> then <i>"Are you sure Yes or No?"</i>). Company deletion is out of S4 by
    ///     ruling, so nothing here contradicts it.</item>
    /// </list>
    /// <b>🔴 WHAT SHIPS, AND ON WHAT BASIS — SETTLED BY THE USER 2026-08-18, IN TWO RULINGS. THE BEHAVIOUR IS
    /// UNCHANGED (one prompt on all five routes, exactly as S4 shipped it); ONLY THE RECORD CHANGES, AND IT
    /// CHANGES INTO TWO RECORDS.</b>
    /// <list type="bullet">
    ///   <item><b>(A) THE VOUCHER ROUTES — OUR DECISION AGAINST WEAK, SELF-CONTRADICTORY ATTESTATION.</b>
    ///     BOOK PDF pp.22-23 attest the double prompt for a voucher and contradict themselves doing it (see the
    ///     bullet above). We keep ONE prompt and record it as a decision taken <i>against</i> that attestation.
    ///     It is explicitly <b>not</b> "corpus silent" and <b>not</b> a
    ///     decline-to-extend-an-unattested-behaviour — <b>the whole earlier D-6 record rested on an absence that
    ///     turned out not to exist.</b></item>
    ///   <item><b>(B) THE THREE MASTER ROUTES (ledger, group, stock item) — A DELIBERATE DIVERGENCE FROM AN
    ///     ATTESTED SCOPE.</b> Here the double prompt IS cleanly attested (BOOK PDF p.21 for a ledger,
    ///     STUDY-GUIDE PDF p.277 with its wording for a Group Company). We ship one prompt anyway and record it
    ///     as a divergence from an attested scope — a different claim, on different evidence, from (A).
    ///     <i>STUDY-GUIDE p.67's single prompt for the same ledger object narrows the divergence and does not
    ///     change its category: we do not get to pick the friendly source and call the result fidelity.</i></item>
    /// </list>
    /// <b>Keep (A) and (B) apart.</b> They are defended by different pages, falsified by different findings and
    /// re-opened by different evidence; conflating them is the exact R7 defect a review lens caught on S3.
    /// Anything restating one must restate both, or say which it means.
    /// <br/><b>SUPERSEDED, quoted so the category history stays legible:</b> this paragraph read <i>"a SINGLE
    /// prompt on all five routes … a CONFLICT RESOLVED IN FAVOUR OF ONE ATTESTED SOURCE. That is a third R7
    /// category"</i>. One category is replaced by the two above.</para>
    ///
    /// <para><b>The gates, and why they live here rather than in the key handler.</b> The window's Alt+D arm
    /// decides only that the keystroke is ours (a delete-capable surface, not typing, no open picker, exactly
    /// Alt). Everything that depends on DATA is decided here, so an on-screen route added later cannot diverge
    /// from the accelerator:
    /// <list type="bullet">
    ///   <item>no company open — inert;</item>
    ///   <item>a confirmation is already up — inert, so Alt+D cannot stack a second prompt over the first, and
    ///         cannot re-point a live cancel confirmation at a delete;</item>
    ///   <item>nothing highlighted, or a row that resolves to no master/voucher — a quiet no-op;</item>
    ///   <item>🔴 the guards in <see cref="MasterDeletionRules"/> — refused with THEIR message, which names the
    ///         count of blocking documents, or (for a filed statutory document) offers Cancel instead. The
    ///         guard is asked BEFORE the question is put: a confirmation for something that cannot happen trains
    ///         an operator to answer prompts without reading them.</item>
    /// </list></para>
    /// </summary>
    public bool RequestDeleteHighlighted()
    {
        if (Company is null) return false;
        if (IsAcceptPromptOpen) return false;

        // 🔴 The previous outcome's notice is cleared in `Arm`, at the moment a NEW QUESTION actually goes up —
        // not here. Clearing it here wiped the refusal the operator was reading whenever the route then returned
        // false because nothing was highlighted: they pressed Alt+D on a header row and their diagnosis vanished
        // with nothing in its place. The invariant that matters is "a stale outcome never shares the status-bar row
        // with a live confirmation", and arming is exactly when that becomes possible.
        return CurrentScreen switch
        {
            // `Reports?` rather than `Reports!` + a `when IsLiveReportPage` clause: on Screen.Report the clause
            // reduced to a null test (IsLiveReportPage IS `Reports is not null && CurrentScreen == Screen.Report`,
            // and the switch has already established the second half), so it was an unfalsifiable guard spelled as
            // a screen predicate. The null-conditional says the same thing, cannot NRE, and leaves nothing dead.
            // Census 4.9–4.16 — the Day Book carries BOTH aggregates' rows now, so this arm asks the accounting
            // question first and the pure-stock one only when that slot is empty. The two slots are mutually
            // exclusive by construction (ReportsViewModel.BuildDayBook fills exactly one), so the order is a
            // reading convenience rather than a precedence rule.
            Screen.Report => RequestDeleteVoucher(Reports?.SelectedRow?.DrillVoucherId)
                             || RequestDeleteInventoryVoucher(Reports?.SelectedRow?.DrillInventoryVoucherId),
            Screen.LedgerVouchers => RequestDeleteVoucher(LedgerVouchers?.SelectedRow?.DrillVoucherId),
            Screen.VoucherDetail => RequestDeleteVoucher(VoucherDetail?.VoucherId),
            Screen.InventoryVoucherDetail => RequestDeleteInventoryVoucher(InventoryVoucherDetail?.VoucherId),
            Screen.ChartOfAccounts => RequestDeleteChartRow(),
            Screen.StockItemMaster => RequestDeleteStockItemRow(),
            Screen.EmployeeCategoryMaster or Screen.EmployeeGroupMaster or Screen.EmployeeMaster
                or Screen.PayrollUnitMaster or Screen.AttendanceTypeMaster or Screen.PayHeadMaster
                => RequestDeletePayrollMasterRow(),
            // W2-03 (census 2.4) — the Voucher Type master, through the SAME shared IMasterListScreen arm.
            Screen.VoucherTypeMaster => RequestDeleteMasterListRow(),

            // W29 U1 (cluster C2) — the six accounting/inventory masters, through that same shared arm. Six of
            // these delete services existed in Apex.Ledger with ZERO callers in Apex.Desktop, and two (the cost
            // masters) had no delete service at all; this line is the only thing that makes any of them reachable.
            // 🔴 The refusal is the point, not the success: MasterDeletionRules now counts every foreign key the
            // schema declares into these six parents, and MasterDeletionForeignKeyCoverageTests fails if a future
            // column is added without a bucket. A godown that holds stock, a unit that measures a posted line, a
            // group or category with masters filed under it, a cost category with centres under it and a cost
            // centre with allocations are all refused BY NAME, with the count and the remedy.
            Screen.GodownMaster or Screen.UnitMaster or Screen.StockGroupMaster
                or Screen.StockCategoryMaster or Screen.CostCategoryMaster or Screen.CostCentreMaster
                => RequestDeleteMasterListRow(),

            // W33 C3 (census 2.9, 2.10, 2.11, 3.8, 3.9, 3.10, 3.11, 3.12) — the eight residual masters, through
            // that same shared arm. Every one of these screens was CREATE-ONLY: a mistyped batch, BOM, currency,
            // budget, scenario, price level, price list version or reorder definition could be added and never
            // removed by any sequence of keys. Five of the eight delete services already existed in Apex.Ledger
            // with ZERO callers in Apex.Desktop, one of them (BomService.DeleteBom) missing the very guard that
            // stops a delete making the open company unsavable — see MasterListScreen above for the per-master
            // refusal and for why three of the eight owe no guard at all.
            Screen.BatchMaster or Screen.BomMaster or Screen.CurrencyMaster or Screen.BudgetMaster
                or Screen.ScenarioMaster or Screen.PriceLevelsMaster or Screen.PriceListsMaster
                or Screen.ReorderLevelsMaster
                => RequestDeleteMasterListRow(),

            // Census 6.28 (wave 12, track hf) — the Nature of Payment master, through that same shared arm. 🔴 This
            // switch IS a second hand-maintained list beside MasterListScreen, whatever the comments above say:
            // joining MasterListScreen alone gave this screen the arrows and Ctrl+Enter but left Alt+D a dead key,
            // and NatureOfPaymentAlterDeleteTests' delete tests were red until this line was added.
            Screen.NatureOfPaymentMaster => RequestDeleteMasterListRow(),
            // Census 6.36 clause 1 (wave 13, track ic) — the Nature of Goods master, the same way and for the same
            // reason: MasterListScreen alone would leave Alt+D a dead key here.
            Screen.NatureOfGoodsMaster => RequestDeleteMasterListRow(),

            _ => false,
        };
    }

    /// <summary>
    /// <b>Alt+D on the Company Alteration screen — arms the confirmation for deleting the OPEN COMPANY</b>
    /// (census row 1.4). Returns <c>true</c> when the question went up.
    ///
    /// <para><b>FIDELITY (R7; RULING 14 — the corpus is gone, so this is the vendor's own help).</b>
    /// <i>help.tallysolutions.com/…/set-up-company-tally/</i> deletes a company by
    /// <i>"Alt+K (Company) &gt; Alter. In the Company Alteration screen, press Alt+D."</i> The SCREEN and the
    /// CHORD are both attested for precisely this act. Only the route to the screen differs — ours is
    /// Gateway → Masters → Alter Company, because the Alt+K top menu is not built and its chord sits inside open
    /// user ruling U-6.</para>
    ///
    /// <para><b>The chord was FREE, so nothing is displaced.</b> <see cref="IsDeleteTargetPage"/>'s five surfaces
    /// exclude <see cref="Screen.AlterCompany"/>, and the bare-letter <c>D</c> quick-jump (Day Book) requires
    /// <c>KeyModifiers.None</c>. The master/voucher Alt+D keeps its meaning everywhere it already had one, which
    /// <c>AltD_elsewhere_still_deletes_the_master_not_the_company</c> pins.</para>
    ///
    /// <para>🔴 <b>THERE IS NO <c>MasterDeletionRules</c> GUARD HERE, AND THAT IS OURS — RULING 9.</b> Every other
    /// arm refuses a master that something else points at; a company is what everything else points AT, so there
    /// is no referential guard to run and no wider book to be inconsistent with. No admissible source says a
    /// company carrying vouchers cannot be deleted, and inventing that refusal would strand the operator with a
    /// book they cannot remove. <b>The confirmation is therefore the ONLY guard</b>, which is why it names the
    /// company and says in words that the whole book goes.</para>
    ///
    /// <para><b>Not gated on <c>IsTyping</c>, unlike the master arm, and the difference is real rather than an
    /// oversight.</b> The master arm guards it because the caret sits in a form over a LIST and the key would
    /// otherwise hit the row behind. This screen has no list behind it: its subject IS the company, so Alt+D can
    /// only mean one thing wherever the caret is. Guarding it would make the attested chord dead in ordinary use,
    /// since the operator reaches this screen precisely to type in its fields.</para>
    /// </summary>
    public bool RequestDeleteOpenCompany()
    {
        if (Company is null) return false;
        if (IsAcceptPromptOpen) return false;
        if (CurrentScreen != Screen.AlterCompany) return false;

        return Arm(DeletionTarget.Company, Guid.Empty,
            $"Delete company '{Company.Name}'? The whole book — every master, voucher and report in it — is "
            + "removed from disk permanently, and there is no undo. (Y/N)");
    }

    /// <summary>Arms the confirmation for a posted voucher, after the S4 guards accept it.</summary>
    private bool RequestDeleteVoucher(Guid? voucherId)
    {
        if (voucherId is not { } id) return false;
        if (Company!.FindVoucher(id) is not { } voucher) return false;

        if (!GuardsAllowDeletion(() => MasterDeletionRules.EnsureVoucherDeletable(Company, voucher),
                                 CancelRoutingFor(voucher))) return false;

        return Arm(DeletionTarget.Voucher, id,
            $"Delete {VoucherLabel(voucher)}? The entry and every line on it are removed from the books "
            + "permanently, and there is no undo. (Y/N)");
    }

    /// <summary>
    /// Arms the confirmation for a posted <b>pure-stock</b> voucher — census rows 4.9–4.16. The sibling of
    /// <see cref="RequestDeleteVoucher"/>, deliberately built on the SAME <see cref="Arm"/> channel, the same
    /// single Y/N prompt and the same notice bar rather than a parallel set.
    ///
    /// <para>🔴 <b>THERE IS NO <c>MasterDeletionRules</c> GUARD HERE, AND ITS ABSENCE IS A MEASURED FACT RATHER
    /// THAN AN OMISSION.</b> <c>MasterDeletionRules.EnsureVoucherDeletable</c> is typed to
    /// <see cref="Apex.Ledger.Domain.Voucher"/> and every refusal it raises is about the ACCOUNTING aggregate —
    /// a bill-wise settlement, a filed statutory document (IRN/e-Way Bill), a numbering consequence. A
    /// pure-stock voucher participates in none of those: it posts no entry, settles no bill and carries no IRN.
    /// Inventing a <c>MasterDeletionRules</c> guard here to look symmetrical would be a refusal with no rule
    /// behind it.
    ///
    /// <para>🔴 <b>THAT REASONING HOLDS FOR <c>MasterDeletionRules</c> AND WAS OVER-READ AS "no guard at all",
    /// WHICH WAS WRONG.</b> This aggregate does have one referential rule, and it is the engine's own: a Job Work
    /// order that posted Material movements still link to cannot be deleted, because doing so leaves those
    /// movements holding a dangling <c>OrderLinks</c> Guid — a state <c>InventoryPostingService.Post</c> refuses
    /// by name, and which under <c>PRAGMA foreign_keys = ON</c> plus delete-all-and-reinsert persistence can make
    /// the open company unsavable. It lives in <c>InventoryPostingService.EnsureDeletable</c> / <c>Delete</c>
    /// rather than in <c>MasterDeletionRules</c> precisely BECAUSE the argument above is right about what that
    /// class is for; it is pre-asked here and re-asked by the engine at the act.</para>
    ///
    /// <para>What deletion CAN also
    /// do is drive a later movement's on-hand negative, and the engine's own doc is explicit that this is no
    /// longer blocked (NS-3, call site 3 of 4) — it is reported afterwards by
    /// <c>InventoryPostingService.DetectNegativeStock</c>, which this route surfaces on the notice bar so the
    /// consequence is stated where the operator performed the act.</para>
    ///
    /// <para><b>An already-cancelled voucher is still deletable</b>, exactly as on the accounting side: Cancel
    /// and Delete are different verbs with different evidence, and refusing the second because the first ran
    /// would strand a voucher that should never have existed.</para>
    /// </summary>
    private bool RequestDeleteInventoryVoucher(Guid? voucherId)
    {
        if (voucherId is not { } id) return false;
        if (id == Guid.Empty) return false;
        if (Company!.FindInventoryVoucher(id) is not { } voucher) return false;

        // The ONE referential rule this aggregate has, pre-asked so a refusal arrives INSTEAD of the irreversible
        // confirmation rather than after the operator has answered it. The engine re-asks it at the act itself.
        if (!GuardsAllowDeletion(
                () => new Apex.Ledger.Services.InventoryPostingService(Company).EnsureDeletable(id),
                StockCancelRouting())) return false;

        return Arm(DeletionTarget.InventoryVoucher, id,
            $"Delete {InventoryVoucherLabel(voucher)}? The entry and every stock line on it are removed from "
            + "the books permanently, the stock it moved is un-moved, and there is no undo. (Y/N)");
    }

    /// <summary>
    /// The human label for a pure-stock voucher, used in every prompt and notice about it. The sibling of
    /// <c>VoucherLabel</c>, and it renders the SAME shape ("Stock Journal No. 3") so an operator cannot tell
    /// from the wording which aggregate they are acting on — because for the purpose of the question they are
    /// being asked, it does not matter.
    /// </summary>
    private string InventoryVoucherLabel(Apex.Ledger.Domain.InventoryVoucher voucher)
    {
        var typeName = Company?.FindVoucherType(voucher.TypeId)?.Name ?? "voucher";
        var number = Company?.FormatVoucherNumber(voucher) ?? voucher.Number.ToString(
            System.Globalization.CultureInfo.InvariantCulture);
        return string.IsNullOrWhiteSpace(number) ? typeName : $"{typeName} No. {number}";
    }

    /// <summary>Arms the confirmation for the Chart of Accounts' highlighted row — a ledger row or a group row,
    /// resolved exactly the way <see cref="AlterHighlightedChartRow"/> resolves it, so Alt+D and Enter can never
    /// disagree about which master the highlight means.</summary>
    private bool RequestDeleteChartRow()
    {
        if (ChartOfAccounts?.HighlightedRow is not { } row) return false;

        if (row.LedgerId is { } ledgerId && Company!.FindLedger(ledgerId) is { } ledger)
        {
            if (!GuardsAllowDeletion(() => MasterDeletionRules.EnsureLedgerDeletable(Company, ledger))) return false;
            return Arm(DeletionTarget.Ledger, ledgerId,
                $"Delete ledger '{ledger.Name}'? This cannot be undone. (Y/N)");
        }

        if (row.GroupId is { } groupId && Company!.FindGroup(groupId) is { } group)
        {
            if (!GuardsAllowDeletion(() => MasterDeletionRules.EnsureGroupDeletable(Company, group))) return false;
            return Arm(DeletionTarget.Group, groupId,
                $"Delete group '{group.Name}'? This cannot be undone. (Y/N)");
        }

        return false;
    }

    /// <summary>Arms the confirmation for the Stock Item master's highlighted existing-item row — the same row
    /// Ctrl+Enter opens for alteration.</summary>
    private bool RequestDeleteStockItemRow()
    {
        if (StockItemMaster?.HighlightedRow is not { } row) return false;
        if (Company!.FindStockItem(row.StockItemId) is not { } item) return false;

        if (!GuardsAllowDeletion(() => MasterDeletionRules.EnsureStockItemDeletable(Company, item))) return false;

        return Arm(DeletionTarget.StockItem, row.StockItemId,
            $"Delete stock item '{item.Name}'? This cannot be undone. (Y/N)");
    }

    /// <summary>
    /// Runs one <see cref="MasterDeletionRules"/> guard and turns its refusal into a notice. Returns <c>true</c>
    /// when the guard passed.
    ///
    /// <para>The guards are pure and communicate by THROWING (the <see cref="MasterAlterationRules"/> shape they
    /// are built on), and their messages are written to be read by an operator — they already name the count of
    /// blocking documents and, for a filed statutory document, the remedy. So the refusal is surfaced verbatim
    /// rather than re-worded here: one wording, one place to correct it, and no chance of the screen saying
    /// something the rule does not.</para>
    /// </summary>
    private bool GuardsAllowDeletion(Action guard, string? routing = null)
    {
        try
        {
            guard();
            return true;
        }
        catch (InvalidOperationException ex)
        {
            RaiseLifecycleNotice(routing is null ? ex.Message : $"{ex.Message} {routing}");
            return false;
        }
    }

    /// <summary>
    /// 🔴 <b>THE HALF OF THE REFUSAL ONLY THE VIEW MODEL CAN KNOW: whether the remedy it names is reachable from
    /// where the operator is standing.</b> Returns the extra sentence to append, or <c>null</c> when the guard's
    /// own wording is already actionable here.
    ///
    /// <para>Both voucher refusals end in <i>"Cancel it instead (Alt+X)"</i>, but the Alt+X arm is gated on
    /// <see cref="IsLiveReportPage"/> while Alt+D is offered on <see cref="Screen.LedgerVouchers"/> and
    /// <see cref="Screen.VoucherDetail"/> as well. Measured on both drill columns: the refusal appears, a real Alt+X
    /// on the same surface does nothing at all, and the destructive verb is then the ONLY lifecycle verb available
    /// there — the exact inverse of the design's argument that Cancel is the default gesture and Delete the
    /// exception. And on the surface where the key DOES work, the commonest filed case is refused by Cancel too
    /// (<see cref="LiveStatutoryDocumentBlocker"/>), so the one-line remedy was unreachable on two of five surfaces
    /// and refused on the third.</para>
    ///
    /// <para><b>Why the routing is added HERE rather than folded into the guard's message.</b> The message is the
    /// rule's, and it stays in one place — that is the whole reason <see cref="GuardsAllowDeletion"/> surfaces it
    /// verbatim. WHERE the operator is standing, and whether a portal document blocks Cancel, are facts the pure
    /// engine rule cannot see. <b>Why not simply extend the Alt+X arm to the two drill columns instead:</b> that
    /// arm belongs to S3 and <c>AltX_in_a_drill_column_beneath_a_live_report_raises_nothing</c> pins its current
    /// scope deliberately. Widening a shipped verb's surface is a scope decision for its own slice, not a
    /// side-effect of a delete fix.</para>
    /// </summary>
    private string? CancelRoutingFor(Voucher voucher)
    {
        if (LiveStatutoryDocumentBlocker(voucher) is { } blocker)
            return $"Alt+X is refused too while it carries {blocker} — cancel that at the portal first.";

        return IsLiveReportPage
            ? null
            : "Alt+X works on the Day Book — open it there to cancel this voucher.";
    }

    /// <summary>
    /// 🔴 <b>The PURE-STOCK analogue of <see cref="CancelRoutingFor"/>, and it exists because the refusal it
    /// appends to named a DEAD KEY on the one screen this slice newly made reachable.</b> Returns the extra
    /// sentence to append, or <c>null</c> when Alt+X is genuinely live where the operator is standing.
    ///
    /// <para><b>Measured, not reasoned.</b> Exactly two surfaces reach a pure-stock lifecycle refusal
    /// (<see cref="RequestDeleteHighlighted"/>'s switch and <see cref="ResolveInventoryVoucherForAlteration"/>
    /// agree on the pair): <see cref="Screen.Report"/>, where the window's Alt+X arm is live because it is gated
    /// on <see cref="IsLiveReportPage"/> and <see cref="RequestCancelHighlightedVoucher"/> routes a row carrying
    /// <see cref="ReportRow.DrillInventoryVoucherId"/> to <c>RequestCancelInventoryVoucher</c>; and
    /// <see cref="Screen.InventoryVoucherDetail"/>, where that arm does not fire at all. On the second surface
    /// the engine's own remedy sentence ("cancel this order with Alt+X instead") was unreachable, and after this
    /// slice's delete guard the destructive verb is refused there too — so a linked Job Work order had NO working
    /// lifecycle verb while two separate refusals both pointed at a key that does nothing.
    ///
    /// <para>🔴 <b>The named surfaces are verified to carry the verb, not assumed.</b> The Day Book lists the
    /// pure-stock aggregate (<c>DayBook</c> walks <c>company.InventoryVouchers</c> whole, Job Work orders
    /// included) and the four Job Work registers plus the two Material registers assign
    /// <see cref="ReportRow.DrillInventoryVoucherId"/>, so Alt+X resolves an order from any of them. Naming a
    /// second dead key would be the same defect wearing different words.</para>
    ///
    /// <para><b>Why not widen the Alt+X arm to <see cref="Screen.InventoryVoucherDetail"/> instead.</b> The same
    /// reason <see cref="CancelRoutingFor"/> records: that arm belongs to S3, its current scope is deliberately
    /// pinned by a test, and widening a shipped destructive verb's surface is a scope decision for its own slice
    /// rather than a side-effect of a delete fix.</para>
    /// </summary>
    private string? StockCancelRouting() =>
        IsLiveReportPage
            ? null
            : "Alt+X does not work on this screen — it works on the Day Book and on the Job Work and Material "
            + "registers, so cancel it from one of those.";

    /// <summary>Arms the ONE confirmation channel for a deletion and puts the question up.</summary>
    private bool Arm(DeletionTarget kind, Guid id, string prompt)
    {
        // A previous outcome's notice goes before a new question is asked — the two share the status-bar row, and
        // this is the one moment at which a stale statement and a live question could appear side by side.
        Notice = string.Empty;
        _pendingDeleteKind = kind;
        _pendingDeleteId = id;
        AcceptPromptText = prompt;
        IsAcceptPromptOpen = true;
        return true;
    }

    /// <summary>
    /// "Y" on a deletion confirmation: performs the armed deletion, persists, and refreshes the surface it was
    /// raised on.
    ///
    /// <para>🔴 <b>WHY THE SAVE IS PRE-FLIGHTED INSTEAD OF ROLLED BACK, and this differs from S3 deliberately.</b>
    /// S3's cancel mutates a flag, so a failed save can be undone by restoring the flag. A DELETE cannot be undone
    /// that way: the voucher is out of <c>Company.Vouchers</c>, and nothing outside the engine assembly can put it
    /// back at its ORIGINAL LIST INDEX — and that index is persisted (<c>ORDER BY rowid</c>) and therefore
    /// user-visible in the Day Book's ordering of same-dated entries. Re-posting it would append it at the end and
    /// silently re-order the operator's book. So the one genuinely reachable save failure is checked BEFORE
    /// anything is removed: <c>CompanyStorage.Save</c> opens with <c>Company.EnsureValid()</c>, which throws
    /// <b>ArgumentException</b> on a bad PIN or a books-begin earlier than the year start — a state a book can be
    /// loaded in and only discovers on its next save. Calling it here means such a company reports a named refusal
    /// with the voucher still on the books, instead of losing the voucher to a save that was never going to
    /// commit.</para>
    ///
    /// <para><b>The residue, stated rather than implied.</b> If the write fails AFTER that check — a locked or
    /// unwritable <c>.db</c> — the store's transaction rolls back but the in-memory aggregate has already lost the
    /// row, so the book on screen is AHEAD of the file. That is reported as a named failure telling the operator to
    /// re-open the company; it is not silently swallowed, and it is not claimed to be handled.</para>
    /// </summary>
    private void PerformPendingDeletion(DeletionTarget kind, Guid id, Guid priceListItemId = default)
    {
        if (Company is null) return;

        // 🔴 THE COMPANY ARM LEAVES BEFORE ANY OF THE SHARED MACHINERY, and every line it skips is a line that
        // would be wrong for it. The `EnsureValid` pre-flight below exists because the other arms finish with
        // `_storage.Save(Company)`; this one must never save — writing the aggregate back after removing its file
        // would re-create the book the operator just deleted — so a company whose stored PIN is invalid must still
        // be deletable, and refusing it here would strand exactly the broken book most in need of removal.
        if (kind == DeletionTarget.Company)
        {
            PerformOpenCompanyDeletion();
            return;
        }

        // Pre-flight the ONE reachable save failure while nothing has been removed yet (see the summary).
        try
        {
            Company.EnsureValid();
        }
        catch (ArgumentException ex)
        {
            RaiseLifecycleNotice($"Cannot delete: {ex.Message}");
            return;
        }

        string what;
        try
        {
            switch (kind)
            {
                case DeletionTarget.Voucher:
                    if (Company.FindVoucher(id) is not { } voucher) return;
                    what = VoucherLabel(voucher);
                    // Re-ask the guards immediately before the irreversible act: the confirmation has been on
                    // screen for an unbounded time and nothing stops another surface changing the book meanwhile.
                    MasterDeletionRules.EnsureVoucherDeletable(Company, voucher);
                    new Apex.Ledger.Services.LedgerService(Company).Delete(id);
                    break;

                // Census 4.9–4.16 — the pure-stock aggregate. No MasterDeletionRules re-ask, because this
                // aggregate's one referential rule lives in the ENGINE rather than in MasterDeletionRules:
                // InventoryPostingService.Delete refuses to delete a Job Work order that posted Material
                // movements still link to (the mirror of its own EnsureReferencesResolve), and it re-asks that
                // rule itself, immediately before the irreversible act, on every caller rather than only on this
                // one. Its InvalidOperationException is reportable, so the catch below turns it into a notice.
                // The engine's Delete appends the edit-log entry, so the deletion leaves the same audit evidence
                // an accounting deletion does.
                case DeletionTarget.InventoryVoucher:
                {
                    if (Company.FindInventoryVoucher(id) is not { } stockVoucher) return;
                    what = InventoryVoucherLabel(stockVoucher);
                    new Apex.Ledger.Services.InventoryPostingService(Company).Delete(id);
                    break;
                }

                case DeletionTarget.Ledger:
                    if (Company.FindLedger(id) is not { } ledger) return;
                    what = $"Ledger '{ledger.Name}'";
                    MasterDeletionRules.EnsureLedgerDeletable(Company, ledger);
                    Company.RemoveLedger(ledger);
                    break;

                case DeletionTarget.Group:
                    if (Company.FindGroup(id) is not { } group) return;
                    what = $"Group '{group.Name}'";
                    MasterDeletionRules.EnsureGroupDeletable(Company, group);
                    Company.RemoveGroup(group);
                    break;

                case DeletionTarget.StockItem:
                    if (Company.FindStockItem(id) is not { } item) return;
                    what = $"Stock item '{item.Name}'";
                    MasterDeletionRules.EnsureStockItemDeletable(Company, item);
                    Company.RemoveStockItem(item);
                    break;

                // 7.16 — the payroll masters. Their referential guards live inside the payroll/pay-head services
                // (predefined categories, groups with children or employees under them, units that are a
                // component of a compound unit or an attendance type's unit, …) rather than in
                // MasterDeletionRules, and they throw with their own message. The screen re-resolves the id
                // rather than caching an entity, so the guard is re-asked immediately before the irreversible
                // act, exactly as the four cases above do.
                case DeletionTarget.PayrollMaster:
                {
                    if (MasterListScreen is not { } list) return;
                    if (list.HighlightedMasterRow is not { } row || row.MasterId != id) return;
                    what = $"{Capitalise(list.MasterKindLabel)} '{row.MasterName}'";
                    list.DeleteMaster(id);
                    break;
                }

                // 🔴 Census 3.11 — EVERY dated version of one (level, item) price list, which is a DIFFERENT act
                // from the arm above on the same screen (that one withdraws the highlighted version). The pair is
                // re-resolved from the live pickers and compared against BOTH halves of the armed key, exactly as
                // the arm above re-checks the highlighted row: the pickers can move while the question is up, and
                // a confirmation read over "Wholesale / Widget" must never execute against "Retail / Hinge".
                case DeletionTarget.WholePriceList:
                {
                    if (PriceLists is not { } lists) return;
                    if (lists.ScopedPair is not { } pair) return;
                    if (pair.LevelId != id || pair.ItemId != priceListItemId) return;
                    what = $"Price list '{lists.ScopedPairLabel}' ({lists.DeleteWholeList(id, priceListItemId)} "
                         + "version(s))";
                    break;
                }

                default:
                    return;
            }

            _storage.Save(Company);
        }
        // 🔴 W0-13's shared predicate. This line used to be the narrow
        // `when (ex is InvalidOperationException or ArgumentException)` filter — the exact shape
        // `SaveFailure.IsReportable` was created to replace — on the ONE destructive verb in the application. The
        // summary above promised the residue "is reported as a named failure telling the operator to re-open the
        // company"; measured with the `.db` set read-only, it was neither reported NOR swallowed: SQLite Error 8
        // escaped the window key handler with the row already gone from memory and the notice bar EMPTY. Every
        // foreign-key failure this slice's guards now prevent escaped the same way. The filter admits DbException,
        // IOException, UnauthorizedAccessException and OverflowException as well, so the promise the doc comment
        // makes is now true. (The `ArgumentException` half of the old filter was additionally UNREACHABLE:
        // `Company.EnsureValid` is the only source, `CompanyStorage.Save` opens with it, and the pre-flight above
        // already calls and catches it — nothing between the two can change the PIN or the books-begin date.)
        catch (Exception ex) when (SaveFailure.IsReportable(ex))
        {
            // A guard that has become true since the question was asked, or a write that failed after the
            // pre-flight. The aggregate may now be AHEAD of the store — say so rather than imply a clean undo.
            RaiseLifecycleNotice($"Cannot delete: {ex.Message} Re-open the company before continuing.");
            RefreshDeletionSurface(kind);
            return;
        }

        RaiseLifecycleNotice($"{what} deleted.");
        RefreshDeletionSurface(kind);
    }

    /// <summary>
    /// "Y" on a COMPANY deletion (census row 1.4): removes the book's <c>.db</c>, releases the open aggregate and
    /// returns to Company Select.
    ///
    /// <para>🔴 <b>THE OUTCOME IS VERIFIED RATHER THAN ASSUMED, because <see cref="CompanyStorage.Delete"/> IS
    /// BEST-EFFORT AND SWALLOWS ITS REFUSALS.</b> Its own summary says so: a file held by a second instance
    /// (<c>IOException</c>) or sitting under an unwritable parent directory on POSIX
    /// (<c>UnauthorizedAccessException</c>) is caught and LEFT IN PLACE, and the method returns exactly as it does
    /// on success. Announcing "deleted" off that return, and releasing the company, would tell the operator their
    /// book was gone while it sat on disk and then show them a Company Select that still lists it — the app
    /// contradicting itself about a destructive act. So the file is re-tested and a survivor is reported as the
    /// failure it is, with the book still open and nothing else touched.</para>
    ///
    /// <para><b>The aggregate is released BEFORE the notice, not after.</b> <see cref="ReleaseOpenCompany"/>
    /// navigates to Company Select, and <see cref="Notice"/> is cleared on every change of screen — a notice
    /// raised first would be wiped by its own navigation and the operator would be returned to the picker with no
    /// statement of what just happened.</para>
    ///
    /// <para><b>Why the entry is rebuilt from the name rather than remembered.</b> It is the same derivation
    /// <see cref="CompanyStorage.ListCompanies"/> uses, so the path deleted is by construction the path the picker
    /// would have offered — including after a rename earlier in the same visit to this screen, which moved the
    /// file and would have staled anything captured when the screen opened.</para>
    /// </summary>
    private void PerformOpenCompanyDeletion()
    {
        var name = Company!.Name;
        var entry = new CompanyEntry(name, _storage.PathForName(name));

        _storage.Delete(entry);

        if (System.IO.File.Exists(entry.DatabasePath))
        {
            RaiseLifecycleNotice(
                $"Company '{name}' could NOT be deleted — its data file is still on disk. It is most likely open "
                + "in another window. Close it and try again; the company is unchanged.");
            return;
        }

        // Release first (this navigates), then say what happened — see the summary.
        ReleaseOpenCompany();
        RaiseLifecycleNotice($"Company '{name}' deleted.");
    }

    /// <summary>
    /// Re-renders the surface the deletion was raised on so the removed row leaves the screen immediately, the
    /// way S3's cancel re-runs the live report. A voucher deletion re-runs the report; a master deletion rebuilds
    /// the Chart of Accounts tree or the Stock Item master's existing-items list.
    ///
    /// <para>A voucher-detail column is deliberately NOT popped: the deletion leaves the operator looking at a
    /// detail pane for a voucher that is gone, and Esc/Left already returns to the register beneath it. Popping a
    /// column from inside a confirmation handler would move the cascade underneath the operator, which is the
    /// work-loss class the Alt+Y hole was closed for.</para>
    ///
    /// <para>🔴 <b>THAT EXCEPTION IS ABOUT DELETION AND DOES NOT CARRY TO ALTERATION — it was read across, and a
    /// document went out wrong.</b> The paragraph above rests on "the voucher is gone": there is nothing left to
    /// re-project, so leaving the pane standing is the least-surprising outcome and the pane cannot mislead
    /// anyone about a live document. After an ALTERATION the voucher still exists, still carries the same number,
    /// and is still PRINTABLE and E-MAILABLE from that very pane — so a pane left alone there is not inert, it
    /// re-issues the superseded document. The alteration doors therefore call
    /// <see cref="VoucherDetailViewModel.Refresh"/> (S5d/S5e review, C2), which is a re-projection and never a
    /// pop, so the cascade still does not move underneath the operator. Deletion and alteration disagree here on
    /// purpose; do not unify them.</para>
    ///
    /// <para>🔴 <b>THE REGISTER DRILL WAS MISSING AND THE COMMENT ABOVE CLAIMED IT WAS NOT.</b> A voucher deleted
    /// from <see cref="Screen.LedgerVouchers"/> re-ran the REPORT (which is not the active column) and left the
    /// deleted row on the drill with its amount still in the running balance, <c>SelectedRow</c> still pointing at
    /// it, and a second Alt+D on that stale row a silent dead key. The shipped register-drill test asserted only
    /// that the voucher had left the books, which is why it was green with the stale screen behind it. Unlike the
    /// voucher-detail exception this was an omission, not a decision — so the drill is rebuilt here, in place, the
    /// same way the report is.</para>
    /// </summary>
    private void RefreshDeletionSurface(DeletionTarget kind)
    {
        switch (kind)
        {
            case DeletionTarget.Voucher:
                Reports?.Show(Reports.Kind);
                LedgerVouchers?.Refresh();
                break;
            // Census 4.9–4.16. The Day Book is rebuilt so the deleted stock row leaves the list in place. The
            // drill column beneath it is CLOSED rather than refreshed when its own voucher was the one deleted:
            // InventoryVoucherDetailViewModel.Refresh returns false precisely when the voucher is gone, and a
            // pane left showing a document that no longer exists is the stale-pane defect the S5d/S5e review
            // filed on the accounting side. Deleting a DIFFERENT voucher leaves this column untouched.
            case DeletionTarget.InventoryVoucher:
                Reports?.Show(Reports.Kind);
                if (InventoryVoucherDetail is { } stockPane && !stockPane.Refresh())
                    Back();
                break;
            case DeletionTarget.Ledger:
            case DeletionTarget.Group:
                ChartOfAccounts?.Refresh();
                break;
            case DeletionTarget.StockItem:
                StockItemMaster?.ReloadExistingItems();
                break;
            case DeletionTarget.PayrollMaster:
            // Census 3.11 — the version history is rebuilt from the company, so the pair the operator is still
            // looking at goes empty in place rather than listing versions that are gone.
            case DeletionTarget.WholePriceList:
                MasterListScreen?.ReloadExisting();
                break;
        }
    }

    /// <summary>"employee category" → "Employee category", for the deleted-notice sentence. The kind labels are
    /// written lower case because the CONFIRMATION reads them mid-sentence; the notice starts with them.</summary>
    private static string Capitalise(string label) =>
        string.IsNullOrEmpty(label) ? label : char.ToUpperInvariant(label[0]) + label[1..];

    // ============================================ Phase 10.11 S5d: Ctrl+Enter — ALTER the highlighted voucher

    /// <summary>
    /// The three surfaces Ctrl+Enter opens a posted voucher for ALTERATION from — the live report page (the Day
    /// Book carries the voucher rows), the register drill, and the read-only voucher-detail column beneath it.
    ///
    /// <para><b>They are EXACTLY the three voucher arms of <see cref="IsDeleteTargetPage"/>, deliberately.</b>
    /// Alt+D and Ctrl+Enter resolve the highlighted voucher through the same three expressions, so the two verbs
    /// can never disagree about which document the highlight means — the same reason
    /// <see cref="RequestDeleteChartRow"/> resolves its row the way <see cref="AlterHighlightedChartRow"/> does.
    /// <see cref="IsDeleteTargetPage"/>'s two MASTER arms (Chart of Accounts, Stock Item master) are absent
    /// because master alteration already has its own route: Enter on the chart, and Ctrl+Enter on the Stock Item
    /// list via <see cref="AlterHighlightedStockItemRow"/>, which the window's arm consults FIRST.</para>
    ///
    /// <para>🔴 <b>Why the report clause is <see cref="IsLiveReportPage"/> and not <see cref="IsReportContext"/>.</b>
    /// Inherited from the S3 review finding and NOT re-derived: <c>IsReportContext</c> is deliberately TRUE while
    /// an F12 config, an Alt+F12 sort/filter, an Alt+A add-voucher picker, an Alt+K saved-views panel or a Print
    /// Preview column is stacked over the report, with the report's row still highlighted behind it. Opening an
    /// alteration from inside one of those columns would push an entry screen over the operator's open panel for
    /// the voucher BEHIND it. Alteration is not destructive the way Alt+X and Alt+D are — but it is the verb that
    /// puts a posted voucher into an editable form, and the scope hole is the same hole.</para>
    ///
    /// <para>🔴 <b>MEASURED, not assumed, and the measurement corrected a claim.</b> Swapping the window arm's
    /// clause for <see cref="IsReportContext"/> does NOT open the stacked-column hole, because
    /// <see cref="RequestAlterHighlightedVoucher"/>'s <c>CurrentScreen</c> switch has no <c>ReportConfig</c> /
    /// <c>ReportSortFilter</c> / <c>AddVoucherPicker</c> / <c>SavedViews</c> / <c>PrintPreview</c> arm and refuses
    /// those a second time. The two are redundant for that case and the switch is what decides it. What this
    /// property is measurably load-bearing for is the OTHER two surfaces: <see cref="IsReportContext"/> excludes
    /// <see cref="Screen.LedgerVouchers"/> and <see cref="Screen.VoucherDetail"/> by construction, so an arm
    /// written on it loses the register drill and the voucher-detail column entirely — which is exactly what the
    /// mutation reddened.</para>
    ///
    /// <para>The <c>Company is not null</c> clause is a precondition, honestly labelled: it is not independently
    /// falsifiable (every screen below needs an open company to reach, and nothing sets <c>Company</c> back to
    /// null) and <see cref="RequestAlterHighlightedVoucher"/> re-tests it anyway. Kept for the same reason
    /// <see cref="IsDeleteTargetPage"/> keeps its own.</para>
    /// </summary>
    public bool IsVoucherAlterTargetPage =>
        Company is not null
        && (IsLiveReportPage
            || (CurrentScreen == Screen.LedgerVouchers && LedgerVouchers is not null)
            || (CurrentScreen == Screen.VoucherDetail && VoucherDetail is not null)
            // 🔴 Census 4.9–4.16 — the pure-stock drill column, added with the alteration verb itself. It is the
            // FOURTH arm and it went in here rather than being special-cased in the key handler for the reason
            // this property exists: Alt+D already reaches Screen.InventoryVoucherDetail
            // (RequestDeleteHighlighted's own switch has that arm), so leaving Ctrl+Enter out would have left the
            // two lifecycle verbs reachable from different sets of screens — the drift IsDeleteTargetPage and
            // this property are a matched pair to prevent.
            || (CurrentScreen == Screen.InventoryVoucherDetail && InventoryVoucherDetail is not null));

    /// <summary>
    /// 🔴 <b>Census 4.9–4.16 — the verb the operator just pressed has NO pure-stock implementation, so SAY SO
    /// rather than do nothing.</b> Returns <c>true</c> (having written the sentence to the notice bar) iff the
    /// Day Book row under the highlight stands for a pure-stock voucher.
    ///
    /// <para><b>THIS EXISTS BECAUSE THE DAY BOOK LISTING CREATED A DEAD KEY THAT DID NOT EXIST BEFORE IT.</b>
    /// Ctrl+Enter (alter) and Alt+2 (duplicate) both resolve through <c>ReportRow.DrillVoucherId</c>, which is
    /// deliberately <see cref="Guid.Empty"/> on an inventory row, so both returned <c>NoVoucherHere</c> — a
    /// documented QUIET no-op. That was the right answer while no such row existed. The moment a Stock Journal
    /// appears in the Day Book it is the wrong one: the operator sees a voucher, presses the verb they use on
    /// every other voucher, and NOTHING HAPPENS AND NOTHING IS SAID. "Honestly unavailable" is not a property a
    /// silent key can have — it is the exact defect class this project has filed three times.</para>
    ///
    /// <para>🔴 <b>THE ALTERATION HALF OF THIS IS NOW FALSE AND IS STRUCK RATHER THAN DELETED, so a reader can
    /// see what changed.</b> It used to read: <i>"Alteration really is unavailable … because no
    /// <c>InventoryPostingService</c> counterpart of <c>Replace</c> exists. Building one is a separate slice."</i>
    /// That slice is this one. <c>InventoryPostingService.Replace</c> and
    /// <see cref="InventoryVoucherEntryViewModel.ForAlter"/> now exist, and Ctrl+Enter on a stock row OPENS the
    /// alteration through <see cref="ShowInventoryVoucherAlteration"/> instead of arriving here. <b>This method's
    /// one surviving caller is Alt+2 (duplicate)</b>, whose gap is real and unchanged: <c>DetachAsDuplicate</c>
    /// is a <c>VoucherEntryViewModel</c> method and has no pure-stock counterpart.</para>
    ///
    /// <para>Scoped to <see cref="Screen.Report"/> alone, which is the only surface that can carry such a row:
    /// <see cref="IsVoucherAlterTargetPage"/>'s other two arms are the register drill and the ACCOUNTING
    /// voucher-detail column, and <see cref="Screen.InventoryVoucherDetail"/> is not one of its arms at all, so
    /// neither verb can reach this from there. A guard for a surface no keystroke arrives from would be
    /// unfalsifiable.</para>
    /// </summary>
    private bool RefuseVoucherVerbOnStockRow(string verb)
    {
        if (CurrentScreen != Screen.Report) return false;
        if (Reports?.SelectedRow?.DrillInventoryVoucherId is not { } stockId || stockId == Guid.Empty)
            return false;

        RaiseLifecycleNotice(
            $"{verb} is not available for a stock voucher. Alter it with Ctrl+Enter, cancel it with Alt+X or "
            + "delete it with Alt+D — or enter a fresh one from the inventory voucher screen.");
        return true;
    }

    /// <summary>
    /// <b>Ctrl+Enter — open the highlighted posted voucher for ALTERATION.</b> Returns the THREE-VALUED
    /// <see cref="VoucherAlterationRequest"/>: <c>Opened</c>, <c>NoVoucherHere</c> (a quiet no-op — the caller
    /// MUST fall through so the row still drills), or <c>Refused</c> (terminal, with a NAMED refusal already on
    /// the notice bar — the caller MUST consume the key, because falling through would drill and
    /// <c>OnCurrentScreenChanged</c> wipes the notice on the way past).
    ///
    /// <para>🔴 It is deliberately NOT a <c>bool</c>. A bool conflates <c>NoVoucherHere</c> with <c>Refused</c>,
    /// and those two demand OPPOSITE caller behaviour — fall through versus consume. That conflation is the
    /// entire reason <see cref="VoucherAlterationRequest"/> exists, so do not "simplify" this signature.</para>
    ///
    /// <para><b>🔴 FIDELITY (R7) — TWO RECORDS, AND THEY MUST NOT BE MERGED.</b>
    /// <list type="bullet">
    ///   <item><b>(A) A DELIBERATE WIDENING OF AN ATTESTED BEHAVIOUR — the gesture.</b> The corpus attests
    ///     <c>Ctrl+Enter</c> as an ALTERATION key reached from a report drill-down, verbatim
    ///     <i>"To alter a master during voucher entry or from drilldown of a report"</i> (Book PDF p.436
    ///     [printed p.432], re-extracted with <c>pdftotext -raw</c> — <c>-layout</c> scrambles that three-column
    ///     table). What it attests is a <b>master</b>. Binding the same chord to a <b>voucher</b> from the same
    ///     place widens an attested behaviour to a second object. It is <b>not</b> corpus silence, and it is not
    ///     a narrowing.</item>
    ///   <item><b>(B) A DELIBERATE DIVERGENCE FROM AN ATTESTED BEHAVIOUR — the chord we did NOT use.</b> The
    ///     corpus's own route to voucher alteration is <b>plain Enter</b> on a register row:
    ///     <i>"… &gt; \&lt;X&gt; Register &gt; Select Month &amp; Show/Edit Entry"</i>, repeated verbatim for every
    ///     voucher family (Book PDF pp.32, 34, 37, 42, 47, 49, 64, 71 and the inventory families), and TallyPrime
    ///     has no separate read-only voucher screen — one action is named, not two. We keep plain Enter for the
    ///     read-only <see cref="Screen.VoucherDetail"/> column to preserve the Miller-column cascade. That is
    ///     USER DECISION 1 / VL-1, settled, with a follow-up to reconsider — recorded here as a divergence from
    ///     an ATTESTED behaviour, never as fidelity.</item>
    /// </list>
    /// <b>Attested and FOLLOWED, so it is neither of the above:</b> <c>Ctrl+A</c> saves the altered voucher —
    /// <i>"… &amp; Show/Edit Entry &gt; Press \"Ctrl+A\" for Save"</i> (Book PDF pp.51, 53, 56, 58). That is why
    /// <see cref="ActivateSelected"/> routes an altering entry screen to <c>AcceptAlteration</c> rather than
    /// inventing a second accept key.
    /// <br/><b>OURS — corpus silent:</b> the three surfaces above, the refusal sentences (they come from
    /// <see cref="VoucherAlterationEligibility"/>), and the notice bar they are shown on.</para>
    ///
    /// <para><b>The gates, and why they live here rather than in the key handler.</b> The window's Ctrl+Enter arm
    /// decides only that the keystroke is ours (a voucher-alteration surface, not typing, no open picker, exactly
    /// Ctrl). Everything that depends on DATA is decided here so a future button route cannot diverge from the
    /// accelerator:
    /// <list type="bullet">
    ///   <item>no company open — inert;</item>
    ///   <item>🔴 a confirmation is already up — inert. An armed Alt+X or Alt+D question names a voucher and is
    ///         answered by a bare Y; opening an entry screen over it would carry the arming into a screen that
    ///         cannot show the question, exactly the class <see cref="ActivateSelected"/>'s own lifecycle gate
    ///         was added for. Answer it first;</item>
    ///   <item>nothing highlighted, or a row that resolves to no voucher (a header, a total, an empty-state note,
    ///         or the <see cref="Guid.Empty"/> a non-drillable row carries) — a quiet no-op;</item>
    ///   <item>🔴 <see cref="VoucherEntryViewModel.ForAlter"/> REFUSED — the family-specific sentence is put on
    ///         the notice bar by name. 13 of the 33 enumerated shapes refuse and 8 more defer, so the refusal is
    ///         the COMMON outcome on a real book, not the edge case. It reaches the operator through
    ///         <see cref="RaiseLifecycleNotice"/> and not through <c>Message</c>, because the report page's
    ///         <c>DataTemplate</c> is typed <c>x:DataType="vm:ReportsViewModel"</c> and has no <c>Message</c>
    ///         property at all — the S3 review's finding, inherited rather than rediscovered.</item>
    /// </list></para>
    ///
    /// <para><b>Why the alteration opens as a DRILL column and not a page column.</b>
    /// <see cref="OpenPageColumn"/> trims every column after the last MENU column, which would delete the report
    /// or register the operator drilled from; the cascade would come back to the Gateway on Esc instead of to the
    /// row they were standing on. <see cref="OpenDrillColumn"/> appends to the right and leaves the pane beneath
    /// intact, and <see cref="BindPageColumn"/> already re-binds a surviving
    /// <see cref="VoucherEntryViewModel"/> when the column is popped.</para>
    /// </summary>
    public VoucherAlterationRequest RequestAlterHighlightedVoucher()
    {
        if (Company is null) return VoucherAlterationRequest.NoVoucherHere;

        // 🔴 An armed Alt+X / Alt+D question is answered by a BARE Y, and the entry screen this would open cannot
        // show it. Reported as Refused, not as NoVoucherHere: the operator is told what to do and the keystroke is
        // consumed, so it cannot fall through and drill out from under the question instead.
        if (IsAcceptPromptOpen)
        {
            RaiseLifecycleNotice(
                "Answer the question on screen first (Y or N) — Ctrl+Enter does nothing while it is up.");
            return VoucherAlterationRequest.Refused;
        }

        var voucherId = CurrentScreen switch
        {
            // `Reports?` rather than `Reports!` + an `IsLiveReportPage` clause, for the reason
            // RequestDeleteHighlighted records: on Screen.Report that clause reduces to a null test, so it would
            // be an unfalsifiable guard spelled as a screen predicate.
            Screen.Report => Reports?.SelectedRow?.DrillVoucherId,
            Screen.LedgerVouchers => LedgerVouchers?.SelectedRow?.DrillVoucherId,
            Screen.VoucherDetail => VoucherDetail?.VoucherId,
            _ => null,
        };

        // 🔴 Census 4.9–4.16 — THE PURE-STOCK ARM, and it is asked BEFORE the accounting fall-through because a
        // stock row carries Guid.Empty in the accounting slot by design (see ReportRow.DrillInventoryVoucherId).
        // This used to be RefuseVoucherVerbOnStockRow — a sentence saying the verb did not exist. It exists now:
        // InventoryPostingService.Replace and InventoryVoucherEntryViewModel.ForAlter shipped together, so the
        // row OPENS instead of explaining why it cannot.
        if (ResolveInventoryVoucherForAlteration() is { } stock)
            return ShowInventoryVoucherAlteration(stock);

        // A row that resolves to no accounting voucher and no stock voucher is a header, a total or an
        // empty-state note — a quiet no-op the caller must fall through on so the row still drills.
        if (voucherId is not { } id || id == Guid.Empty || Company.FindVoucher(id) is null)
            return VoucherAlterationRequest.NoVoucherHere;

        var voucher = Company.FindVoucher(id)!;
        return ShowVoucherAlteration(voucher);
    }

    /// <summary>
    /// The posted <see cref="InventoryVoucher"/> the highlight stands on, or <c>null</c>. Resolved from the two
    /// surfaces a pure-stock voucher can be reached from — a report row carrying
    /// <see cref="ReportRow.DrillInventoryVoucherId"/> (the Day Book and, since this slice, the four Job Work
    /// registers) and the <see cref="Screen.InventoryVoucherDetail"/> drill column itself.
    ///
    /// <para>🔴 It resolves through <c>FindInventoryVoucher</c> rather than trusting the id on the row: the row
    /// was built when the report was drawn, and the voucher may have been deleted since (Alt+D on another
    /// column). A stale id would otherwise reach <c>ForAlter</c> and be refused there with a less specific
    /// sentence.</para>
    /// </summary>
    private InventoryVoucher? ResolveInventoryVoucherForAlteration()
    {
        if (Company is null) return null;

        var id = CurrentScreen switch
        {
            Screen.Report => Reports?.SelectedRow?.DrillInventoryVoucherId,
            Screen.InventoryVoucherDetail => InventoryVoucherDetail?.VoucherId,
            _ => null,
        };

        return id is { } stockId && stockId != Guid.Empty ? Company.FindInventoryVoucher(stockId) : null;
    }

    /// <summary>
    /// 🔴 <b>Opens a posted PURE-STOCK voucher's alteration screen, or puts its named refusal on the notice
    /// bar</b> — the pure-stock twin of <see cref="ShowVoucherAlteration"/>, census rows 4.9–4.16 and 9.2.
    ///
    /// <para><b>Fidelity (R7; RULING 14).</b> The chord and the save key are the ones the accounting alteration
    /// already uses, and their provenance is recorded in full on
    /// <see cref="RequestAlterHighlightedVoucher"/> — Ctrl+Enter as a deliberate widening of an attested
    /// alteration gesture, Ctrl+A as the attested save. <b>OURS — no source speaks:</b> that a PURE-STOCK
    /// voucher is reachable by that chord from the Day Book, from a Job Work register and from the stock drill
    /// column. Nothing is claimed for it beyond consistency with the accounting door.</para>
    ///
    /// <para><b>Why it opens as a DRILL column.</b> Same reason <see cref="ShowVoucherAlteration"/> gives:
    /// <see cref="OpenPageColumn"/> trims every column after the last MENU column, which would delete the report
    /// the operator drilled from, so Esc would return to the Gateway instead of to the row they were standing
    /// on.</para>
    /// </summary>
    private VoucherAlterationRequest ShowInventoryVoucherAlteration(InventoryVoucher voucher)
    {
        // Captured as INSTANCES, not as closures over the properties: OpenDrillColumn does not clear the sub
        // screens but a later pop rebinds them, and a `() => Reports?.Show(...)` read at save time could see a
        // different report. The same trap ShowVoucherAlteration records.
        var report = Reports;
        var detail = InventoryVoucherDetail;

        var open = InventoryVoucherEntryViewModel.ForAlter(
            Company!, voucher.Id, _storage,
            onSaved: () =>
            {
                BackFromPage();
                report?.Show(report.Kind);
                // 🔴 The stock drill column is the pane that ISSUES DOCUMENTS from this family, so leaving it
                // unrefreshed would re-print the SUPERSEDED movement under the live voucher number — the exact
                // defect the accounting arm's `detail?.Refresh()` was added for. Refresh returns false when the
                // voucher is gone, which cannot happen on a successful alteration.
                detail?.Refresh();
            },
            onCancelled: BackFromPage);

        if (open.Refusal is { } refusal)
        {
            // Shown, never swallowed — a dropped refusal is indistinguishable from a dead key, which is the
            // defect census row 9.2 names as the worst of the three.
            //
            // 🔴 AND A REFUSAL THAT OFFERS Alt+X MUST NOT OFFER IT WHERE Alt+X IS DEAD — the SAME defect one
            // remove, and the reason `StockCancelRouting` exists. `ShapeThisScreenCannotServe` is static and
            // type-free by design (it is asked before a view model exists), so it cannot know the surface; this
            // is the nearest site that does. Appended only when the sentence actually names the key, so the
            // refusals that do not mention it are left exactly as the rule wrote them.
            var routing = refusal.Contains("Alt+X", System.StringComparison.Ordinal)
                ? StockCancelRouting()
                : null;
            RaiseLifecycleNotice(routing is null ? refusal : $"{refusal} {routing}");
            return VoucherAlterationRequest.Refused;
        }

        var entry = open.Entry!;
        // The batch-allocation cascade wiring OpenInventoryVoucher does. Without it a batch-tracked line on an
        // altering screen raises an event nobody handles — the shell owns the cascade, not the entry VM.
        entry.BatchAllocationRequested += (item, godown, qty, isOutward, onCommitted) =>
            ShowBatchAllocation(item, godown, qty, isOutward, onCommitted);

        var title = $"Inventory Voucher Alteration — {entry.Type.Name}";
        OpenDrillColumn(new GatewayColumn(entry.Type.Name + " Voucher — Alteration", entry),
            Screen.InventoryVoucherEntry, title, () => InventoryVoucherEntry = entry);
        return VoucherAlterationRequest.Opened;
    }

    /// <summary>
    /// Opens <paramref name="voucher"/>'s alteration screen, or puts its named refusal on the notice bar. Split
    /// out from <see cref="RequestAlterHighlightedVoucher"/> so the surface resolution and the open are separately
    /// legible — and so the refusal has exactly ONE exit.
    /// </summary>
    private VoucherAlterationRequest ShowVoucherAlteration(Voucher voucher)
    {
        // The surface the operator drilled from, captured as an INSTANCE: OpenDrillColumn does not clear the sub
        // screens, but a later pop rebinds them, and a `() => Reports?.Show(...)` closure read at save time could
        // see a different report. Same trap ShowLedgerAlter records for the Chart of Accounts tree.
        var report = Reports;
        var register = LedgerVouchers;
        // 🔴 THE THIRD SURFACE, AND THE ONE THE REVIEW CAUGHT MISSING. Ctrl+Enter is admitted FROM
        // Screen.VoucherDetail (IsVoucherAlterTargetPage's third arm), so the read-only column can be the pane
        // the alteration was raised from — and it is the pane that ISSUES DOCUMENTS: OpenPrintPreview's
        // Screen.VoucherDetail branch prints it, and EmailComposeViewModel attaches the same bytes. Left
        // unrefreshed it re-issued the SUPERSEDED document under the live voucher number. See
        // VoucherDetailViewModel.Refresh.
        var detail = VoucherDetail;

        // 🔴 S5e — A POS BILL GOES TO THE POS SCREEN, and the branch is here rather than inside ForAlter because
        // WHICH SCREEN opens is a shell decision. Every field of a POS bill's tender split is persisted, so it is
        // fully recoverable — but only on the screen that keys a tender split. VoucherAlterationEligibility still
        // refuses it for the accounting entry screen, correctly and for the unchanged reason; this route means an
        // operator never has to read that refusal.
        if (Company!.FindVoucherType(voucher.TypeId) is { IsPosSales: true })
            return ShowPosBillAlteration(voucher, report, register);

        var open = VoucherEntryViewModel.ForAlter(
            Company!, voucher.Id, _storage,
            onSaved: () =>
            {
                // Pop the alteration column, then re-render whatever survived beneath it so the amended figures
                // are on screen without the operator re-opening the report — the same courtesy S3's cancel and
                // S4's delete already pay through RefreshDeletionSurface.
                BackFromPage();
                report?.Show(report.Kind);
                register?.Refresh();
                detail?.Refresh();
            },
            onCancelled: BackFromPage);

        if (open.Refusal is { } refusal)
        {
            // 🔴 The refusal is SHOWN, never swallowed. `ForAlter` returns a refusal for most shapes on a real
            // book, and a caller that dropped it would make Ctrl+Enter indistinguishable from a dead key — the
            // precise failure VoucherAlterationOpen was made a two-sided type to prevent.
            RaiseLifecycleNotice(refusal);
            return VoucherAlterationRequest.Refused;
        }

        var entry = open.Entry!;
        // The same batch-allocation cascade wiring OpenVoucher does. Without it a batch-tracked line on an
        // altering screen would raise an event nobody handles — the shell owns the cascade, not the entry VM.
        entry.BatchAllocationRequested += (item, godown, qty, isOutward, onCommitted) =>
            ShowBatchAllocation(item, godown, qty, isOutward, onCommitted);

        var title = $"Accounting Voucher Alteration — {entry.Type.Name}";
        // No `Notice = string.Empty` here: OpenDrillColumn moves CurrentScreen to VoucherEntry from one of three
        // other screens, and OnCurrentScreenChanged clears the bar on every change. Writing it again would be a
        // guard no test could fail.
        // The CASCADE COLUMN label says Alteration too, not just the screen title above it. OpenVoucher labels
        // its column `type.Name + " Voucher"`, and reusing that here left an operator with the Day Book on
        // the left and a column on the right that read identically for a new entry and for an amendment of a
        // posted one. The master screens already distinguish the two ("Stock Item Alteration").
        OpenDrillColumn(new GatewayColumn(entry.Type.Name + " Voucher — Alteration", entry),
            Screen.VoucherEntry, title, () => VoucherEntry = entry);
        return VoucherAlterationRequest.Opened;
    }

    // ============================================ W2-15 (row 5.4): Alt+2 — DUPLICATE the highlighted voucher

    /// <summary>
    /// <b>Alt+2 — open a COPY of the highlighted posted voucher as a fresh entry</b> (census row 5.4). Returns
    /// the same three-valued <see cref="VoucherAlterationRequest"/> the alteration door returns, and for the same
    /// reason: <c>NoVoucherHere</c> must fall through (nothing was chosen — there is nothing to say), while
    /// <c>Refused</c> must be consumed, because a named sentence is already on the notice bar and
    /// <c>OnCurrentScreenChanged</c> wipes it on the way past.
    ///
    /// <para><b>Fidelity (R7; RULING 14).</b> <i>help.tallysolutions.com/day-book-tally/</i> gives the verb and
    /// the chord verbatim — <i>"Press <b>Alt</b>+<b>2</b> (Duplicate Vch)"</i> — on the Day Book. <c>Key.D2</c>
    /// had ZERO hits anywhere in <c>src/</c>, so this is a free addition of an attested chord, not a
    /// re-assignment of an occupied one; nothing in the open U-6 chord ruling is touched.</para>
    ///
    /// <para><b>The three surfaces are EXACTLY <see cref="IsVoucherAlterTargetPage"/>'s</b>, resolved by the very
    /// same <c>CurrentScreen</c> switch Ctrl+Enter uses. Duplicate and Alter must never disagree about which
    /// document the highlight means — the same rule that already binds Alt+D and Ctrl+Enter together.</para>
    ///
    /// <para><b>The armed-confirmation gate is the alteration door's, verbatim in effect.</b> An armed Alt+X /
    /// Alt+D question names a voucher and is answered by a bare Y; opening an entry screen over it would carry
    /// the arming into a screen that cannot show the question.</para>
    ///
    /// <para>🔴 <b>What this deliberately does NOT do — Insert Voucher (census row 5.5) is NOT built here.</b>
    /// The vendor's Insert (<i>"Select the entry above which you want to insert the transaction, press
    /// <b>Alt</b>+<b>I</b> (Insert Vch)"</i>) differs from the shipped Alt+A "Add voucher in a report" — which
    /// already seeds the new voucher with the highlighted row's date — in exactly one respect: inserting between
    /// two existing vouchers <i>"causes all subsequent vouchers of that type to be renumbered"</i>. That
    /// renumbering rewrites document numbers on vouchers that have already been issued, which collides head-on
    /// with the freezes <see cref="VoucherAlterationEligibility"/> already enforces (a live IRN, a challan
    /// record). It needs a user ruling, and Alt+I is in any case spent on the POS tender-mode toggle. Row 5.5
    /// therefore stays ABSENT rather than being closed by a second name for a verb that already exists.</para>
    /// </summary>
    public VoucherAlterationRequest RequestDuplicateHighlightedVoucher()
    {
        if (Company is null) return VoucherAlterationRequest.NoVoucherHere;

        if (IsAcceptPromptOpen)
        {
            RaiseLifecycleNotice(
                "Answer the question on screen first (Y or N) — Alt+2 does nothing while it is up.");
            return VoucherAlterationRequest.Refused;
        }

        var voucherId = CurrentScreen switch
        {
            Screen.Report => Reports?.SelectedRow?.DrillVoucherId,
            Screen.LedgerVouchers => LedgerVouchers?.SelectedRow?.DrillVoucherId,
            Screen.VoucherDetail => VoucherDetail?.VoucherId,
            _ => null,
        };

        // Census 4.9–4.16 — the duplicate sibling of the clause in RequestAlterHighlightedVoucher, and for its
        // reasons exactly. Alt+2 is the worse of the two to leave silent: it is not followed by a fall-through
        // arm of any kind, so on a stock row it was a key that did nothing at all and said nothing at all.
        if (voucherId is not { } id || id == Guid.Empty || Company.FindVoucher(id) is null)
            return RefuseVoucherVerbOnStockRow("Duplicate (Alt+2)")
                ? VoucherAlterationRequest.Refused
                : VoucherAlterationRequest.NoVoucherHere;

        var voucher = Company.FindVoucher(id)!;
        return ShowVoucherDuplicate(voucher);
    }

    /// <summary>
    /// Opens a fresh entry screen pre-filled from <paramref name="voucher"/>, or puts its named refusal on the
    /// notice bar. The duplicate sibling of <see cref="ShowVoucherAlteration"/>.
    ///
    /// <para><b>It opens as a DRILL column for the identical reason the alteration does</b>:
    /// <see cref="OpenPageColumn"/> trims every column after the last MENU column, which would delete the report
    /// or register the operator duplicated FROM, and Esc would then return to the Gateway instead of to the row
    /// they were standing on.</para>
    ///
    /// <para>🔴 <b>There is no POS branch here, and its absence is deliberate.</b>
    /// <see cref="ShowVoucherAlteration"/> re-routes a POS bill to the POS screen because a posted bill's tender
    /// split is fully recoverable and must be amended somewhere. A POS bill's DUPLICATE is a different question —
    /// a till receipt is raised by taking money at a counter, not by copying yesterday's — and
    /// <see cref="VoucherAlterationEligibility"/> already refuses it by name before this method is reached. It is
    /// left refused rather than silently routed, and that is recorded as OURS.</para>
    /// </summary>
    private VoucherAlterationRequest ShowVoucherDuplicate(Voucher voucher)
    {
        // Captured as INSTANCES, exactly as the alteration door captures them: OpenDrillColumn does not clear the
        // sub screens, but a later pop rebinds them, so a closure reading `Reports` at save time could see a
        // different report.
        var report = Reports;
        var register = LedgerVouchers;
        VoucherEntryViewModel? duplicate = null;

        var open = VoucherEntryViewModel.ForDuplicate(
            Company!, voucher.Id, _storage,
            onSaved: () =>
            {
                // Pop the duplicate column, then re-render whatever survived beneath it so the NEW voucher is on
                // screen without the operator re-opening the report. The voucher-detail pane is deliberately NOT
                // refreshed here (unlike the alteration door): it projects the SOURCE voucher, which a duplicate
                // does not touch, so there is nothing on it that could have gone stale.
                BackFromPage();
                report?.Show(report.Kind);
                register?.Refresh();
                // 🔴 CENSUS 5.11 — a duplicate POSTS A NEW VOUCHER of the type, so the type's "Print voucher after
                // saving" applies exactly as on OpenVoucher, and AFTER the surfaces beneath are re-rendered. The id
                // is the NEW voucher's (SavedVoucherId), never the source's.
                if (duplicate is { Type.PrintAfterSaving: true, SavedVoucherId: var saved } && saved != Guid.Empty)
                    OpenVoucherPrintingAfterSave(saved);
            },
            onCancelled: BackFromPage);
        duplicate = open.Entry;

        if (open.Refusal is { } refusal)
        {
            RaiseLifecycleNotice(refusal);
            return VoucherAlterationRequest.Refused;
        }

        var entry = open.Entry!;
        entry.BatchAllocationRequested += (item, godown, qty, isOutward, onCommitted) =>
            ShowBatchAllocation(item, godown, qty, isOutward, onCommitted);

        var title = $"Accounting Voucher Creation — {entry.Type.Name} (Duplicate)";
        OpenDrillColumn(new GatewayColumn(entry.Type.Name + " Voucher — Duplicate", entry),
            Screen.VoucherEntry, title, () => VoucherEntry = entry);
        return VoucherAlterationRequest.Opened;
    }

    /// <summary>
    /// Opens <paramref name="voucher"/>'s alteration on the POS BILLING screen, or puts its named refusal on the
    /// notice bar. The POS sibling of <see cref="ShowVoucherAlteration"/>, and it opens a DRILL column for the
    /// identical reason: <see cref="OpenPageColumn"/> trims every column after the last MENU column, which would
    /// delete the report the operator drilled from and send Esc back to the Gateway instead of to the row they
    /// were standing on.
    /// </summary>
    private VoucherAlterationRequest ShowPosBillAlteration(
        Voucher voucher, ReportsViewModel? report, LedgerVouchersViewModel? register)
    {
        // The same third surface, for the same reason — this door is reached from Screen.VoucherDetail too.
        var detail = VoucherDetail;

        // 🔴 PRINT AFTER SAVE ON THE ALTERATION DOOR (review finding C8 — MAJOR / fidelity), and it is a
        // TWO-LAYERED fix of which this is the second layer. AcceptAlterationCore now RAISES
        // PrintReceiptRequested when the POS type's print-after-save is on; before this line nothing on this route
        // SUBSCRIBED — OpenPosBilling wires the event and its onSaved is the only caller of the receipt preview —
        // so raising it alone would still have produced no paper. The customer's only receipt kept understating
        // an amended bill.
        PosReceiptData? pendingReceipt = null;
        var open = PosBillingViewModel.ForAlter(
            Company!, voucher.Id, _storage,
            onSaved: () =>
            {
                BackFromPage();
                report?.Show(report.Kind);
                register?.Refresh();
                detail?.Refresh();
                // The receipt column is pushed AFTER the surfaces beneath are re-rendered, so Esc from the receipt
                // returns to a correct pane rather than to a stale one.
                if (pendingReceipt is { } r) { pendingReceipt = null; OpenPosReceiptDrill(r); }
            },
            onCancelled: BackFromPage);

        if (open.Refusal is { } refusal)
        {
            // 🔴 SHOWN, never swallowed — the same channel ShowVoucherAlteration uses, and for the same reason:
            // the report page's DataTemplate is typed to ReportsViewModel and has no Message property at all.
            RaiseLifecycleNotice(refusal);
            return VoucherAlterationRequest.Refused;
        }

        var entry = open.Entry!;
        entry.PrintReceiptRequested += r => pendingReceipt = r;
        var title = $"POS Bill Alteration — {entry.Type.Name}";
        OpenDrillColumn(new GatewayColumn(entry.Type.Name + " — POS Alteration", entry),
            Screen.PosBilling, title, () => PosBilling = entry);
        return VoucherAlterationRequest.Opened;
    }

    /// <summary>
    /// Shows an ALTERED POS bill's retail receipt as a Print-Preview <b>drill</b> column, appended over whatever
    /// the operator drilled from.
    ///
    /// <para><b>Why not <see cref="OpenPosReceiptPreview"/>, the fresh-entry sibling.</b> That one runs
    /// <c>ClearSubScreens</c> and REMOVES the trailing column, because a fresh bill's entry screen is a PAGE
    /// column that has served its purpose. An alteration is a drill column stacked over a live report, register or
    /// voucher-detail pane — the same reason <see cref="ShowPosBillAlteration"/> uses
    /// <see cref="OpenDrillColumn"/> rather than <see cref="OpenPageColumn"/> — so tearing the cascade down here
    /// would send Esc back to the Gateway instead of to the row the operator was standing on. The body is
    /// <see cref="OpenPrintPreview"/>'s tail verbatim, which is the shape that appends without trimming.</para>
    /// </summary>
    private void OpenPosReceiptDrill(PosReceiptData receipt)
    {
        var preview = new PrintPreviewViewModel(receipt);
        PrintPreview = preview;
        Columns.Add(new GatewayColumn(preview.Title, preview));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.PrintPreview;
        ScreenTitle = preview.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// 🔴 <b>The ONE place that decides which accept verb the POS billing screen runs</b> — <c>Accept</c> for a new
    /// bill, <see cref="PosBillingViewModel.AcceptAlteration"/> for a posted one being altered. The POS sibling of
    /// <see cref="AcceptVoucherEntryOrAlteration"/>, and it exists for the identical reason: the screen has TWO
    /// accept routes (Ctrl+A through <see cref="ActivateSelected"/>, and the on-screen Accept button through
    /// <c>MainWindow.OnAcceptPosClick</c>), and on an altering screen <c>Accept</c> would Post a SECOND bill
    /// beside the original. Both routes now come through here, so they cannot disagree.
    /// </summary>
    public bool AcceptPosBillingOrAlteration() =>
        PosBilling is { } pos && (pos.IsAltering ? pos.AcceptAlteration() : pos.Accept());

    /// <summary>
    /// 🔴 <b>The ONE place that decides which accept verb the voucher-entry screen runs</b> — <c>Accept</c> for a
    /// new voucher, <see cref="VoucherEntryViewModel.AcceptAlteration"/> for a posted one being altered. Returns
    /// what the verb returned; <c>false</c> when no entry screen is bound.
    ///
    /// <para><b>Why one method and not two call sites.</b> The screen has TWO accept routes — Ctrl+A through
    /// <see cref="ActivateSelected"/>, and the on-screen <i>Accept</i> button through
    /// <c>MainWindow.OnAcceptVoucherClick</c> — and until this slice the button called <c>VoucherEntry.Accept()</c>
    /// directly. On an altering screen that is a HARD REFUSAL ("use AcceptAlteration"), so the button and the key
    /// would have disagreed the moment alteration became reachable. Both now come through here, which is the same
    /// discipline <c>RequestDeleteChartRow</c> follows in resolving its row exactly as
    /// <see cref="AlterHighlightedChartRow"/> does.</para>
    ///
    /// <para><b>FIDELITY (R7) — ATTESTED AND FOLLOWED.</b> The corpus saves an altered voucher with the SAME key
    /// as creation: <i>"… &amp; Show/Edit Entry &gt; Press \"Ctrl+A\" for Save"</i>, Book PDF pp.51, 53, 56, 58.
    /// No second accept chord is invented. The branch on <c>IsAltering</c> (rather than on a separate screen id)
    /// is what lets the alteration form BE the entry form pre-filled, which is also how the reference product
    /// presents it — <i>"TallyPrime has no separate read-only voucher screen"</i>, design record §2.1.</para>
    ///
    /// <para><b>Why <c>Accept</c> could not simply be made to cope.</b> <c>Accept</c> is build + <c>Post</c> +
    /// REGISTRATION SIDE EFFECTS: it re-runs <c>DetectTdsContext</c>, <c>DetectRcmShape</c> and
    /// <c>BuildAdvanceLines</c> against TODAY's masters, mints a fresh <see cref="Guid"/> and posts a SECOND
    /// voucher beside the original (design §6.6a.6). Its refusal on an altering screen is a designed guard, not an
    /// oversight, and this branch is what stops an operator ever meeting it.</para>
    ///
    /// <para>🔴 <b>AND IT ALSO ENFORCES THE SCREEN PRECONDITION, because until census 14.4 only ONE of the two
    /// routes had it.</b> Ctrl+A reaches this through <see cref="ActivateSelected"/>'s
    /// <c>switch (CurrentScreen)</c>, so the key is inert the moment an overlay column owns the screen. The
    /// on-screen button had no such test: the cascade DRAWS the voucher column beneath an overlay (that is what
    /// makes Escape hand the half-keyed voucher back intact), so with More Details open over the voucher its
    /// "Accept (Ctrl+A)" button was still visible, still enabled — <c>CanAccept</c> is the voucher's own
    /// readiness and knows nothing about the shell — and clicking it POSTED THE VOUCHER. An operator reading
    /// optional fields could commit the document by clicking a button that looks like it belongs to the panel
    /// they are standing in, and the button's caption even names the key that is inert there. The guard is
    /// written here rather than on the button's <c>IsEnabled</c> so that it holds for EVERY overlay that can sit
    /// over a voucher, present and future, and so that it is testable without a click.</para>
    /// </summary>
    public bool AcceptVoucherEntryOrAlteration()
    {
        if (CurrentScreen != Screen.VoucherEntry || VoucherEntry is not { } entry) return false;

        // Census 4.17 clause (2), wave 15 track kc — a memorandum whose voucher type was changed on this screen is
        // CONVERTED, not altered: Ctrl+A asks the conversion's Y/N question, and "Y" runs ConvertToRegular.
        if (entry.IsAltering && entry.MemorandumConvertTarget is not null)
            return RequestConvertMemorandumFromAlteration(entry);

        return entry.IsAltering ? entry.AcceptAlteration() : entry.Accept();
    }

    // =============================================================== WI-11: the Accept? (Y/N) confirmation

    /// <summary>
    /// WI-11 — true while the terminal "Accept? (Y/N)" confirmation is up over a master screen. Every Y/N key
    /// arm in the window's tunnel handler is SCOPED to this flag, which is what stops the confirmation from
    /// hijacking Y (Gateway → Export Data) or Alt+N (Auto Columns) anywhere else in the app.
    /// <para>
    /// <b>Modifier scoping (Phase 10.11 S1).</b> While the flag is true the confirmation arm owns bare and
    /// Shift-held <c>Y</c>/<c>N</c> (answer it), <c>Escape</c> and <c>Alt+Escape</c> (dismiss it, master
    /// intact), and it CONSUMES <c>Alt+Y</c>/<c>Alt+N</c> as inert — those two neither answer the question nor
    /// reach their own accelerators, because the Alt+Y owner (Data → Backup / Restore) tears the open master's
    /// column down and would discard everything the operator keyed. <c>Ctrl</c>-held keys are excluded
    /// entirely, so Ctrl+A still saves outright. Answer the prompt first, then press the accelerator.
    /// </para>
    /// </summary>
    [ObservableProperty] private bool _isAcceptPromptOpen;

    /// <summary>The prompt text shown while <see cref="IsAcceptPromptOpen"/> — e.g. "Accept Ledger? (Y/N)".</summary>
    [ObservableProperty] private string _acceptPromptText = string.Empty;

    /// <summary>
    /// True on the master screens that carry an Accept confirmation (the WI-11 scope).
    ///
    /// <para><b>The two company screens joined this list when the company profile form shipped</b>, so the
    /// company is accepted exactly the way every other master is: Ctrl+A saves outright, Enter asks first.
    /// This is a real behaviour change on creation — Enter used to create immediately — and it is made
    /// deliberately rather than left as an inconsistency, because the confirmation and the shortcut route
    /// through the same <see cref="ActivateSelected"/> and so cannot drift apart. Creation had NO test
    /// coverage of its navigation or keyboard behaviour at all before this (only its side effect, a company
    /// object, was exercised), which is why the change ships with that coverage rather than unobserved.</para>
    /// </summary>
    public bool IsMasterAcceptScreen =>
        CurrentScreen is Screen.CreateCompany or Screen.AlterCompany
            or Screen.LedgerMaster or Screen.AccountGroupMaster or Screen.CostCategoryMaster
            or Screen.CostCentreMaster or Screen.BudgetMaster or Screen.ScenarioMaster
            or Screen.CurrencyMaster or Screen.StockGroupMaster or Screen.StockCategoryMaster
            or Screen.UnitMaster or Screen.GodownMaster or Screen.StockItemMaster
            or Screen.VoucherTypeMaster
            or Screen.BatchMaster or Screen.BomMaster or Screen.ReorderLevelsMaster
            or Screen.NatureOfPaymentMaster or Screen.NatureOfGoodsMaster
            or Screen.GstRegistrationsMaster or Screen.GstClassificationMaster
            or Screen.EmployeeCategoryMaster or Screen.EmployeeGroupMaster or Screen.EmployeeMaster
            or Screen.PayrollUnitMaster or Screen.AttendanceTypeMaster
            or Screen.PayHeadMaster or Screen.SalaryStructureMaster
            // W2-20: Enter over the multi-master GRID must ASK, not commit. Enter is the natural
            // move-to-the-next-cell key in a grid, so a silent Enter-commits would post a half-typed batch of
            // masters the first time an operator used it as navigation. Ctrl+A still saves outright.
            or Screen.MultiMasterCreate;

    /// <summary>
    /// WI-11 — raises the "Accept? (Y/N)" confirmation over the open master screen. This is the route the
    /// on-screen Accept affordance and the Enter key take.
    /// <para>
    /// <b>Ctrl+A does NOT come through here.</b> The accept-as-is shortcut keeps its existing direct path
    /// (<see cref="ActivateSelected"/>), so it saves without ever raising the prompt — matching the reference
    /// product, where the operator may answer Yes under Accept OR press Ctrl+A, and keeping the ~40 screens
    /// already regression-locked on Ctrl+A untouched.
    /// </para>
    /// <returns><c>true</c> when the prompt was raised; <c>false</c> off a master screen (a safe no-op).</returns>
    /// </summary>
    public bool RequestMasterAccept()
    {
        if (!IsMasterAcceptScreen || IsAcceptPromptOpen) return false;

        AcceptPromptText = $"Accept {MasterAcceptNoun()}? (Y/N)";
        IsAcceptPromptOpen = true;
        return true;
    }

    /// <summary>
    /// WI-11 — "Y": dismiss the prompt and perform the SAME save Ctrl+A performs.
    /// <para>Phase 10.11 S3: when <see cref="_pendingCancelVoucherId"/> is armed the prompt is a voucher
    /// CANCELLATION, not a master accept, and Y routes there instead. The id is read and disarmed BEFORE the
    /// action runs, so a cancellation can never leave the channel armed for the next unrelated prompt.</para>
    /// <para>Phase 10.11 S4: likewise for <see cref="_pendingDeleteKind"/> — a DELETION. Both armed slots are read
    /// and torn down together before either action runs, which is what makes "the channel is disarmed no matter
    /// what the action does" true of the destructive verb as well as the reversible one.</para>
    /// </summary>
    public bool ConfirmMasterAccept()
    {
        if (!IsAcceptPromptOpen) return false;

        // Read the armed action, then tear the prompt down through the ONE teardown before running it, so the
        // channel is disarmed no matter what the action does.
        var pendingCancel = _pendingCancelVoucherId;
        // Census 4.9–4.16 — the pure-stock cancellation slot, read and torn down with the other two so the
        // channel is disarmed no matter what the action does.
        var pendingCancelStock = _pendingCancelInventoryVoucherId;
        var pendingDeleteKind = _pendingDeleteKind;
        var pendingDeleteId = _pendingDeleteId;
        // Census 3.11 — the armed key's SECOND half for a whole-price-list delete, read here with the first
        // because ResetMasterAcceptPrompt below clears both before the action runs.
        var pendingDeletePriceListItem = _pendingDeletePriceListItemId;
        // Census 4.17 — the third armed action, read with the other two and torn down with them below.
        var pendingConvert = _pendingConvertMemorandumId;
        // Census 4.17 clause (1) — the operator's CHOSEN type and amount travel with the armed id.
        var pendingConvertTarget = _pendingConvertTargetTypeId;
        var pendingConvertAmount = _pendingConvertAmount;
        ResetMasterAcceptPrompt();
        if (pendingCancel != Guid.Empty)
        {
            CancelPendingVoucher(pendingCancel);
            return true;
        }

        if (pendingCancelStock != Guid.Empty)
        {
            CancelPendingInventoryVoucher(pendingCancelStock);
            return true;
        }

        if (pendingConvert != Guid.Empty)
        {
            ConvertPendingMemorandum(pendingConvert, pendingConvertTarget, pendingConvertAmount);
            return true;
        }

        if (pendingDeleteKind != DeletionTarget.None)
        {
            PerformPendingDeletion(pendingDeleteKind, pendingDeleteId, pendingDeletePriceListItem);
            return true;
        }

        // Deliberately the identical code path as Ctrl+A, so the confirmation can never drift from the
        // accept-as-is shortcut into saving something different.
        ActivateSelected();
        return true;
    }

    /// <summary>
    /// WI-11 — "N" / Esc: dismiss the prompt and return to editing WITHOUT saving.
    /// <para>Phase 10.11 S3: this is also the "No" of a voucher cancellation, so it must disarm the pending
    /// cancellation — otherwise the next Accept prompt raised anywhere in the app inherits the armed id and a
    /// plain "Y" on a ledger master cancels a voucher. It clears the prompt through
    /// <see cref="ResetMasterAcceptPrompt"/> rather than by hand: an inline copy of the three assignments was
    /// written first, and a mutation run proved NOTHING could distinguish deleting the disarm from keeping it,
    /// because the teardown already covered every reachable path. Routing here leaves ONE place that clears this
    /// state, which is one place to get right and one place a test can pin.</para>
    /// </summary>
    public bool DismissMasterAccept()
    {
        if (!IsAcceptPromptOpen) return false;

        ResetMasterAcceptPrompt();
        return true;
    }

    /// <summary>
    /// WI-11 — THE TEARDOWN CHOKE POINT for the Accept confirmation. Answering Y/N is only ONE way to leave a
    /// master screen; Ctrl+A (accept-as-is, which bypasses the prompt by design), Esc / the Cancel button (abandon),
    /// navigation away all leave it too. Before this existed the flag stayed TRUE after those exits and the
    /// still-live Y/N arm — which sits EARLIER in the window's first-match-wins chain — then swallowed the next
    /// bare <c>Y</c> on the Gateway, drilling the highlighted row instead of opening Export Data (and leaving a
    /// stale confirmation bar until that stray keystroke). That is a shipped accelerator being SHADOWED, the
    /// exact invariant WI-11 promised not to break.
    /// <para>
    /// Rather than scatter a reset down every exit, this is called from the three places a master screen can be
    /// torn down or superseded: <see cref="OnCurrentScreenChanged"/> (navigating away — Esc, Back, any
    /// jump), <see cref="ClearSubScreens"/> (the page view models being nulled, the campaign convention for new
    /// screen state) and the top of <see cref="ActivateSelected"/> (Ctrl+A, which SAVES WITHOUT changing the
    /// screen and so is invisible to the other two).
    /// </para>
    /// </summary>
    private void ResetMasterAcceptPrompt()
    {
        // Phase 10.11 S3 — the early return does NOT test `_pendingCancelVoucherId`, and a clause that did was
        // removed after a mutation run proved it could never change the outcome. The invariant that makes it
        // redundant: the ONLY writer that arms the id (`RequestCancelHighlightedVoucher`) sets
        // `IsAcceptPromptOpen = true` in the same breath, and the only reader disarms it through here — so
        // "id armed AND prompt closed AND text empty" is unreachable, and on the Ctrl+A teardown path the id can
        // only be armed if the prompt is open, in which case this return does not fire. Keeping it would have been
        // a guard no test can fail — the same dead code wearing the costume of safety that the `id == Guid.Empty`
        // clause in `RequestCancelHighlightedVoucher` was deleted for, twenty lines away in the same slice.
        if (!IsAcceptPromptOpen && AcceptPromptText.Length == 0) return;

        IsAcceptPromptOpen = false;
        AcceptPromptText = string.Empty;
        // The armed cancellation is part of the prompt's state and dies with it.
        _pendingCancelVoucherId = Guid.Empty;
        // Census 4.9–4.16 — and so does the PURE-STOCK one. Missing this line is the exact defect the two
        // comments around it describe, one aggregate over: an armed action that outlives its prompt lets a plain
        // "Y" on the next unrelated Accept confirmation, anywhere in the app, cancel a posted stock movement.
        _pendingCancelInventoryVoucherId = Guid.Empty;
        // Phase 10.11 S4 — and so is the armed DELETION. Missing this line is the defect S3's own comment
        // describes one verb earlier: an armed action that outlives its prompt lets a plain "Y" on the next
        // unrelated Accept confirmation, anywhere in the app, execute it. With Delete behind the channel that is
        // a voucher or a master destroyed by a keystroke aimed at a ledger master.
        _pendingDeleteKind = DeletionTarget.None;
        // …and its id, which is PAIRED-STATE HYGIENE, honestly labelled. It is not independently falsifiable and a
        // mutation run confirms that: the id is only ever read when the KIND is armed, and the kind's disarm IS
        // pinned (`A_dismissed_deletion_cannot_be_executed_by_a_later_unrelated_Y`). It is kept rather than deleted
        // for a mutation score, because clearing one half of a two-field slot and not the other is exactly the
        // asymmetry the next reader would trip over. This is a different category from the dead clause the comment
        // above describes: that one CLAIMED a mechanism it could not deliver.
        _pendingDeleteId = Guid.Empty;
        // Census 3.11 — the pair's second half, cleared with the first for the same paired-state hygiene.
        _pendingDeletePriceListItemId = Guid.Empty;
        // Census 4.17 — and so is the armed CONVERSION, for the reason the two lines above give with a destructive
        // verb behind them. An armed conversion that outlived its prompt would let a plain "Y" on the next
        // unrelated Accept confirmation, anywhere in the app, post a memorandum onto the real books.
        // `A_dismissed_conversion_cannot_be_executed_by_a_later_unrelated_Y` pins it.
        _pendingConvertMemorandumId = Guid.Empty;
        _pendingConvertTargetTypeId = Guid.Empty;
        _pendingConvertAmount = null;
    }

    /// <summary>
    /// Any change of screen tears down whatever master was open, so the Accept confirmation can never survive
    /// into the next screen (see <see cref="ResetMasterAcceptPrompt"/>). Raising the prompt does not change the
    /// screen, so this never cancels a confirmation the operator is looking at.
    /// <para>Phase 10.11 S3 — the window-level <see cref="Notice"/> goes the same way and is cleared HERE rather
    /// than inside <see cref="ResetMasterAcceptPrompt"/>: that method early-returns when no prompt is up, which is
    /// precisely the state a notice is displayed in, so a notice routed through it would never be cleared.</para>
    /// </summary>
    partial void OnCurrentScreenChanged(Screen value)
    {
        // Census 4.17 clause (1) — the convert chooser belongs to the Memorandum Register and dies with it.
        ConvertMemo = null;
        ResetMasterAcceptPrompt();
        Notice = string.Empty;
    }

    /// <summary>The human noun for the open master screen, used in the prompt text.</summary>
    private string MasterAcceptNoun() => CurrentScreen switch
    {
        Screen.CreateCompany or Screen.AlterCompany => "Company",
        Screen.LedgerMaster => "Ledger",
        Screen.AccountGroupMaster => "Group",
        // WBB-1: the noun follows the open grid's FAMILY, so the accept prompt cannot name ledgers over a grid of
        // godowns. It deliberately does not name the verb — the prompt is "Accept?", and the button beside it
        // carries MultiMasterCreateViewModel.CommitLabel, which does.
        Screen.MultiMasterCreate => MultiMasterCreate?.Kind switch
        {
            MultiMasterKind.AccountGroup => "these Groups",
            MultiMasterKind.StockItem => "these Stock Items",
            MultiMasterKind.Godown => "these Godowns",
            MultiMasterKind.CostCentre => "these Cost Centres",
            _ => "these Ledgers",
        },
        Screen.CostCategoryMaster => "Cost Category",
        Screen.CostCentreMaster => "Cost Centre",
        Screen.BudgetMaster => "Budget",
        Screen.ScenarioMaster => "Scenario",
        Screen.CurrencyMaster => "Currency",
        Screen.StockGroupMaster => "Stock Group",
        Screen.StockCategoryMaster => "Stock Category",
        Screen.UnitMaster => "Unit",
        Screen.VoucherTypeMaster => "Voucher Type",
        Screen.GodownMaster => "Godown",
        Screen.StockItemMaster => "Stock Item",
        Screen.BatchMaster => "Batch",
        Screen.BomMaster => "Bill of Materials",
        Screen.ReorderLevelsMaster => "Reorder Level",
        Screen.NatureOfPaymentMaster => "Nature of Payment",
        Screen.NatureOfGoodsMaster => "Nature of Goods",
        Screen.GstRegistrationsMaster => "GST Registration",
        Screen.GstClassificationMaster => "GST Classification",
        Screen.EmployeeCategoryMaster => "Employee Category",
        Screen.EmployeeGroupMaster => "Employee Group",
        Screen.EmployeeMaster => "Employee",
        Screen.PayrollUnitMaster => "Payroll Unit",
        Screen.AttendanceTypeMaster => "Attendance Type",
        Screen.PayHeadMaster => "Pay Head",
        Screen.SalaryStructureMaster => "Salary Structure",
        _ => "",
    };

    /// <summary>Ctrl+A on the Currency master: create the currency form's entry (its main create action).</summary>
    public bool CreateCurrency() => CurrencyMaster?.CreateCurrency() ?? false;

    /// <summary>Create a rate-of-exchange quote on the Currency master (the "Add Rate" button).</summary>
    public bool CreateExchangeRate() => CurrencyMaster?.CreateRate() ?? false;

    /// <summary>Re-runs the Forex Gain/Loss revaluation at the current as-of date (the "Recompute" button).</summary>
    public void RecomputeForex() => ForexReport?.Recompute();

    /// <summary>Books the Forex Gain/Loss revaluation adjustment through the engine (the "Book" button).</summary>
    public void BookForexAdjustment() => ForexReport?.BookAdjustment();

    /// <summary>Ctrl+T: toggle the in-progress voucher as post-dated (post-dated cheque handling).</summary>
    public void TogglePostDated()
    {
        if (CurrentScreen == Screen.VoucherEntry)
            VoucherEntry?.TogglePostDated();
        else if (CurrentScreen == Screen.InventoryVoucherEntry)
            InventoryVoucherEntry?.TogglePostDated();
    }

    /// <summary>Ctrl+L: toggle the in-progress voucher as Optional (a provisional, scenario-only entry).
    /// <para>Since schema v69 (census 5.7) the stock/order entry screen answers too: the vendor's
    /// <i>"Any voucher in TallyPrime can be marked as Optional by pressing Ctrl+L (Optional) during voucher entry
    /// or in alteration mode"</i> (help.tallysolutions.com/tally-prime/accounting/accounting-entry-tally/, opened
    /// by content 2026-11-02).</para></summary>
    public void ToggleOptional()
    {
        if (CurrentScreen == Screen.VoucherEntry)
            VoucherEntry?.ToggleOptional();
        else if (CurrentScreen == Screen.InventoryVoucherEntry)
            InventoryVoucherEntry?.ToggleOptional();
    }

    /// <summary>Toggle the in-progress Purchase/Sales voucher between plain accounting and item-invoice mode.
    /// <para>NOT a chord's verb since ruling 17 — the "Item Invoice (Ctrl+H)" checkbox calls this; from the
    /// keyboard the mode is reached by <see cref="ChangeMode"/> (Ctrl+H). Ctrl+I is More Details.</para></summary>
    public void ToggleItemInvoice()
    {
        if (CurrentScreen == Screen.VoucherEntry)
            VoucherEntry?.ToggleItemInvoice();
    }

    /// <summary>Ctrl+H "Change Mode": cycle the in-progress Purchase/Sales voucher through As Voucher → Item Invoice →
    /// Accounting Invoice → As Voucher. A no-op on any other screen/type.</summary>
    public void ChangeMode()
    {
        if (CurrentScreen == Screen.VoucherEntry)
            VoucherEntry?.ChangeMode();
    }

    /// <summary>The Accounting-Invoice checkbox affordance: flip the in-progress Purchase/Sales voucher between plain
    /// accounting and accounting-(service)-invoice mode. A no-op on any other screen/type.</summary>
    public void ToggleAccountingInvoice()
    {
        if (CurrentScreen == Screen.VoucherEntry)
            VoucherEntry?.ToggleAccountingInvoice();
    }

    /// <summary>True while a Purchase/Sales voucher-entry page is active (the item-invoice affordance's gate; it
    /// is a strict subset of <see cref="IsChangeModeEntry"/>, which gates the Ctrl+H chord that now reaches it).</summary>
    public bool IsInvoiceableEntry =>
        CurrentScreen == Screen.VoucherEntry && VoucherEntry?.CanBeItemInvoice == true;

    /// <summary>
    /// True while a voucher-entry page has ANY alternative entry mode for Ctrl+H to change to — Purchase/Sales (the
    /// three invoice modes) OR Contra/Payment/Receipt (Single ⟷ Double Entry, G-6).
    /// <para>This exists because Ctrl+H was gated on <see cref="IsInvoiceableEntry"/>, which is Purchase/Sales only —
    /// so Single Entry, though implemented, would have been unreachable from the keyboard on exactly the three
    /// vouchers it belongs to. TallyPrime has ONE "Change Mode" key whose mode list varies by voucher type; this is
    /// that key's gate.</para>
    /// </summary>
    public bool IsChangeModeEntry =>
        CurrentScreen == Screen.VoucherEntry
        && VoucherEntry is { } entry
        && (entry.CanBeItemInvoice || entry.CanBeSingleEntry);

    /// <summary>True while a Memorandum voucher-entry page is the active screen (drives the Convert action).</summary>
    public bool IsMemorandumEntry =>
        CurrentScreen == Screen.VoucherEntry && VoucherEntry?.Type.BaseType == VoucherBaseType.Memorandum;

    /// <summary>
    /// Converts a posted <b>Memorandum</b> voucher into a real voucher of <paramref name="targetBaseType"/>
    /// (default Journal) so it now affects the books, then persists the company. The memo is removed and the
    /// regularised voucher takes a fresh automatic number for its target type. Returns the new voucher, or
    /// null when the memo/target is invalid (surfaced as a message). This is the UI surface for the engine's
    /// <see cref="Apex.Ledger.Services.LedgerService.ConvertToRegular"/> (catalog §7).
    /// </summary>
    public Voucher? ConvertMemorandum(Guid memorandumVoucherId,
        VoucherBaseType targetBaseType = VoucherBaseType.Journal)
    {
        if (Company is null) return null;

        // Same rule as every other route: an INACTIVE type is never the target of a conversion either — a
        // provisional voucher must not silently become a real one under a series the operator switched off.
        var target = VoucherTypeResolver.ResolveForEntry(Company, targetBaseType);
        if (target is null)
        {
            Message = $"No active '{VoucherTypeResolver.DisplayName(Company, targetBaseType)}' "
                      + "voucher type is configured to convert into.";
            return null;
        }

        return ConvertMemorandum(memorandumVoucherId, target, amount: null);
    }

    /// <summary>
    /// Census 4.17 clause (1) — converts a posted memorandum into the operator's CHOSEN
    /// <paramref name="target"/> type (identity, not a base kind), optionally for a re-entered
    /// <paramref name="amount"/>, then persists. The engine refuses an inactive or non-accounting target and an
    /// amount the memo's lines cannot take; the refusal lands on <see cref="Message"/> as before.
    /// </summary>
    public Voucher? ConvertMemorandum(Guid memorandumVoucherId, VoucherType target, Apex.Ledger.Money? amount)
    {
        if (Company is null) return null;
        ArgumentNullException.ThrowIfNull(target);

        try
        {
            var service = new Apex.Ledger.Services.LedgerService(Company);
            var regular = service.ConvertToRegular(memorandumVoucherId, target.Id, amount);
            _storage.Save(Company);
            Message = $"Memorandum converted to {target.Name} No. {Company.FormatVoucherNumber(regular)}.";
            return regular;
        }
        catch (InvalidOperationException ex)
        {
            Message = $"Cannot convert: {ex.Message}";
            return null;
        }
    }

    // ============================ census 4.17 (T2-9): the ROUTE that was missing for ConvertMemorandum ===========

    /// <summary>
    /// The memorandum a raised conversion confirmation will regularise, or <see cref="Guid.Empty"/> when the
    /// confirmation currently up (if any) is something else.
    ///
    /// <para>A THIRD armed slot on the ONE confirmation channel, for the reason
    /// <see cref="_pendingCancelVoucherId"/> and <see cref="_pendingDeleteKind"/> already give in full: a second
    /// pair of Y/N key arms would have to be inserted into the window's first-match-wins chain, and a stray
    /// accelerator answering a confirmation nobody read is the defect that duplication produces.
    /// <see cref="ConfirmMasterAccept"/> branches on it and <see cref="ResetMasterAcceptPrompt"/> disarms it.</para>
    /// </summary>
    private Guid _pendingConvertMemorandumId;

    /// <summary>Census 4.17 clause (1) — the voucher type the armed conversion was CHOSEN to become.</summary>
    private Guid _pendingConvertTargetTypeId;

    /// <summary>Census 4.17 clause (1) — the amount the armed conversion was confirmed or re-entered at.</summary>
    private Apex.Ledger.Money? _pendingConvertAmount;

    /// <summary>
    /// Census 4.17 clause (1) — the "Convert Memorandum" chooser (target type + amount), non-null only while it is
    /// up over the Memorandum Register. Bare C opens it; Enter raises the Y/N confirmation naming the chosen type;
    /// Esc closes it with nothing armed. Any change of screen closes it (<see cref="OnCurrentScreenChanged"/>).
    /// </summary>
    [ObservableProperty] private ConvertMemorandumViewModel? _convertMemo;

    /// <summary>True while the convert chooser is up (the window's key arm and the overlay both gate on it).</summary>
    public bool IsConvertMemorandumOpen => ConvertMemo is not null;

    partial void OnConvertMemoChanged(ConvertMemorandumViewModel? value) =>
        OnPropertyChanged(nameof(IsConvertMemorandumOpen));

    /// <summary>Esc on the convert chooser: closes it, arming nothing.</summary>
    public void CloseConvertMemorandum()
    {
        ConvertMemo = null;
    }

    /// <summary>
    /// Wave 14 review (jd) — ANY Y/N confirmation raised while the convert chooser is up closes the chooser.
    /// Measured before this: with the chooser up, Tab moves focus off the amount box onto the register row behind
    /// it, Alt+X then raises "Cancel Memorandum …? (Y/N)" with the chooser still painted, and the chooser's Enter
    /// overwrote that prompt's TEXT with "Convert … (Y/N)" while the cancellation stayed ARMED — so Y cancelled the
    /// memo under a question that said "Convert". The chooser is a snapshot over the register; once another
    /// question is asked about that register it is stale, so it goes. (The chooser's own Enter closes the chooser
    /// BEFORE it raises its prompt, so this never closes the question the chooser itself asked.)
    /// </summary>
    partial void OnIsAcceptPromptOpenChanged(bool value)
    {
        if (value) ConvertMemo = null;
    }

    /// <summary>
    /// Enter on the convert chooser: reads the highlighted target type and the amount box, and — when both are
    /// valid — closes the chooser and raises the Y/N confirmation that NAMES the chosen type and the amount.
    /// Nothing is posted here; only "Y" posts. Returns true when the confirmation was raised.
    /// </summary>
    public bool ConfirmConvertMemorandumChoice()
    {
        if (Company is null || ConvertMemo is not { } chooser) return false;

        if (chooser.Selected is not { } choice)
        {
            chooser.Error = "No active accounting voucher type is available to convert into.";
            return false;
        }

        // T2-189 F3 (wave 15, kc) — an `IsActive` re-check used to sit here, commented as catching a type
        // "deactivated behind" the chooser. It was DEAD: any screen change closes the chooser
        // (OnCurrentScreenChanged), so no keyboard route can deactivate a type while it is up, and the wave-14
        // review's mutation disabling it survived every Memorandum test. Deleted rather than kept as a guard no test
        // can fail. The LIVE guard is the engine: ConvertToRegular refuses an inactive target by name (IV-432,
        // MemorandumConvertTargetTests.An_inactive_target_type_is_refused_by_the_engine_and_the_memo_survives).

        if (!chooser.TryReadAmount(out var amount, out var error))
        {
            chooser.Error = error;
            return false;
        }

        var memo = chooser.Memo;
        CloseConvertMemorandum();

        _pendingConvertMemorandumId = memo.Id;
        _pendingConvertTargetTypeId = choice.Type.Id;
        _pendingConvertAmount = amount;
        // 🔴 THE WORDING IS OURS AND IT MUST TELL THE TRUTH ABOUT THE BOOKS — see the note at the original raise.
        AcceptPromptText = ConvertPromptText(memo, choice.Name, amount);
        IsAcceptPromptOpen = true;
        return true;
    }

    /// <summary>
    /// <b>Opens the "Convert Memorandum" chooser for the memorandum highlighted on the live Memorandum Register</b>
    /// (census 4.17 / <c>T2-9</c>; clause (1) since wave 14 — the target type and amount are the operator's).
    /// Returns <c>true</c> when the chooser was opened; <c>false</c> (a quiet no-op, or a named notice) otherwise.
    /// Enter on the chooser (<see cref="ConfirmConvertMemorandumChoice"/>) raises the Y/N confirmation.
    ///
    /// <para>🔴 <b>THIS IS THE MISSING HALF THE CENSUS RECORDS, AND THE ENGINE WAS NEVER THE GAP.</b>
    /// <see cref="ConvertMemorandum"/> and <c>LedgerService.ConvertToRegular</c> both shipped complete — with the
    /// audit verb <c>VoucherEditVerb.ConvertMemorandum</c> (persisted ordinal 3) already reserved for them — and
    /// had <b>zero production callers and no key route</b>, which is this project's thrice-filed dead-feature
    /// shape. A memorandum could be posted and never regularised by any keystroke a user could press.</para>
    ///
    /// <para>🔴 <b>CONFIRMED, NOT FIRED ON THE KEYSTROKE, BECAUSE THIS VERB PUTS MONEY ON THE BOOKS.</b> A
    /// memorandum is a NON-POSTING note: <c>LedgerBalances.IsProvisionalBaseType</c> excludes it from every
    /// balance. Converting it posts a real voucher through the validating path and then REMOVES the memo — so one
    /// keystroke moves the Trial Balance, the Balance Sheet and the P&amp;L, and there is no un-convert. It is
    /// therefore gated exactly as Alt+X (cancel) and Alt+D (delete) are, on the same single channel, with the
    /// prompt naming the memo and the target type.</para>
    ///
    /// <para><b>The gates, and why they live here rather than in the key handler</b> — the same division
    /// <see cref="RequestCancelHighlightedVoucher"/> draws, so a button route and the accelerator can never
    /// diverge: no company / no report · a confirmation already up (never stack a second) · the highlighted row
    /// resolves to no voucher (a header, the total, the empty-state note, or the <see cref="Guid.Empty"/> a
    /// non-drillable row carries — one lookup answers all of them) · the voucher is not a memorandum · no active
    /// target voucher type is configured.</para>
    ///
    /// <para><b>Fidelity (R7 / RULING 14), stated honestly rather than overclaimed.</b> The CAPABILITY is
    /// vendor-attested: <i>"You can alter and convert a Memo voucher into a regular voucher when you decide to
    /// bring the entry into your books"</i>, and the worked example <i>"enter a Memo voucher when the cash is
    /// advanced, and then turn it into a Payment voucher for the actual amount spent"</i>
    /// (<c>help.tallysolutions.com/docs/te9rel65/Voucher_Entry/Optional_Non-Accounting_Vouchers/Memorandum_Voucher.htm</c>).
    /// 🔴 <b>That page is a Tally.ERP 9 page, and this build does NOT treat it as a TallyPrime route.</b> The
    /// TallyPrime-era page <c>help.tallysolutions.com/voucher-types-tally/</c> confirms Memorandum survives as one
    /// of the predefined voucher types and is special-cased there ("Not applicable to Memorandum voucher and
    /// Reversing Journal voucher types"), but describes no conversion and gives no chord, and
    /// <c>help.tallysolutions.com/tally-prime/keyboard-shortcuts-tally/</c> lists none either.
    /// <b>So the capability is cloned and the ROUTE AND CHORD ARE OURS</b>, shipped as a documented divergence
    /// under R7's last clause rather than dressed up as fidelity — which is why this chord is deliberately NOT in
    /// <see cref="ShellChordTable"/>, whose contract is "where the vendor is silent the chord is absent".</para>
    ///
    /// <para><b>Wave 14 (census 4.17 clause 1).</b> The TallyPrime-era page <c>help.tallysolutions.com/memorandum-voucher/</c>
    /// (last updated 2026-10-22, read by content) DOES describe the conversion: open the Memorandum Register, drill
    /// down to the memo, and <i>"record the actual transaction by changing the voucher type and entering the
    /// required amount"</i>. It still names no key for it. So the type and the amount are now the operator's to
    /// choose (the chooser), and the bare-C route remains ours (IV-428).</para>
    /// </summary>
    public bool RequestConvertHighlightedMemorandum()
    {
        if (Company is null || Reports is null) return false;
        if (IsAcceptPromptOpen) return false;
        // Never stack a second chooser over the first.
        if (IsConvertMemorandumOpen) return false;

        // A previous outcome's notice goes before a new question is asked — the two share the status-bar row, so a
        // stale notice would paint underneath the confirmation. Same reason as the cancellation door.
        Notice = string.Empty;

        if (Reports.SelectedRow is not { DrillVoucherId: var id } selected) return false;

        // Wave 15 (kc) — the register's top level is now one row per MONTH. C on a month row names no memo; say
        // where the memo is rather than doing nothing.
        if (id == Guid.Empty && selected.DrillPeriod is not null)
        {
            RaiseLifecycleNotice("Press Enter on the month to list its memoranda, then press C on the memorandum.");
            return false;
        }

        if (Company.FindVoucher(id) is not { } voucher) return false;

        // Not a memorandum. Unreachable through the register's own rows (it lists memoranda only) but this door is
        // public and the engine's refusal would otherwise surface as a bare exception message.
        if (Company.FindVoucherType(voucher.TypeId) is not { BaseType: VoucherBaseType.Memorandum })
        {
            RaiseLifecycleNotice($"{VoucherLabel(voucher)} is not a memorandum; only memoranda are converted.");
            return false;
        }

        // Census 4.17 clause (1): the target is no longer hard-coded to Journal. The chooser offers every ACTIVE
        // accounting voucher type (ConvertMemorandumViewModel.TargetTypes) — an inactive series is never offered,
        // the same rule every other route applies, so a provisional voucher cannot silently become a real one under
        // a series the operator switched off. A question that cannot be answered truthfully is not asked at all.
        if (ConvertMemorandumViewModel.TargetTypes(Company).Count == 0)
        {
            RaiseLifecycleNotice("No active accounting voucher type is configured to convert into.");
            return false;
        }

        ConvertMemo = new ConvertMemorandumViewModel(Company, voucher, VoucherLabel(voucher));
        return true;
    }

    // 🔴 THE CONFIRMATION WORDING (raised by ConfirmConvertMemorandumChoice) IS OURS AND MUST TELL THE TRUTH ABOUT
    // THE BOOKS — the lesson `The_prompt_tells_the_truth_about_the_books` pinned one verb earlier, where a
    // cancellation prompt claimed "the books are unaffected" and meant the exact opposite. A memorandum counts for
    // NOTHING today; after this it counts for everything, and the memo itself is gone.

    /// <summary>
    /// "Y" on the conversion confirmation: regularises the armed memorandum through
    /// <see cref="ConvertMemorandum"/> and rebuilds the live register so the converted memo leaves it immediately.
    ///
    /// <para>It goes through <see cref="ConvertMemorandum"/> rather than calling
    /// <c>LedgerService.ConvertToRegular</c> again, so the engine call, the <c>_storage.Save</c> and the
    /// success/failure messages have exactly ONE implementation — the method census 4.17 says had no callers now
    /// has its caller, instead of a second copy of it beside it.</para>
    ///
    /// <para>The rebuild is not cosmetic: <c>MemorandumRegister.Build</c> lists memoranda only, so a successful
    /// conversion must drop the row. Without the refresh the register would keep showing a memo that no longer
    /// exists, and the next keystroke on that row would resolve to a deleted voucher.</para>
    /// </summary>
    private void ConvertPendingMemorandum(Guid memorandumVoucherId, Guid targetTypeId, Apex.Ledger.Money? amount)
    {
        // Census 4.17 clause (1) — the CHOSEN type, by identity. An armed id with no chosen type cannot arise (the
        // only writer arms all three together) but if it did, refusing is the truthful outcome, not a Journal.
        Voucher? converted = null;
        if (Company?.FindVoucherType(targetTypeId) is { } target)
            converted = ConvertMemorandum(memorandumVoucherId, target, amount);
        else
            Message = "Cannot convert: the chosen voucher type no longer exists.";

        // Census 4.17 clause (2), wave 15 track kc — when the question was asked FROM THE MEMO'S ALTERATION SCREEN
        // (the vendor route), a successful conversion pops that screen first: it is altering a voucher that no
        // longer exists, and a Ctrl+A left on it would refuse with "no longer in this company's books". The pop
        // is a screen change, which clears the notice bar (OnCurrentScreenChanged), so it runs BEFORE the outcome
        // is raised below, never after it.
        if (converted is not null
            && CurrentScreen == Screen.VoucherEntry
            && VoucherEntry is { IsAltering: true } altering
            && altering.AlteringVoucherId == memorandumVoucherId)
        {
            BackFromPage();
        }

        // ConvertMemorandum has already put the outcome — the named refusal, or the "Memorandum converted to …"
        // confirmation — on `Message`. It is re-raised as a lifecycle NOTICE because the report page's
        // DataTemplate is typed `x:DataType="vm:ReportsViewModel"` and has no `Message` property at all, so an
        // operator standing on the register would otherwise be told nothing either way. That is the S3 review's
        // finding, inherited rather than rediscovered. `Message` is declared nullable on this view model, hence
        // the coalesce — a refusal that somehow left it unset must still not blank the bar silently.
        RaiseLifecycleNotice(Message ?? string.Empty);

        // Rebuilt ONLY on success. MemorandumRegister.Build lists memoranda only, so a converted memo must leave
        // the register; a refused conversion changed nothing, and re-running the report would merely throw away
        // the operator's highlight for no reason.
        //
        // Wave 15 (kc): the register is now TWO levels (month → list), each its own cascade column, so every
        // surviving Memorandum Register pane is rebuilt — the month row's count and total move too.
        if (converted is not null)
        {
            Reports?.Show(Reports.Kind);
            foreach (var column in Columns)
                if (column.Page is ReportsViewModel { Kind: ReportKind.MemorandumRegister } register
                    && !ReferenceEquals(register, Reports))
                    register.Show(register.Kind);
        }
    }

    // ===================== census 4.17 clause (2), wave 15 track kc: THE VENDOR ROUTE — change the memo's type

    /// <summary>
    /// Enter on a memorandum of the Memorandum Register's voucher-wise level: opens the memo on the accounting
    /// alteration screen (the same door Ctrl+Enter uses, <see cref="ShowVoucherAlteration"/>), where a voucher-type
    /// key converts it. Vendor, by content (<c>help.tallysolutions.com/memorandum-voucher/</c>, last updated
    /// October 22, 2026): <i>"You can drill down to individual vouchers and record the actual transaction by
    /// changing the voucher type and entering the required amount."</i> That the drill lands on the alteration
    /// screen rather than the read-only detail is ours (IV-449).
    /// </summary>
    public VoucherAlterationRequest OpenMemorandumForAlteration(Guid voucherId)
    {
        if (Company is null) return VoucherAlterationRequest.NoVoucherHere;
        if (IsAcceptPromptOpen)
        {
            RaiseLifecycleNotice("Answer the question on screen first (Y or N) — Enter does nothing while it is up.");
            return VoucherAlterationRequest.Refused;
        }

        if (Company.FindVoucher(voucherId) is not { } voucher) return VoucherAlterationRequest.NoVoucherHere;
        return ShowVoucherAlteration(voucher);
    }

    /// <summary>True while the live screen is the alteration of a posted MEMORANDUM — the one screen on which a
    /// voucher-type key converts rather than opens a fresh voucher (census 4.17 clause (2)).</summary>
    public bool IsAlteringMemorandum =>
        CurrentScreen == Screen.VoucherEntry
        && VoucherEntry is { IsAltering: true } entry
        && entry.Type.BaseType == VoucherBaseType.Memorandum;

    /// <summary>
    /// A voucher-type key (F4 Contra, F5 Payment, F6 Receipt, F7 Journal, F8 Sales, F9 Purchase, Alt+F5 Debit
    /// Note, Alt+F6 Credit Note) pressed on a memorandum's alteration screen: CHANGES THE VOUCHER TYPE the memo
    /// will be recorded as. Nothing is posted here — the header shows the new type and Ctrl+A raises the Y/N
    /// question (<see cref="RequestConvertMemorandumFromAlteration"/>). The key resolves the company's own active
    /// series for that kind by rule (<see cref="VoucherTypeResolver.ResolveForEntry"/>), exactly as the same key
    /// does on a fresh entry. Returns true when the key was consumed (converted or refused by name).
    /// <para>The keys are OURS (IV-450): the vendor page says "changing the voucher type" and names no key; these
    /// are this build's own voucher-type keys, reused rather than invented.</para>
    /// </summary>
    public bool ChooseMemorandumConvertTarget(VoucherBaseType baseType)
    {
        if (Company is null || !IsAlteringMemorandum) return false;
        var entry = VoucherEntry!;

        var target = VoucherTypeResolver.ResolveForEntry(Company, baseType);
        if (target is null)
        {
            RaiseLifecycleNotice(VoucherTypeResolver.NoActiveTypeMessage(Company, baseType));
            return true;
        }

        if (entry.SetMemorandumConvertTarget(target) is { } refusal)
        {
            RaiseLifecycleNotice(refusal);
            return true;
        }

        ScreenTitle = $"Accounting Voucher Alteration — Memorandum → {target.Name}";
        return true;
    }

    /// <summary>
    /// Ctrl+A on a memorandum's alteration screen after a type key: reads what the screen asks for (the memo's
    /// own figures, or a re-entered amount on a plain two-line memo — <see cref="VoucherEntryViewModel.TryReadMemorandumConversion"/>)
    /// and raises the SAME Y/N question the chooser raises, on the same armed slot. "Y" then runs
    /// <see cref="ConvertPendingMemorandum"/> → <see cref="ConvertMemorandum"/> → <c>LedgerService.ConvertToRegular</c>,
    /// so the edit log records <see cref="VoucherEditVerb.ConvertMemorandum"/> exactly as on the chooser route.
    /// </summary>
    public bool RequestConvertMemorandumFromAlteration(VoucherEntryViewModel entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (Company is null) return false;

        if (!entry.TryReadMemorandumConversion(out var target, out var amount, out var refusal))
        {
            entry.Message = refusal;
            RaiseLifecycleNotice(refusal ?? string.Empty);
            return false;
        }

        var memo = Company.FindVoucher(entry.AlteringVoucherId)!;   // TryRead refuses a vanished memo by name
        _pendingConvertMemorandumId = memo.Id;
        _pendingConvertTargetTypeId = target!.Id;
        _pendingConvertAmount = amount;
        AcceptPromptText = ConvertPromptText(memo, target.Name, amount ?? memo.TotalDebit);
        IsAcceptPromptOpen = true;
        return true;
    }

    /// <summary>The conversion question, worded once for both routes (IV-434: the wording is ours).</summary>
    private string ConvertPromptText(Voucher memo, string targetName, Apex.Ledger.Money amount) =>
        $"Convert {VoucherLabel(memo)} to {targetName} for "
        + $"{amount.Amount.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("en-IN"))}? "
        + "The memorandum counts for nothing today — the converted voucher will move every "
        + "balance it touches, and the memorandum is removed. This cannot be undone. (Y/N)";

    /// <summary>
    /// Alt+C: create the master appropriate to the active screen. On the stock-only Manufacturing Journal and
    /// BOM screens it inline-creates a COMPONENT stock item (RQ-53) — opening the accounting Ledger master there
    /// is nonsensical. Everywhere else (with a company open) it opens the Ledger-creation master.
    /// <para>WI-1: <paramref name="fieldId"/>/<paramref name="caller"/> carry the FOCUSED voucher field (the view
    /// resolves them from the key source; see <c>Views.CreateField</c>). When they name a master-backed field the
    /// shortcut becomes context-aware "create on the fly": the matching creation screen opens NON-DESTRUCTIVELY
    /// beside the live voucher and the new master is selected back into that very field. Both are null off a
    /// voucher (or on an untagged enum/voucher-reference field), where the historic behaviour above applies.</para>
    /// </summary>
    public void CreateLedgerShortcut(string? fieldId = null, object? caller = null)
    {
        if (Company is null) return;

        // WI-1 — the context-aware arm. Only a TAGGED field dispatches — from a voucher-entry screen, OR from a
        // create column already open over one. That second case is DEPTH 2 and it is the corpus's own example:
        // Alt+C on the Stock Item master's "Under" / "Base unit" picker. Without it the Stock Item creation
        // screen is a DEAD END on a company with no stock group or unit (CanCreate is false and the only offered
        // escape — create the missing master — is unreachable).
        var kind = MasterCreateFields.KindFor(fieldId);
        if (kind != MasterCreateKind.None && (IsCreateOnTheFlyCaller() || IsCreateOnTheFlyOpen))
        {
            CreateMasterOnTheFly(kind, fieldId!, caller);
            return;
        }

        // WI-1 / DEFECT 1 — THE SECOND DATA-LOSS GATE. A create column is open OVER a live entry screen, so
        // CurrentScreen is the MASTER screen and IsCreateOnTheFlyCaller() below is false. Every route past this
        // line replaces the page (OpenPageColumn → TrimColumnsAfter + ClearSubScreens), which would null the
        // entry view model still living underneath and destroy the in-progress voucher — the very loss WI-1
        // exists to remove, reintroduced one screen deeper. Alt+C on an UNTAGGED field of a create column is
        // therefore INERT. (Before this guard a nested Alt+C over a non-Ledger create column fell through to
        // ShowLedgerMaster; over a Ledger create column it was safe only by the != Screen.LedgerMaster accident.)
        if (IsCreateOnTheFlyOpen) return;

        // RQ-53 — the stock-only Manufacturing Journal / BOM screens inline-create a COMPONENT stock item;
        // opening the accounting Ledger master there is nonsensical. On the Manufacturing Journal (a live ENTRY
        // screen) this now goes through the non-destructive open too, so the shipped shortcut can no longer
        // discard a half-built manufacturing entry either. The BOM master is not an entry screen, so it keeps
        // the ordinary page-replacing route.
        if (CurrentScreen == Screen.ManufacturingJournalEntry)
        {
            CreateMasterOnTheFly(MasterCreateKind.StockItem, MasterCreateFields.StockItem, caller: null);
            return;
        }
        if (CurrentScreen == Screen.BomMaster)
        {
            ShowStockItemMaster();
            return;
        }

        // WI-1 — INERT on an entry screen whose focused field has no creatable master behind it (a Dr/Cr side,
        // a bill Ref-Type, a reference to an existing voucher). Falling through to the Ledger master here would
        // be BOTH a wrong-screen open AND — because that route replaces the page — the very data loss this work
        // item exists to remove.
        if (IsCreateOnTheFlyCaller()) return;

        if (CurrentScreen != Screen.LedgerMaster)
            ShowLedgerMaster();
    }

    /// <summary>
    /// WI-1 — the master kind the Alt+C BUTTON creates on the active screen. The button carries no focused
    /// field, so it cannot use the key's field dispatch; it uses the screen's own default instead. On the
    /// stock-only Manufacturing-Journal / BOM screens that is a Stock Item, everywhere else a Ledger.
    /// </summary>
    private MasterCreateKind CreateMasterButtonKind() => CurrentScreen
        is Screen.ManufacturingJournalEntry or Screen.BomMaster
        ? MasterCreateKind.StockItem
        : MasterCreateKind.Ledger;

    /// <summary>
    /// WI-1 — the Alt+C button label for the active screen. On the stock-only Manufacturing-Journal / BOM
    /// screens the shortcut creates a Stock Item, so the button must say so rather than promise a Ledger.
    /// </summary>
    private string CreateMasterButtonLabel()
        => "Create " + MasterCreateFields.NounFor(CreateMasterButtonKind());

    /// <summary>
    /// WI-1 / DEFECT 3 — what the Alt+C BUTTON-BAR item runs. Binding it straight to
    /// <see cref="CreateLedgerShortcut()"/> made it a DEAD control on every voucher-entry screen: with no field
    /// context it hit the inert guard and did nothing while still rendering enabled and captioned "Create
    /// Ledger" (before WI-1 the button bound <c>ShowLedgerMaster</c> and worked, so that was a regression of
    /// shipped behaviour). The button now takes the SAME non-destructive dispatch the key takes — the screen's
    /// default master opens beside the live voucher instead of replacing it — and simply has no field to return
    /// the new master into. Off an entry screen it keeps the historic page-replacing route.
    /// </summary>
    private void CreateMasterFromButton()
    {
        if (Company is null) return;

        if (IsCreateOnTheFlyCaller())
        {
            var kind = CreateMasterButtonKind();
            CreateMasterOnTheFly(kind, MasterCreateFields.FieldIdFor(kind), caller: null);
            return;
        }

        CreateLedgerShortcut();
    }

    // =============================================================== WI-1: Alt+C create-on-the-fly

    /// <summary>
    /// WI-1 — the in-flight "create on the fly" round-trip: which master screen was opened, from which field of
    /// which caller view model, the exact column it was appended as, and the master ids that existed BEFORE it
    /// opened (so the newly-created one can be identified by set difference — no reliance on "the last row",
    /// which a name-sorted master list does not guarantee).
    /// </summary>
    private sealed record CreateOnTheFlyRequest(
        MasterCreateKind Kind,
        string FieldId,
        object? Caller,
        GatewayColumn Column,
        System.Collections.Generic.HashSet<Guid> ExistingIds);

    /// <summary>
    /// WI-1 — the in-flight requests, innermost LAST (a stack). It is a stack rather than a single slot because
    /// the corpus's own case nests: Alt+C on a voucher's item field opens Stock Item Creation, and Alt+C on THAT
    /// screen's "Under" / "Base unit" picker must open Stock Group / Unit Creation over it, then unwind — each
    /// pop returning to the screen beneath with the new master selected. There is deliberately no depth cap.
    /// </summary>
    private readonly System.Collections.Generic.List<CreateOnTheFlyRequest> _createOnTheFly = new();

    /// <summary>True while an Alt+C create screen is open OVER a live entry screen (WI-1).</summary>
    public bool IsCreateOnTheFlyOpen => _createOnTheFly.Count > 0;

    /// <summary>How many create-on-the-fly columns are stacked (0 when none is open). 2 = the nested case.</summary>
    public int CreateOnTheFlyDepth => _createOnTheFly.Count;

    /// <summary>The screens a create-on-the-fly may be launched FROM — the voucher-entry family.</summary>
    private bool IsCreateOnTheFlyCaller() => CurrentScreen
        is Screen.VoucherEntry or Screen.InventoryVoucherEntry or Screen.ManufacturingJournalEntry
        or Screen.JobWorkOrderEntry or Screen.MaterialMovementEntry or Screen.PosBilling;

    /// <summary>
    /// WI-1 — opens <paramref name="kind"/>'s creation screen NON-DESTRUCTIVELY over the live voucher and arms
    /// the return-to-caller. Returns false when the kind has no master screen, or when the shell is not on a
    /// screen a create may be launched from — an entry screen, or a create column already open over one (the
    /// nested Stock Item → Stock Group / Unit case). Anywhere else the ordinary page-replacing route applies.
    /// </summary>
    public bool CreateMasterOnTheFly(MasterCreateKind kind, string fieldId, object? caller)
    {
        if (Company is null || kind == MasterCreateKind.None) return false;
        if (!IsCreateOnTheFlyCaller() && !IsCreateOnTheFlyOpen) return false;

        var existing = SnapshotMasterIds(kind);

        // Build the master with its onChanged wired to the round-trip completion — this is the ONLY difference
        // from the ordinary Show*Master route, which passes an empty callback.
        Action onCreated = CompleteCreateOnTheFly;
        GatewayColumn column;
        Screen screen;
        string title;
        Action setPage;

        switch (kind)
        {
            case MasterCreateKind.Ledger:
            {
                var m = new LedgerMasterViewModel(Company, _storage, onCreated);
                (column, screen, title, setPage) =
                    (new GatewayColumn("Ledger Creation", m), Screen.LedgerMaster, "Ledger Creation",
                     () => LedgerMaster = m);
                break;
            }
            case MasterCreateKind.AccountGroup:
            {
                // WI-7 (S2) shipped this master; Alt+C REUSES it rather than introducing a second Group screen.
                var m = new AccountGroupMasterViewModel(Company, _storage, onCreated);
                (column, screen, title, setPage) =
                    (new GatewayColumn("Group Creation", m), Screen.AccountGroupMaster, "Group Creation",
                     () => AccountGroupMaster = m);
                break;
            }
            case MasterCreateKind.CostCategory:
            {
                var m = new CostCategoryMasterViewModel(Company, _storage, onCreated);
                (column, screen, title, setPage) =
                    (new GatewayColumn("Cost Category Creation", m), Screen.CostCategoryMaster,
                     "Cost Category Creation", () => CostCategoryMaster = m);
                break;
            }
            case MasterCreateKind.CostCentre:
            {
                var m = new CostCentreMasterViewModel(Company, _storage, onCreated);
                (column, screen, title, setPage) =
                    (new GatewayColumn("Cost Centre Creation", m), Screen.CostCentreMaster,
                     "Cost Centre Creation", () => CostCentreMaster = m);
                break;
            }
            case MasterCreateKind.StockItem:
            {
                var m = new StockItemMasterViewModel(Company, _storage, onCreated);
                (column, screen, title, setPage) =
                    (new GatewayColumn("Stock Item Creation", m), Screen.StockItemMaster,
                     "Stock Item Creation", () => StockItemMaster = m);
                break;
            }
            case MasterCreateKind.StockGroup:
            {
                var m = new StockGroupMasterViewModel(Company, _storage, onCreated);
                (column, screen, title, setPage) =
                    (new GatewayColumn("Stock Group Creation", m), Screen.StockGroupMaster,
                     "Stock Group Creation", () => StockGroupMaster = m);
                break;
            }
            case MasterCreateKind.StockCategory:
            {
                var m = new StockCategoryMasterViewModel(Company, _storage, onCreated);
                (column, screen, title, setPage) =
                    (new GatewayColumn("Stock Category Creation", m), Screen.StockCategoryMaster,
                     "Stock Category Creation", () => StockCategoryMaster = m);
                break;
            }
            case MasterCreateKind.Unit:
            {
                var m = new UnitMasterViewModel(Company, _storage, onCreated);
                (column, screen, title, setPage) =
                    (new GatewayColumn("Unit Creation", m), Screen.UnitMaster,
                     "Unit Creation", () => UnitMaster = m);
                break;
            }
            case MasterCreateKind.Godown:
            {
                var m = new GodownMasterViewModel(Company, _storage, onCreated);
                (column, screen, title, setPage) =
                    (new GatewayColumn("Godown Creation", m), Screen.GodownMaster,
                     "Godown Creation", () => GodownMaster = m);
                break;
            }
            default:
                return false;
        }

        _createOnTheFly.Add(new CreateOnTheFlyRequest(kind, fieldId, caller, column, existing));
        OpenCreateMasterColumn(column, screen, title, setPage);
        return true;
    }

    /// <summary>
    /// WI-1 — THE DATA-LOSS FIX. Appends a create-master page column to the right of the LIVE entry screen
    /// WITHOUT <see cref="TrimColumnsAfter"/>/<see cref="ClearSubScreens"/> — the same non-destructive append the
    /// WI-12 Day-Book Alt+A picker uses (<see cref="OpenAddVoucherFromReport"/>) and the F12 config column uses
    /// over its live report.
    /// <para>Going through <see cref="OpenPageColumn"/> instead would trim back to the last MENU column and null
    /// <see cref="VoucherEntry"/>, SILENTLY DESTROYING the half-typed voucher: the operator who pressed Alt+C to
    /// add one missing ledger would lose every line already keyed. The entry view model instance therefore
    /// survives beneath this column, and popping the column (Esc / the Cancel button / a completed create) re-binds that SAME
    /// instance through <see cref="RehydratePageFromRightmostColumn"/> with its state intact.</para>
    /// </summary>
    private void OpenCreateMasterColumn(GatewayColumn pageColumn, Screen screen, string title, Action setPage)
    {
        setPage();
        Columns.Add(pageColumn);
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = screen;
        ScreenTitle = title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>The ids of every master of <paramref name="kind"/> currently on the company.</summary>
    private System.Collections.Generic.HashSet<Guid> SnapshotMasterIds(MasterCreateKind kind)
        => new(EnumerateMasterIds(kind));

    private System.Collections.Generic.IEnumerable<Guid> EnumerateMasterIds(MasterCreateKind kind)
    {
        if (Company is null) return Array.Empty<Guid>();
        return kind switch
        {
            MasterCreateKind.Ledger => Company.Ledgers.Select(x => x.Id),
            MasterCreateKind.AccountGroup => Company.Groups.Select(x => x.Id),
            MasterCreateKind.CostCategory => Company.CostCategories.Select(x => x.Id),
            MasterCreateKind.CostCentre => Company.CostCentres.Select(x => x.Id),
            MasterCreateKind.StockItem => Company.StockItems.Select(x => x.Id),
            MasterCreateKind.StockGroup => Company.StockGroups.Select(x => x.Id),
            MasterCreateKind.StockCategory => Company.StockCategories.Select(x => x.Id),
            MasterCreateKind.Unit => Company.Units.Select(x => x.Id),
            MasterCreateKind.Godown => Company.Godowns.Select(x => x.Id),
            _ => Array.Empty<Guid>(),
        };
    }

    /// <summary>
    /// WI-1 — the master was created: pop the create column (returning to the SAME live voucher) and SELECT the
    /// new master in the very field Alt+C was pressed in. Identifying the new master by set difference against
    /// the pre-open snapshot is deliberate — master lists are name-sorted, so "the last one" would frequently be
    /// the wrong record.
    /// </summary>
    private void CompleteCreateOnTheFly()
    {
        if (_createOnTheFly.Count == 0) return;

        // The INNERMOST request is the one whose screen just created something (the create columns unwind in
        // stack order), so pop from the top.
        var req = _createOnTheFly[^1];
        var created = EnumerateMasterIds(req.Kind).FirstOrDefault(id => !req.ExistingIds.Contains(id));
        _createOnTheFly.RemoveAt(_createOnTheFly.Count - 1);

        // Pop the create column — the entry view model beneath is re-bound by BackFromPage's rehydrate.
        if (Columns.Count > 0 && ReferenceEquals(Columns[^1], req.Column))
            BackFromPage();

        if (created != Guid.Empty)
            ApplyCreatedMaster(req.Kind, req.FieldId, req.Caller, created);
    }

    /// <summary>
    /// WI-1 — drops every armed create-on-the-fly whose column is no longer in the cascade, i.e. one popped
    /// WITHOUT a create (Esc / the Cancel button) or TRIMMED AWAY by a page-replacing navigation. Without this the request
    /// would stay armed and a later, unrelated master create on the same screen would jump back into a stale
    /// field.
    /// <para><b>DEFECT 2 — the session soft-lock.</b> This used to be called from <see cref="BackFromPage"/>
    /// ALONE, so any <see cref="OpenPageColumn"/> navigation trimmed the create column while leaving the request
    /// armed — and <see cref="IsCreateOnTheFlyOpen"/> then made the new Alt+C guard (and, before it, the
    /// "already open" check) reject EVERY subsequent Alt+C for the rest of the session, silently, because
    /// <see cref="CreateLedgerShortcut"/> discards the false. It is now driven from
    /// <see cref="TrimColumnsAfter"/> — the one place every page-replacing route funnels through — so the
    /// request cannot outlive its column by any path.</para>
    /// </summary>
    private void AbandonCreateOnTheFlyIfColumnGone()
    {
        for (var i = _createOnTheFly.Count - 1; i >= 0; i--)
            if (!Columns.Contains(_createOnTheFly[i].Column))
                _createOnTheFly.RemoveAt(i);
    }

    /// <summary>
    /// WI-1 — writes the newly-created master back into the field Alt+C was pressed in. The caller is the tagged
    /// control's own DataContext (the specific line/row view model), so the value lands in THAT row.
    /// </summary>
    private void ApplyCreatedMaster(MasterCreateKind kind, string fieldId, object? caller, Guid createdId)
    {
        if (Company is null) return;

        // The party/stock-leg pickers are wrapper lists owned by the entry view model; refresh them first so the
        // new ledger is an option before it is selected (otherwise the selection would silently not stick).
        (VoucherEntry as VoucherEntryViewModel)?.RefreshMasterPickers();

        switch (caller)
        {
            case VoucherLineViewModel line when fieldId == MasterCreateFields.Ledger:
                line.SelectedLedger = Company.Ledgers.FirstOrDefault(l => l.Id == createdId);
                return;

            case AdditionalCostRowViewModel row when fieldId == MasterCreateFields.Ledger:
                row.SelectedLedger = Company.Ledgers.FirstOrDefault(l => l.Id == createdId);
                return;

            // Accounting-invoice Particulars row. Resolved out of the ROW'S OWN option list (rebuilt a few lines above
            // by RefreshMasterPickers), not out of Company.Ledgers: that list is filtered to income/expense-nature
            // non-tax ledgers, so a ledger created under some other group is genuinely not selectable here and the
            // field must keep what it had rather than hold a value its ComboBox cannot display. Without this case the
            // create round-trip returned to a blank field on every Alt+C in that column.
            case AccountingInvoiceLineViewModel row when fieldId == MasterCreateFields.Ledger:
                row.SelectedLedger = row.Ledgers.FirstOrDefault(l => l.Id == createdId) ?? row.SelectedLedger;
                return;

            case CostAllocationRowViewModel row when fieldId == MasterCreateFields.CostCategory:
                row.SelectedCategory = Company.CostCategories.FirstOrDefault(c => c.Id == createdId);
                return;

            case CostAllocationRowViewModel row when fieldId == MasterCreateFields.CostCentre:
                row.SelectedCentre = Company.CostCentres.FirstOrDefault(c => c.Id == createdId);
                return;

            case InventoryVoucherLineViewModel line when fieldId == MasterCreateFields.StockItem:
                line.SelectedItem = Company.StockItems.FirstOrDefault(i => i.Id == createdId);
                return;

            case InventoryVoucherLineViewModel line when fieldId == MasterCreateFields.Godown:
                line.SelectedGodown = Company.Godowns.FirstOrDefault(g => g.Id == createdId);
                return;

            case JobWorkComponentLineViewModel line when fieldId == MasterCreateFields.StockItem:
                line.SelectedItem = Company.StockItems.FirstOrDefault(i => i.Id == createdId);
                return;

            case JobWorkComponentLineViewModel line when fieldId == MasterCreateFields.Godown:
                line.SelectedGodown = Company.Godowns.FirstOrDefault(g => g.Id == createdId);
                return;

            case VoucherEntryViewModel entry when fieldId == MasterCreateFields.Party:
                entry.SelectedParty = ResolvePartyOption(entry.Parties, createdId) ?? entry.SelectedParty;
                return;

            case VoucherEntryViewModel entry when fieldId == MasterCreateFields.StockLedger:
                entry.SelectedStockLedger = entry.StockLedgers.FirstOrDefault(l => l.Id == createdId)
                                            ?? entry.SelectedStockLedger;
                return;

            case InventoryVoucherEntryViewModel entry when fieldId == MasterCreateFields.Party:
                entry.SelectedParty = ResolvePartyOption(entry.Parties, createdId) ?? entry.SelectedParty;
                return;

            case JobWorkOrderEntryViewModel entry when fieldId == MasterCreateFields.Party:
                entry.SelectedParty = ResolvePartyOption(entry.Parties, createdId) ?? entry.SelectedParty;
                return;

            case MaterialMovementEntryViewModel entry when fieldId == MasterCreateFields.Party:
                entry.SelectedParty = ResolvePartyOption(entry.Parties, createdId) ?? entry.SelectedParty;
                return;

            case PosBillingViewModel entry when fieldId == MasterCreateFields.Party:
                entry.SelectedParty = ResolvePartyOption(entry.Parties, createdId) ?? entry.SelectedParty;
                return;

            // ---- DEPTH 2: the CREATE SCREEN's own pickers (the corpus's Stock Item → Unit / Stock Group /
            // Stock Category case, plus Ledger → Group). Refresh the master's picker list FIRST — the list was
            // built before the new record existed, so selecting into a stale list silently would not stick.
            case StockItemMasterViewModel m when fieldId == MasterCreateFields.StockGroup:
                m.RefreshPickers();
                m.SelectedGroup = m.Groups.FirstOrDefault(g => g.Id == createdId) ?? m.SelectedGroup;
                return;

            case StockItemMasterViewModel m when fieldId == MasterCreateFields.Unit:
                m.RefreshPickers();
                m.SelectedUnit = m.Units.FirstOrDefault(u => u.Id == createdId) ?? m.SelectedUnit;
                return;

            case StockItemMasterViewModel m when fieldId == MasterCreateFields.StockCategory:
                m.RefreshPickers();
                m.SelectedCategory = m.CategoryOptions.FirstOrDefault(o => o.Category?.Id == createdId)
                                     ?? m.SelectedCategory;
                return;

            case LedgerMasterViewModel m when fieldId == MasterCreateFields.AccountGroup:
                m.RefreshGroups();
                m.SelectedGroup = m.Groups.FirstOrDefault(g => g.Id == createdId) ?? m.SelectedGroup;
                return;
        }
    }

    /// <summary>
    /// WI-1 — the <see cref="PartyOption"/> for a just-created ledger, APPENDING one when the entry screen's
    /// party list was built before the ledger existed. Without the append the round-trip would silently fail on
    /// every entry screen whose party picker is a snapshot wrapper list: the ledger would be created, the
    /// operator returned to the voucher, and the field left blank as though nothing had happened.
    /// </summary>
    private PartyOption? ResolvePartyOption(
        System.Collections.ObjectModel.ObservableCollection<PartyOption> parties, Guid createdId)
    {
        if (parties.FirstOrDefault(p => p.Ledger?.Id == createdId) is { } existing) return existing;
        if (Company?.Ledgers.FirstOrDefault(l => l.Id == createdId) is not { } ledger) return null;

        var option = new PartyOption { Ledger = ledger, Display = ledger.Name };
        parties.Add(option);
        return option;
    }

    /// <summary>Adds a fresh blank particulars line to the current voucher (view "Add line" button).</summary>
    public void AddVoucherLine()
    {
        if (CurrentScreen == Screen.VoucherEntry)
            VoucherEntry?.AddLine();
    }

    /// <summary>Adds a fresh blank item line to the current item-invoice's inventory grid ("+ Add item").</summary>
    public void AddItemInvoiceLine()
    {
        if (CurrentScreen == Screen.VoucherEntry)
            VoucherEntry?.AddInventoryLine();
    }

    /// <summary>Adds a fresh blank Particulars line to the current accounting-invoice's grid ("+ Add line").</summary>
    public void AddAccountingInvoiceLine()
    {
        if (CurrentScreen == Screen.VoucherEntry)
            VoucherEntry?.AddAccountingInvoiceLine();
    }

    /// <summary>Adds a fresh blank line to the current inventory voucher's primary grid ("+ Add line").</summary>
    public void AddInventoryLine()
    {
        if (CurrentScreen == Screen.InventoryVoucherEntry)
            InventoryVoucherEntry?.AddLine();
    }

    /// <summary>Adds a fresh blank line to the current Stock Journal's destination grid ("+ Add destination line").</summary>
    public void AddInventoryDestinationLine()
    {
        if (CurrentScreen == Screen.InventoryVoucherEntry)
            InventoryVoucherEntry?.AddDestinationLine();
    }

    /// <summary>Adds a bill-wise allocation row to a voucher line (the sub-panel "+ Add bill" button).</summary>
    public void AddBillAllocation(VoucherLineViewModel line)
    {
        if (CurrentScreen == Screen.VoucherEntry)
            VoucherEntry?.AddBillAllocation(line);
    }

    /// <summary>Adds a cost-allocation row to a voucher line (the sub-panel "+ Add centre" button).</summary>
    public void AddCostAllocation(VoucherLineViewModel line)
    {
        if (CurrentScreen == Screen.VoucherEntry)
            VoucherEntry?.AddCostAllocation(line);
    }

    /// <summary>True while an Outstandings (Receivables/Payables) page column is the active screen.</summary>
    public bool IsOutstandingsScreen => CurrentScreen == Screen.Outstandings && Outstandings is not null;

    /// <summary>True while the Chart of Accounts page is the active screen — WI-3 gives it arrow-key highlighting
    /// and Enter-to-alter.</summary>
    public bool IsChartOfAccountsScreen =>
        CurrentScreen == Screen.ChartOfAccounts && ChartOfAccounts is not null;

    /// <summary>True iff the Stock Item master is the live screen — the arrows then move its existing-items
    /// highlight and Ctrl+Enter opens the highlighted item for alteration (WI-3).</summary>
    public bool IsStockItemMasterScreen =>
        CurrentScreen == Screen.StockItemMaster && StockItemMaster is not null;

    /// <summary>True iff the Stock Group master is the live screen — the arrows then move its existing-groups
    /// highlight and Ctrl+Enter opens the highlighted group for alteration (census 3.13). The Stock Group master
    /// had NO alteration route at all before that row; a GST rung that could be set once and never corrected is
    /// what made adding one part of the row rather than a nicety.</summary>
    public bool IsStockGroupMasterScreen =>
        CurrentScreen == Screen.StockGroupMaster && StockGroupMaster is not null;

    // ======================================================= census 7.16: Alter + Delete on the payroll masters

    /// <summary>
    /// The open payroll master screen, seen through the one interface the arrows, Ctrl+Enter and Alt+D all use —
    /// or <c>null</c> when the live screen is not a payroll master.
    ///
    /// <para><b>ONE resolver, deliberately.</b> Census row 7.16 records the defect as a capability missing across
    /// <i>all eight</i> payroll master kinds "rather than eight coincidences", and eight parallel shell arms is
    /// exactly how one kind silently ends up gated differently from the other seven. A screen either appears here
    /// and gets all three verbs, or it appears on none of them.</para>
    /// </summary>
    public IPayrollMasterList? PayrollMasterScreen => CurrentScreen switch
    {
        Screen.EmployeeCategoryMaster => EmployeeCategoryMaster,
        Screen.EmployeeGroupMaster => EmployeeGroupMaster,
        Screen.PayrollUnitMaster => PayrollUnitMaster,
        Screen.AttendanceTypeMaster => AttendanceTypeMaster,

        // W7-D2 (census T0-13): the EMPLOYEE master joins the family. It now implements IPayrollMasterList and
        // carries a ForAlter factory, so it can be driven end-to-end — which is the bar for appearing here.
        // Altering an employee is the ONLY keystroke in the product that can set Employee.DateOfLeaving, and
        // three engines read that field (PF Form 10 selects its rows by it; ESI Form 5 column 7(A) reads
        // "still working" from it). Without this arm those two statutory returns are permanently, silently empty.
        Screen.EmployeeMaster => EmployeeMaster,

        // W28 V3 (census 7.6 / 7.16; defect T2-38): the PAY HEAD master joins the family. The blocker was one
        // level further back than this switch — PayHeadService had CreatePayHead, RenamePayHead, SetComputation
        // and DeletePayHead and NO Alter at all, so a mistyped RATE or a wrong Under-group could never be
        // corrected: renaming does not fix a rate, and delete-and-recreate is refused the moment a salary
        // structure references the head or another head computes on it. The rate therefore stayed wrong on every
        // payslip thereafter. PayHeadService.AlterPayHead now exists, the view model implements
        // IPayrollMasterList and carries ForAlter, so the kind can be driven end-to-end — which is the bar for
        // appearing here.
        Screen.PayHeadMaster => PayHeadMaster,

        // 🔴 SIX OF EIGHT, AND THAT IS THE HONEST STATE OF ROW 7.16 ON THIS BRANCH.
        // Listing a screen here once it merely compiles would be worse than leaving it out, because appearing
        // in this switch is what grants a screen the arrows, Ctrl+Enter AND Alt+D in a single step. A kind is
        // added here only when it can be driven end-to-end. The remainder, precisely:
        //   • Salary structure master and tax declaration master — never considered by the slice. The salary
        //     structure is NOT merely unwired: PayrollService has no alter or delete for it either, and what
        //     "alter" means for a structure already used to pay a period is an open scoping question (census
        //     7.7), not a wiring job. The tax declaration master has never been scoped at all.
        // PayrollMasterHalfWiredKindsTests locks the remainder, so this comment cannot quietly go stale.
        _ => null,
    };

    /// <summary>
    /// The open master screen whose existing-list the arrows walk, Alt+D deletes from and a refresh re-renders —
    /// <see cref="PayrollMasterScreen"/>'s four payroll kinds PLUS the Voucher Type master (W2-03; census 2.4),
    /// or <c>null</c> on every other screen.
    ///
    /// <para><b>Why a union rather than a second set of arms.</b> <see cref="IPayrollMasterList"/>'s own remarks
    /// give the reason: parallel arms are how one kind silently ends up gated differently from the rest. The
    /// Voucher Type master needs exactly the five members payroll needed, so it implements the extracted
    /// <see cref="IMasterListScreen"/> and joins the same arms. Ctrl+Enter stays resolved per screen, because
    /// <c>ForAlter</c> is a static factory per type that builds a whole screen with its own pickers.</para>
    /// </summary>
    public IMasterListScreen? MasterListScreen => CurrentScreen switch
    {
        Screen.VoucherTypeMaster => VoucherTypeMaster,

        // ───────────────────────────────────────────────────────────────────────────────────────────────────────
        // W29 U1 (clusters C2 + C3) — the SIX accounting/inventory masters join the same arm.
        //
        // 🔴 WHAT THIS LINE-BLOCK ACTUALLY DOES, because it looks like six words and is the whole capability.
        // Appearing here is what grants a screen the arrows, Alt+D and the post-delete refresh in ONE step. Before
        // it, all six view models already implemented every member of IMasterListScreen — the predecessor build
        // wrote them — and NOTHING resolved them, so no arrow moved their list, no Alt+D saw a highlighted row,
        // and `ViewModelAlterEntryPointReachabilityTests` was red with five unreachable ForAlter factories. That
        // test is the standing lock, and it named exactly these screens; it is green because of this switch and
        // the Ctrl+Enter arm in AlterHighlightedMasterListRow, not because anything was allow-listed.
        //
        // FIDELITY (R7 / ruling 14). The vendor attests Alt+D deletion on the Godown master by name
        // (help.tallysolutions.com/…/inventory-storage-using-godowns-locations-tally/) and states the cost-master
        // deletion conditions outright (help.tallysolutions.com/cost-centre-or-profit-centre-tally/). The chord
        // itself is this application's single master-delete accelerator and is unchanged.
        Screen.GodownMaster => GodownMaster,
        Screen.UnitMaster => UnitMaster,
        Screen.StockGroupMaster => StockGroupMaster,
        Screen.StockCategoryMaster => StockCategoryMaster,
        Screen.CostCategoryMaster => CostCategoryMaster,
        Screen.CostCentreMaster => CostCentreMaster,

        // ───────────────────────────────────────────────────────────────────────────────────────────────────────
        // W33 C3 (census 2.9, 2.10, 2.11, 3.8, 3.9, 3.10, 3.11, 3.12) — the EIGHT residual masters join the same
        // arm, continuing what PR #108 started.
        //
        // 🔴 AN EARLIER DRAFT OF THIS COMMENT CLAIMED THAT AFTER THIS LINE "every master screen in the product
        // that owns an existing-list is on ONE arrow arm and ONE Alt+D arm". THAT IS FALSE AND IS CORRECTED HERE
        // RATHER THAN DELETED, because an overstated closure claim in a comment is how a census row drifts to
        // COMPLETE without anyone building anything. Counted from the source, what is still OFF the arm:
        //   • the SALARY STRUCTURE and TAX DECLARATION masters — PayrollMasterScreen's own remarks below carry the
        //     detail (PayrollService has no alter or delete for a salary structure at all), row 7.16 stays open;
        //   • the RATES OF EXCHANGE grid on the Currency screen — IMasterListScreen exposes exactly one
        //     highlighted row per screen, so the second grid on that page is deliberately unreachable by Alt+D and
        //     Company.RemoveExchangeRate still has no Desktop caller (see CurrencyMasterViewModel).
        // What IS true after this line: every master screen listed in this switch is on one arrow arm and one
        // Alt+D arm, and no screen in it is half-wired.
        //
        // 🔴 EIGHT WORDS, EIGHT CAPABILITIES, AND NOT ONE OF THEM IS A NEW MECHANISM. Appearing here is what
        // grants a screen the arrows, the Alt+D confirmation, the guarded engine call, the save and the
        // post-delete refresh — IsDeleteTargetPage and RequestDeleteHighlighted both ask THIS property rather
        // than keeping their own list, which is the whole reason a master cannot arrive half-wired.
        //
        // 🔴 WHAT EACH ONE'S REFUSAL IS, because "it joined the arm" is not evidence that it is SAFE to delete:
        //   · Batch      — BatchService.DeleteBatch: refuses a batch whose number appears on any opening
        //                  balance, allocation, invoice line or physical-count line for the same item.
        //   · BOM        — BomService.DeleteBom: refuses a BOM a job-work order was filled from. 🔴 THAT GUARD
        //                  DID NOT EXIST BEFORE THIS SLICE. The service shipped without it and with zero
        //                  production callers; this line is what would have made the omission reachable, and
        //                  the consequence was an open company that could never be saved again.
        //   · Currency   — MasterDeletionRules.EnsureCurrencyDeletable (NEW): base currency refused outright;
        //                  posted forex lines, denominated ledgers and rate quotes each counted by name.
        //   · Price Level— PriceListService.DeleteLevel: price lists, or a party default, refuse it.
        //   · Budget / Scenario / Price List / Reorder — NO referential guard, and that is DERIVED FROM THE DDL
        //                  rather than assumed: each one's only inbound foreign key is a child row written from
        //                  the parent's own object graph (budget_lines, scenario_voucher_types, price_list_lines)
        //                  or there is none at all (reorder_definitions). The full derivation is written out in
        //                  MasterDeletionRules' W33 block so a later reader can falsify it against the schema
        //                  instead of trusting this comment.
        Screen.BatchMaster => BatchMaster,
        Screen.BomMaster => BomMaster,
        Screen.CurrencyMaster => CurrencyMaster,
        Screen.BudgetMaster => BudgetMaster,
        Screen.ScenarioMaster => ScenarioMaster,
        Screen.PriceLevelsMaster => PriceLevels,
        Screen.PriceListsMaster => PriceLists,
        Screen.ReorderLevelsMaster => ReorderLevels,

        // ───────────────────────────────────────────────────────────────────────────────────────────────────────
        // Census 6.28 (wave 12, track hf) — the NATURE OF PAYMENT (TDS section) master joins the same arm. It was
        // create-only with immutable predefined rows (T1-21), so a wrong seeded rate had no remedy in-app. Its
        // refusal is NatureOfPaymentRules.EnsureDeletable (NEW file): a predefined section is refused outright, and
        // a custom one is refused by name while a posted TDS line carries it or a ledger names it as its default.
        // Neither reference has a foreign key in the store, so that guard is the only thing preventing an orphan.
        Screen.NatureOfPaymentMaster => NatureOfPaymentMaster,

        // Census 6.36 clause 1 (wave 13, track ic) — the NATURE OF GOODS (§206C TCS) master joins the same arm. Its
        // refusal is NatureOfGoodsRules.EnsureDeletable (NEW file): a predefined nature is refused outright, and a
        // custom one by name while a posted TCS line carries it or a ledger or stock item names it.
        Screen.NatureOfGoodsMaster => NatureOfGoodsMaster,

        _ => PayrollMasterScreen,
    };

    /// <summary>
    /// <b>Ctrl+Enter on one of the EIGHT master lists this switch resolves — open the highlighted master for
    /// ALTERATION.</b> Returns false (a quiet no-op) on every other screen, and while the screen is already
    /// mid-alteration, so the chord stays free elsewhere.
    ///
    /// <para>🔴 <b>COUNTED FROM THE CASES BELOW, NOT FROM THE LAST REPORT.</b> This sentence read "one of the six
    /// W29 master lists" until W33 C3 added the <b>price level</b> (census 3.10) and the <b>currency</b> (census
    /// 2.11) — and the word "six" was already describing five cases plus the Stock Group's separate arm. It then
    /// read SEVEN until census 3.11 added the <b>price list</b> version. The list is: Godown, Unit, Stock Category,
    /// Cost Category, Cost Centre (W29 U1), Price Level and Currency (W33 C3), Price List (3.11).
    /// <c>IPayrollMasterList</c>'s own remarks record what a stale count in a doc comment like this one costs.</para>
    ///
    /// <para><b>Its own arm rather than a member of <see cref="IMasterListScreen"/></b> for the reason
    /// <see cref="AlterHighlightedPayrollMasterRow"/>'s remarks give: <c>ForAlter</c> is a static factory per type
    /// that builds a whole screen with its own pickers, so alteration is the one verb that cannot be shared
    /// through the interface. Every OTHER verb these screens gained IS shared, through the switch above.</para>
    ///
    /// <para>🔴 <b><see cref="Screen.StockGroupMaster"/> is DELIBERATELY ABSENT from this switch and that is not an
    /// oversight.</b> Census 3.13 already gave the Stock Group master an identical, already-tested Ctrl+Enter arm
    /// (<see cref="AlterHighlightedStockGroupRow"/>) which the window dispatches BEFORE this one. Listing it here
    /// as well would add a second route to the same act that could never execute — dead code that reads as
    /// coverage. It still appears in <see cref="MasterListScreen"/> above, because the verb it was missing is
    /// Alt+D, not Ctrl+Enter.</para>
    /// </summary>
    public bool AlterHighlightedMasterListRow()
    {
        if (Company is null) return false;
        if (MasterListScreen is not { IsAltering: false } list) return false;
        if (list.HighlightedMasterRow is not { } row) return false;

        var id = row.MasterId;
        switch (CurrentScreen)
        {
            case Screen.GodownMaster:
            {
                if (GodownMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.GodownMaster, m.Caption,
                    () => GodownMaster = m);
                return true;
            }
            case Screen.UnitMaster:
            {
                if (UnitMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.UnitMaster, m.Caption,
                    () => UnitMaster = m);
                return true;
            }
            case Screen.StockCategoryMaster:
            {
                if (StockCategoryMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.StockCategoryMaster, m.Caption,
                    () => StockCategoryMaster = m);
                return true;
            }
            case Screen.CostCategoryMaster:
            {
                if (CostCategoryMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.CostCategoryMaster, m.Caption,
                    () => CostCategoryMaster = m);
                return true;
            }
            case Screen.CostCentreMaster:
            {
                if (CostCentreMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.CostCentreMaster, m.Caption,
                    () => CostCentreMaster = m);
                return true;
            }

            // ───────────────────────────────────────────────────────────── W33 C3: the ALTER half of the cluster
            //
            // 🔴 TWO OF THE EIGHT RESIDUAL MASTERS, NOT EIGHT, AND THE SPLIT IS BY EVIDENCE. Alteration needs a
            // `ForAlter` factory, and building one is only honest where a VENDOR PAGE says what altering that
            // master means. Two do: the price level ("Change the names of the Price Levels and press Ctrl+A to
            // save" — help.tallysolutions.com/selling-buying-prices/) and the currency ("Alt+G > Alter Master >
            // Currency", altering symbol / formal name / ISO code / decimal places —
            // help.tallysolutions.com/create-alter-or-delete-currencies/), both read 2026-09-25. 🔴 The "other six"
            // this comment named are now FIVE — the price list left the list at census 3.11, on its own vendor
            // page; see the arm below. 🔴 AND THAT FIVE IS NOW **THREE**: budget and scenario left the list in
            // W46 / track AF, each on its own vendor page (see the two arms at the END of this switch).
            // 🔴 AND THAT THREE IS NOW **TWO**: REORDER left the list at census 3.12 — its page was not missing,
            // only MOVED, and the new slug was opened and read BY CONTENT on 2026-10-23 (see the reorder arm at
            // the END of this switch for the slug and the attested sentences). Only
            // BATCH and BOM keep create+delete only and their
            // census rows stay PARTIAL. Inventing an alter shape for a master no source describes is how this
            // project has previously shipped a verb nobody asked for.
            case Screen.PriceLevelsMaster:
            {
                if (PriceLevelsViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.PriceLevelsMaster, m.Caption,
                    () => PriceLevels = m);
                return true;
            }
            // ───────────────────────────────────────────────── census 3.11: the price-list version Alter arm
            //
            // 🔴 THE W33 C3 BLOCK ABOVE LISTED "price list" AMONG THE SIX THAT KEEP CREATE+DELETE ONLY BECAUSE NO
            // VENDOR PAGE HAD THEN BEEN FOUND DESCRIBING WHAT ALTERING ONE MEANS. A page does:
            // "You can alter a price list by overwriting the details entered in the Price List screen", reached via
            // "Press Alt+G (Go To) > Alter Master > Price List"
            // [help.tallysolutions.com/selling-buying-prices/, opened and read by content 2026-10-04]. The list in
            // that block was then FIVE (batch, BOM, budget, scenario, reorder) and is now ~~THREE (batch, BOM,
            // reorder)~~ **TWO (batch, BOM)** — budget and scenario left it in W46 / track AF; ~~the reorder page
            // 404s, so reorder alter stays withheld rather than invented~~ 🔴 THE REORDER PAGE WAS MOVED, NOT
            // DELETED: census 3.12 opened it by content at its new slug on 2026-10-23 and the reorder alter is
            // built on it (see the reorder arm at the END of this switch).
            //
            // The row the arrows walk here is the dated VERSION history, so Ctrl+Enter opens one version for
            // correction — see PriceListService.AlterList for why overwriting a version is not a breach of the
            // append-only revision history.
            case Screen.PriceListsMaster:
            {
                if (PriceListsViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.PriceListsMaster, m.Caption,
                    () => PriceLists = m);
                return true;
            }
            case Screen.CurrencyMaster:
            {
                // 🔴 THE BASE CURRENCY IS REFUSED WITH A NOTICE, NOT WITH SILENCE. ForAlter returns null for it —
                // its row is a projection of the company profile's own base-currency fields and nothing re-syncs
                // the two — and a bare `return false` would make Ctrl+Enter on that one row do nothing whatsoever
                // with no statement why: the same shape a sibling review caught as an empty notice bar on a
                // refused delete. Returning TRUE also stops the chord falling through to another arm.
                if (Company.FindCurrency(id) is { IsBaseCurrency: true })
                {
                    RaiseLifecycleNotice(
                        "The base currency cannot be altered here — its symbol, formal name and decimal places "
                        + "belong to the company itself. Change them on Alter Company (F3) instead.");
                    return true;
                }

                if (CurrencyMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.CurrencyMaster, m.Caption,
                    () => CurrencyMaster = m);
                return true;
            }

            // ─────────────────────────────── W46 AF: the BUDGET and SCENARIO alter arms (census 2.9, 2.10)
            //
            // 🔴 THE W33 C3 BLOCK ABOVE NAMED BUDGET AND SCENARIO AMONG THE MASTERS THAT KEEP CREATE+DELETE
            // ONLY, ON THE EXPLICIT GROUND THAT NO VENDOR PAGE SAID WHAT ALTERING THEM MEANS. THAT GROUND IS
            // GONE — BOTH PAGES EXIST AND BOTH WERE OPENED AND READ BY CONTENT ON 2026-10-11:
            //   · Budget — "Alter a Budget": "You can enable the facility to alter a budget in TallyPrime and
            //     then make the necessary changes, as per your requirement" … "As always press Ctrl+A to save
            //     the Budget Alteration screen", reached by "Gateway of Tally > Alter > Budgets"
            //     [help.tallysolutions.com/tally-prime/budgets-and-scenario/budgets-tally/].
            //   · Scenario — "Press Alt+G (Go To) > Alter Master > Scenario" … "Select the Scenario you want to
            //     alter from the List of Scenarios" … "Modify the details as required and, as always, accept
            //     the Scenario Alteration screen"
            //     [help.tallysolutions.com/tally-prime/financial-controlling/scenarios-tally/].
            // That list is now ~~THREE (batch, BOM, reorder)~~ **TWO (batch, BOM)**. ~~The reorder page still
            // 404s, so reorder alter stays withheld rather than invented.~~ 🔴 IT WAS MOVED, NOT DELETED — see
            // the reorder arm at the END of this switch. The ROUTE here (arrows + Ctrl+Enter on the existing-list) is OURS,
            // as it is for every other arm in this switch.
            // ───────────────────────────────── census 6.28 (wave 12, track hf): the NATURE OF PAYMENT alter arm
            //
            // The vendor attests that a predefined nature's figures are operator-editable: the TDS FAQ tells the
            // user to "Manually change the No PAN rate to 5%" on the predefined Purchase of Any Goods nature and to
            // set the §194Q threshold "in the Nature of Payment master" [help.tallysolutions.com/tds-faq-tally/,
            // read by content 2026-11-22]. The ROUTE (arrows + Ctrl+Enter on the existing-list) is OURS, as it is
            // for every other arm in this switch; the vendor's own is the Go To menu's Alter Master.
            case Screen.NatureOfPaymentMaster:
                return OpenNatureOfPaymentAlteration(id);
            // Census 6.36 clause 1 (wave 13, track ic) — the NATURE OF GOODS alter arm. The vendor's TCS FAQ alters a
            // predefined nature's rate on the existing master ("Press Alt+G (Go To) > Alter Master > TCS Nature of
            // Goods and press Enter." — help.tallysolutions.com/tcs-faq-tally/, read by content 2026-11-24); that
            // Go To route is now real too (the "Alter Master" group). This list route is OURS, as for every arm here.
            case Screen.NatureOfGoodsMaster:
                return OpenNatureOfGoodsAlteration(id);
            case Screen.BudgetMaster:
            {
                if (BudgetMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.BudgetMaster, m.Caption,
                    () => BudgetMaster = m);
                return true;
            }
            case Screen.ScenarioMaster:
            {
                if (ScenarioMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.ScenarioMaster, m.Caption,
                    () => ScenarioMaster = m);
                return true;
            }

            // ───────────────────────────────────── census 3.12: the REORDER LEVEL alter arm
            //
            // 🔴 EVERY BLOCK ABOVE NAMES REORDER AMONG THE MASTERS THAT KEEP CREATE+DELETE ONLY, ON THE EXPLICIT
            // GROUND THAT ITS VENDOR PAGE 404s. THAT GROUND IS GONE and the stale sentences above are struck
            // where they say so. The page lives at a new slug and was opened and read BY CONTENT on 2026-10-23:
            //   help.tallysolutions.com/tally-prime/inventory/reorder-stock-items-reorder-status-and-reorder-quantity/
            // The vendor's own route to the reorder level IS an alteration route — "Press Alt+G (Go To) > Alter
            // Master > type or select Reorder Level (Stock Item) and press Enter." — and the page attests the
            // field set the screen shows ("Period: Select the consumption for various periods – Days, Weeks,
            // Months, or Years.", a Criteria of Higher or Lower, "Minimum Order Quantity: Enter the minimum
            // quantity you want to order.") and the two Advanced toggles Alt+S / Alt+V this screen already binds.
            //
            // That list of create+delete-only masters is now TWO: batch and BOM.
            //
            // The ROUTE here (arrows + Ctrl+Enter on the existing-definitions list) is OURS, as it is for every
            // other arm in this switch; only the screen and its fields are attested.
            case Screen.ReorderLevelsMaster:
            {
                if (ReorderLevelsViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.ReorderLevelsMaster, m.Caption,
                    () => ReorderLevels = m);
                return true;
            }

            default:
                return false;
        }
    }

    /// <summary>
    /// Ctrl+Enter on a payroll master's existing-list: opens the highlighted master for <b>alteration</b>. Returns
    /// false (and does nothing) on any other screen, or when nothing is highlighted, so the key stays free.
    ///
    /// <para>The <c>ForAlter</c> factories are static and per-type — each builds a whole screen with its own
    /// pickers — so this is the one place that resolves by screen. Everything the eight kinds genuinely share
    /// lives on <see cref="IPayrollMasterList"/> instead of being faked here.</para>
    /// </summary>
    public bool AlterHighlightedPayrollMasterRow()
    {
        if (Company is null) return false;
        if (PayrollMasterScreen is not { IsAltering: false } list) return false;
        if (list.HighlightedMasterRow is not { } row) return false;

        var id = row.MasterId;
        switch (CurrentScreen)
        {
            case Screen.EmployeeCategoryMaster:
            {
                if (EmployeeCategoryMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.EmployeeCategoryMaster, m.Caption,
                    () => EmployeeCategoryMaster = m);
                return true;
            }
            case Screen.EmployeeGroupMaster:
            {
                if (EmployeeGroupMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.EmployeeGroupMaster, m.Caption,
                    () => EmployeeGroupMaster = m);
                return true;
            }
            case Screen.EmployeeMaster:
            {
                // W7-D2 / census T0-13 — the route in to Employee.DateOfLeaving.
                if (EmployeeMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.EmployeeMaster, m.Caption,
                    () => EmployeeMaster = m);
                return true;
            }
            case Screen.PayrollUnitMaster:
            {
                if (PayrollUnitMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.PayrollUnitMaster, m.Caption,
                    () => PayrollUnitMaster = m);
                return true;
            }
            case Screen.AttendanceTypeMaster:
            {
                if (AttendanceTypeMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.AttendanceTypeMaster, m.Caption,
                    () => AttendanceTypeMaster = m);
                return true;
            }
            case Screen.PayHeadMaster:
            {
                // W28 V3 / census 7.6 — the route in to correcting a mistyped pay-head RATE. Before this arm the
                // only recovery was delete-and-recreate, which the engine refuses on any head a salary structure
                // references.
                if (PayHeadMasterViewModel.ForAlter(Company, _storage, id, onChanged: () => { })
                    is not { } m) return false;
                OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.PayHeadMaster, m.Caption,
                    () => PayHeadMaster = m);
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary>
    /// <b>Ctrl+Enter on the Voucher Type master's existing-list — open the highlighted type for ALTERATION</b>
    /// (W2-03; census 2.4). Returns false (a quiet no-op) on any other screen, or when nothing is highlighted, so
    /// the chord stays free.
    ///
    /// <para>Its own arm rather than a case inside <see cref="AlterHighlightedPayrollMasterRow"/> for the reason
    /// that method's remarks give: <c>ForAlter</c> is a static factory per type, so alteration is the one verb
    /// that cannot be shared through <see cref="IMasterListScreen"/>. Every OTHER verb is shared.</para>
    /// </summary>
    public bool AlterHighlightedVoucherTypeRow()
    {
        if (Company is null) return false;
        if (CurrentScreen != Screen.VoucherTypeMaster) return false;
        if (VoucherTypeMaster is not { IsAltering: false } list) return false;
        if (list.HighlightedRow is not { } row) return false;

        if (VoucherTypeMasterViewModel.ForAlter(Company, _storage, row.MasterId, onChanged: () => { })
            is not { } m) return false;
        OpenPageColumn(new GatewayColumn(m.Caption, m), Screen.VoucherTypeMaster, m.Caption,
            () => VoucherTypeMaster = m);
        return true;
    }

    /// <summary>
    /// <b>Space on the Voucher Type master's existing-list — activate or deactivate the highlighted type</b>
    /// (W2-03; census 5.11). Returns false on every other screen so the key stays free.
    ///
    /// <para>This is the gesture <c>VoucherTypeResolver</c>'s remarks record as having "meant nothing": before it,
    /// <see cref="Apex.Ledger.Domain.VoucherType.IsActive"/> had no write route anywhere in the product except
    /// <c>JobWorkService</c> and a rollback restore inside a <c>catch</c>, so a seeded-inactive type — the whole
    /// payroll family — could never be switched on.</para>
    /// </summary>
    public bool ToggleHighlightedVoucherTypeActive()
    {
        if (CurrentScreen != Screen.VoucherTypeMaster) return false;
        return VoucherTypeMaster?.ToggleActiveOnHighlighted() ?? false;
    }

    /// <summary>Arms the confirmation for the highlighted payroll master, exactly the way the Stock Item master's
    /// list does. The engine service owns the referential guards, and it is asked before the question is put.</summary>
    private bool RequestDeletePayrollMasterRow() => RequestDeleteMasterListRow();

    /// <summary>
    /// Arms the confirmation for whatever <see cref="MasterListScreen"/> has highlighted — the ONE arm shared by
    /// the four payroll master kinds and, since W2-03, the Voucher Type master. The engine service owns the
    /// referential guards and is asked when the answer is Y, not here, exactly as the payroll arm always did.
    /// </summary>
    private bool RequestDeleteMasterListRow()
    {
        if (MasterListScreen is not { IsAltering: false } list) return false;
        if (list.HighlightedMasterRow is not { } row) return false;

        return Arm(DeletionTarget.PayrollMaster, row.MasterId,
            $"Delete {list.MasterKindLabel} '{row.MasterName}'? This cannot be undone. (Y/N)");
    }

    /// <summary>
    /// <b>Alt+Shift+D on the Price List master — withdraws the WHOLE price list for the (level, item) pair the
    /// screen is scoped to</b>, every dated version of it. Census 3.11's last open clause. Returns <c>true</c>
    /// when the question went up.
    ///
    /// <para>🔴 <b>WHY A SECOND CHORD RATHER THAN WIDENING Alt+D.</b> Alt+D on this screen already means
    /// something precise and useful — withdraw the ONE highlighted dated version — and it is tested as such.
    /// Overloading it would make one key mean "remove one price" or "remove every price" depending on state the
    /// operator cannot see, with money on the other side of the difference. Alt+Shift+D is genuinely free: the
    /// window's Alt+D arm matches <c>e.KeyModifiers == KeyModifiers.Alt</c> EXACTLY (not <c>HasFlag</c>) and its
    /// own comment already names Alt+Shift+D as a different chord it deliberately excludes, so nothing is
    /// displaced and no existing binding changes meaning.</para>
    ///
    /// <para>⚠️ <b>THE CHORD IS OURS AND SO IS THE VERB.</b> The vendor page documents creating, revising and
    /// altering a price list and never mentions deleting one — see
    /// <c>PriceListService.DeleteAllListsFor</c> for the citation and for why that silence is recorded as
    /// silence rather than spent as permission or as prohibition.</para>
    ///
    /// <para><b>The gates mirror the master arm's.</b> No company, a confirmation already up, the screen
    /// mid-ALTERATION (correcting a version is not the moment to remove all of them), no pair picked, or a pair
    /// with no versions at all — each is inert, and the last is a quiet no-op rather than a question about
    /// nothing.</para>
    /// </summary>
    public bool RequestDeleteWholePriceList()
    {
        if (Company is null) return false;
        if (IsAcceptPromptOpen) return false;
        if (CurrentScreen != Screen.PriceListsMaster) return false;
        if (PriceLists is not { IsAltering: false } lists) return false;
        if (lists.ScopedPair is not { } pair) return false;
        if (lists.ScopedVersionCount == 0) return false;

        _pendingDeletePriceListItemId = pair.ItemId;
        return Arm(DeletionTarget.WholePriceList, pair.LevelId,
            $"Delete the WHOLE price list '{lists.ScopedPairLabel}'? All {lists.ScopedVersionCount} dated "
            + "version(s) go, and this pair is then priced by the stock item's own rate. Vouchers already "
            + "posted keep the rate they were entered with. This cannot be undone. (Y/N)");
    }

    /// <summary>Spacebar on the Outstandings page: toggle the highlighted bill's multi-select flag.</summary>
    public void ToggleOutstandingSelection()
    {
        if (IsOutstandingsScreen) Outstandings!.ToggleSelectHighlighted();
    }

    /// <summary>
    /// Alt+A on the Outstandings page — settle the spacebar-selected bills by OPENING a Single-Entry
    /// Receipt/Payment pre-loaded with them as Against-Reference allocations. Nothing is posted here: the
    /// operator confirms the date, picks the cash/bank ledger and every per-bill amount, and presses Accept.
    ///
    /// <para>This replaces the deleted Ctrl+B binding, which posted the whole batch unasked (register row IV-5).
    /// <b>Alt+A is TallyPrime's own "Add voucher in report"</b> [TallyHelp keyboard-shortcuts, Reports bottom bar;
    /// CORPUS-BOOK p.431], which is exactly the semantic needed — create a voucher FROM this report — and it is
    /// the meaning this app already gives Alt+A on the Day Book.</para>
    ///
    /// <para><b>The date is not seeded</b> (<c>date: null</c>), so a settlement is dated exactly like any
    /// hand-keyed Receipt/Payment. <b>That is a consistency choice, NOT a protection</b> — an earlier draft of
    /// this comment claimed it avoided <c>Outstandings.AsOf</c>, and it does not: <c>AsOf</c> is the maximum
    /// voucher date in the company and the entry screen's own default is the same expression
    /// (<c>Date = date ?? company.Vouchers.Max(v =&gt; v.Date) ?? BooksBeginFrom</c>), so on every reachable path
    /// the two are equal. A book whose newest voucher is a 31-Mar year-end journal DOES open the settlement dated
    /// 31-Mar. The difference from the deleted Ctrl+B path is that the date is now an editable field on screen
    /// that the operator confirms, rather than one stamped invisibly on an already-posted voucher.</para>
    ///
    /// <para>The <c>onSaved</c> hook is required, not decorative: <see cref="OpenVoucher(VoucherType, DateOnly?,
    /// Action?)"/> defaults to <see cref="ShowGateway"/>, which would dump the operator on the Gateway with no
    /// confirmation that the bill closed. Returning to a refreshed Outstandings of the SAME side is what shows
    /// them the settled bill is gone.</para>
    /// </summary>
    public void OpenSettlementVoucherFromOutstandings()
    {
        if (Company is null || !IsOutstandingsScreen) return;

        var outstandings = Outstandings!;
        var kind = outstandings.Kind;                       // captured now — the page is replaced by the entry screen
        var preload = outstandings.BuildSettlementPreload();
        if (preload is null) return;                        // the page carries the reason in its Message

        OpenVoucher(preload.Type, date: null, onSaved: () => OpenOutstandings(kind));
        if (CurrentScreen != Screen.VoucherEntry || VoucherEntry is null) return;
        VoucherEntry.PreloadSettlement(preload);
    }

    // =============================================================== keyboard navigation

    /// <summary>Moves the highlight up (arrow Up) within the active column, skipping headers; wraps.</summary>
    public void MoveUp() => StepActive(-1);

    /// <summary>Moves the highlight down (arrow Down) within the active column, skipping headers; wraps.</summary>
    public void MoveDown() => StepActive(+1);

    /// <summary>
    /// Steps the highlight in the active list (the cascade's focused menu column on the Gateway, else
    /// the centred pre-company menu). Changing the selection in an earlier column discards all columns
    /// to its right (the far-right page/submenu is replaced when the user next drills in).
    /// </summary>
    private void StepActive(int direction)
    {
        // Census 3.9: on the Copy BoM Details screen the arrows change the active field's value.
        if (CurrentScreen == Screen.CopyBomDetails && CopyBomDetails is { } copyBom)
        {
            copyBom.Move(direction);
            return;
        }

        // Census 3.9: on the M BOM name list the arrows move the BOM-name highlight Enter opens.
        if (CurrentScreen == Screen.BomNameList && BomNameList is { } bomNames)
        {
            bomNames.MoveHighlight(direction);
            return;
        }

        // On the Outstandings page the arrows move the bill-row highlight (for spacebar select + Alt+A settle).
        if (IsOutstandingsScreen)
        {
            Outstandings!.MoveHighlight(direction);
            return;
        }

        // On an open graphical dashboard (census 14.3) the arrows move the TILE highlight — the tile Alt+C
        // configures. This arm is what makes DashboardViewModel.SelectedTileIndex a real knob: it had no mover
        // and no painted indicator, so Alt+C could only ever configure tile zero while its own doc comment
        // claimed the column was keyboard-navigable. Routed through StepActive rather than a new arm in the key
        // tunnel for the same reason every other row-selecting page above is: one door, so Up and Down cannot
        // come to mean different things on different pages.
        if (CurrentScreen == Screen.Dashboard && Dashboard is { } dashboard)
        {
            if (direction < 0) dashboard.MoveTileUp(); else dashboard.MoveTileDown();
            return;
        }

        // On the GSTR-2B Reconciliation report the arrows move the bucket-row highlight (keeps a live selection).
        if (IsGstr2bReconScreen)
        {
            Gstr2bReconReport!.MoveHighlight(direction);
            return;
        }

        // On the IMS screen the arrows move the 2B-line highlight (the line the Accept/Reject/Pending acts on).
        if (IsImsActionsScreen)
        {
            ImsActions!.MoveHighlight(direction);
            return;
        }

        // On the Post-ITC-Reversal screen the arrows move the posted-reversal highlight (what a Reclaim acts on).
        if (IsPostItcReversalScreen)
        {
            PostItcReversal!.MoveHighlight(direction);
            return;
        }

        // On the Record-ISD-Credit screen the arrows move the recorded-receipt highlight.
        if (IsRecordIsdCreditScreen)
        {
            RecordIsdCredit!.MoveHighlight(direction);
            return;
        }

        // On the DRC-03 screen the arrows move the filed-DRC-03 highlight.
        if (IsDrc03PaymentScreen)
        {
            Drc03Payment!.MoveHighlight(direction);
            return;
        }

        // On the e-Invoice / e-Way Bill screens the arrows move the voucher highlight (what the actions act on).
        if (IsGenerateEInvoiceScreen)
        {
            GenerateEInvoice!.MoveHighlight(direction);
            return;
        }

        if (IsGenerateEWayBillScreen)
        {
            GenerateEWayBill!.MoveHighlight(direction);
            return;
        }

        // On the Challan Reconciliation report the arrows move the section-row highlight (keeps a live selection).
        if (IsChallanReconciliationScreen)
        {
            ChallanReconciliation!.MoveHighlight(direction);
            return;
        }

        // On the Form 26Q return the arrows move the deductee-row highlight (keeps a live selection).
        if (IsForm26QScreen)
        {
            Form26Q!.MoveHighlight(direction);
            return;
        }

        // On the Form 24Q return the arrows move the Annexure-I deductee-row highlight (keeps a live selection).
        if (IsForm24QScreen)
        {
            Form24Q!.MoveHighlight(direction);
            return;
        }

        // On the Form 16 certificate the arrows move the employee highlight (rebuilds the certificate).
        if (IsForm16Screen)
        {
            Form16!.MoveHighlight(direction);
            return;
        }

        // On the Form 12BA annexure the arrows move the employee highlight (re-projects the statement).
        if (IsForm12BaScreen)
        {
            Form12Ba!.MoveHighlight(direction);
            return;
        }

        // On the Income-Tax-Declaration master the arrows move the employee highlight (loads that declaration).
        if (IsTaxDeclarationMasterScreen)
        {
            TaxDeclarationMaster!.MoveHighlight(direction);
            return;
        }

        // On the TCS Challan Reconciliation report the arrows move the code-row highlight (keeps a live selection).
        if (IsTcsChallanReconciliationScreen)
        {
            TcsChallanReconciliation!.MoveHighlight(direction);
            return;
        }

        // On the Form 27EQ return the arrows move the collectee-row highlight (keeps a live selection).
        if (IsForm27EQScreen)
        {
            Form27EQ!.MoveHighlight(direction);
            return;
        }

        // WI-3: on the Chart of Accounts the arrows move the account-row highlight (the master Enter opens for
        // alteration). This arm MUST sit before the IsGatewayCascade branch below — the CoA is a page column, so
        // that branch would otherwise swallow the keystroke and the tree would never respond.
        if (IsChartOfAccountsScreen)
        {
            ChartOfAccounts!.MoveHighlight(direction);
            return;
        }

        // WI-3: on the Stock Item master the arrows move the EXISTING-ITEMS highlight (Ctrl+Enter then opens that
        // item for alteration). Same placement rule as the Chart of Accounts arm above — the master is a page
        // column, so the IsGatewayCascade branch below would swallow the keystroke and the list would never
        // respond. Nothing regresses: a page column is not a menu, so that branch already returned without acting.
        if (IsStockItemMasterScreen)
        {
            StockItemMaster!.MoveHighlight(direction);
            return;
        }

        // census 3.13: the same rule on the Stock Group master's existing-groups list (Ctrl+Enter then opens that
        // group for alteration). Same placement reason as the arm above.
        if (IsStockGroupMasterScreen)
        {
            StockGroupMaster!.MoveHighlight(direction);
            return;
        }

        // 7.16: on any payroll master the arrows move the EXISTING-MASTERS highlight (Ctrl+Enter then opens that
        // master for alteration, Alt+D deletes it). Same placement rule as the two master arms above — these are
        // page columns, so the IsGatewayCascade branch below would swallow the keystroke and the list never move.
        if (MasterListScreen is { } masterList)
        {
            masterList.MoveHighlight(direction);
            return;
        }

        // Numbering S4: on the F12 voucher-numbering config the arrows move the N1 voucher-type highlight (the type
        // whose numbering fields the N2/N3 editors show). Same placement rule as the master arms above — it is a page
        // column, so the IsGatewayCascade branch below would otherwise swallow the keystroke and the list never move.
        if (IsVoucherNumberingConfigScreen)
        {
            VoucherNumberingConfig!.MoveHighlight(direction);
            return;
        }

        // Census 4.17 clause (2), wave 15 track kc: on the Memorandum Register (either level) the arrows move the row
        // highlight — the vendor's "drill down from a particular month" has to be reachable without a mouse. Same
        // placement rule as the page-column arms above; scoped to this register only (IV-451).
        if (IsMemorandumRegisterReport)
        {
            Reports!.MoveMemorandumRegisterHighlight(direction);
            return;
        }

        if (IsGatewayCascade)
        {
            var col = ActiveColumn;
            if (col is null || !col.IsMenu) return;

            // Moving within an earlier column collapses the columns it had opened to the right.
            if (ActiveColumnIndex < Columns.Count - 1)
            {
                TrimColumnsAfter(ActiveColumnIndex);
                ClearSubScreens();
                CurrentScreen = Screen.Gateway;
            }

            col.Step(direction);
            SyncActiveColumn();
            return;
        }

        // Pre-company centred menu.
        if (Menu.Count == 0 || !Menu.Any(m => m.IsSelectable)) return;
        var index = _menuSelectedIndex;
        for (var i = 0; i < Menu.Count; i++)
        {
            index = (index + direction + Menu.Count) % Menu.Count;
            if (Menu[index].IsSelectable) { SetMenuSelected(index); return; }
        }
    }

    /// <summary>
    /// Enter / Right / Ctrl+A: on a form page runs its accept action; on a menu column drills into the
    /// highlighted item — a Group opens its submenu column, a Page opens its page column, an Action runs.
    ///
    /// <para>🔴 <b><paramref name="viaAcceptChord"/> EXISTS BECAUSE ENTER AND CTRL+A ARRIVE HERE AS THE SAME
    /// CALL, AND ON THE REPORT SURFACE THEY DO NOT MEAN THE SAME THING.</b> Enter on a report means DRILL — on
    /// ~90 report kinds that is all it means. The window's Enter arm tries <c>DrillSelectedRow</c> first and
    /// falls through to this method when it returns false, which it always does on a matrix report because
    /// <c>Rows</c> is empty. So any <c>case Screen.Report when …</c> arm below that WRITES is reachable by a
    /// bare Enter aimed at a drill. Measured on the realised window before this parameter existed: one Enter on
    /// the re-homed Gratuity Provision register took the voucher count 0 -> 1 with no confirmation. The
    /// re-home created that by moving a destructive-on-Enter action onto the drill surface; the fix is that a
    /// report action which POSTS belongs to the accept chord alone. Enter says so and does nothing.</para>
    /// </summary>
    /// <param name="viaAcceptChord">
    /// True for the accept chord and everything that is deliberately identical to it — Ctrl+A,
    /// <see cref="AcceptCurrent"/>, and the "Y" answer to the WI-11 <i>Accept? (Y/N)</i> confirmation. FALSE
    /// only for a bare Enter, which is a navigation key here. Defaulted to true so every existing caller keeps
    /// its meaning and only the one Enter call site has to opt out.
    /// </param>
    public void ActivateSelected(bool viaAcceptChord = true)
    {
        // 🔴 Phase 10.11 S4 — CTRL+A IS INERT OVER AN ARMED LIFECYCLE QUESTION, AND SAYS SO.
        // The Ctrl+A arm sits ABOVE the WI-11 confirmation arm in the window's tunnel chain, deliberately, so the
        // ~40 accept-as-is screens keep working and "Ctrl+A while the prompt happens to be up simply accepts" — and
        // that reasoning is sound while the prompt asks about the SAME object Ctrl+A would save. It stops being
        // sound the moment the shared channel carries a second verb about a DIFFERENT object. Measured on the Stock
        // Item master with "Widget" highlighted, "Gizmo" typed in the form and `Delete stock item 'Widget'?` up: one
        // Ctrl+A silently discarded the delete question (ResetMasterAcceptPrompt runs at the top of this method) and
        // CREATED Gizmo instead — a destructive question replaced by an unrelated write, with nothing on the notice
        // bar. That is the S1 Alt+Y hole shape on the destructive channel, and the arm's own comment claims the
        // prompt is "MODAL against Alt+letter chords" while leaving this one open.
        // So: answer the lifecycle question first. Two presses, exactly the doctrine already settled for Alt+Y and
        // for Escape. Nothing is saved, nothing is discarded, and the question stays on screen.
        // Census 4.9–4.16 — the pure-stock cancellation is on this list for the identical reason the other two
        // are: it is a lifecycle question about a DIFFERENT object than the one Ctrl+A would save. Omitting it
        // would leave exactly the measured hole described above, one aggregate over.
        if (IsAcceptPromptOpen
            && (_pendingDeleteKind != DeletionTarget.None
                || _pendingCancelVoucherId != Guid.Empty
                || _pendingCancelInventoryVoucherId != Guid.Empty))
        {
            RaiseLifecycleNotice("Answer the question on screen first (Y or N) — Ctrl+A does nothing while it is up.");
            return;
        }

        // WI-11: the accept-as-is path. Ctrl+A saves WITHOUT changing the screen, so it is invisible to the
        // screen-change reset — clear the confirmation here or it leaks and shadows the Gateway's bare Y.
        ResetMasterAcceptPrompt();

        switch (CurrentScreen)
        {
            case Screen.CreateCompany:
                CreateCompany();
                return;
            case Screen.AlterCompany:
                AlterCompany?.Accept();
                return;
            case Screen.VoucherEntry:
                AcceptVoucherEntryOrAlteration();
                return;
            // Census 4.9–4.16 — the SAME screen serves Create and Alter, so Ctrl+A runs whichever verb it was
            // opened for, exactly as the accounting arm above and the master screens below do. 🔴 Branching here
            // rather than inside Accept is not cosmetic: Accept builds with a FRESH Guid and number 0, so running
            // it on an altering screen would post a SECOND stock movement and leave the original standing —
            // closing stock double-counted. Accept ALSO hard-refuses, so this is a belt-and-braces pair and the
            // refusal is what a test can red.
            case Screen.InventoryVoucherEntry:
                if (InventoryVoucherEntry is { IsAltering: true } altering) altering.AcceptAlteration();
                else InventoryVoucherEntry?.Accept();
                return;
            // WI-3: the SAME screen serves Create and Alter, so Ctrl+A runs whichever verb it was opened for.
            // Branching on IsAltering (not on a separate screen id) is what lets the alteration form be literally
            // the creation form pre-filled, exactly as Tally does it.
            case Screen.ChartOfAccounts:
                AlterHighlightedChartRow();
                return;
            case Screen.LedgerMaster:
                if (LedgerMaster is { IsAltering: true }) LedgerMaster.Alter();
                else LedgerMaster?.Create();
                return;
            case Screen.AccountGroupMaster:
                if (AccountGroupMaster is { IsAltering: true }) AccountGroupMaster.Alter();
                else AccountGroupMaster?.Create();
                return;
            // W2-20: Ctrl+A accepts the WHOLE multi-master grid in one all-or-nothing pass.
            case Screen.MultiMasterCreate:
                MultiMasterCreate?.Accept();
                return;
            // 🔴 W29 U1 — THE FIVE CASES BELOW ALL GAINED THE SAME BRANCH, AND WITHOUT IT THE ALTER VERB WAS
            // REACHABLE BUT UNSAVEABLE. Ctrl+Enter opened a "… Alteration" column on each of these screens and
            // Ctrl+A then ran Create(), which failed on the duplicate name and left the operator's edits unsaved
            // behind a confusing "already exists" — the exact defect recorded on the Stock Item master at WI-3 and
            // on the Stock Group master at census 3.13, arriving a third time because the alteration factories
            // were written without this dispatch. Measured by driving the real keys: five of the six renames
            // silently did nothing. The Voucher Type master is deliberately NOT changed here — its own Create()
            // branches internally on IsAltering, and giving it a second branch would be two guards for one job.
            case Screen.CostCategoryMaster:
                if (CostCategoryMaster is { IsAltering: true }) CostCategoryMaster.Alter();
                else CostCategoryMaster?.Create();
                return;
            case Screen.CostCentreMaster:
                if (CostCentreMaster is { IsAltering: true }) CostCentreMaster.Alter();
                else CostCentreMaster?.Create();
                return;
            case Screen.StockGroupMaster:
                // census 3.13: the Stock Group master now has an Alter mode, so Ctrl+A must branch exactly as the
                // Ledger and accounting-Group cases above do.
                if (StockGroupMaster is { IsAltering: true }) StockGroupMaster.Alter();
                else StockGroupMaster?.Create();
                return;
            case Screen.StockCategoryMaster:
                if (StockCategoryMaster is { IsAltering: true }) StockCategoryMaster.Alter();
                else StockCategoryMaster?.Create();
                return;
            case Screen.UnitMaster:
                if (UnitMaster is { IsAltering: true }) UnitMaster.Alter();
                else UnitMaster?.Create();
                return;
            case Screen.GodownMaster:
                if (GodownMaster is { IsAltering: true }) GodownMaster.Alter();
                else GodownMaster?.Create();
                return;
            // WI-3: the SAME screen serves Create and Alter here too, so Ctrl+A runs whichever verb it was opened
            // for. Without this branch a Stock Item Alteration screen's Ctrl+A ran Create() — which then failed
            // on the duplicate name, leaving the operator's edits unsaved with a confusing "already exists".
            case Screen.StockItemMaster:
                if (StockItemMaster is { IsAltering: true }) StockItemMaster.Alter();
                else StockItemMaster?.Create();
                return;
            case Screen.BatchMaster:
                BatchMaster?.Create();
                return;
            case Screen.BatchAllocation:
                // Ctrl+A commits the batch allocation; on success pop the sub-screen back to the voucher.
                if (BatchAllocation?.Apply() == true) BackFromPage();
                return;
            case Screen.BomNameList:
                // Census 3.9: Enter (and Ctrl+A) on the M BOM name list goes on to the components screen.
                OpenBomFromNameList();
                return;
            case Screen.CopyBomDetails:
                // Census 3.9: Enter walks Stock Item -> Component of BOM and then copies; Ctrl+A copies at once.
                ApplyCopyBom(viaAcceptChord);
                return;
            case Screen.BomMaster:
                // Census 3.9: the item-side "Alter Components (BOM)" route opens this screen over an EXISTING BOM,
                // so Ctrl+A must run whichever verb it was opened for — the WI-3 branch shape. Without it the
                // correction would run Create() and either append a second BOM or bounce off the name check.
                if (BomMaster is { IsAltering: true }) BomMaster.Alter();
                else BomMaster?.Create();
                return;
            // W33 C3: the same screen now serves Create and Alter, so Ctrl+A must run whichever verb it was
            // opened for — the WI-3 branch shape. Without it, a Price Level Alteration screen's Ctrl+A would run
            // Create() and fail on the duplicate name, leaving the rename unsaved behind an "already exists".
            case Screen.PriceLevelsMaster:
                if (PriceLevels is { IsAltering: true }) PriceLevels.Alter();
                else PriceLevels?.Create();
                return;
            case Screen.PriceListsMaster:
                // Census 3.11: the same screen now serves Save (append a dated revision) and Alter (overwrite the
                // version it was opened over). Without this branch a Price List Alteration screen's Ctrl+A would
                // run Save() and be refused by AddOrReviseList's strictly-later-date rule — the correction would
                // bounce off an "already has an Applicable-From of ... or later" with the operator's fix unsaved.
                if (PriceLists is { IsAltering: true }) PriceLists.Alter();
                else PriceLists?.Save();
                return;
            case Screen.ReorderLevelsMaster:
                // Census 3.12: the same screen now serves Create (an upsert over a (scope, target)) and Alter
                // (rewrite the definition it was opened over, THROUGH ITS OWN ID). Without this branch a Reorder
                // Level Alteration screen's Ctrl+A would run Create(), which mints a fresh Guid and discards the
                // row the operator opened — the correction would land as a DIFFERENT record while the screen
                // reported success, and the arrow highlight (restored by id) would point at nothing.
                if (ReorderLevels is { IsAltering: true }) ReorderLevels.Alter();
                else ReorderLevels?.Create();
                return;
            case Screen.EmployeeCategoryMaster:
                EmployeeCategoryMaster?.Create();
                return;
            case Screen.EmployeeGroupMaster:
                EmployeeGroupMaster?.Create();
                return;
            case Screen.EmployeeMaster:
                EmployeeMaster?.Create();
                return;
            case Screen.PayrollUnitMaster:
                PayrollUnitMaster?.Create();
                return;
            case Screen.AttendanceTypeMaster:
                AttendanceTypeMaster?.Create();
                return;
            case Screen.VoucherTypeMaster:
                VoucherTypeMaster?.Create();
                return;
            case Screen.PayHeadMaster:
                PayHeadMaster?.Create();
                return;
            case Screen.SalaryStructureMaster:
                SalaryDetails?.Save();
                return;
            case Screen.AttendanceVoucherEntry:
                AttendanceVoucher?.Accept();
                return;
            case Screen.PayrollVoucherEntry:
                PayrollVoucher?.Accept();
                return;
            case Screen.ManufacturingJournalEntry:
                ManufacturingJournalEntry?.Accept();
                return;
            case Screen.JobWorkOrderEntry:
                JobWorkOrderEntry?.Accept();
                return;
            case Screen.MaterialMovementEntry:
                MaterialMovementEntry?.Accept();
                return;
            case Screen.PosBilling:
                AcceptPosBillingOrAlteration();
                return;
            // 🔴 W46 AF — THESE TWO BRANCH NOW. They used to be a bare unconditional `Create()`, which is the
            // EXACT shape that got census rows 3.2 and 3.5 DEMOTED: on an alteration screen the unchanged name
            // fails Create's own uniqueness check, so the operator's correction is lost rather than saved. The
            // keyboard arm and the mouse buttons (OnCreateBudgetClick / OnCreateScenarioClick) must agree.
            case Screen.BudgetMaster:
                if (BudgetMaster is { IsAltering: true }) BudgetMaster.Alter();
                else BudgetMaster?.Create();
                return;
            case Screen.ScenarioMaster:
                if (ScenarioMaster is { IsAltering: true }) ScenarioMaster.Alter();
                else ScenarioMaster?.Create();
                return;
            // W33 C3: the currency form now serves Create and Alter through the one screen, so Ctrl+A branches.
            // 🔴 The RATE form on the same page is untouched: it has its own accept (CreateRate) and adds a dated
            // quote whether or not the currency half is mid-alteration, which is what the vendor page describes as
            // available alongside an alteration ("Modify the Rates of Exchange, if required").
            case Screen.CurrencyMaster:
                if (CurrencyMaster is { IsAltering: true }) CurrencyMaster.AlterCurrency();
                else CurrencyMaster?.CreateCurrency();
                return;
            case Screen.GstConfig:
                GstConfig?.AcceptStatutoryConfig();
                return;
            // Numbering S4: Ctrl+A / Enter commits the working numbering config (validation runs inside Save — a
            // duplicate-date reject, digit-adjacent warn, or historical-stability block/confirm never tears the
            // screen down, so this stays a non-destructive accept action like every other master). Accept semantics
            // parity (Ctrl+A/Enter = accept): the FIRST accept on a change needing confirmation warns (Save →
            // NeedsConfirmation, IsConfirmPending); a SECOND accept confirms it (ConfirmSave persists). Without this
            // branch the accept key re-ran Save(), which resets IsConfirmPending and re-warns forever — leaving Confirm
            // reachable only by mouse / Tab+Space. Purely VM-side; the b8c617e key handler in MainWindow.axaml.cs is untouched.
            case Screen.VoucherNumberingConfig:
                if (VoucherNumberingConfig is { IsConfirmPending: true }) VoucherNumberingConfig.ConfirmSave();
                else VoucherNumberingConfig?.Save();
                return;
            case Screen.GstRateSetup:
                GstRateSetup?.AddRateHistory(); // Ctrl+A appends the add-form's dated rate window (primary action)
                return;
            case Screen.Cmp08Report:
                return; // read-only report — Ctrl+A/Enter is a safe no-op
            case Screen.Gstr4Report:
                return; // read-only report — Ctrl+A/Enter is a safe no-op
            // Census row 6.24: GSTR-6 is a report screen, but unlike its neighbours it has a PRIMARY ACTION — it is
            // a return that gets FILED, so Ctrl+A writes the selected ISD registration's offline JSON, exactly as it
            // does on the Offline Return Files page. Left on the no-op list below, the emitter would have had no
            // user and the row would have been a screen you can read but nothing you can file.
            case Screen.Gstr6Report:
                Gstr6Report?.ExportJson();
                return;
            // Advanced-GST report screens (Phase 9 UI-1) — all read-only projections; Ctrl+A/Enter is a safe no-op.
            case Screen.ElectronicLedgersReport:
            case Screen.ItcSetOffReport:
            case Screen.ItcReversalReport:
            case Screen.Gstr2bReconReport:
            case Screen.ItcGateReport:
            case Screen.QrmpReport:
            case Screen.GstAmendmentsReport:
            case Screen.EInvoiceEWayStatusReport:
                return; // read-only report — Ctrl+A/Enter is a safe no-op
            // Advanced-GST INTERACTIVE action screens (Phase 9 UI-2) — Ctrl+A fires the page's PRIMARY action, which
            // is always an explicit, user-initiated mutation (opening the page never posts).
            case Screen.ImsActions:
                ImsActions?.Accept();   // Ctrl+A = accept the highlighted 2B line
                return;
            case Screen.RunSetOff:
                RunSetOff?.PostSetOff();   // Ctrl+A = run the previewed Rule-88A set-off
                return;
            case Screen.PostItcReversal:
                PostItcReversal?.Post();   // Ctrl+A = post the form's reversal
                return;
            case Screen.RecordIsdCredit:
                RecordIsdCredit?.Record(); // Ctrl+A = record the form's ISD credit receipt
                return;
            case Screen.Drc03Payment:
                Drc03Payment?.Post();      // Ctrl+A = file the form's DRC-03 (Rule 142(2)/142(3))
                return;
            case Screen.ImportGstr2b:
                ImportGstr2b?.Import();    // Ctrl+A = import the chosen portal JSON
                return;
            case Screen.GenerateEInvoice:
                GenerateEInvoice?.PrepareAndWriteJson();   // Ctrl+A = prepare + write the offline INV-01
                return;
            case Screen.GenerateEWayBill:
                GenerateEWayBill?.PrepareAndWriteJson();   // Ctrl+A = prepare + write the offline EWB-01
                return;
            // Census 6.28 (wave 12, track hf): the form serves Create AND Alter, so Ctrl+A goes through Accept(),
            // which branches on IsAltering. A bare Create() here would refuse the altered nature's own unchanged
            // section code as a duplicate — the shape that got census rows 3.2 and 3.5 demoted.
            case Screen.NatureOfPaymentMaster:
                NatureOfPaymentMaster?.Accept();
                return;
            // Census 6.36 clause 1 (wave 13, track ic): Create OR Alter, through Accept() — see the NOP arm above.
            case Screen.NatureOfGoodsMaster:
                NatureOfGoodsMaster?.Accept();
                return;
            // v61 (census 6.23/6.25): Ctrl+A accepts the master form, the same verb every other master here uses.
            case Screen.GstRegistrationsMaster:
                GstRegistrationsMaster?.Create();
                return;
            case Screen.GstClassificationMaster:
                GstClassificationMaster?.Create();
                return;
            case Screen.TdsStatPayment:
                TdsStatPayment?.Deposit();
                return;
            case Screen.ChallanReconciliation:
                return; // read-only report — Ctrl+A/Enter is a safe no-op
            case Screen.Form26Q:
                Form26Q?.ExportFvu(); // Ctrl+A exports the FVU flat file (the return's primary action)
                return;
            case Screen.GstOfflineReturns:
                GstOfflineReturns?.ExportJson(); // Ctrl+A writes the selected return's offline JSON (primary action)
                return;
            case Screen.PfEcrReport:
                PfEcrReport?.ExportEcr(); // Ctrl+A exports the ECR 2.0 flat file (the return's primary action)
                return;
            case Screen.EsiContributionReport:
                EsiContributionReport?.ExportReturn(); // Ctrl+A exports the ESIC monthly-contribution offline file
                return;
            case Screen.ProfessionalTaxRegister:
                ProfessionalTaxRegister?.ExportRegister(); // Ctrl+A exports the PT register CSV (the page's primary action)
                return;
            case Screen.GratuityProvisionRegister:
                GratuityProvisionRegister?.PostProvision(); // Ctrl+A posts the period-end gratuity provision (the page's primary action)
                return;
            case Screen.BonusRegister:
                return; // read-only register — Ctrl+A/Enter is a safe no-op
            case Screen.KeralaFloodCessReturn:
                KeralaFloodCessPage?.ExportReturn(); // Ctrl+A exports the Kerala Flood Cess return CSV (census 6.26)
                return;

            case Screen.TaxDeclarationMaster:
                TaxDeclarationMaster?.Save(); // Ctrl+A saves the per-employee Form-12BB declaration
                return;
            case Screen.Form24Q:
                Form24Q?.ExportFvu(); // Ctrl+A exports the Form 24Q flat file (the return's primary action)
                return;
            case Screen.Form16:
                Form16?.ExportPdf(); // Ctrl+A exports the Form 16 certificate PDF (the page's primary action)
                return;
            case Screen.Form12Ba:
                return; // read-only annexure — Ctrl+A/Enter is a safe no-op (there is no PDF: see Form12BaViewModel)
            case Screen.TcsStatPayment:
                TcsStatPayment?.Deposit();
                return;
            case Screen.TcsChallanReconciliation:
                return; // read-only report — Ctrl+A/Enter is a safe no-op
            case Screen.Form27EQ:
                Form27EQ?.ExportFvu(); // Ctrl+A exports the FVU flat file (the return's primary action)
                return;
            case Screen.BankReconciliation:
                BankReconciliation?.Reconcile();
                return;
            case Screen.BankStatementImport:
                BankStatementImport?.Import();
                return;

            // Census 8.10 — Ctrl+A on the e-Payments report writes the payment-instruction file. `when`-guarded
            // deliberately: an unguarded `case Screen.Report:` would swallow Ctrl+A on EVERY report and silence
            // the fall-through the rest of them rely on.
            //
            // 🔴 AND IT IS GESTURE-GUARDED FOR THE SAME REASON THE GRATUITY ARM BELOW IS — this arm is the OTHER
            // half of the class `viaAcceptChord` exists to close, and an earlier pass guarded one of the two and
            // said in a comment that it had closed the class. Measured on a shown MainWindow with a real Enter
            // press before this guard: EPaymentsExportStatus went from empty to "Nothing is ready to send. …",
            // i.e. the arm RAN and only a nothing-ready early return stopped the file being written. On a
            // populated e-Payments report the same Enter writes PaymentInstructions-<from>-<to>.csv to the export
            // folder — a bank payment-instruction file produced by an operator pressing the DRILL key. Enter now
            // says which key exports and exports nothing; Ctrl+A is unchanged.
            case Screen.Report when Reports?.Kind == ReportKind.EPayments:
                if (viaAcceptChord) Reports.ExportPaymentInstructions();
                else Reports.EPaymentsExportStatus =
                    "Press Ctrl+A to export the payment instruction file. Enter does not export it.";
                return;

            // W-V2 census 7.13 — Ctrl+A on the re-homed Gratuity Provision register posts the period-end
            // provision voucher, the action that came across with it from Screen.GratuityProvisionRegister.
            // `when`-guarded for the same reason the arm above is: a bare `case Screen.Report:` would swallow
            // Ctrl+A on all ninety report kinds and silence the fall-through every other one relies on.
            //
            // 🔴 AND IT IS GUARDED ON THE GESTURE, WHICH IS THE WHOLE POINT OF `viaAcceptChord`. Enter reaches
            // this method too (MainWindow.axaml.cs's `case Key.Enter when !IsPickerOpen(e)` arm, after
            // DrillSelectedRow returns false — as it always does on a matrix report, whose Rows are empty). On
            // the other ~90 report kinds Enter means DRILL and nothing else, so a bare Enter posting a
            // period-end provision is an operator pressing the drill key and silently booking a voucher.
            // Measured on the realised window before this guard: vouchers 0 -> 1, "Posted gratuity provision
            // as-on 30-Apr-2026: Dr 1,50,000.00 = Cr 1,50,000.00". Enter now says which key posts and posts
            // nothing. Ctrl+A is unchanged and still posts outright, exactly as it did on the page Screen this
            // register was re-homed from — no gesture LOST a capability here, one gesture stopped having a
            // capability it was never meant to have.
            case Screen.Report when Reports?.Kind == ReportKind.GratuityProvisionRegister:
                if (viaAcceptChord) PostGratuityProvisionFromReport();
                else Reports.ReportActionStatus =
                    "Press Ctrl+A to post the gratuity provision. Enter does not post it.";
                return;

            // 🔴 THE SAVED-VIEWS PANEL HAD NO CASE HERE AT ALL, SO ITS **ENTER DID NOTHING** — and the vendor's
            // flow is built on Enter: "choose the view to delete … and press Enter", then "Press Enter or Y to
            // confirm deletion" (help.tallysolutions.com/use-save-view-feature-in-tallyprime/, re-opened by
            // content 2026-09-23). Open had a keyboard door only through this method's Ctrl+A caller, and Delete
            // had NO keyboard door in the product — a mouse Click handler was its only route — which left the
            // Ctrl+H > "Delete Saved Views" row leading somewhere a keyboard user could not follow.
            // TakeSavedViewsRow decides by the row the operator arrived through; see its remarks.
            case Screen.SavedViews:
                TakeSavedViewsRow();
                return;
        }

        if (IsGatewayCascade)
        {
            DrillIn();
            return;
        }

        // Pre-company centred menu.
        if (Menu.Count == 0) return;
        if (_menuSelectedIndex < 0 || _menuSelectedIndex >= Menu.Count) return;
        var item = Menu[_menuSelectedIndex];
        if (item.IsSelectable) item.Activate();
    }

    /// <summary>
    /// Right/Enter on the Gateway cascade: drill into the active column's highlighted item. If it is
    /// already opened as the next column, just move focus there; otherwise open its submenu/page column.
    /// </summary>
    public void DrillIn()
    {
        var col = ActiveColumn;
        var item = col?.Selected;
        if (col is null || !col.IsMenu || item is null || !item.IsSelectable) return;

        switch (item.Kind)
        {
            case MenuItemKind.Group:
                OpenGroupOf(item);
                break;
            case MenuItemKind.Page:
                OpenPageOf(item);
                break;
            case MenuItemKind.Action:
                item.Activate();
                break;
        }
    }

    /// <summary>Opens (or refocuses) the submenu column for a highlighted Group item.</summary>
    private void OpenGroupOf(MenuItemViewModel item)
    {
        TrimColumnsAfter(ActiveColumnIndex);
        ClearSubScreens();
        CurrentScreen = Screen.Gateway;

        // The fallback is the historical behaviour of this switch's `_` arm and is kept EXACTLY: an unrecognised
        // Group label lands on the Create column. It lives here rather than inside SubmenuFor so that the lookup
        // can answer "no such submenu" honestly — W2-14's index must not walk into a Create column that a typo
        // conjured, and would silently mis-file every one of its rows if it did.
        var (column, menu, title) = SubmenuFor(item.Label, CurrentGatewayMenu)
            ?? (BuildCreateColumn(), GatewayMenu.Create, "Gateway of Apex Solutions");

        Columns.Add(column);
        column.SelectFirstSelectable();
        ActiveColumnIndex = Columns.Count - 1;
        CurrentGatewayMenu = menu;
        ScreenTitle = title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// The Group-label → submenu-column table, as a PURE lookup: it builds a column and names the menu and
    /// title it would carry, without touching a single piece of shell state. Returns <c>null</c> for a label
    /// that names no submenu.
    ///
    /// <para><b>Why <paramref name="parentMenu"/> is a parameter and not <see cref="CurrentGatewayMenu"/>.</b>
    /// Two labels are ambiguous — "Batch" is a Group under Inventory Reports and a Page (the batch master)
    /// under Create; "Ledger" is a Group under Account Books and a Page (the ledger master) everywhere else.
    /// Taking the parent explicitly is what lets W2-14's Go To index resolve them from a stored ancestor path
    /// instead of from wherever the operator happens to be standing.</para>
    /// </summary>
    private (GatewayColumn Column, GatewayMenu Menu, string Title)? SubmenuFor(
        string label, GatewayMenu parentMenu)
    {
        return label switch
        {
            "Vouchers" => (BuildVouchersColumn(), GatewayMenu.Vouchers,
                "Gateway of Apex Solutions — Vouchers"),
            "Other Vouchers" => (BuildOtherVouchersColumn(), GatewayMenu.OtherVouchers,
                "Gateway of Apex Solutions — Other Vouchers"),
            "Order Vouchers" => (BuildOrderVouchersColumn(), GatewayMenu.OrderVouchers,
                "Gateway of Apex Solutions — Order Vouchers"),
            "Inventory Vouchers" => (BuildInventoryVouchersColumn(), GatewayMenu.InventoryVouchers,
                "Gateway of Apex Solutions — Inventory Vouchers"),
            "Banking" => (BuildBankingColumn(), GatewayMenu.Banking,
                "Gateway of Apex Solutions — Banking"),
            "Create" => (BuildCreateColumn(), GatewayMenu.Create,
                "Gateway of Apex Solutions — Create"),
            "Statements of Accounts" => (BuildStatementsOfAccountsColumn(), GatewayMenu.StatementsOfAccounts,
                "Gateway of Apex Solutions — Statements of Accounts"),
            "Inventory Reports" => (BuildInventoryReportsColumn(), GatewayMenu.InventoryReports,
                "Gateway of Apex Solutions — Inventory Reports"),
            // "Batch" is a Group ONLY under Inventory Reports (under Create it is a Page → the batch master); the
            // Inventory-Reports hub is the active parent here, so drilling it opens the batch-reports submenu.
            "Batch" when parentMenu == GatewayMenu.InventoryReports => (
                BuildInventoryBatchReportsColumn(), GatewayMenu.InventoryBatchReports,
                "Gateway of Apex Solutions — Batch Reports"),
            "GST Reports" => (BuildGstReportsColumn(), GatewayMenu.GstReports,
                "Gateway of Apex Solutions — GST Reports"),
            "Statements" => (BuildStatementsColumn(), GatewayMenu.Statements,
                "Gateway of Apex Solutions — Statements"),
            "Account Books" => (BuildAccountBooksColumn(), GatewayMenu.AccountBooks,
                "Gateway of Apex Solutions — Account Books"),
            "Cash Book" => (BuildLedgerBookPickerColumn("Cash Book",
                    l => Apex.Ledger.Reports.ClassificationRules.IsCashLedger(l, Company!)),
                GatewayMenu.CashBook, "Gateway of Apex Solutions — Cash Book"),
            "Bank Book" => (BuildLedgerBookPickerColumn("Bank Book",
                    l => Apex.Ledger.Reports.ClassificationRules.IsBankLedger(l, Company!)),
                GatewayMenu.BankBook, "Gateway of Apex Solutions — Bank Book"),
            // "Ledger" is a Group ONLY under Account Books (elsewhere it is a Page → the ledger master); the
            // Account-Books hub is the active parent here, so drilling it opens the all-ledgers book picker.
            "Ledger" when parentMenu == GatewayMenu.AccountBooks => (
                BuildLedgerBookPickerColumn("Ledger", _ => true),
                GatewayMenu.LedgerBooks, "Gateway of Apex Solutions — Ledger"),
            // W2-12 (census 11.7): the two group reports each open a picker of the company's own groups.
            "Group Summary" => (BuildGroupPickerColumn("Group Summary"), GatewayMenu.GroupSummaryPicker,
                "Gateway of Apex Solutions — Group Summary"),
            "Group Vouchers" => (BuildGroupPickerColumn("Group Vouchers"), GatewayMenu.GroupVouchersPicker,
                "Gateway of Apex Solutions — Group Vouchers"),
            "Exception Reports" => (BuildExceptionReportsColumn(), GatewayMenu.ExceptionReports,
                "Gateway of Apex Solutions — Exception Reports"),
            // Census 14.3 — the three graphical dashboards.
            "Dashboard" => (BuildDashboardColumn(), GatewayMenu.Dashboard,
                "Gateway of Apex Solutions — Dashboard"),
            "Statutory Reports" => (BuildStatutoryReportsColumn(), GatewayMenu.StatutoryReports,
                "Gateway of Apex Solutions — Statutory Reports"),
            "TDS Reports" => (BuildTdsReportsColumn(), GatewayMenu.TdsReports,
                "Gateway of Apex Solutions — TDS Reports"),
            "TCS Reports" => (BuildTcsReportsColumn(), GatewayMenu.TcsReports,
                "Gateway of Apex Solutions — TCS Reports"),
            "Payroll" => (BuildPayrollStatutoryReportsColumn(), GatewayMenu.PayrollStatutoryReports,
                "Gateway of Apex Solutions — Payroll"),
            // W-N1 (census 15.5 / 15.6) — State VAT & CST.
            "VAT Reports" => (BuildVatReportsColumn(), GatewayMenu.VatReports,
                "Gateway of Apex Solutions — VAT Reports"),
            "Declaration Forms" => (BuildVatDeclarationFormsColumn(), GatewayMenu.VatDeclarationForms,
                "Gateway of Apex Solutions — Declaration Forms"),
            "Composition Returns" => (BuildCompositionReturnsColumn(), GatewayMenu.CompositionReturns,
                "Gateway of Apex Solutions — Composition Returns"),
            "Annual Returns" => (BuildAnnualReturnsColumn(), GatewayMenu.AnnualReturns,
                "Gateway of Apex Solutions — Annual Returns"),
            "GST Returns (Advanced)" => (BuildGstAdvancedReturnsColumn(), GatewayMenu.GstAdvancedReturns,
                "Gateway of Apex Solutions — GST Returns (Advanced)"),
            "GST Actions" => (BuildGstActionsColumn(), GatewayMenu.GstActions,
                "Gateway of Apex Solutions — GST Actions"),
            "Payroll Reports" => (BuildPayrollReportsColumn(), GatewayMenu.PayrollReports,
                "Gateway of Apex Solutions — Payroll Reports"),
            "Outstandings" => (BuildOutstandingsColumn(), GatewayMenu.Outstandings,
                "Gateway of Apex Solutions — Outstandings"),
            "Cost Centres" => (BuildCostCentresColumn(), GatewayMenu.CostCentres,
                "Gateway of Apex Solutions — Cost Centres"),
            "Budgets" => (BuildBudgetsColumn(), GatewayMenu.Budgets,
                "Gateway of Apex Solutions — Budgets"),
            // Data → Backup / Restore (the R-7 carve-out).
            "Backup / Restore" => (BuildDataColumn(), GatewayMenu.Data,
                "Gateway of Apex Solutions — Backup / Restore"),
            // Data → Split (census 16.5): Verify Data + Split Data.
            "Split Company Data" => (BuildSplitColumn(), GatewayMenu.Split,
                "Gateway of Apex Solutions — Split Company Data"),
            // Census 6.28 (iii) / 6.36 (wave 13, track ic): Masters → Alter Master and its two master pickers.
            "Alter Master" when parentMenu == GatewayMenu.Root => (BuildAlterMasterColumn(), GatewayMenu.AlterMaster,
                "Gateway of Apex Solutions — Alter Master"),
            AlterNatureOfPaymentLabel when parentMenu == GatewayMenu.AlterMaster => (
                BuildNatureOfPaymentAlterPickerColumn(), GatewayMenu.AlterNatureOfPaymentPicker,
                "Gateway of Apex Solutions — Alter Master — " + AlterNatureOfPaymentLabel),
            AlterNatureOfGoodsLabel when parentMenu == GatewayMenu.AlterMaster => (
                BuildNatureOfGoodsAlterPickerColumn(), GatewayMenu.AlterNatureOfGoodsPicker,
                "Gateway of Apex Solutions — Alter Master — " + AlterNatureOfGoodsLabel),
            _ => null,
        };
    }

    // NOTE: a non-nullable BuildGroupColumn wrapper over SubmenuFor stood here, added only so a second walk of
    // the Gateway tree could resolve submenus without repeating the Create-column fallback. That walk is gone
    // (Switch To projects the Go To index instead), and the wrapper went with it, so SubmenuFor is once again
    // the single statement of the group tree with exactly one caller applying the fallback.

    // =============================================================== W2-14: Go To (Alt+G)

    /// <summary>
    /// W2-14 (census 14.1) — raises the <b>Go To</b> overlay over whatever is on screen.
    ///
    /// <para>The index is rebuilt on every open rather than cached, and that is deliberate: half this menu is
    /// conditional on company feature flags (Payroll, TDS/TCS, batches, BOM, price levels, the GST dealer
    /// kind), so a cached index would offer a screen the operator had just switched off — or hide one they had
    /// just switched on. Rebuilding costs one pass over a few hundred menu rows.</para>
    /// </summary>
    public void OpenGoTo()
    {
        if (!CanOpenGoTo) return;
        GoTo = new GoToViewModel(BuildGoToIndex());
    }

    /// <summary>
    /// True when Go To can actually raise something — nothing to jump to before a company is open, since the
    /// whole index IS the open company's own menu.
    ///
    /// <para>The button-bar badge and <see cref="OpenGoTo"/> both read this ONE predicate, so the bar can never
    /// advertise an enabled "Alt+G · Go To" that fires nothing (register defect IV-31), and can never dim a
    /// chord that would in fact have worked.</para>
    /// </summary>
    /// <para>🔴 It now READS <see cref="HasLiveCompanyShell"/> rather than repeating its two clauses. The shell's
    /// navigation chords (Ctrl+G, Alt+K) were found firing in the one state this predicate had always excluded —
    /// a loaded company with the cascade region hidden — so the test became shared rather than duplicated, and
    /// the two can no longer drift into disagreeing about whether the shell is live.</para>
    public bool CanOpenGoTo => HasLiveCompanyShell;

    /// <summary>
    /// The single door Alt+G and the button bar's "Go To" badge both run, so key and button cannot drift into
    /// doing different things — the failure this file records for Alt+C and for Alt+A.
    /// </summary>
    public void ToggleGoTo()
    {
        if (IsGoToOpen) CloseGoTo();
        else OpenGoTo();
    }

    /// <summary>Dismisses the Go To overlay, leaving the screen underneath exactly as it was.</summary>
    public void CloseGoTo() => GoTo = null;

    /// <summary>
    /// Enter on the highlighted Go To result — REPLAYS the ordinary cascade navigation to it: back to the
    /// Gateway root, drill each Group on the stored path, then open the target Page row.
    ///
    /// <para><b>Why replay rather than dispatch the label directly.</b> The ~180-case page dispatch reads
    /// <see cref="CurrentGatewayMenu"/> for its context-sensitive arms ("Price List" is a master under Create
    /// and a report under Inventory Reports; "Ledger" is a master except under Account Books). Jumping
    /// straight to the label from wherever the operator stood would run those arms against the WRONG parent.
    /// Replaying puts the shell in exactly the state the arms expect, and as a bonus leaves the cascade
    /// columns behind the new page so the operator can walk back up the path they landed on.</para>
    ///
    /// <para>Returns <c>false</c> without navigating and WITHOUT closing when nothing is highlighted, so an
    /// Enter on an empty result list is a no-op the operator can simply retype past.</para>
    /// </summary>
    public bool ActivateGoTo()
    {
        if (GoTo?.Selected is not { } destination) return false;
        if (Company is null) return false;

        ShowGateway();

        foreach (var groupLabel in destination.Path)
        {
            var column = Columns[ActiveColumnIndex];
            var group = column.Items.FirstOrDefault(
                i => i.IsSelectable && i.Kind == MenuItemKind.Group && i.Label == groupLabel);
            // A path that no longer resolves means a feature flag went off between building the index and
            // pressing Enter. Leave the operator on the Gateway rather than half-way down a dead path.
            if (group is null) { CloseGoTo(); return false; }

            column.SetSelected(column.Items.IndexOf(group));
            SyncActiveColumn();
            OpenGroupOf(group);
        }

        var wantedKind = destination.OpensSubmenu ? MenuItemKind.Group : MenuItemKind.Page;
        var last = Columns[ActiveColumnIndex];
        var target = last.Items.FirstOrDefault(
            i => i.IsSelectable && i.Kind == wantedKind && i.Label == destination.Label);
        if (target is null) { CloseGoTo(); return false; }

        last.SetSelected(last.Items.IndexOf(target));
        SyncActiveColumn();
        if (destination.OpensSubmenu) OpenGroupOf(target);
        else OpenPageOf(target);
        CloseGoTo();
        return true;
    }

    /// <summary>
    /// Walks the REAL Gateway menu and collects every Page row it can reach, with the Group path that reaches
    /// it. Building the index from the menu itself — rather than from a hand-written table of destinations — is
    /// what stops Go To drifting: a row added to any menu builder appears here automatically, and a row removed
    /// disappears with it.
    /// </summary>
    internal IReadOnlyList<GoToDestination> BuildGoToIndex()
    {
        var into = new List<GoToDestination>();
        if (Company is null) return into;
        WalkGoTo(BuildRootColumn(), GatewayMenu.Root, new List<string>(), prefix: null, into, depth: 0);
        return into;
    }

    /// <summary>
    /// The breadcrumb for a row: its column's ancestry, plus the section header it sits under. A blank half is
    /// treated as absent, so a row in an unheaded column never gets a breadcrumb that opens with a stray "→".
    /// </summary>
    private static string GoToSection(string? prefix, string? header)
    {
        var p = string.IsNullOrWhiteSpace(prefix) ? null : prefix;
        var h = string.IsNullOrWhiteSpace(header) ? null : header;
        if (p is null) return h ?? string.Empty;
        return h is null ? p : $"{p} → {h}";
    }

    private void WalkGoTo(
        GatewayColumn column, GatewayMenu menu, List<string> path, string? prefix,
        List<GoToDestination> into, int depth)
    {
        // 🔴 A DATA-DRIVEN column is a picker over COMPANY DATA — every row is a ledger or group NAME. Walking
        // into one would put a Go To row on screen per ledger and bury the reports the feature exists to find.
        // The picker itself is still indexed as a destination by its parent; only its contents are skipped.
        if (column.Kind == GatewayColumnKind.DataDriven) return;
        if (depth > 6) return;   // the menu is a shallow tree; this only bounds a future accidental cycle.

        string? header = null;
        foreach (var item in column.Items)
        {
            if (item.IsHeader)
            {
                // A submenu column usually repeats its own name as its first header ("Outstandings" inside the
                // Outstandings column). Dropping the repeat keeps the breadcrumb from reading "… → Outstandings
                // → Outstandings".
                header = path.Count > 0 && string.Equals(item.Label, path[^1], StringComparison.Ordinal)
                    ? null
                    : item.Label;
                continue;
            }

            var section = GoToSection(prefix, header);

            switch (item.Kind)
            {
                case MenuItemKind.Page:
                    into.Add(new GoToDestination(item.Label, section, path.ToArray(), opensSubmenu: false));
                    break;

                case MenuItemKind.Group:
                    if (SubmenuFor(item.Label, menu) is not { } sub) break;
                    // The hub is itself a destination. Several report families are groups rather than pages —
                    // the Account-Books pickers among them — so an index of pages alone could not reach the
                    // Cash Book at all, which is precisely the kind of screen Go To exists to find.
                    into.Add(new GoToDestination(item.Label, section, path.ToArray(), opensSubmenu: true));
                    path.Add(item.Label);
                    WalkGoTo(sub.Column, sub.Menu, path, GoToSection(section, item.Label), into, depth + 1);
                    path.RemoveAt(path.Count - 1);
                    break;

                // MenuItemKind.Action ("Quit — Change Company") is not a destination: Go To navigates, it does
                // not run verbs that close the company out from under the screen the operator is standing on.
            }
        }
    }

    /// <summary>Opens the page column for a highlighted Page item (report / voucher / ledger / chart).</summary>
    private void OpenPageOf(MenuItemViewModel item)
    {
        // Inside an Account-Books ledger picker (Cash Book / Bank Book / Ledger), every Page row is a LEDGER
        // NAME — open that ledger's Account Book (its LedgerBook) rather than falling through the fixed switch.
        if (CurrentGatewayMenu is GatewayMenu.CashBook or GatewayMenu.BankBook or GatewayMenu.LedgerBooks)
        {
            OpenAccountBook(item.Label);
            return;
        }

        // W2-12 (census 11.7): inside a group picker every Page row is a GROUP NAME — open that group's
        // report rather than falling through to the fixed label switch (where "Group" means the master).
        if (CurrentGatewayMenu is GatewayMenu.GroupSummaryPicker)
        {
            OpenGroupReportByName(ReportKind.GroupSummary, item.Label);
            return;
        }

        if (CurrentGatewayMenu is GatewayMenu.GroupVouchersPicker)
        {
            OpenGroupReportByName(ReportKind.GroupVouchers, item.Label);
            return;
        }

        // Census 6.28 (iii) / 6.36 (wave 13, track ic): inside an Alter Master picker every Page row is one of the
        // company's own natures — open THAT nature for alteration ("Select the required TCS Nature of Goods and press
        // Enter." — help.tallysolutions.com/tcs-faq-tally/).
        if (CurrentGatewayMenu is GatewayMenu.AlterNatureOfPaymentPicker)
        {
            if (Company?.NaturesOfPayment.FirstOrDefault(n => NatureOfPaymentPickerLabel(n) == item.Label) is { } nop)
                OpenNatureOfPaymentAlteration(nop.Id);
            return;
        }

        if (CurrentGatewayMenu is GatewayMenu.AlterNatureOfGoodsPicker)
        {
            if (Company?.NaturesOfGoods.FirstOrDefault(n => NatureOfGoodsPickerLabel(n) == item.Label) is { } nog)
                OpenNatureOfGoodsAlteration(nog.Id);
            return;
        }

        switch (item.Label)
        {
            // Company → Alter Company (the open company's own profile).
            case "Alter Company": ShowAlterCompany(); break;
            // Data → Backup / Restore (the R-7 carve-out).
            case "Backup Company": OpenBackupCompany(); break;
            case "Restore Company": OpenRestoreCompany(); break;
            // Data → Split (census row 16.5).
            case "Verify Data": OpenVerifyData(); break;
            case "Split Data": OpenSplitCompany(); break;
            case "Chart of Accounts": ShowChartOfAccounts(); break;
            case "Day Book": OpenReport(ReportKind.DayBook); break;
            case "Balance Sheet": OpenReport(ReportKind.BalanceSheet); break;
            case "Profit & Loss A/c": OpenReport(ReportKind.ProfitAndLoss); break;
            case "Trial Balance": OpenReport(ReportKind.TrialBalance); break;
            case "Ledger": ShowLedgerMaster(); break;
            case "Group": ShowAccountGroupMaster(); break;
            // W2-20 (census 2.12) — the two multi-master grids.
            case "Multi Ledger": ShowMultiLedgerCreate(); break;
            case "Multi Group": ShowMultiGroupCreate(); break;
            case "Multi Stock Item": ShowMultiStockItemCreate(); break;
            case "Multi Godown": ShowMultiGodownCreate(); break;
            case "Multi Cost Centre": ShowMultiCostCentreCreate(); break;
            case "Cost Category": ShowCostCategoryMaster(); break;
            case "Cost Centre": ShowCostCentreMaster(); break;
            case "Stock Group": ShowStockGroupMaster(); break;
            case "Stock Category": ShowStockCategoryMaster(); break;
            case "Unit": ShowUnitMaster(); break;
            case "Voucher Type": ShowVoucherTypeMaster(); break;
            case "Godown": ShowGodownMaster(); break;
            case "Stock Item": ShowStockItemMaster(); break;
            case "Reorder Levels": ShowReorderLevelsMaster(); break;
            case "Batch": ShowBatchMaster(); break;
            case "Bill of Materials": ShowBomMaster(); break;
            case "Price Level": ShowPriceLevelsMaster(); break;
            // "Price List" is the master under Create, but the report under Inventory Reports (mirrors "Batch").
            case "Price List" when CurrentGatewayMenu == GatewayMenu.InventoryReports:
                OpenReport(ReportKind.PriceList); break;
            case "Price List": ShowPriceListsMaster(); break;
            case "Batch-wise": OpenReport(ReportKind.Batchwise); break;
            case "Age Analysis": OpenReport(ReportKind.BatchAgeAnalysis); break;
            case "Budget": ShowBudgetMaster(); break;
            case "Scenario": ShowScenarioMaster(); break;
            case "Currency": ShowCurrencyMaster(); break;
            case "GST & Taxation": ShowGstConfig(); break;
            case "GST Rate Setup": ShowGstRateSetup(); break;
            // Composition returns (Phase 9 slice 3) — under Reports → Statutory Reports → Composition Returns.
            case "CMP-08": OpenCmp08Report(); break;
            case "GSTR-4": OpenGstr4Report(); break;
            // Advanced-GST report screens (Phase 9 UI-1) — under Reports → Statutory Reports → Annual Returns /
            // GST Returns (Advanced).
            case "GSTR-9": OpenGstr9Report(); break;
            case "GSTR-9C": OpenGstr9cReport(); break;
            // Census row 6.24 — the Input Service Distributor return.
            case "GSTR-6 (ISD)": OpenGstr6Report(); break;
            // The offline-return JSON page (W2-06). "GSTR-9A" opens it already on the composition annual return —
            // the only route that form has ever had (census row 6.13).
            case "GSTR-9A": OpenGstOfflineReturns(GstOfflineReturnKind.Gstr9a); break;
            case "Offline Return Files (JSON)": OpenGstOfflineReturns(); break;
            case "Electronic Ledgers": OpenElectronicLedgersReport(); break;
            case "ITC Set-Off": OpenItcSetOffReport(); break;
            case "ITC Reversal": OpenItcReversalReport(); break;
            case "GSTR-2B Reconciliation": OpenGstr2bReconReport(); break;
            case "ITC Gate": OpenItcGateReport(); break;
            case "QRMP / IFF": OpenQrmpReport(); break;
            case "GST Amendments": OpenGstAmendmentsReport(); break;
            case "e-Invoice / e-Way Status": OpenEInvoiceEWayStatusReport(); break;
            // Advanced-GST INTERACTIVE action screens (Phase 9 UI-2) — under Reports → Statutory Reports → GST Actions.
            case "IMS (Accept / Reject / Pending)": OpenImsActions(); break;
            case "Run Set-Off & Pay": OpenRunSetOff(); break;
            case "Post ITC Reversal": OpenPostItcReversal(); break;
            case "Record ISD Credit": OpenRecordIsdCredit(); break;
            case "DRC-03 Voluntary Payment": OpenDrc03Payment(); break;
            case "Import GSTR-2B": OpenImportGstr2b(); break;
            case "Generate e-Invoice": OpenGenerateEInvoice(); break;
            case "Generate e-Way Bill": OpenGenerateEWayBill(); break;
            case "Nature of Payment": ShowNatureOfPaymentMaster(); break;
            case "Nature of Goods": ShowNatureOfGoodsMaster(); break;
            // GST masters (census 6.23 / 6.25) — under Masters → Create → Statutory Masters, gated by F11 GST.
            case "GST Registration": ShowGstRegistrationsMaster(); break;
            case "GST Classification": ShowGstClassificationMaster(); break;
            // Payroll masters (Phase 8 slice 1) — under Masters → Create → Payroll Masters, gated by F11 Maintain Payroll.
            case "Employee Category": ShowEmployeeCategoryMaster(); break;
            case "Employee Group": ShowEmployeeGroupMaster(); break;
            case "Employee": ShowEmployeeMaster(); break;
            case "Payroll Unit": ShowPayrollUnitMaster(); break;
            case "Attendance / Production Type": ShowAttendanceTypeMaster(); break;
            case "Pay Head": ShowPayHeadMaster(); break;
            case "Salary Details": ShowSalaryStructureMaster(); break;
            case "Income Tax Declaration": ShowTaxDeclarationMaster(); break;
            // Payroll vouchers (Phase 8 slice 3) — under Transactions → Vouchers → Payroll, gated by F11 Maintain Payroll.
            case "Attendance / Production": ShowAttendanceVoucher(); break;
            case "Payroll": ShowPayrollVoucher(); break;
            case "TDS Stat Payment": ShowTdsStatPayment(); break;
            // W-Y4 (area 6) — RE-HOMED off Screen.ChallanReconciliation onto ReportKind. Same projection, same
            // ER-13 gate; what changes is that the report-parameter chords are alive on it.
            case "Challan Reconciliation": OpenTdsChallanReconciliationReport(); break;
            // CA S9 — each return/certificate answers to BOTH its 1961-Act and its confirmed 2025-Act number, because
            // FormMenuLabel picks the label by financial year and this switch dispatches on that label. Omitting a
            // renumbered case would leave the menu item present but DEAD from FY 2026-27 onward. The dual-form labels
            // ("Form 26Q / 140") are matched too, for the no-company-in-scope fallback.
            case "Form 26Q" or "Form 140" or "Form 26Q / 140": OpenForm26Q(); break;
            case "TCS Stat Payment": ShowTcsStatPayment(); break;
            // W-Y4 (area 6) — RE-HOMED off Screen.TcsChallanReconciliation onto ReportKind.
            case "TCS Challan Reconciliation": OpenTcsChallanReconciliationReport(); break;
            case "Form 27EQ" or "Form 143" or "Form 27EQ / 143": OpenForm27EQ(); break;
            case "Form 16A" or "Form 131" or "Form 16A / 131": OpenForm16A(); break;
            case "Form 27D" or "Form 133" or "Form 27D / 133": OpenForm27D(); break;
            case "Form 27A (TDS)": OpenForm27A("26Q"); break;
            case "Form 27A (TCS)": OpenForm27A("27EQ"); break;
            // W-V2 (census 11.9 / 11.10 / 11.11) — RE-HOMED off dedicated page Screens onto ReportKind. Each of
            // these five menu rows used to open a bespoke page, and a page Screen leaves the report context null,
            // which switches off Ctrl+P, Ctrl+E, F2/Alt+F2, F12, Alt+F12 and Alt+K all at once. Routing the SAME
            // projections through OpenReport is the whole fix — no figure below changed.
            case "Receivables": OpenReport(ReportKind.ReceivablesOutstanding); break;
            case "Payables": OpenReport(ReportKind.PayablesOutstanding); break;
            case "Category Summary": OpenReport(ReportKind.CostCategorySummary); break;
            case "Cost Centre Break-up": OpenReport(ReportKind.CostCentreBreakup); break;
            // 🔴 The first menu row CostReports.BuildLedgerBreakup has ever had. The engine shipped, tested and
            // documented with zero production callers and is cited by name in seven source comments as this
            // project's canonical unreachable-delivered-code example.
            case "Ledger Break-up": OpenReport(ReportKind.CostCentreLedgerBreakup); break;
            // Census 11.10 (wave 46) — the missing monthly level, vendor-attested on the same page as the three
            // above it. Gated by ReportFeatureGate.CostCentres like its three siblings, so the saved-view door
            // (Alt+K) cannot reach it on a company with F11 Cost Centres off.
            case "Cost Centre Monthly Summary": OpenReport(ReportKind.CostCentreMonthlySummary); break;
            case "Budget Variance": OpenReport(ReportKind.BudgetVariance); break;
            // W-Y4 (census 11.11, gap 1) — RE-HOMED off Screen.InterestReport onto ReportKind. The default window
            // is unchanged (both compute books-begin → last-voucher-date), so no figure moves; F2/Alt+F2 now act.
            case "Interest Calculation": OpenInterestCalculationReport(); break;
            case "Forex Gain/Loss": OpenForexReport(); break;
            case "Stock Summary": OpenReport(ReportKind.StockSummary); break;
            case "Godown Summary": OpenReport(ReportKind.GodownSummary); break;
            case "Stock Movement": OpenReport(ReportKind.StockItemMovement); break;
            case "Reorder Status": OpenReport(ReportKind.ReorderStatus); break;
            case "Receipt Note Register": OpenReport(ReportKind.ReceiptNoteRegister); break;
            case "Delivery Note Register": OpenReport(ReportKind.DeliveryNoteRegister); break;
            case "Rejection Register": OpenReport(ReportKind.RejectionRegister); break;
            case "Physical Stock Register": OpenReport(ReportKind.PhysicalStockRegister); break;
            case "Order Register": OpenReport(ReportKind.OrderRegister); break;
            // W-K1 (census 9.8 / 9.7 / 9.6) — Reports → Inventory Reports, each under its own heading and each
            // gated by the F11 feature that surfaces the menu row (see BuildInventoryReportsColumn).
            // W-N1 (census 15.5 / 15.6) — Reports → Statutory Reports → VAT Reports [→ Declaration Forms].
            // Reachable only while F11 "Enable Value Added Tax (VAT)" is on (see BuildStatutoryReportsColumn).
            case "VAT Computation": OpenReport(ReportKind.VatComputation); break;
            case "Forms Receivable": OpenReport(ReportKind.CstFormsReceivable); break;
            case "Forms Issuable": OpenReport(ReportKind.CstFormsIssuable); break;
            case "Purchase Bills Pending": OpenReport(ReportKind.PurchaseBillsPending); break;
            case "Sales Bills Pending": OpenReport(ReportKind.SalesBillsPending); break;
            case "Stock Item Cost Analysis": OpenReport(ReportKind.StockItemCostAnalysis); break;
            case "Stock Group Cost Analysis": OpenReport(ReportKind.StockGroupCostAnalysis); break;
            case "Cost Track Break-up": OpenReport(ReportKind.CostTrackBreakup); break;
            case "Job Work Analysis": OpenReport(ReportKind.JobWorkAnalysis); break;
            case "POS Register": OpenReport(ReportKind.PosRegister); break;
            case "Tax Analysis": OpenReport(ReportKind.TaxAnalysis); break;
            case "GSTR-1": OpenReport(ReportKind.Gstr1); break;
            case "GSTR-3B": OpenReport(ReportKind.Gstr3b); break;
            case "Cash Flow": OpenReport(ReportKind.CashFlow); break;
            case "Funds Flow": OpenReport(ReportKind.FundsFlow); break;
            case "Ratio Analysis": OpenReport(ReportKind.RatioAnalysis); break;
            case "Negative Stock": OpenReport(ReportKind.NegativeStock); break;
            case "Negative Cash / Bank": OpenReport(ReportKind.NegativeCashBank); break;
            case "Memorandum Register": OpenReport(ReportKind.MemorandumRegister); break;
            case "Reversing Journal Register": OpenReport(ReportKind.ReversingJournalRegister); break;
            // Census 5.7 / 5.8 — Gateway > Exception Reports > Optional / Post-Dated Vouchers (see the column).
            case "Optional Vouchers": OpenReport(ReportKind.OptionalVouchersRegister); break;
            case "Post-Dated Vouchers": OpenReport(ReportKind.PostDatedVouchersRegister); break;
            case "Overdue Receivables": OpenReport(ReportKind.OverdueReceivables); break;
            case "Overdue Payables": OpenReport(ReportKind.OverduePayables); break;
            // W2-12 (census 11.6) — Reports → Account Books → Registers. Each opens MONTH-WISE.
            // Census 14.3 — the three graphical dashboards, under Reports → Dashboard.
            case "Default Dashboard": OpenDashboard(DashboardKind.Default); break;
            case "Sales Dashboard": OpenDashboard(DashboardKind.Sales); break;
            case "Purchase Dashboard": OpenDashboard(DashboardKind.Purchase); break;
            case "Sales Register": OpenReport(ReportKind.SalesRegister); break;
            case "Purchase Register": OpenReport(ReportKind.PurchaseRegister); break;
            case "Journal Register": OpenReport(ReportKind.JournalRegister); break;
            case "Credit Note Register": OpenReport(ReportKind.CreditNoteRegister); break;
            case "Debit Note Register": OpenReport(ReportKind.DebitNoteRegister); break;
            // W2-12 (census 11.8) — Reports → Statements of Accounts → Statistics.
            case "Statistics": OpenReport(ReportKind.Statistics); break;
            // W2-32 (census 12.6) — Reports → Statements of Accounts → Multi-Account Printing.
            case "Multi-Account Printing": OpenMultiAccountPrint(); break;
            // Census 12.6 (multi-voucher half) — Reports → Statements of Accounts → Multi-Voucher Printing.
            case "Multi-Voucher Printing": OpenMultiVoucherPrint(); break;
            // Statutory TDS/TCS exception & outstanding reports (Phase 7 slice 8) — under Reports → Statutory Reports.
            case "TDS Outstandings": OpenReport(ReportKind.TdsOutstanding); break;
            case "TDS Not Deducted": OpenReport(ReportKind.TdsNotDeducted); break;
            case "TDS Interest u/s 201(1A)": OpenReport(ReportKind.TdsInterest); break;
            case "TDS Nature of Payment Summary": OpenReport(ReportKind.TdsNatureSummary); break;
            case "TCS Outstandings": OpenReport(ReportKind.TcsOutstanding); break;
            case "TCS Not Collected": OpenReport(ReportKind.TcsNotCollected); break;
            case "TCS Interest u/s 206C(7)": OpenReport(ReportKind.TcsInterest); break;
            case "TCS Nature of Goods Summary": OpenReport(ReportKind.TcsNatureSummary); break;
            case "Ledgers without PAN": OpenReport(ReportKind.LedgersWithoutPan); break;
            // Kerala Flood Cess return (census row 6.26) — under Reports → Statutory Reports, Kerala registrants only.
            case "Kerala Flood Cess": OpenKeralaFloodCessReturn(); break;
            // Payroll statutory reports (Phase 8 slice 4/5) — under Reports → Statutory Reports → Payroll.
            case "PF ECR / Challan": OpenPfEcrReport(); break;
            case "ESI Monthly Contribution": OpenEsiContributionReport(); break;
            // W7-D2 — the PF statutory forms beyond the ECR (census 7.20) and the ESI statutory forms beyond the
            // monthly contribution file (census 7.21). Each is a payroll-matrix report, so Ctrl+P prints it and
            // the tabular export serves it through the same projectors the other payroll grids already use.
            case "PF Form 3A": OpenPayrollStatutoryForm(ReportKind.PfForm3A); break;
            case "PF Form 5": OpenPayrollStatutoryForm(ReportKind.PfForm5); break;
            case "PF Form 6A": OpenPayrollStatutoryForm(ReportKind.PfForm6A); break;
            case "PF Form 10": OpenPayrollStatutoryForm(ReportKind.PfForm10); break;
            case "PF Form 12A": OpenPayrollStatutoryForm(ReportKind.PfForm12A); break;
            case "ESI Form 3": OpenPayrollStatutoryForm(ReportKind.EsiForm3); break;
            case "ESI Form 5": OpenPayrollStatutoryForm(ReportKind.EsiForm5); break;
            case "ESI Form 6": OpenPayrollStatutoryForm(ReportKind.EsiForm6); break;
            // W-J1 census 7.25 — the payable/paid roll-up over the PF/ESI/PT heads. Behind the same
            // PayrollStatutoryEnabled gate as every other row in this column.
            case "Payroll Statutory Summary": OpenPayrollStatutoryForm(ReportKind.PayrollStatutorySummary); break;
            case "PT Deduction Register": OpenProfessionalTaxRegister(); break;
            // Gratuity provision + statutory Bonus registers (Phase 8 slice 9) — under Reports → Statutory Reports → Payroll.
            // W-V2 (census 7.13 / 7.14) — RE-HOMED onto ReportKind. Both used to open a bespoke page Screen with
            // measured ZERO Export/Print/Pdf reachability; the report surface gives them both plus F2/Alt+F2,
            // F12, Alt+F12 and Alt+K. Gratuity's Ctrl+A Post Provision travelled with it.
            case "Gratuity Provision": OpenGratuityProvisionReport(); break;
            case "Bonus Register": OpenBonusRegisterReport(); break;
            // §192 salary-TDS return + certificate (Phase 8 slice 7) — under Reports → Statutory Reports → Payroll.
            case "Form 24Q" or "Form 138" or "Form 24Q / 138": OpenForm24Q(); break;
            case "Form 16" or "Form 130" or "Form 16 / 130": OpenForm16(); break;
            // Form 12BA / 123 — the same three-way match as its Form 16 parent: FY-gated label, renumbered label, and
            // the dual label the menu shows before a company is loaded.
            case "Form 12BA" or "Form 123" or "Form 12BA / 123": OpenForm12Ba(); break;
            // W-J1 census 7.26 — the per-employee Income Tax Computation, beside the Form 16 it reconciles to.
            case "Income Tax Computation": OpenPayrollStatutoryForm(ReportKind.IncomeTaxComputation); break;
            // Payroll presentation reports (Phase 8 slice 8) — under Reports → Payroll Reports.
            case "Payslip": OpenReport(ReportKind.Payslip); break;
            case "Pay Sheet": OpenReport(ReportKind.PaySheet); break;
            case "Payroll Register": OpenReport(ReportKind.PayrollRegister); break;
            case "Attendance Register": OpenReport(ReportKind.AttendanceRegister); break;
            case "Payment Advice": OpenReport(ReportKind.PaymentAdvice); break;
            // W-J1 census 7.22 / 7.23 / 7.24 — under Reports → Payroll Reports. 🔴 "Attendance Sheet" is a
            // SEPARATE case from "Attendance Register" above: they are two vendor reports, and routing one label
            // to the other's ReportKind is exactly the fold census row 7.22 exists to prevent.
            case "Attendance Sheet": OpenReport(ReportKind.AttendanceSheet); break;
            case "Pay Head Employee Breakup": OpenReport(ReportKind.PayHeadEmployeeBreakup); break;
            case "Employee Pay Head Breakup": OpenReport(ReportKind.EmployeePayHeadBreakup); break;
            case "Bank Reconciliation": OpenBankReconciliation(); break;
            case "Import Bank Statement": OpenBankStatementImport(); break;
            // Wave 7 D1 — Transactions → Banking (census 8.4 / 8.7). Both are ReportKinds, so they inherit
            // Ctrl+P, export, F2 period, F12 config and Alt+K saved views; a bespoke page Screen would have
            // switched all of those off at once.
            case "Cheque Printing": OpenReport(ReportKind.ChequePrinting); break;
            case "Payment Advice (Suppliers)": OpenReport(ReportKind.SupplierPaymentAdvice); break;
            // Wave J2 — the rest of Transactions → Banking (census 8.5 / 8.6). ReportKinds for the same reason
            // the two above are: a bespoke page Screen leaves the report context null and switches off Ctrl+P,
            // export, F2 period, F12 config and Alt+K saved views in one move.
            case "Cheque Register": OpenReport(ReportKind.ChequeRegister); break;
            case "Deposit Slip": OpenReport(ReportKind.DepositSlip); break;
            // Wave K2 — census 8.10. A ReportKind for the same reason as the four above; Ctrl+A on it exports the
            // payment-instruction file.
            case "e-Payments": OpenReport(ReportKind.EPayments); break;
            case "Contra": OpenVoucher(VoucherBaseType.Contra); break;
            case "Payment": OpenVoucher(VoucherBaseType.Payment); break;
            case "Receipt": OpenVoucher(VoucherBaseType.Receipt); break;
            case "Journal": OpenVoucher(VoucherBaseType.Journal); break;
            case "Sales": OpenVoucher(VoucherBaseType.Sales); break;
            case "Purchase": OpenVoucher(VoucherBaseType.Purchase); break;
            // The §34 Credit / Debit Note entries — their new menu rows (Transactions → Vouchers) route here, to
            // the same screens Alt+F6 / Alt+F5 already opened.
            case "Credit Note": OpenVoucher(VoucherBaseType.CreditNote); break;
            case "Debit Note": OpenVoucher(VoucherBaseType.DebitNote); break;
            case "Reversing Journal": OpenVoucher(VoucherBaseType.ReversingJournal); break;
            case "Memorandum": OpenVoucher(VoucherBaseType.Memorandum); break;
            case "Purchase Order": OpenInventoryVoucher(VoucherBaseType.PurchaseOrder); break;
            case "Sales Order": OpenInventoryVoucher(VoucherBaseType.SalesOrder); break;
            case "Receipt Note": OpenInventoryVoucher(VoucherBaseType.ReceiptNote); break;
            case "Delivery Note": OpenInventoryVoucher(VoucherBaseType.DeliveryNote); break;
            case "Rejection In": OpenInventoryVoucher(VoucherBaseType.RejectionIn); break;
            case "Rejection Out": OpenInventoryVoucher(VoucherBaseType.RejectionOut); break;
            case "Stock Journal": OpenInventoryVoucher(VoucherBaseType.StockJournal); break;
            case "Physical Stock": OpenInventoryVoucher(VoucherBaseType.PhysicalStock); break;
            case "Manufacturing Journal": OpenManufacturingJournal(); break;
            case "POS Billing": OpenPosBilling(); break;
            // Job Work vouchers (Phase 6 slice 8; RQ-47/RQ-48) — under F10 Other Vouchers, gated by the F11 feature.
            case "Job Work In Order": OpenJobWorkOrder(JobWorkDirection.In); break;
            case "Job Work Out Order": OpenJobWorkOrder(JobWorkDirection.Out); break;
            case "Material In": OpenMaterialMovement(VoucherBaseType.MaterialIn); break;
            case "Material Out": OpenMaterialMovement(VoucherBaseType.MaterialOut); break;
            // Job Work registers (Phase 6 slice 8; RQ-51) — under Reports → Inventory Reports → Job Work Reports.
            case "Job Work In Order Book": OpenReport(ReportKind.JobWorkInOrderBook); break;
            case "Job Work Out Order Book": OpenReport(ReportKind.JobWorkOutOrderBook); break;
            case "Material In Register": OpenReport(ReportKind.MaterialInRegister); break;
            case "Material Out Register": OpenReport(ReportKind.MaterialOutRegister); break;
        }
    }

    /// <summary>
    /// Esc / Left: steps back one level. On a pre-company screen the classic step-back applies. On the
    /// Gateway cascade it removes the rightmost column and returns focus to the previous column, with
    /// its selection intact — collapsing to Company Select once only the root column remains.
    /// </summary>
    public void Back()
    {
        switch (CurrentScreen)
        {
            case Screen.CreateCompany:
                ShowCompanySelect();
                return;
            case Screen.CompanySelect:
                return; // top level — nothing above
        }

        if (IsGatewayCascade)
        {
            BackFromPage();
            return;
        }

        ShowGateway();
    }

    /// <summary>
    /// Removes the rightmost cascade column and refocuses the previous one (its selection intact). When
    /// only the root column is left, leaves the Gateway to Company Select.
    /// </summary>
    private void BackFromPage()
    {
        if (!IsGatewayCascade || Columns.Count == 0)
        {
            ShowGateway();
            return;
        }

        if (Columns.Count <= 1)
        {
            ShowCompanySelect();
            return;
        }

        Columns.RemoveAt(Columns.Count - 1);
        ClearSubScreens();
        // WI-1: an Alt+C create column that is popped WITHOUT creating (Esc / the Cancel button) disarms the round-trip.
        AbandonCreateOnTheFlyIfColumnGone();
        ActiveColumnIndex = Columns.Count - 1;
        // If a page column survives (e.g. the report under a just-closed F12 config column), re-bind its
        // page view model and screen so the surviving page stays live — otherwise fall to the Gateway.
        RehydratePageFromRightmostColumn();
        CurrentGatewayMenu = RightmostMenuKind();
        ScreenTitle = Columns[ActiveColumnIndex].Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>
    /// After a column pop, re-binds EVERY surviving page column's view model to its shell property and restores
    /// <see cref="CurrentScreen"/> from the rightmost one, so no page that is still drawn in the cascade is left
    /// orphaned. When the rightmost column is a menu, the shell returns to the Gateway.
    ///
    /// <para>🔴 <b>IT BINDS ALL OF THEM, NOT ONLY THE RIGHTMOST, AND THAT IS THE FIX FOR A WHOLE DEFECT CLASS
    /// RATHER THAN ONE MORE INSTANCE OF IT.</b> <c>BackFromPage</c> calls <c>ClearSubScreens</c>, which nulls
    /// EVERY page property unconditionally; the markup, however, binds each column's own
    /// <see cref="GatewayColumn"/> projection, so a column whose shell property has been nulled keeps rendering,
    /// keeps its enabled buttons and keeps its highlight — and every verb that reaches for the shell property
    /// finds <c>null</c> and silently does nothing. The invariant is therefore simple and was being applied one
    /// column at a time: <b>a column still in <see cref="Columns"/> must be bound.</b> Binding only the rightmost
    /// satisfied it for depth 1 and left depth 2+ broken, which is why this method already carried a
    /// create-on-the-fly special case (WI-1 DEPTH 2, below) — the general rule with one caller's name on it.</para>
    ///
    /// <para>🔴 <b>THE MEASURED DEFECT THAT FORCED THE GENERALISATION.</b> The four action menus (Ctrl+H Change
    /// View, Alt+P Print, Alt+E Export, Alt+M Share) are built on "pop my own column, THEN run the verb against
    /// the page beneath" — see <see cref="PopMenuColumn"/>. Over the <b>Saved Views</b> panel that page is two
    /// deep: the panel sits on the report it was opened from. With rightmost-only binding, choosing any row of any
    /// of those four menus from that panel re-bound the panel and left <see cref="Reports"/> null, so Alt+P
    /// Current printed nothing, Alt+E Current exported nothing, Alt+M's two rows composed nothing and Ctrl+H Show
    /// Original View reverted nothing — four dead rows, no message. Worse, before the
    /// <see cref="SavedViewsViewModel"/> arm existed in <see cref="BindPageColumn"/> the panel itself fell to
    /// <c>default</c>, so the shell was left at <see cref="Screen.Gateway"/> with a page column still drawn: the
    /// Gateway's own bare letters (Y = Export Data, O = Import) went live over a report cascade, which is the
    /// blank-shell-that-owns-the-keyboard state <see cref="HasLiveCompanyShell"/> exists to prevent.</para>
    ///
    /// <para><b>Why binding a deeper page cannot re-arm a report shortcut it should not.</b> Every predicate that
    /// gates the report-parameter and print/export/share verbs is written on <see cref="CurrentScreen"/> as well
    /// as on null-ness — <see cref="IsReportContext"/> excludes the drill screens by id,
    /// <see cref="IsLiveReportPage"/> is <see cref="Screen.Report"/> and nothing else — and only the RIGHTMOST
    /// column sets <c>CurrentScreen</c> here. So a report re-bound beneath a drill column is reachable by the
    /// shell (which is the point) and is still not re-parameterisable from on top of it (which is RQ-7).</para>
    /// </summary>
    private void RehydratePageFromRightmostColumn()
    {
        // The columns BENEATH the active one first, so the rightmost binds LAST and wins both its shell property
        // and CurrentScreen when two columns project the same page kind.
        //
        // (WI-1 DEPTH 2 recorded the create-on-the-fly half of this: while a create column is still open the page
        // columns beneath it must stay bound too, or the in-progress voucher is unreachable from the shell —
        // VoucherEntry null — even though its column and all its data are still there, and the write-back that
        // follows a nested create silently skips it. That is this loop, no longer conditional on the caller.)
        for (var i = 0; i < ActiveColumnIndex; i++)
            if (Columns[i].IsPage) BindPageColumn(Columns[i], isActiveColumn: false);

        // 🔴 THE ACTIVE COLUMN MAY BE A MENU COLUMN, AND BindPageColumn CANNOT SPEAK FOR ONE. It switches on
        // `col.Page`, which a menu column does not have, so every menu column fell to its `default:` arm and
        // reported Screen.Gateway. The loop above is guarded `if (Columns[i].IsPage)` precisely because of that;
        // this line was not, and the asymmetry was the defect. A menu column that knows its own id restores it
        // (GatewayColumn.MenuScreen); a Gateway/navigation menu has none and keeps the Gateway default it wants.
        //
        // WHAT IT COST: the four action menus are pushed OVER a live page without clearing it, so any column
        // opened on top of one and then popped — and the window's tunnel has several arms with no screen guard
        // at all (Alt+G, Alt+R, Ctrl+F, Ctrl+R, Ctrl+T) that push a page column from anywhere — landed the shell
        // on Screen.Gateway with the menu and the report still drawn beneath it. IsActionMenuColumn is written
        // on the screen id, so it went false, every predicate its clause protects was re-armed, and the
        // Gateway's bare Y (whole-company Export Data) and O (Import) went live over the cascade. That is the
        // blank-shell-that-owns-the-keyboard state HasLiveCompanyShell exists to prevent.
        // 🔴 THE ACTIVE COLUMN MAY BE ONE BindPageColumn CANNOT SPEAK FOR, AND ITS `default:` ARM SAYS
        // "Screen.Gateway" RATHER THAN "I DO NOT KNOW". The loop above is guarded `if (Columns[i].IsPage)`
        // precisely because a menu column has no Page to switch on; this line was not, and that asymmetry was
        // the defect. 34 page columns are ALSO pushed by hand rather than through OpenPageColumn and most of
        // their types have no arm, so they fall through the same hole — but no REACHABLE page-column instance
        // was found (OpenPageColumn trims page columns after the last menu column rather than stacking, which
        // is what keeps the Dashboard's Alt+C tile-config column out of this state). The menu half below is the
        // measured one; the page half is covered for free and is not claimed as proven. See ColumnScreen.
        //
        // WHAT IT COST: a column opened over such a column and then popped left the shell on Screen.Gateway
        // with the whole cascade still drawn — and the window's tunnel has several arms with NO screen guard at
        // all (Alt+G, Alt+R, Ctrl+F, Ctrl+R, Ctrl+T) that push a page column from anywhere, so the state is
        // reachable by ordinary keys. IsActionMenuColumn is written on the screen id, so it went false and
        // re-armed every predicate its clause protects; the Gateway's bare Y (whole-company Export Data) and O
        // (Import) answered over a live report.
        //
        // Screen.Gateway coming out of BindPageColumn therefore means "no arm" and never a real answer — every
        // arm returns a specific screen — so it is safe to prefer the id the column recorded while it was last
        // active (GatewayColumn.ColumnScreen). A genuine Gateway menu column recorded Gateway and is unchanged.
        var active = Columns[ActiveColumnIndex];
        var derived = active.IsPage ? BindPageColumn(active, isActiveColumn: true) : Screen.Gateway;
        CurrentScreen = derived == Screen.Gateway && active.ColumnScreen is { } recorded ? recorded : derived;
    }

    /// <summary>
    /// Re-binds ONE surviving column's page view model to its shell property and reports the screen it
    /// represents (Gateway for a menu column or a page kind that never sits beneath another).
    /// </summary>
    /// <param name="isActiveColumn">True when <paramref name="col"/> is the rightmost (active) column. Only the
    /// active column's returned screen is used, and one arm's side effect is scoped to it — see the Dashboard
    /// arm, which must not close a tile-configuration panel whose own column is still open above it.</param>
    private Screen BindPageColumn(GatewayColumn col, bool isActiveColumn = true)
    {
        switch (col.Page)
        {
            case ReportsViewModel r:
                Reports = r;
                return Screen.Report;
            // RQ-7 drill columns can sit beneath one another (report → ledger-vouchers → voucher-detail); when a
            // deeper drill column is popped the surviving one must be re-bound so it stays live. A report may also
            // survive beneath a just-popped ledger-vouchers/voucher-detail column.
            case LedgerVouchersViewModel lv:
                LedgerVouchers = lv;
                return Screen.LedgerVouchers;
            case VoucherDetailViewModel vd:
                VoucherDetail = vd;
                return Screen.VoucherDetail;
            // Census 4.9–4.16 — the pure-stock drill column, on the same rule as the accounting one beside it.
            // Without this arm ClearSubScreens would null the property on a pop and the surviving column would
            // render EMPTY while its GatewayColumn was still in the cascade.
            case InventoryVoucherDetailViewModel ivd:
                InventoryVoucherDetail = ivd;
                return Screen.InventoryVoucherDetail;
            // A dashboard column survives beneath a just-popped Alt+C tile-configuration column (census 14.3).
            // 🔴 CloseTileConfig() is load-bearing, not tidying: OpenDashboardTileConfig REFUSES while
            // `dash.TileConfig` is non-null ("already open — don't stack a second one"), so leaving it set after
            // its own column has been popped would make Alt+C permanently inert for the rest of that dashboard's
            // life — the operator escapes out of the panel once and can never open it again.
            // (It used to be load-bearing for a second reason as well: the panel was bound through
            // `Dashboard.TileConfig` and rendered as a stacked overlay ON the dashboard column. That defect is
            // fixed — MainWindow.axaml now binds `DashboardTileConfig`, the pushed column's own projection — so
            // the reopen guard is the only thing this call now protects. It still must be called.)
            // 🔴 SCOPED TO THE ACTIVE COLUMN, and that clause arrived with the all-columns rehydrate above. The
            // reopen guard must be released only when the dashboard is the column the operator is standing on,
            // i.e. when the panel above it really is gone. A dashboard bound as a column BENEATH something still
            // open may have its own Alt+C tile-configuration column sitting right there; closing the panel then
            // would null `dash.TileConfig` while that column is still drawn — the exact enabled-but-inert survivor
            // this method exists to prevent, arriving from the fix for it.
            case DashboardViewModel d:
                Dashboard = d;
                if (isActiveColumn) d.CloseTileConfig();
                return Screen.Dashboard;
            // A print-preview column survives beneath a just-popped F12 print-config panel (RQ-12), so re-bind it.
            case PrintPreviewViewModel pv:
                PrintPreview = pv;
                return Screen.PrintPreview;
            // 🔴 CENSUS 12.5 — THE PRINTER COLUMN SURVIVES BENEATH A COLUMN OPENED OVER IT, AND WITHOUT THIS ARM
            // THE SURVIVOR SILENTLY PRINTS NOTHING.
            //
            // The route is real and needs no exotic sequence: `IsReportContext` is deliberately TRUE while the
            // Printer column is open (the report is still bound two columns down), so the button bar's E-Mail
            // badge is live and `OpenEmailCompose` APPENDS its column on top. Pop that with Esc and
            // `BackFromPage`'s `ClearSubScreens()` has just nulled `PrinterPanel` — but the printer's own
            // `GatewayColumn` is still in `Columns`, still holding the same `PrinterSelectionViewModel` as its
            // Page, and the markup binds `GatewayColumn.PrinterPanel`, not the shell property. So the column
            // keeps rendering, its "Print (Ctrl+A)" button keeps rendering ENABLED (`IsEnabled` binds the
            // panel's own `HasPrinters`, which is still true) — and clicking it reaches
            // `PrintCurrentJobAsync`, which is `PrinterPanel?.PrintAsync() ?? Task.CompletedTask` against a
            // null panel. Nothing is spooled, nothing is said, and the operator has no way to tell.
            //
            // Re-binding is what makes the button on screen mean what its caption says. It also restores
            // `Screen.Printer`, without which the Ctrl+A key arm falls through to `ActivateSelected()`.
            case PrinterSelectionViewModel ps:
                PrinterPanel = ps;
                return Screen.Printer;
            // W2-32 — the Multi-Account Printing panel survives beneath a just-popped print-preview column, and
            // it MUST be re-bound: Escape out of the preview and the operator is back on their selection, so
            // pressing Print again reprints the same job rather than finding a null panel and doing nothing.
            case MultiAccountPrintViewModel map:
                MultiAccountPrint = map;
                return Screen.MultiAccountPrint;
            // Census 12.6 (multi-voucher half) — the same survival rule, for the same reason: Escape out of the
            // preview and the operator is back on his type/party/period selection, so pressing Print again
            // reprints that range instead of finding a null panel and doing nothing.
            case MultiVoucherPrintViewModel mvp:
                MultiVoucherPrint = mvp;
                return Screen.MultiVoucherPrint;
            // Census 12.7's export arm, for the same reason as the print panel above it: Escape out of a
            // column opened over the export panel and the operator is back on their file list, so Ctrl+A has
            // to find the panel rather than a null and do nothing.
            case MultiAccountExportViewModel mae:
                MultiAccountExportPanel = mae;
                return Screen.MultiAccountExport;
            // WI-1 — an ENTRY screen survives beneath a just-popped Alt+C create-master column. Re-binding the
            // SAME view-model instance (the column has held it all along) is what makes the in-progress voucher
            // come back with every line, party and amount intact instead of as a fresh blank entry.
            case VoucherEntryViewModel ve:
                VoucherEntry = ve;
                return Screen.VoucherEntry;
            case InventoryVoucherEntryViewModel ive:
                InventoryVoucherEntry = ive;
                return Screen.InventoryVoucherEntry;
            case ManufacturingJournalEntryViewModel mje:
                ManufacturingJournalEntry = mje;
                return Screen.ManufacturingJournalEntry;
            case JobWorkOrderEntryViewModel jwe:
                JobWorkOrderEntry = jwe;
                return Screen.JobWorkOrderEntry;
            case MaterialMovementEntryViewModel mme:
                MaterialMovementEntry = mme;
                return Screen.MaterialMovementEntry;
            case PosBillingViewModel pos:
                PosBilling = pos;
                return Screen.PosBilling;
            // WI-1 DEPTH 2 — a MASTER-creation column can itself sit beneath a nested Alt+C create column (Stock
            // Item Creation with Stock Group / Unit Creation over it). Re-binding the SAME instance is what
            // brings the half-filled master back with its name, alias and opening balance intact — and what lets
            // ApplyCreatedMaster then select the just-created record into the field it was launched from.
            case LedgerMasterViewModel lm:
                LedgerMaster = lm;
                return Screen.LedgerMaster;
            case AccountGroupMasterViewModel agm:
                AccountGroupMaster = agm;
                return Screen.AccountGroupMaster;
            case MultiMasterCreateViewModel mmc:
                MultiMasterCreate = mmc;
                return Screen.MultiMasterCreate;
            case StockItemMasterViewModel sim:
                StockItemMaster = sim;
                return Screen.StockItemMaster;
            case StockGroupMasterViewModel sgm:
                StockGroupMaster = sgm;
                return Screen.StockGroupMaster;
            case StockCategoryMasterViewModel scm:
                StockCategoryMaster = scm;
                return Screen.StockCategoryMaster;
            case UnitMasterViewModel um:
                UnitMaster = um;
                return Screen.UnitMaster;
            case GodownMasterViewModel gm:
                GodownMaster = gm;
                return Screen.GodownMaster;
            case CostCategoryMasterViewModel ccatm:
                CostCategoryMaster = ccatm;
                return Screen.CostCategoryMaster;
            case CostCentreMasterViewModel ccm:
                CostCentreMaster = ccm;
                return Screen.CostCentreMaster;
            // 🔴 ADDED BY census 2.13, and it fixes a PRE-EXISTING gap rather than serving only the new panel.
            // The Chart of Accounts had no arm here at all, so popping ANY column that sat over it — the Ctrl+J
            // Exception Reports panel now, and an Alt+C create-master column all along — fell through to
            // `default` and dumped the operator on the GATEWAY, losing the tree and its highlight. Every other
            // page that can carry a column above it is listed here; this one was simply missed.
            case ChartOfAccountsViewModel coa:
                ChartOfAccounts = coa;
                return Screen.ChartOfAccounts;
            // 🔴 THE SAVED VIEWS PANEL, AND WITHOUT THIS ARM THE FOUR ACTION MENUS ARE ALL DEAD ON IT.
            //
            // The panel is a page column pushed OVER a live report (<see cref="OpenSavedViews"/> deliberately does
            // not ClearSubScreens, so the report stays bound beneath it and the report chords keep working). Every
            // row of Ctrl+H / Alt+P / Alt+E / Alt+M pops its own menu column through <see cref="PopMenuColumn"/>
            // before running its verb, and that pop lands here. With no arm the panel fell to `default`:
            // CurrentScreen became <see cref="Screen.Gateway"/> while the panel's column was still the rightmost
            // pane drawn, `SavedViews` stayed null — so the re-entrancy guard in <see cref="OpenSavedViews"/>
            // ("panel already open — don't stack a second") could not see the panel that was on screen and Ctrl+H
            // STACKED A DUPLICATE, and the Gateway's own bare letters went live over a report cascade.
            //
            // It is the same missed arm the Printer and Chart-of-Accounts notes above record, and it is listed
            // here for the same reason: this column can carry another column above it.
            case SavedViewsViewModel sv:
                SavedViews = sv;
                return Screen.SavedViews;
            // 🔴 Census 3.9 (IV-227 closed). The components screen is now STACKED beside the M BOM name list, and
            // the Copy BoM Details screen beside the components screen, so each of the three can sit beneath a
            // column that is popped. Without these arms a pop fell to `default` and landed on the Gateway with the
            // list still drawn and unbound. The list re-reads the item's BOMs when it becomes active again, so a
            // BOM just created from it is listed.
            case BomNameListViewModel bnl:
                BomNameList = bnl;
                if (isActiveColumn) bnl.Reload();
                return Screen.BomNameList;
            case BomMasterViewModel bm:
                BomMaster = bm;
                return Screen.BomMaster;
            case CopyBomDetailsViewModel cbd:
                CopyBomDetails = cbd;
                return Screen.CopyBomDetails;
            // Census 11.13 (IV-305, wave 10 review). The report verbs stay live on the F6 ageing criteria (it is a
            // page over the report, so IsReportContext holds), so Ctrl+B can stack Basis of Values over it. Without
            // this arm, Esc from that column left the criteria drawn and focused but unbound, and Enter, Ctrl+A and
            // the Accept button all did nothing.
            case AgeingCriteriaViewModel ac:
                AgeingCriteria = ac;
                return Screen.AgeingCriteria;
            default:
                return Screen.Gateway;
        }
    }

    /// <summary>The submenu kind of the rightmost menu column (Root when it is the root Gateway).</summary>
    private GatewayMenu RightmostMenuKind()
    {
        for (var i = Columns.Count - 1; i >= 0; i--)
            if (Columns[i].IsMenu)
                return Columns[i].Title switch
                {
                    "Vouchers" => GatewayMenu.Vouchers,
                    "Other Vouchers" => GatewayMenu.OtherVouchers,
                    "Order Vouchers" => GatewayMenu.OrderVouchers,
                    "Inventory Vouchers" => GatewayMenu.InventoryVouchers,
                    "Banking" => GatewayMenu.Banking,
                    "Create" => GatewayMenu.Create,
                    "Statements of Accounts" => GatewayMenu.StatementsOfAccounts,
                    "Inventory Reports" => GatewayMenu.InventoryReports,
                    "Batch" => GatewayMenu.InventoryBatchReports,
                    "GST Reports" => GatewayMenu.GstReports,
                    "Statements" => GatewayMenu.Statements,
                    "Exception Reports" => GatewayMenu.ExceptionReports,
                    "Dashboard" => GatewayMenu.Dashboard,
                    "Statutory Reports" => GatewayMenu.StatutoryReports,
                    "TDS Reports" => GatewayMenu.TdsReports,
                    "TCS Reports" => GatewayMenu.TcsReports,
                    "Payroll" => GatewayMenu.PayrollStatutoryReports,
                    "Composition Returns" => GatewayMenu.CompositionReturns,
                    "Annual Returns" => GatewayMenu.AnnualReturns,
                    "GST Returns (Advanced)" => GatewayMenu.GstAdvancedReturns,
                    "GST Actions" => GatewayMenu.GstActions,
                    "Payroll Reports" => GatewayMenu.PayrollReports,
                    "Account Books" => GatewayMenu.AccountBooks,
                    "Cash Book" => GatewayMenu.CashBook,
                    "Bank Book" => GatewayMenu.BankBook,
                    "Ledger" => GatewayMenu.LedgerBooks,
                    "Outstandings" => GatewayMenu.Outstandings,
                    "Cost Centres" => GatewayMenu.CostCentres,
                    "Budgets" => GatewayMenu.Budgets,
                    "Backup / Restore" => GatewayMenu.Data,
                    "Split Company Data" => GatewayMenu.Split,
                    "Alter Master" => GatewayMenu.AlterMaster,
                    AlterNatureOfPaymentLabel => GatewayMenu.AlterNatureOfPaymentPicker,
                    AlterNatureOfGoodsLabel => GatewayMenu.AlterNatureOfGoodsPicker,
                    _ => GatewayMenu.Root,
                };
        return GatewayMenu.Root;
    }

    /// <summary>The currently focused column, or null.</summary>
    private GatewayColumn? ActiveColumn =>
        ActiveColumnIndex >= 0 && ActiveColumnIndex < Columns.Count ? Columns[ActiveColumnIndex] : null;

    /// <summary>
    /// The kind of the focused menu column, or null when the focused column is not a menu (a page column) or
    /// there is no cascade. Exposed so a test can assert the WI-2/WI-9 routing rule directly.
    /// </summary>
    public GatewayColumnKind? ActiveColumnKind =>
        IsGatewayCascade && ActiveColumn is { IsMenu: true } col ? col.Kind : null;

    /// <summary>The bare-letter hotkey rows of the focused menu column — diagnostics and tests.</summary>
    public System.Collections.Generic.IReadOnlyList<MenuItemViewModel> ActiveColumnHotKeyItems =>
        ActiveColumn is { IsMenu: true } col
            ? col.Items.Where(i => i.HasHotKey).ToList()
            : System.Array.Empty<MenuItemViewModel>();

    /// <summary>The type-ahead prefix accumulated in the focused data-driven picker column ("" when none).</summary>
    public string ActiveTypeAheadPrefix => ActiveColumn?.TypeAheadPrefix ?? string.Empty;

    /// <summary>
    /// WI-2 / WI-9 — THE CONFLICT RESOLUTION, in one place. A bare letter arriving on the Gateway cascade means
    /// one of two different things, decided by the KIND of the focused column (never case by case):
    /// <list type="bullet">
    /// <item><b>Authored</b> menu column (Gateway, Vouchers, Create, …) — the letter ACTIVATES the row that owns
    /// it as its computed hotkey, exactly as if the operator had arrowed to that row and pressed Enter.</item>
    /// <item><b>Data-driven</b> picker column (ledgers, parties, stock items) — the letter FILTERS: it extends
    /// the type-ahead prefix and moves the highlight to the first matching row. Enter then selects it.</item>
    /// </list>
    /// <para>
    /// Returns <c>true</c> only when the letter was actually consumed, so the caller (the window's tunnel
    /// handler) can fall through to the existing bare-letter accelerators — the report quick-jumps (B/P/T/D)
    /// and the Gateway-root E/O/Y panels — whenever no row claimed it. That "claimed or fall through" contract
    /// is what keeps this arm from shadowing the accelerators that already shipped.
    /// </para>
    /// </summary>
    public bool HandleMenuLetter(char letter)
    {
        if (!IsGatewayCascade) return false;
        if (ActiveColumn is not { IsMenu: true } col) return false;

        if (col.Kind == GatewayColumnKind.DataDriven)
        {
            if (!col.TypeAhead(letter)) return false;
            SyncActiveColumn();
            return true;
        }

        var target = col.FindByHotKey(letter);
        if (target is null) return false;

        var index = col.Items.IndexOf(target);
        if (index < 0) return false;

        col.SetSelected(index);
        SyncActiveColumn();
        DrillIn();
        return true;
    }

    /// <summary>
    /// Repaints the cascade after a focus/selection change: marks the active column active (bright
    /// highlight) and the rest inactive (dim), and mirrors the active menu column into <see cref="Menu"/>
    /// / <see cref="SelectedIndex"/> so the keyboard driver and headless tests see the focused list.
    /// </summary>
    private void SyncActiveColumn()
    {
        for (var i = 0; i < Columns.Count; i++)
        {
            Columns[i].SetActive(i == ActiveColumnIndex);
            // C4 F1: only the rightmost column is "terminal" and fills the leftover viewport; a page column
            // with another column to its right keeps a bounded width so a report + its drill fit together.
            Columns[i].IsLast = i == Columns.Count - 1;
        }

        Menu.Clear();
        var col = ActiveColumn;
        if (col is not null && col.IsMenu)
            foreach (var item in col.Items)
                Menu.Add(item);
        _menuSelectedIndex = col?.SelectedIndex ?? -1;

        // 🔴 THE ACTIVE COLUMN RECORDS THE SCREEN ID IT IS BEING SHOWN AS, AND THIS ONE LINE CLOSES A WHOLE
        // DEFECT CLASS. `RehydratePageFromRightmostColumn` re-derives CurrentScreen from the active column
        // through BindPageColumn, whose `default:` arm answers Screen.Gateway for any column type it has no arm
        // for — menu columns (no Page at all) and the 34 page columns pushed by hand, most of which were never
        // given one. The shell then claimed to be the Gateway with that column still the rightmost pane drawn,
        // which re-arms every guard written on CurrentScreen (IsActionMenuColumn) and makes the Gateway's bare
        // Y / O live over a live cascade. See GatewayColumn.ColumnScreen.
        //
        // IT IS HERE, AND NOT AT THE ~55 PUSH SITES, BECAUSE EVERY ONE OF THEM ALREADY CALLS THIS METHOD after
        // setting CurrentScreen. Recording it per-site would have to be remembered by the next column added;
        // recording it here cannot be forgotten. Writing only the ACTIVE column's id is what keeps a column's
        // own id intact while something else is stacked above it.
        if (ActiveColumnIndex >= 0 && ActiveColumnIndex < Columns.Count)
            Columns[ActiveColumnIndex].ColumnScreen = CurrentScreen;
    }

    private void SetMenuSelected(int index)
    {
        for (var i = 0; i < Menu.Count; i++)
            Menu[i].IsSelected = i == index && Menu[i].IsSelectable;
        _menuSelectedIndex = index;
    }

    /// <summary>
    /// Index of the currently highlighted item — the active cascade column's selection on the Gateway,
    /// else the centred pre-company menu's selection.
    /// </summary>
    public int SelectedIndex => IsGatewayCascade ? (ActiveColumn?.SelectedIndex ?? -1) : _menuSelectedIndex;

    // =============================================================== right button bar

    /// <summary>
    /// <b>F12 Configure — the CONTEXT-SENSITIVE per-screen configuration, as the BAR fires it.</b> Every context
    /// <see cref="CanConfigureCurrentScreen"/> lights the badge in has an arm here, one for one.
    ///
    /// <para>🔴 <b>Why the report and print-preview arms are here even though the key tunnel handles them.</b>
    /// The bar badge is <c>&lt;Button Command="{Binding Invoke}"&gt;</c> and <see cref="ButtonBarItem.Invoke"/>
    /// wraps the row's action directly — so a MOUSE CLICK on the badge arrives HERE and never passes through the
    /// window's key tunnel at all. The first cut of ruling 21's gate lit the badge on
    /// <c>IsReportContext</c> and <see cref="Screen.PrintPreview"/> (because the KEY works there) while this
    /// method had no arm for either, so clicking the lit badge on a report — the most common F12 context in this
    /// application — opened nothing and told the operator, falsely, that the screen had no configuration. The two
    /// arms below close that, in the tunnel's own order (print preview is checked before the report, because a
    /// preview opened over a report leaves <see cref="Reports"/> bound beneath it).</para>
    ///
    /// <para>The openers are idempotent — <see cref="OpenReportConfig"/> and <see cref="OpenPrintConfig"/> both
    /// return early when their panel is already up — so the bar route inherits the same no-stacking guard the key
    /// route has.</para>
    /// </summary>
    private void F12Configure()
    {
        // Re-pressing F12 while the numbering config is already open POPS it (the F12/Esc toggle, numbering S4).
        if (CurrentScreen == Screen.VoucherNumberingConfig)
        {
            Back();
            return;
        }

        if (CurrentScreen == Screen.LedgerMaster && LedgerMaster is { } lm)
        {
            lm.ToggleConfiguration();
            return;
        }

        // On a voucher-entry context F12 opens the per-type voucher-numbering configuration (numbering-design-v2 §5.1),
        // pushed as a cascade column to the right (prior panes persist).
        if (Company is not null && IsVoucherNumberingContext(out var preselectTypeId))
        {
            OpenVoucherNumberingConfig(preselectTypeId);
            return;
        }

        // The print-config panel (RQ-12). Checked BEFORE the report arm, mirroring MainWindow.axaml.cs's tunnel:
        // a preview opened over a report keeps Reports bound, so the report test would otherwise win here.
        if (CurrentScreen == Screen.PrintPreview && PrintPreview is not null)
        {
            OpenPrintConfig();
            return;
        }

        // The report configuration panel (RQ-1/2/6) — the context an operator reaches for F12 in most often.
        if (IsReportContext)
        {
            OpenReportConfig();
            return;
        }

        // 🔴 UNREACHABLE FROM THE BAR AND FROM THE KEY, and kept only as a defensive arm (ruling 21). The badge is
        // gated on CanConfigureCurrentScreen, whose five disjuncts are exactly the five arms above, and Fire()
        // skips a disabled row — so no operator can land here. It used to claim "F12 Configure — display options
        // (Phase 1 defaults)", which was a FALSE CAPTION: there were no display options behind it, and the global
        // layer it implied is the very thing the reference product moved to F1 (Help) > Settings.
        Message = "F12 Configure acts on the screen you are on, and this screen has no configuration. "
                + "Press F1 for the application settings.";
    }

    /// <summary>
    /// True when the live screen is a voucher-entry context whose type's numbering F12 configures; outputs that
    /// type's id so the config column opens pre-selected on it (numbering S4).
    /// </summary>
    private bool IsVoucherNumberingContext(out Guid preselectTypeId)
    {
        preselectTypeId = Guid.Empty;
        switch (CurrentScreen)
        {
            case Screen.VoucherEntry when VoucherEntry is { } v: preselectTypeId = v.Type.Id; return true;
            case Screen.InventoryVoucherEntry when InventoryVoucherEntry is { } iv: preselectTypeId = iv.Type.Id; return true;
            case Screen.ManufacturingJournalEntry when ManufacturingJournalEntry is { } mj: preselectTypeId = mj.Type.Id; return true;
            case Screen.JobWorkOrderEntry when JobWorkOrderEntry is { } jw: preselectTypeId = jw.Type.Id; return true;
            case Screen.MaterialMovementEntry when MaterialMovementEntry is { } mm: preselectTypeId = mm.Type.Id; return true;
            case Screen.PosBilling when PosBilling is { } pos: preselectTypeId = pos.Type.Id; return true;
            default: return false;
        }
    }

    /// <summary>
    /// Opens the F12 voucher-numbering configuration as a cascade column pushed to the RIGHT of the current pane
    /// (numbering S4; §5.1). Like <see cref="OpenReportConfig"/> it does NOT trim the pane it opened over, so the
    /// voucher-entry column stays live beneath and Esc/F12 pops back to it. Re-pressing while open is a no-op (the F12
    /// toggle in <see cref="F12Configure"/> pops instead). Optionally pre-selects <paramref name="preselectTypeId"/>.
    /// </summary>
    public void OpenVoucherNumberingConfig(Guid? preselectTypeId = null)
    {
        if (Company is null) return;
        if (VoucherNumberingConfig is not null) return; // already open — don't stack a second column

        var page = new VoucherNumberingConfigViewModel(Company, _storage, onSaved: BuildButtonBar);
        if (preselectTypeId is { } id) page.SelectByTypeId(id);
        VoucherNumberingConfig = page;
        Columns.Add(new GatewayColumn(page.Title, page));
        ActiveColumnIndex = Columns.Count - 1;
        CurrentScreen = Screen.VoucherNumberingConfig;
        ScreenTitle = page.Title;
        SyncActiveColumn();
        BuildButtonBar();
    }

    /// <summary>True while the F12 voucher-numbering configuration is the live screen — the arrows then move its N1
    /// voucher-type highlight (numbering S4).</summary>
    public bool IsVoucherNumberingConfigScreen =>
        CurrentScreen == Screen.VoucherNumberingConfig && VoucherNumberingConfig is not null;

    /// <summary>
    /// 🔴 <b>The type F-keys (F4–F9) as the OPERATOR presses them — the same six verbs, with the one thing
    /// <see cref="OpenVoucher"/> must never do added in front: silently destroying unsaved keying.</b>
    ///
    /// <para><b>The defect (S5d/S5e review, C9 — MAJOR).</b> The six rows were enabled on <c>hasCompany</c> alone
    /// and the window dispatches plain F4–F9 with no screen test at all, so ONE keystroke ran
    /// <see cref="OpenVoucher"/> → <see cref="OpenPageColumn"/> → <c>ClearSubScreens</c>, which nulls
    /// <see cref="VoucherEntry"/> and <see cref="Reports"/> unconditionally. Measured on a half-keyed alteration:
    /// no prompt (<c>IsAcceptPromptOpen == false</c>), no <see cref="Notice"/>, no <c>Message</c>, the amendment
    /// gone, and the Day Book column beneath it torn down (Columns 3 → 2). Measured on a half-keyed NEW entry:
    /// the identical silent loss without the column teardown.</para>
    ///
    /// <para>🔴 <b>SCOPED TO THE SCREEN, NOT TO <c>IsAltering</c>.</b> See
    /// <see cref="VoucherEntryViewModel.HasUnsavedWork"/> for why — an <c>IsAltering</c> guard closes the smaller
    /// half of the defect and leaves a new entry destroyed by the same key.</para>
    ///
    /// <para><b>Why a REFUSAL and not a discard PROMPT.</b> The Y/N confirmation channel is
    /// <see cref="IsAcceptPromptOpen"/>, and it is scoped to master screens (<see cref="IsMasterAcceptScreen"/>
    /// excludes <see cref="Screen.VoucherEntry"/>); raising a question on a screen whose arms cannot answer it is
    /// the Alt+Y hole S1 closed. The operator already has both exits and they are named in the sentence: Esc
    /// abandons, Ctrl+A accepts. A discard prompt is a design question, not a defect fix.</para>
    ///
    /// <para><b>Why the row stays ENABLED and the guard sits in the action.</b> <c>Fire</c> skips a disabled row
    /// entirely, so dimming these six would turn a silent discard into a silent DEAD KEY — the same failure in a
    /// different costume. The action runs and puts the reason on the notice bar.</para>
    ///
    /// <para><b>Narrowness, deliberately.</b> Only the six type-key ROWS are wrapped. Direct
    /// <see cref="OpenVoucher"/> callers — the Vouchers menu, <c>OpenAddVoucherFromReport</c>, the settlement
    /// route, every test fixture — are untouched, because none of them is a keystroke aimed at a screen the
    /// operator is standing on. <b>KNOWN AND NOT CLOSED HERE:</b> the same six keys on
    /// <see cref="Screen.PosBilling"/> discard an in-progress or altering POS bill the same way; that needs a
    /// <c>HasUnsavedWork</c> on <see cref="PosBillingViewModel"/> and is reported, not smuggled into this fix.</para>
    /// </summary>
    private void OpenVoucherFromTypeKey(VoucherBaseType baseType)
    {
        // Census 4.17 clause (2), wave 15 track kc — on a MEMORANDUM's alteration screen the type key CHANGES THE
        // VOUCHER TYPE (the vendor's "record the actual transaction by changing the voucher type") instead of
        // refusing as unsaved work. Every other alteration keeps the refusal below.
        if (ChooseMemorandumConvertTarget(baseType)) return;

        if (CurrentScreen == Screen.VoucherEntry && VoucherEntry is { HasUnsavedWork: true } entry)
        {
            RaiseLifecycleNotice(entry.IsAltering
                ? "Opening another voucher type would discard this alteration and close the report beneath it. "
                + "Press Esc to abandon the alteration, or Ctrl+A to save it, and then press the key again."
                : "Opening another voucher type would discard the voucher you are keying. Press Esc to abandon "
                + "it, or Ctrl+A to accept it, and then press the key again.");
            return;
        }

        OpenVoucher(baseType);
    }

    private void BuildButtonBar()
    {
        ButtonBar.Clear();

        // The core accounting F-keys. Report/voucher shortcuts are wired where implemented.
        // F1 — Help. Census row 1.8 / ruling 21: the badge now OPENS the application-wide Settings page, which is
        // where the reference product put the former General Configuration ("F1: Help > Settings"). It used to set
        // a stub string ("Apex Solutions — accounting (Phase 1).") and configure nothing.
        ButtonBar.Add(new ButtonBarItem("F1", "Help", OpenAppSettings, CanOpenAppSettings));
        // F2 — Date. On an entry screen this now SETS the working date (caret into the date field, keyboard-only);
        // elsewhere it reports the current date. It used to unconditionally print the never-updated FY-start.
        ButtonBar.Add(new ButtonBarItem("F2", "Date", SetWorkingDate));
        // F3 is CONTEXT-SENSITIVE and exactly ONE row is emitted, for the mechanical reason the F4 and F6
        // branches below state: the shell's Fire()/hint lookup takes the FIRST key match, so a second F3 row
        // would shadow this one and the badge would fire the wrong handler.
        //
        // 🔴 On a LIVE VOUCHER-ENTRY SCREEN of a MULTI-REGISTRATION company the vendor's F3 is COMPANY/TAX
        // REGISTRATION (census 6.23 / T2-121(i)): "if you have multiple registrations, press F3 (Company/Tax
        // Registration) and select the registration under which you want to create the voucher"
        // (help.tallysolutions.com/tally-prime/gst-regular-sales/gst-sales-tally/). Everywhere else — and on
        // EVERY single-registration book, which is the vendor's own scoping of the sentence — F3 stays Change
        // Company and nothing about it moves (ER-13). The two contexts are disjoint, so neither is rebound.
        if (IsVoucherRegistrationSelectable)
            ButtonBar.Add(new ButtonBarItem("F3", "Tax Regn", OpenVoucherRegistrationPicker));
        else
            ButtonBar.Add(new ButtonBarItem("F3", "Company", ShowCompanySelect));

        var hasCompany = Company is not null;
        // F4–F9 now open the real accounting voucher-entry screens. They go through OpenVoucherFromTypeKey, NOT
        // straight to OpenVoucher, so a type key can never silently discard keying — see that method.
        // F4 is CONTEXT-SENSITIVE and exactly ONE row is emitted, for the mechanical reason the F6 branch a few
        // lines below states: the shell's Fire()/hint lookup takes the FIRST key match, so a second F4 row would
        // shadow this one and the badge would fire the wrong handler.
        //
        // On the DAY-BOOK FAMILY the vendor's F4 is VOUCHER TYPE (census 11.4 gap (a)): "Day Book > F4 (Voucher
        // Type), and select the Debit Note voucher type." and "Press F4 (Voucher Type) > Purchase."
        // (help.tallysolutions.com/tally-prime/accounting-financial-reports/day-book-tally/). Its generic report
        // page agrees F4 is the per-report context key: "F4 — This button name differs based on the report you are
        // viewing" (help.tallysolutions.com/working-with-reports/). Everywhere else F4 stays the Contra voucher —
        // the settled keyboard contract — and the two contexts are disjoint, so neither side is rebound.
        //
        // The caption names the ACTIVE filter rather than always reading "Voucher Type", because a button bar row
        // is a claim about a keystroke: with a narrowing on, "Voucher Type: Purchase" is the only caption that
        // tells the operator the book in front of them is filtered without their having to read the subtitle.
        if (IsDayBookFamilyReport)
        {
            var activeFilter = Reports?.VoucherTypeFilterName ?? string.Empty;
            ButtonBar.Add(new ButtonBarItem(
                "F4",
                activeFilter.Length == 0 ? "Voucher Type" : "Voucher Type: " + activeFilter,
                OpenVoucherTypeFilterPicker,
                !IsDayBookRowHidden));
        }
        else
            ButtonBar.Add(new ButtonBarItem("F4", "Contra", () => OpenVoucherFromTypeKey(VoucherBaseType.Contra), hasCompany));
        ButtonBar.Add(new ButtonBarItem("F5", "Payment", () => OpenVoucherFromTypeKey(VoucherBaseType.Payment), hasCompany));
        // F6 is CONTEXT-SENSITIVE, and exactly ONE row is emitted — the shell's Fire()/hint lookup takes the
        // FIRST key match, so a second F6 row would shadow this one and the badge would fire the wrong handler.
        // That is the same rule the Alt+I / Alt+A / Alt+C branches below record, learned the hard way.
        //
        // On a LEDGER BOOK the vendor's F6 is MONTHLY (census 11.5): "Press F6 (Monthly) to view the monthly
        // summary" (help.tallysolutions.com/accounting-faq/), reached from Accounts Books > Ledger. Everywhere
        // else F6 stays the Receipt voucher. The two contexts are disjoint, so neither side is rebound.
        //
        // On Bills Receivable / Payable and Overdue Receivables / Payables the vendor's F6 is AGEING METHOD (census
        // 11.13 / 11.9, T2-24): "Press F6 (Ageing Method) to configure the report view as per ageing by bill dates
        // or by due dates and set the ageing windows." (help.tallysolutions.com/manage-receivables-outstanding-tally/).
        // Gated on IsReportContext — the exact condition OpenAgeingMethodPicker accepts — so the badge is never lit
        // over a column that would refuse it. The three contexts are disjoint (a ledger book is not a report page).
        if (IsLedgerBookPage)
            ButtonBar.Add(new ButtonBarItem("F6", "Monthly", OpenMonthlySummaryForLedgerBook, true));
        // Wave 10 review: OpenAgeingMethodPicker also refuses while the F6 ageing criteria are open (IV-305), so the
        // badge is dimmed there rather than lit over a door that refuses. It still says Ageing Method, not Receipt.
        // Wave 10 verifier: the same refusal holds on the F6 picker itself (a second F6 does not stack a second
        // picker), so the badge is dimmed there too. The enable test mirrors OpenAgeingMethodPicker's guards.
        else if (IsReportContext && Reports is { SupportsAgeingMethod: true })
            ButtonBar.Add(new ButtonBarItem("F6", "Ageing Method", OpenAgeingMethodPicker,
                CurrentScreen is not (Screen.AgeingCriteria or Screen.AgeingMethodPicker) && AgeingCriteria is null));
        else
            ButtonBar.Add(new ButtonBarItem("F6", "Receipt", () => OpenVoucherFromTypeKey(VoucherBaseType.Receipt), hasCompany));
        ButtonBar.Add(new ButtonBarItem("F7", "Journal", () => OpenVoucherFromTypeKey(VoucherBaseType.Journal), hasCompany));
        ButtonBar.Add(new ButtonBarItem("F8", "Sales", () => OpenVoucherFromTypeKey(VoucherBaseType.Sales), hasCompany));
        ButtonBar.Add(new ButtonBarItem("F9", "Purchase", () => OpenVoucherFromTypeKey(VoucherBaseType.Purchase), hasCompany));

        // Ctrl+L — mark the in-progress voucher Optional (only while entering a real voucher). v69 (census 5.7):
        // the stock/order entry screen is a real voucher too, and its ToggleOptional is live.
        var onVoucher = CurrentScreen is Screen.VoucherEntry or Screen.InventoryVoucherEntry;
        ButtonBar.Add(new ButtonBarItem("Ctrl+L", "Optional", ToggleOptional, onVoucher));
        // 🔴 THE "Ctrl+I / As Invoice" ROW IS GONE, AND ITS ABSENCE IS THE POINT (user ruling 17, 2026-09-06).
        // Ctrl+I is now More Details (census 14.4, added below); the item-invoice toggle answers to Ctrl+H
        // ONLY, with no alias. A button-bar row is a CLAIM ABOUT A KEYSTROKE, so leaving "Ctrl+I  As Invoice"
        // on screen after the key stopped doing that would be a false caption, not a cosmetic miss.
        //
        // It is DELETED rather than relabelled to "Ctrl+H  As Invoice", for a mechanical reason recorded in
        // this very method a few lines down (see the Alt+A branch): the shell's Fire()/hint lookup takes the
        // FIRST key match, so a second Ctrl+H row would shadow — or be shadowed by — Change Mode, and the two
        // do different things. One key, one row. Change Mode is the row that survives because its cycle is a
        // superset: As Voucher → Item Invoice → Accounting Invoice already reaches item-invoice mode on every
        // screen the deleted row was enabled on (IsChangeModeEntry ⊇ IsInvoiceableEntry).
        //
        // Ctrl+H — TallyPrime's one "Change Mode" picker: the invoice modes on Purchase/Sales, Single ⟷ Double
        // Entry on Contra/Payment/Receipt (G-6). Advertised only where there is another mode to change to.
        ButtonBar.Add(new ButtonBarItem("Ctrl+H", "Change Mode", ChangeMode, IsChangeModeEntry));
        // Ctrl+I — More Details (census 14.4): the vendor's per-instance optional-field panel. The vendor lists
        // this chord in the RIGHT BUTTON AREA, which is precisely this bar, so the button bar is not a
        // consolation affordance for it — it is where the reference product puts it.
        ButtonBar.Add(new ButtonBarItem("Ctrl+I", "More Details", OpenMoreDetails, CanOpenMoreDetails));
        // Alt+I / Alt+A — POS payment-mode toggle + tax analysis; enabled only on the POS Billing entry (slice 7).
        var onPos = CurrentScreen == Screen.PosBilling;
        // Alt+I is context-sensitive, and is emitted as EXACTLY ONE ROW for the same reason Alt+A below is: the
        // shell's Fire()/hint lookup takes the first key match, so a second Alt+I row would shadow this one and
        // the POS screen would advertise a verb that fires the wrong handler. On the Day Book the chord is the
        // vendor's INSERT VOUCHER (census row 5.5; "To insert a voucher in a report",
        // help.tallysolutions.com/tally-prime/keyboard-shortcuts-tally/); on POS it stays the tender-mode toggle.
        // The two contexts are DISJOINT — see RequestInsertVoucherAtHighlight for why that resolves the U-6 arm
        // without either side being rebound.
        // ENABLED on the exact predicate the door enforces (IV-31): the door refuses under a picker column, so the
        // badge is dimmed there too rather than advertising a verb that now returns NoVoucherHere.
        if (IsDayBookReport)
            ButtonBar.Add(new ButtonBarItem("Alt+I", "Insert Vch",
                () => RequestInsertVoucherAtHighlight(), !IsDayBookRowHidden));
        else
            ButtonBar.Add(new ButtonBarItem("Alt+I", "Payment Mode", TogglePosPaymentMode, onPos));
        // Alt+A is context-sensitive: on Outstandings it SETTLES the selected bills (Phase 10.11 S2 / VL-4), on
        // the Day Book it ADDS a voucher (WI-12), on POS it shows tax analysis.
        // Only ONE Alt+A row is emitted — the shell's Fire()/hint lookup takes the first key match, so a second
        // Alt+A would shadow this. BRANCH ORDER MIRRORS THE KEY DISPATCHER: Outstandings first, then the Day Book,
        // then POS. Get it wrong and the Outstandings page advertises "Tax Analysis" and fires the POS handler.
        if (IsOutstandingsScreen)
            ButtonBar.Add(new ButtonBarItem("Alt+A", "Settle Bills", OpenSettlementVoucherFromOutstandings, true));
        else if (IsDayBookReport)
            ButtonBar.Add(new ButtonBarItem("Alt+A", "Add Voucher", OpenAddVoucherFromReport,
                !IsDayBookRowHidden));   // same IV-31 rule as Alt+I above — the door refuses under a picker
        else
            ButtonBar.Add(new ButtonBarItem("Alt+A", "Tax Analysis", ShowPosTaxAnalysis, onPos));

        // W2-15 (row 5.4) — Alt+2 DUPLICATE. Advertised rather than key-only: a chord nobody can find is not a
        // feature, and this file's own Data-section comment states that rule. It is ENABLED on exactly the three
        // surfaces the chord bites on (`IsVoucherAlterTargetPage` — the live report page, the register drill, the
        // voucher-detail column) and DIMMED everywhere else, because an enabled badge that fires nothing is
        // register defect IV-31. The click runs the identical door the key runs, so the two cannot drift — the
        // same rule the Alt+C row above records after key and button once did different things.
        ButtonBar.Add(new ButtonBarItem("Alt+2", "Duplicate",
            () => RequestDuplicateHighlightedVoucher(), IsVoucherAlterTargetPage));

        // Census 4.17 (T2-9) — CONVERT MEMORANDUM, offered on the Memorandum Register and nowhere else.
        // 🔴 THE ROW IS ADDED CONDITIONALLY RATHER THAN DIMMED, and the asymmetry with Alt+2 above is deliberate.
        // Alt+2's badge is always present because its chord is bound app-wide and an absent badge would hide a live
        // key. This chord is bound ONLY on this one report (see the bare-`C` arm in MainWindow.OnKeyDown), so a
        // permanent badge would advertise a key that is genuinely dead on every other screen — register defect
        // IV-31, the very fault the Alt+2 comment cites. The badge and the key therefore appear and disappear
        // together, on the same predicate. Pinned by
        // `The_convert_badge_is_shown_on_the_register_and_absent_everywhere_else` (mutation-verified: replacing
        // this predicate with `true` reddens exactly that test and nothing else).
        if (IsMemorandumRegisterReport)
            ButtonBar.Add(new ButtonBarItem("C", "Convert Memo",
                () => RequestConvertHighlightedMemorandum(), true));


        // W2-14 (row 14.1) — Alt+G GO TO. Advertised for the same reason Alt+2 above is: a chord nobody can
        // find is not a feature, and this file already states that rule twice. Go To is worse than most in that
        // respect — it has no menu row and no screen of its own by design, so the badge is the ONLY thing that
        // tells an operator the chord exists. The click runs `ToggleGoTo`, the identical door the key runs, and
        // the badge is enabled on exactly the predicate that door enforces.
        ButtonBar.Add(new ButtonBarItem("Alt+G", "Go To", ToggleGoTo, CanOpenGoTo));

        // Create master + report quick-jumps (enabled once a company is open).
        // WI-1: the button runs the SAME dispatch as the Alt+C key (it previously bound ShowLedgerMaster
        // directly, so on the Manufacturing-Journal / BOM screens the key created a Stock Item while the button
        // created a Ledger — key and button advertised one shortcut and did two different things). The button
        // carries no focused field, so it opens the SCREEN's default master (CreateMasterFromButton) — but
        // still through the non-destructive route, so clicking it mid-voucher no longer discards the entry.
        // DEFECT 3: it is DISABLED while a create column is already open, where Alt+C is inert by design — an
        // enabled button captioned "Create Ledger" that does nothing is worse than an honestly dimmed one.
        // 🔴 ON A DASHBOARD Alt+C IS "CONFIGURE TILE", AND THE BADGE MUST SAY SO. The key tunnel routes Alt+C on
        // Screen.Dashboard to OpenDashboardTileConfig (MainWindow.axaml.cs), and this row had no Dashboard arm —
        // so the operator read an ENABLED badge saying "Alt+C  Create Ledger", pressed Alt+C and got the tile
        // configuration, then CLICKED the same badge and got the Ledger-creation master. Two doors for one
        // advertised chord doing two different things is register row IV-1's exact shape, and this file already
        // records the identical defect being fixed once before ("key and button advertised one shortcut and did
        // two different things", the WI-1 note below). The click now runs the SAME method the key runs, and the
        // enable predicate is the SAME condition that method enforces, so the two cannot drift.
        // ONE Alt+C row only — the shell's Fire()/hint lookup takes the first key match, so this is an if/else
        // and never two Adds. Locked by The_Alt_C_badge_on_a_dashboard_says_what_the_Alt_C_key_does.
        if (CurrentScreen == Screen.Dashboard)
            ButtonBar.Add(new ButtonBarItem("Alt+C", "Configure Tile", OpenDashboardTileConfig,
                Dashboard is { Tiles.Count: > 0, TileConfig: null }));   // the EXACT pair OpenDashboardTileConfig returns on
        else
            ButtonBar.Add(new ButtonBarItem("Alt+C", CreateMasterButtonLabel(), CreateMasterFromButton,
                hasCompany && !IsCreateOnTheFlyOpen));
        ButtonBar.Add(new ButtonBarItem("Scn", "Scenarios", ShowScenarioMaster, hasCompany));

        // W2-13a (census 14.5) — Ctrl+B BASIS OF VALUES. This is the row the Alt+A note below says was
        // deliberately absent: Ctrl+B was the Bill-Settlement badge until Phase 10.11 S2 removed the binding,
        // and the chord was left free precisely because in the reference product it is Basis of Values
        // (OutstandingsViewModel records that in its own remarks). It is now that, and nothing else.
        // ENABLED only where the open report can actually be re-scaled, and DIMMED everywhere else, because an
        // enabled badge that fires nothing is register defect IV-31.
        //
        // 🔴 `IsReportContext &&` IS THE HALF THIS ROW WAS MISSING, AND THE COMMENT HERE USED TO ASSERT IT WAS
        // NOT. It read "the key arm carries the identical guard" while the key arm required IsReportContext and
        // this row did not, so with an action menu up the key refused and the badge stayed LIT — clicking it
        // stacked a Basis-of-Values column over the modal menu. The predicate is now literally the one
        // OpenBasisOfValues enforces on its first two lines, which is the rule the Alt+I / Alt+A / Ctrl+J rows
        // below already follow: a badge is enabled on exactly what its own door accepts, never on more.
        ButtonBar.Add(new ButtonBarItem("Ctrl+B", "Basis of Values", OpenBasisOfValues,
            IsReportContext && Reports is { SupportsBasisOfValues: true }));

        // Ctrl+J EXCEPTION REPORTS — CONTEXT-SENSITIVE, and exactly ONE row is emitted.
        //
        // 🔴 THE SINGLE ROW IS LOAD-BEARING, NOT TIDINESS. The shell's Fire()/hint lookup takes the FIRST key
        // match, so a second Ctrl+J row would shadow this one and the badge would fire the wrong handler. W28 V3
        // added the Day Book arm as its own `if (IsDayBookReport) ButtonBar.Add(...)` block higher up and that is
        // EXACTLY what happened — on the Day Book the bar carried two Ctrl+J rows, the new enabled one and this
        // dimmed one. Caught by ExceptionReportsRegisterTests.The_Ctrl_J_badge_is_on_the_day_book_and_absent_on_
        // another_report, which is why that test asserts the ABSENCE half as well. It is now one if/else, the
        // same shape the Alt+I / Alt+A / Alt+C rows above use and for the same measured reason.
        //
        //   • Census 2.13 — on the CHART OF ACCOUNTS the chord opens the "Show Unused" filter panel.
        //   • Census 5.2 / 5.7 / 5.8 — on the DAY BOOK it opens the vendor's three exception registers
        //     (Optional / Cancelled / Post-Dated Vouchers).
        //
        // The two contexts are disjoint by construction (one needs Screen.ChartOfAccounts, the other needs
        // Reports bound with Kind == DayBook), so neither rebinds the other — the same resolution the key tunnel
        // uses for its two Ctrl+J arms. Each branch is enabled on exactly the predicate its own door enforces,
        // for the IV-31 reason the Ctrl+B row above spells out: an enabled badge that fires nothing is a defect.
        if (IsDayBookReport)
            ButtonBar.Add(new ButtonBarItem("Ctrl+J", "Exception Reports", OpenExceptionReportsPicker,
                !IsDayBookRowHidden));   // same IV-31 rule — the door refuses while a picker column is on top
        else
            ButtonBar.Add(new ButtonBarItem("Ctrl+J", "Exception Reports", OpenExceptionReports,
                IsChartOfAccountsScreen));
        // NOTE ON Ctrl+B (updated by W2-13a): Ctrl+B was the Bill-Settlement badge until Phase 10.11 S2 (register
        // row IV-5) removed the binding, and this note used to say there was deliberately no Ctrl+B row at all.
        // The chord now carries the verb the reference product puts on it — Basis of Values — and its row is
        // emitted ABOVE, guarded so it is only enabled where it fires. Settlement remains on the Alt+A row above
        // and is NOT reachable from Ctrl+B: the old destructive path is gone, not re-pointed.
        // "Outs" (not "O") — the bare-O key is bound to Import on the Gateway (RQ-28: a hint's letter must map
        // to the action that key actually triggers), so the Outstandings quick-button uses a non-key mnemonic
        // badge and is reached by click, never by a colliding "O" keystroke.
        // W-V2 (census 11.9): routed to the REPORT, not to the old page, so the bar and the menu row land an
        // operator on the same surface. Two doors to two different surfaces for one report is how a product ends
        // up with a printable copy and an unprintable copy of the same figures.
        ButtonBar.Add(new ButtonBarItem("Outs", "Outstandings", () => OpenReport(ReportKind.ReceivablesOutstanding), hasCompany));
        ButtonBar.Add(new ButtonBarItem("BRS", "Bank Recon", OpenBankReconciliation, hasCompany));
        ButtonBar.Add(new ButtonBarItem("Imp", "Import Stmt", OpenBankStatementImport, hasCompany));
        // Census 1.7 — these two quick-buttons are DOORS to the same two features the F11 → Accounting group
        // gates, so they close with it. Leaving them enabled would have made the gate cosmetic: the menu row
        // would vanish and one click on the bar would still open the report the company had switched off.
        // The F11 page calls BuildButtonBar through its onChanged hook, so the bar follows the tick live.
        // W-V2 (census 11.10): routed to the REPORT for the same reason "Outs" above is. The F11 Cost Centres
        // gate on the button is unchanged — it must stay, or the gate becomes cosmetic (the menu row vanishes
        // and one click on the bar still opens the report the company switched off).
        ButtonBar.Add(new ButtonBarItem("C", "Cost Centres", () => OpenReport(ReportKind.CostCentreBreakup),
            hasCompany && CostCentresFeatureOn));
        // W-Y4 (census 11.11): routed to the REPORT for the same reason "Outs" and "C" above are, and the F11
        // Interest Calculation gate on the button is unchanged. It now reads the named property rather than
        // re-inlining `Company?.EnableInterestCalculation != false`, so the button, the menu row and the saved-view
        // gate are one expression. 🔴 This button is the THIRD door onto this report (menu row, this bar, and
        // Alt+K) and it was the one a route-grep nearly missed: re-pointing the menu row alone would have left one
        // click on the bar opening the superseded page, so the same figures would have had a printable copy and an
        // unprintable copy depending on which door the operator used.
        ButtonBar.Add(new ButtonBarItem("Int", "Interest", OpenInterestCalculationReport,
            hasCompany && InterestCalculationFeatureOn));
        ButtonBar.Add(new ButtonBarItem("SS", "Stock Summary", () => OpenReport(ReportKind.StockSummary), hasCompany));
        ButtonBar.Add(new ButtonBarItem("B", "Balance Sheet", () => OpenReport(ReportKind.BalanceSheet), hasCompany));
        ButtonBar.Add(new ButtonBarItem("P", "Profit & Loss", () => OpenReport(ReportKind.ProfitAndLoss), hasCompany));
        ButtonBar.Add(new ButtonBarItem("T", "Trial Balance", () => OpenReport(ReportKind.TrialBalance), hasCompany));
        ButtonBar.Add(new ButtonBarItem("D", "Day Book", () => OpenReport(ReportKind.DayBook), hasCompany));

        // 🔴 BOTH SHARE BADGES ARE GATED ON IsShareablePage, NOT IsPrintablePage, AND THAT IS A CORRECTION.
        //
        // Both rows read `IsPrintablePage` — the same wrong predicate `OpenShareMenu` was corrected off (see
        // IsShareablePage). Printability carries a third arm, TopMasterExportSource(), so it is TRUE on every
        // master list (Chart of Accounts, Groups, Godowns, Units, …) and NEITHER share channel can build a
        // document from one: OpenEmailCompose and OpenWhatsAppShare each fall through their two branches and
        // return. So on a master list both badges rendered ENABLED, in their normal colour, and clicking either
        // did nothing at all — the dead-affordance class ruling 21 and IV-31 both settle against ("an enabled
        // badge that fires nothing is a defect"), left live three lines from the new predicate.
        //
        // The measured argument that protects the BARE M / W KEY arms does not reach here, and the difference is
        // worth stating because it is why this is not a one-line copy of that decision: a key arm that matches and
        // no-ops changes what an unclaimed letter would otherwise fall through to (type-ahead on a data-driven
        // column), so re-gating it is a behaviour change on a keystroke. A badge has no fall-through — its gate IS
        // its IsEnabled — so narrowing it removes an affordance that lies and takes nothing away.
        //
        // M — E-Mail (RQ-25/26): compose an offline .eml / mailto for the current report or drilled invoice.
        // Nothing is sent.
        ButtonBar.Add(new ButtonBarItem("M", "E-Mail", OpenEmailCompose, IsShareablePage));
        // W — Share via WhatsApp (census row 14.10): the SECOND CHANNEL on the same share seam as M, on the same
        // gate. Nothing is sent: the document is saved and a prepared wa.me link is handed
        // to the OS. 🔴 The W chord is INVENTED (the vendor nests WhatsApp under its own Alt+M share point) —
        // recorded in docs/invented-vs-cloned.md as IV-64. This note used to add "and our M is already spent";
        // that was false — the vendor's chord is Alt+M and Alt+M is unclaimed here (the M arm in the key tunnel
        // excludes Alt), so W was chosen, not forced. See the corrected IV-64 row.
        ButtonBar.Add(new ButtonBarItem("W", "WhatsApp", OpenWhatsAppShare, IsShareablePage));
        // SMTP — capture the outgoing-mail server profile (RQ-27; no password, nothing sent). Company-scoped.
        ButtonBar.Add(new ButtonBarItem("SMTP", "SMTP Settings", OpenSmtpSettings, hasCompany));

        // Alt+Y — Data (Backup / Restore; the R-7 carve-out). A quick door to the data-safety menu from anywhere,
        // alongside the Gateway → Data cascade. Bare Y is already Export Data on the Gateway root, so this one is
        // Alt-modified and the badge says so.
        // 🔴 ENABLED WITH NO COMPANY OPEN (A12 review w6, F4). It was gated on hasCompany, which left the badge
        // greyed on exactly the screen a machine that has lost its only book lands on — while the column it opens
        // offers Restore there (BuildDataColumn), and restore with nothing open is the case backup exists for.
        ButtonBar.Add(new ButtonBarItem("Alt+Y", "Data", ShowDataMenu, true));

        // F11 Features → the company GST (Statutory) configuration page (slice 4c).
        ButtonBar.Add(new ButtonBarItem("F11", "Features", ShowGstConfig, hasCompany));
        // F12 Configure — CONTEXT-SENSITIVE, and now advertised only where it acts (ruling 21's dead-knob gate).
        // See CanConfigureCurrentScreen for the four arms and for why disabling the row is also correct for the key.
        ButtonBar.Add(new ButtonBarItem("F12", "Configure", F12Configure, CanConfigureCurrentScreen));
    }
}
