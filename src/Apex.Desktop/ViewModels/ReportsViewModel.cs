using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Apex.Desktop.ViewModels;

/// <summary>
/// A CST declaration-form option for the <i>Set/Alter Form No.</i> picker (census 15.6). A <c>null</c>
/// <see cref="Value"/> is the "no form" entry, which REMOVES the whole block from the voucher — an operator
/// who marked the wrong transaction must be able to unmark it, and the only alternative would be leaving a
/// wrong Form C on a transaction for ever.
/// </summary>
public sealed class CstFormTypeOption
{
    public CstDeclarationForm? Value { get; init; }
    public string Display { get; init; } = string.Empty;
}

/// <summary>The report kinds surfaced in the reports viewer — the four Phase-1 accounting reports, the
/// nine Phase-3 inventory reports (slice 3.4b), and the three Phase-4 GST reports (slice 4d).</summary>
public enum ReportKind
{
    TrialBalance,
    BalanceSheet,
    ProfitAndLoss,
    DayBook,

    // ---- W28 V3: the Day Book's three EXCEPTION REPORTS (census 5.2(c), 5.7(c), 5.8) ----
    // Reached with Ctrl+J on the Day Book. The vendor names the set outright — "The Exception Reports available
    // in the Day Book in TallyPrime are of Optional Vouchers, Cancelled Vouchers, and Post-Dated Vouchers"
    // (help.tallysolutions.com/tally-prime/accounting-financial-reports/day-book-tally/). Exactly three; no
    // fourth is invented. Each is the Day Book filtered by one flag, over the shared ExceptionVouchers engine so
    // a register can never disagree with the Day Book the operator pressed Ctrl+J on.
    OptionalVouchersRegister,
    CancelledVouchersRegister,
    PostDatedVouchersRegister,

    // ---- inventory reports (slice 3.4b) ----
    StockSummary,
    GodownSummary,
    StockItemMovement,
    ReceiptNoteRegister,
    DeliveryNoteRegister,
    RejectionRegister,
    PhysicalStockRegister,
    OrderRegister,
    ReorderStatus,

    // ---- batch reports (Phase 6 Cluster 1 — Reports → Inventory Books → Batch) ----
    Batchwise,
    BatchAgeAnalysis,

    // ---- price list report (Phase 6 slice 5 — Reports → Inventory Books → Price List; RQ-31) ----
    PriceList,

    // ---- GST reports (slice 4d) ----
    TaxAnalysis,
    Gstr1,
    Gstr3b,

    // ---- statements reports (RQ-5 part 1 — Reports → Statements) ----
    CashFlow,
    FundsFlow,
    RatioAnalysis,

    // ---- exception reports (RQ-5 part 2 — Reports → Exception Reports) ----
    NegativeStock,
    NegativeCashBank,
    MemorandumRegister,
    ReversingJournalRegister,
    /// <summary>Census 11.13 — the open receivable bills whose due date has passed as of the report date
    /// (vendor: "Alt+G (Go To) &gt; Overdue Receivables", help.tallysolutions.com/manage-receivables-outstanding-tally/).</summary>
    OverdueReceivables,
    /// <summary>Census 11.13 — the payable twin of <see cref="OverdueReceivables"/> ("Alt+G (Go To) &gt; Overdue Payables").</summary>
    OverduePayables,

    // ---- POS (Phase 6 slice 7 — RQ-44): the day-close tender view of POS-flagged Sales vouchers (DP-6). ----
    PosRegister,

    // ---- Job Work (Phase 6 slice 8 — RQ-51): the four Job Work registers (Reports → Job Work Reports). ----
    JobWorkInOrderBook,
    JobWorkOutOrderBook,
    MaterialInRegister,
    MaterialOutRegister,

    // ---- Statutory TDS/TCS exception & outstanding reports (Phase 7 slice 8; R1–R9) ----
    // Reports → Statutory Reports → TDS Reports / TCS Reports. Pure read-only projections over the posted
    // TdsLineTax/TcsLineTax withholdings + recorded challans (no schema); surfaced through the wide statutory grids.
    TdsOutstanding,
    TdsNotDeducted,
    TdsInterest,
    TdsNatureSummary,
    TcsOutstanding,
    TcsNotCollected,
    TcsInterest,
    TcsNatureSummary,
    LedgersWithoutPan,

    // ---- Payroll presentation reports (Phase 8 slice 8; RQ-16; catalog §14) ----
    // Reports → Payroll Reports, gated on Payroll. Pure projections over the same PayrollComputationService the
    // payroll voucher posts (no schema, no new persisted data): the Payslip (a single-employee detail + PDF via the
    // PayslipPdf writer) and the four wide tabular reports (Pay Sheet / Payroll Register / Attendance Register /
    // Payment Advice) rendered through a shared dynamic payroll matrix so every figure reconciles to the books.
    Payslip,
    PaySheet,
    PayrollRegister,
    AttendanceRegister,
    PaymentAdvice,

    // ---- W2-12: the report families of census rows 11.6 / 11.7 / 11.8 ----
    // Reports → Account Books → Registers: the five accounting registers (11.6). Each opens MONTH-WISE and
    // drills to that month's voucher-wise listing — a register is NOT a filtered Day Book, and building one
    // that way is the trap this row sat on for three census passes.
    SalesRegister,
    PurchaseRegister,
    JournalRegister,
    CreditNoteRegister,
    DebitNoteRegister,

    // Reports → Account Books → Groups (11.7). Both are scoped to one group, picked from a cascade column.
    GroupSummary,
    GroupVouchers,

    // The Ledger Monthly Summary — census T1-32, the level the whole Account Books family was missing.
    // It is Group Summary's documented drill target (group → ledger → MONTHLY SUMMARY → vouchers), which is
    // why it lands with 11.7 rather than waiting for 11.5: a flat group→ledger→voucher jump would have
    // shipped 11.5's defect a second time.
    LedgerMonthlySummary,

    // Reports → Statements of Accounts → Statistics (11.8).
    Statistics,

    // ---- Wave 7 D1: Banking documents (census rows 8.4 / 8.7) ----
    // Transactions → Banking. Both are ReportKinds rather than bespoke page Screens ON PURPOSE: a page Screen
    // leaves the report context null, and that single fact switches off Ctrl+P, export, F2 period, F12 config,
    // Alt+F12 sort/filter and Alt+K saved views at once — the defect that hollowed out rows 8.1, 11.9, 11.10
    // and 11.11 (docs/full-clone-census.md:612). A banking document that cannot be PRINTED is not a document.

    /// <summary>help.tallysolutions.com/print-cheques/, "Cheque Printing Report" — the cheques pending for
    /// printing on a bank, drilling to the paying voucher where Ctrl+P inks the leaf.</summary>
    ChequePrinting,

    /// <summary>help.tallysolutions.com/payment-advice/ — the advices for payments made to SUPPLIERS. Distinct
    /// from <see cref="PaymentAdvice"/>, which is the payroll bank advice for EMPLOYEES; the two are different
    /// documents for different counterparties and must not be conflated.</summary>
    SupplierPaymentAdvice,

    // ---- Wave J2: the rest of the banking documents (census rows 8.5 / 8.6) ----

    /// <summary>help.tallysolutions.com/cheque-register/ and
    /// help.tallysolutions.com/docs/te9rel65/Banking/Cheque_Register.htm — one row per cheque BOOK with the six
    /// status counts, drilling to the leaf list.</summary>
    ChequeRegister,

    /// <summary>The leaf-by-leaf half of the Cheque Register ("View More Details in Cheque Register"): one row
    /// per cheque number, showing which bucket it falls in and, when it has been issued, the paying voucher.</summary>
    ChequeRegisterDetail,

    /// <summary>help.tallysolutions.com/deposit-slips/ — the bank pay-in slip, in the vendor's two modes (Cash
    /// Deposit Slip and Cheque Deposit Slip), switched on F5.</summary>
    DepositSlip,

    /// <summary>help.tallysolutions.com/e-payments-report/ (census row 8.10) — the electronic payments waiting to
    /// go to the bank, in the vendor's sections, with Ctrl+A exporting the payment-instruction file.</summary>
    EPayments,

    // ---- W7-D2: the PF statutory forms beyond the ECR (census row 7.20) ----
    // Reports → Statutory Reports → Payroll → Provident Fund. Pure re-presentations of the SAME PfEcr projection
    // the ECR and the challan come from (Apex.Ledger/Reports/PfStatutoryForms.cs) — no new PF arithmetic. Forms 3A
    // and 6A run over the 1-Mar…28/29-Feb CURRENCY PERIOD (not the financial year); Forms 5, 10 and 12A are
    // monthly. Read PfStatutoryForms' type doc before changing any column: several print deliberately blank.
    PfForm3A,
    PfForm5,
    PfForm6A,
    PfForm10,
    PfForm12A,

    // ---- W7-D2: the ESI statutory forms beyond the monthly contribution file (census row 7.21) ----
    // Reports → Statutory Reports → Payroll → Employee State Insurance. Form 3 is monthly (Reg. 14); Forms 5
    // (Reg. 26) and 6 (Reg. 32(1)) run over the Apr–Sep / Oct–Mar CONTRIBUTION PERIOD.
    EsiForm3,
    EsiForm5,
    EsiForm6,

    // ---- W-J1: the five payroll reports of census rows 7.22–7.26 (added by user ruling 19 because they had no
    // census row at all). Every one is a REPORT over payroll data this product already computes — none needs
    // storage and none computes a new figure. ----

    /// <summary>Census 7.22 — the Attendance <b>Sheet</b>: the fixed four-figure per-employee summary (days
    /// present / days absent / units produced / overtime),
    /// help.tallysolutions.com/tally-prime/payroll-reports/attendance-sheet-payroll/.
    /// 🔴 <b>NOT <see cref="AttendanceRegister"/> (row 7.15)</b>, which is the wide per-type matrix. The vendor
    /// publishes the two on separate pages and folding them is the trap row 7.22 exists to close.</summary>
    AttendanceSheet,

    /// <summary>Census 7.23 — Pay Head Employee Breakup: ONE employee, group-wise across their pay heads,
    /// help.tallysolutions.com/tally-prime/payroll-reports/pay-head-employee-breakup-tally/.</summary>
    PayHeadEmployeeBreakup,

    /// <summary>Census 7.24 — Employee Pay Head Breakup: ONE pay head, across all employees,
    /// help.tallysolutions.com/tally-prime/payroll-reports/payroll-employee-pay-head-breakup-tally/. The transpose
    /// of <see cref="PayHeadEmployeeBreakup"/>, over the same engine so neither can answer for the other.</summary>
    EmployeePayHeadBreakup,

    /// <summary>Census 7.25 — Payroll Statutory Summary: the payable/paid roll-up OVER the PF/ESI/PT computations
    /// (rows 7.10/7.11/7.12 ship those),
    /// help.tallysolutions.com/tally-prime/payroll-statutory-reports/payroll-statutory-summary-tally/.</summary>
    PayrollStatutorySummary,

    /// <summary>Census 7.26 — the per-employee Income Tax Computation in Form 16 shape,
    /// help.tallysolutions.com/tally-prime/payroll-income-tax-reports/tax-computation-tally/. Reads the SAME
    /// annual computation that backs Form 16 Part B; it computes no tax of its own.</summary>
    IncomeTaxComputation,

    // ---- W-K1: the inventory costing & tracking reports of census rows 9.8 / 9.7 / 9.6 ----
    // Every one is a ReportKind rather than a bespoke page Screen ON PURPOSE — a page Screen leaves the report
    // context null and switches off Ctrl+P, export, F2 period, F12 config, Alt+F12 sort/filter and Alt+K saved
    // views all at once (docs/full-clone-census.md:612). Reports an operator cannot print or export are the
    // hollowed-out shape rows 8.1/11.9/11.10/11.11 were caught in.

    /// <summary>Census 9.8 — <b>Purchase Bills Pending</b>: Receipt Notes netted against Purchase invoices by
    /// Tracking No., in the vendor's two sections "Goods Recd. but Bills not Recd." and "Bills Recd. but Goods
    /// not Recd.", help.tallysolutions.com/purchase-order-tally/.</summary>
    PurchaseBillsPending,

    /// <summary>Census 9.8 — <b>Sales Bills Pending</b>: the Delivery Note ↔ Sales twin of
    /// <see cref="PurchaseBillsPending"/>, help.tallysolutions.com/sales-order-tally/.</summary>
    SalesBillsPending,

    /// <summary>Census 9.7 — <b>Stock Item Cost Analysis</b>: per item, Cost (Expense) / Revenue (Income) /
    /// Balance at Cost / Profit-Loss over its cost tracking numbers,
    /// help.tallysolutions.com/tally-prime/inventory/track-item-cost-tally/.</summary>
    StockItemCostAnalysis,

    /// <summary>Census 9.7 — <b>Stock Group Cost Analysis</b>: the same four columns rolled up to the stock
    /// group.</summary>
    StockGroupCostAnalysis,

    /// <summary>Census 9.7 — <b>Cost Track Break-up</b>: one row per (item, cost tracking number), the finest
    /// grain the feature has.</summary>
    CostTrackBreakup,

    /// <summary>Census 9.6 — <b>Job Work Analysis</b>: per job/project (a cost centre a godown designates), the
    /// Revenue (Income) and Cost (Expenses) lines and the Nett Profit/Loss,
    /// help.tallysolutions.com/job-costing-tally/.</summary>
    JobWorkAnalysis,

    // ---- W-N1: State VAT & Central Sales Tax, for the goods GST never absorbed (census 15.5 / 15.6) ----
    // All three are ReportKinds rather than bespoke page Screens ON PURPOSE — a page Screen leaves the report
    // context null and switches off Ctrl+P, export, F2 period, F12 config, Alt+F12 sort/filter and Alt+K saved
    // views at once (docs/full-clone-census.md:612). A statutory working paper an operator cannot print is not
    // a working paper.

    /// <summary>Census 15.5 — <b>VAT Computation</b>, the vendor's <i>Particulars of Computation Details</i>
    /// (help.tallysolutions.com/tally-prime/reports/vat-particulars-computation-tally/): Sales and Purchases
    /// split local/inter-State × taxable/exempt, the net VAT position and CST Payable.
    /// 🔴 The tax on it is COMPUTED, not posted — see <see cref="Apex.Ledger.Reports.VatComputation"/>. The ~30
    /// state return FORMS are a separate half of row 15.5 and are deliberately not built.</summary>
    VatComputation,

    /// <summary>Census 15.6 — <b>Forms Receivable</b>: the CST declaration forms this dealer is waiting to
    /// receive from customers against inter-State sales,
    /// help.tallysolutions.com/tally-prime/reports/forms-receivables-tally/.</summary>
    CstFormsReceivable,

    /// <summary>Census 15.6 — <b>Forms Issuable</b>: the mirror image, the forms this dealer owes its
    /// suppliers against inter-State purchases,
    /// help.tallysolutions.com/tally-prime/reports/forms-issuables-tally/.</summary>
    CstFormsIssuable,

    // ---- W-V2: the five reports RE-HOMED off dedicated page Screens (census 11.9 / 11.10 / 11.11 / 7.13 / 7.14)
    //
    // Each of these already shipped, correctly computed, on its own bespoke page Screen — and a page Screen leaves
    // the report context null, which switches off Ctrl+P print, Ctrl+E export, F2/Alt+F2 period, F12 configuration,
    // Alt+F12 sort/filter and Alt+K saved views ALL AT ONCE (docs/full-clone-census.md:612). That is six gestures
    // off per report, and it is why these five rows sat at PARTIAL for several census passes with nothing actually
    // wrong with their arithmetic.
    //
    // ⚠️ SIX OFF IS NOT SIX BACK, AND THIS COMMENT IS THE ONE A READER MEETS FIRST, SO IT SAYS SO HERE. The count
    // above is what the page Screen SWITCHED OFF — a measurement, and it stands. What the re-home HANDS BACK is
    // four and a half: Ctrl+P, Ctrl+E, F2/Alt+F2 and Alt+K in full, plus the PERIOD half of F12. The three F12
    // display knobs do not act on these kinds and are hidden (SupportsHideZeroBalances and its two siblings), and
    // Alt+F12 says out loud that it cannot act. Both of those are correct behaviour and both make the count
    // SMALLER. The full derivation is at the re-homed builders' banner further down this file.
    //
    // 🔴 THEY RENDER THROUGH THE SHARED DYNAMIC MATRIX (IsWideMatrixReport → IsPayrollMatrix), NOT THROUGH A NEW
    // BESPOKE GRID, AND THE REASON IS THE EXPORT AND THE PRINT. A report re-homed onto a bespoke grid GAINS a
    // blank export header row and a blank printed header band — worse than the dedicated Screen it replaced.
    //
    // THE TWO CAPTION HELPERS, NAMED SO A READER CAN CHECK THIS, AND THE FIGURES RE-COUNTED AT HEAD:
    //   • EXPORT — ReportTabularProjector.HeadersFor(ReportKind) (src/Apex.Desktop/Services/, the switch under
    //     BuildColumns). It maps 16 kinds; ReportKind has 93 members; every unmapped kind falls to
    //     `Array.Empty<string>()`, i.e. blank captions. 16 of 93.
    //   • PRINT — ReportPrintProjector.BuildColumns(ReportsViewModel). It has NO per-kind caption table at all:
    //     an accounting report gets Particulars/Debit/Credit or Particulars/Amount, and every OTHER kind gets a
    //     hardcoded "Particulars" followed by `new PrintColumn(string.Empty, …)` for each remaining cell. Zero
    //     non-accounting kinds carry real printed captions.
    //
    // ⚠️ AN EARLIER DRAFT OF THIS BLOCK POINTED AT A SYMBOL CALLED `ReportColumnCaptions` "for the same argument
    // stated once". THAT SYMBOL DOES NOT EXIST ANYWHERE IN src/ — the reference was unresolvable, which on a
    // branch whose measured failure mode is unverifiable claims is the same defect one layer in. It is replaced
    // above by the two helpers that are really there.
    //
    // The matrix's column band, by contrast, is a live list that both ReportTabularProjector.ProjectPayrollMatrix
    // and ReportPrintProjector.ProjectPayrollMatrix read directly, so screen, export and print take their captions
    // from ONE source and cannot drift apart.

    /// <summary>Census 11.9 — <b>Bills Receivable</b>: the open bills of every bill-by-bill debtor, with each
    /// bill's due date, pending amount, overdue days and ageing bucket.
    /// help.tallysolutions.com/tally-prime/analysis-verification/outstandings-tally/ (the vendor calls this
    /// side the <i>Pending Bills Receivables Summary</i>).</summary>
    ReceivablesOutstanding,

    /// <summary>Census 11.9 — <b>Bills Payable</b>: the creditor-side mirror of
    /// <see cref="ReceivablesOutstanding"/>, over the same projection with the party nature flipped.</summary>
    PayablesOutstanding,

    /// <summary>Census 11.9 — <b>Ledger Outstandings</b>: one party ledger's open bills and On Account money, aged on
    /// F6. Scoped by the shell's ledger id. Vendor route: "Gateway of Tally &gt; Display More Reports &gt; Statements of
    /// Accounts &gt; Outstandings &gt; Ledger" (help.tallysolutions.com/manage-receivables-outstanding-tally/).</summary>
    LedgerOutstandings,

    /// <summary>Census 11.9 — <b>Group Outstandings</b>: every ledger under one group with its Debit / Credit
    /// closing, open-bill count and overdue part, plus the ageing. Scoped by the shell's group id. Vendor route:
    /// "... &gt; Statements of Accounts &gt; Outstandings &gt; Group" (the same page).</summary>
    GroupOutstandings,

    /// <summary>Census 11.10 — <b>Category Summary</b>: the total allocated amount per cost category.</summary>
    CostCategorySummary,

    /// <summary>Census 11.10 — <b>Cost Centre Break-up</b>: every centre's own and rolled-up totals, indented
    /// depth-first inside its category.</summary>
    CostCentreBreakup,

    /// <summary>Census 11.10 — <b>Ledger Break-up</b>: per cost centre, the amount allocated to it split by the
    /// ledger its line posts to.
    /// 🔴 <b>THIS KIND IS THE ROUTE IN FOR A REPORT THAT SHIPPED WITH NO CALLER AT ALL.</b>
    /// <c>CostReports.BuildLedgerBreakup</c> has been implemented and unit-tested since Phase 2 with <b>zero</b>
    /// production callers — this project's own canonical example of unreachable delivered code, cited by name in
    /// seven separate source comments. Nothing about the engine needed fixing; it simply had no door.</summary>
    CostCentreLedgerBreakup,

    /// <summary>
    /// Census 11.10 — <b>Cost Centre Monthly Summary</b>: for ONE cost centre, the month-wise income and expense
    /// allocated to it with the cumulative closing balance carried down the column.
    ///
    /// <para><b>Vendor-attested</b> at
    /// <c>help.tallysolutions.com/tally-prime/financial-controlling/cost-centre-or-profit-centre-tally/</c>
    /// (opened by content 2026-10-13): <i>"You can view the monthly breakup of income and expense details along
    /// with the closing balance for the selected Cost Centre."</i> The census recorded this as absent "because
    /// that primitive does not exist (T1-32)" — <see cref="Apex.Ledger.Reports.CostCentreMonthlySummary"/> is
    /// that primitive.</para>
    ///
    /// <para>🔴 <b>It renders on the ACCOUNTING two-column grid, NOT on the wide matrix the other three
    /// 11.10 reports use, and that is a reachability decision rather than a styling one.</b> The wide matrix has
    /// no row selection and no Enter handler at all, so a report hosted there cannot be drilled, cannot be
    /// Ctrl+J'd and cannot be navigated by keyboard — and this report's own shape (month | Dr | Cr | running
    /// closing) is exactly <see cref="LedgerMonthlySummary"/>'s, which the Dr/Cr grid already renders. Putting it
    /// on the matrix would have shipped the vendor's figures on a surface where the vendor's own
    /// <i>"Select the required month and press Enter"</i> gesture is physically impossible.</para>
    /// </summary>
    CostCentreMonthlySummary,

    /// <summary>Census 11.11 — <b>Budget Variance</b>: per budget line, Budget / Actual / Variance and the
    /// variance percentage, over the posted vouchers in the budget's own period.
    /// 🔴 <b>A KNOWN DIVERGENCE, LABELLED RATHER THAN HIDDEN.</b> The vendor has no dedicated Budget Variance
    /// screen at all: its budget comparison is <b>F10 (Budget Variance)</b> taken ON an existing report, which
    /// adds a budget column beside the actuals. Verified by content at help.tallysolutions.com/budgets-tally/,
    /// quoted rather than paraphrased because the paraphrase is where this comment previously drifted — the page
    /// says <i>"You can view the Budget Variance report from Trial Balance, Group Summary, and Monthly
    /// Summary"</i> and, for the chord itself, <i>"Press F10 (Budget Variance) &gt; select the budget from the
    /// List of Budgets"</i>. (The chord is stated on the Trial Balance and Group Summary routes; the page names
    /// Monthly Summary as a third surface without repeating the keystroke there, so do not assert F10-on-Monthly
    /// Summary as sourced.) Re-homing our page onto ReportKind gives it
    /// print, export and the report parameters it never had, but it does NOT make the surface itself
    /// vendor-shaped, and this row must not be graded as though it did.
    /// <para>🔴 The wave-28 gap analysis named this chord <b>Alt+B</b>. That is the Tally.ERP 9 button; the
    /// TallyPrime page says F10. Recorded here so the eventual F10-on-Trial-Balance slice does not inherit the
    /// wrong key from the analysis.</para></summary>
    BudgetVariance,

    /// <summary>Census 7.13 — the <b>Gratuity Provision</b> register: per employee, join date, completed years,
    /// vested flag, Basic + DA and the accrued provision as at the report date, with the prior posted provision
    /// and the delta still to post. Payment of Gratuity Act 1972; the 15/26 accrual the voucher itself posts, so
    /// the register reconciles to the Gratuity Provision ledger by construction.</summary>
    GratuityProvisionRegister,

    /// <summary>Census 7.14 — the <b>Statutory Bonus</b> register: per employee, eligibility, actual Basic + DA,
    /// the §12-capped base, the applied rate and the annual bonus for the accounting year containing the report
    /// date. Payment of Bonus Act 1965.</summary>
    BonusRegister,

    // =============================================== W-Y4: three MORE reports re-homed off dedicated page Screens
    //
    // The W-V2 block above moved five of them and the pattern it established is the one these three follow, line
    // for line: a ReportKind member, an IsWideMatrixReport entry, a builder that declares its OWN column band and
    // calls the SAME pure engine the page called, a persisted token, an ER-13 gate decision, and a menu row routed
    // through OpenReport. Nothing below re-implements any arithmetic.
    //
    // 🔴 WHY THESE THREE AND NOT THE OTHER ~27. The gesture the re-home hands back that matters most is F2/Alt+F2,
    // and a report whose figures do not MOVE when the period moves gains a dead knob instead of a live one. All
    // three engines below take (Company, from, to) and nothing else, so the report window is the whole of their
    // parameterisation and F2 acts on every figure. The dedicated screens that are driven by a GSTR-2B snapshot
    // picker, by a three-section layout the two-band matrix cannot hold, or by nothing at all (the e-Invoice /
    // e-Way status listing is not period-scoped) are deliberately NOT converted here — see the refusals recorded
    // with this slice. Converting one of those would hand it a period knob that silently does nothing, which is
    // the defect the F12-display-knob trio was already fixed for once.

    /// <summary>
    /// Census 11.11 — <b>Interest Calculation</b>: each interest-enabled ledger's accrued interest over the report
    /// window (principal and its side, rate, day count, interest), per open bill where the ledger carries a
    /// post-due block, plus the total. Projects <c>Apex.Ledger.Reports.InterestCalculation</c>, the same engine the
    /// dedicated <see cref="Screen.InterestReport"/> page projected.
    /// </summary>
    InterestCalculation,

    /// <summary>
    /// The <b>TDS Challan Reconciliation</b> (census area 6): per income-tax section, the tax deducted, the tax
    /// deposited by ITNS-281 challan, whether the two tie and what remains payable. Projects
    /// <c>Apex.Ledger.Reports.ChallanReconciliation</c> — the same engine the dedicated
    /// <see cref="Screen.ChallanReconciliation"/> page projected.
    /// </summary>
    TdsChallanReconciliation,

    /// <summary>
    /// The <b>TCS Challan Reconciliation</b> (census area 6): the collector's mirror of
    /// <see cref="TdsChallanReconciliation"/>, keyed by §206C collection code rather than by section. Projects
    /// <c>Apex.Ledger.Reports.TcsChallanReconciliation</c>.
    /// </summary>
    TcsChallanReconciliation,

    // ---- W-BJ (census 11.16 / 12.1 / 6.12): the two ANNUAL GST returns, re-homed off their dedicated page
    // Screens. Both are VENDOR-ATTESTED to carry the report period control, which is the gesture the page
    // Screen switched off: help.tallysolutions.com/tally-prime/gstr-9-9c/file-gstr-9-tally/ (opened by content
    // 2026-10-18) says "Press F2 (Period) and set it to the relevant financial year." and, for the export leg,
    // "Press F2 (Period) to select the period for which you want to export GSTR-9 data."; the GSTR-9C page
    // help.tallysolutions.com/file-gstr-9c-tally/ (same date) carries the identical sentence "Press F2 (Period)
    // and set it to the relevant financial year." So this is a fidelity fix, not a convenience: on a dedicated
    // page Screen the shell's report context is null and F2 does nothing at all.

    /// <summary>
    /// The <b>Form GSTR-9 annual return</b> (census 6.12): Parts II–VI — Table 4 (outward + inward-RCM tax
    /// payable), Table 5 (exempt / nil / non-GST and total turnover), Table 6 (ITC availed), Table 7 (ITC
    /// reversed by rule), Table 8 (ITC reconciliation 8A / 8B / 8D), Table 9 (tax paid through ITC vs cash) and,
    /// in the matrix's SECOND band, Table 17 (the outward HSN summary). Projects
    /// <c>Apex.Ledger.Reports.Gstr9</c> — the same engine the dedicated <c>Screen.Gstr9Report</c> (since removed) page
    /// projected, over the same financial-year window.
    /// </summary>
    Gstr9AnnualReturn,

    /// <summary>
    /// Wave 16 track la (census 6.12 O1-O4, IV-458..IV-462) — <b>GST Annual Computation</b>, the drill-down surface
    /// that feeds GSTR-9: overall summary → monthly summary → voucher register → voucher, and the HSN/SAC summary
    /// with its F5 Summary View / Registration Period View and one row per rate. One kind for every level; the
    /// level a column shows is its <see cref="GstAnnualComputationDrill"/>.
    /// </summary>
    GstAnnualComputation,

    /// <summary>
    /// The <b>Form GSTR-9C reconciliation statement</b> (census 6.12): Part A Table 5 (books turnover → return
    /// turnover → unreconciled), Part III Tables 9–11 (tax per return vs tax per books → unreconciled tax) and
    /// Part B Table 12 (ITC per books → net ITC per GSTR-9 → unreconciled). Projects
    /// <c>Apex.Ledger.Reports.Gstr9c</c> — the same engine the dedicated <c>Screen.Gstr9cReport</c> (since removed) page
    /// projected.
    ///
    /// <para>🔴 <b>Each reconciliation carries all THREE of its lines, never the difference alone</b>, for the
    /// reason the page's own export comment gives: ₹0 unreconciled is a clean tie, and it is also what you get
    /// when both sides failed to build, and a reviewer must be able to tell which.</para>
    /// </summary>
    Gstr9cReconciliation,

    /// <summary>
    /// <b>Credit Notes against Purchases</b> (census 6.12, T2-179 / T2-166 purchase limb; wave 15, track ka, IV-439) —
    /// OURS: the one-time finder for LEGACY §34 credit notes linked to a purchase original, each with its GSTR-3B
    /// 3.1(a) / 3.1(c), books-turnover and GSTR-9C 5R effect over the annual-return window, so the 5R such a note
    /// leaves is explained note by note. Projects <c>Apex.Ledger.Reports.CreditNotesAgainstPurchases</c>.
    /// </summary>
    CreditNotesAgainstPurchases,

    /// <summary>
    /// <b>Branch Vouchers Taxed as Inter-State</b> (census 6.8 / 6.23, T2-227; wave 19, track pb, IV-591) - OURS: the
    /// vouchers recorded under a branch registration that an earlier build taxed with IGST by comparing the party with
    /// the FIRST registration's State. Projects <c>Apex.Ledger.Reports.BranchIgstExceptions</c>.
    /// </summary>
    BranchIgstExceptions,

    // ---- W-BJ2 (census 11.16 / 12.1): THE REST OF THE FINANCIAL-YEAR-COMBOBOX FAMILY. Three more advanced-GST
    // report pages that, exactly like the two annual returns above, replaced the vendor's report period control
    // with a financial-year ComboBox of their own — and so had F2 as-of, Alt+F2 period, the F12 configuration
    // panel, Ctrl+H saved views and the Enter-drill all switched off at once by their page Screen.
    //
    // 🔴 GROUNDING, AND IT IS THE GENERAL CONTRACT RATHER THAN A PER-REPORT SENTENCE — SAID THAT WAY ON PURPOSE.
    // Opened by content 2026-10-20 at help.tallysolutions.com/tally-prime/keyboard-shortcuts/keyboard-shortcuts-
    // tally-prime/, the vendor gives F2 as "To change the date of voucher entry or date/period for reports". No
    // vendor page we have opened carries a per-report period sentence for these three by name — unlike GSTR-9 and
    // GSTR-9C, which do — so the claim made here is the general one: a REPORT carries the period control, and a
    // dedicated page Screen cannot. (Note for the next pass: the same page gives Alt+F2 as "To change the period
    // of the company", NOT the report period; our report-scoped Alt+F2 is a pre-existing divergence, untouched.)
    //
    // 🔴 WHAT IS DELIBERATELY NOT HERE, AND WHY — so the count is not read as the whole family:
    //   · GST Amendments  carries a multi-registration PICKER (GstAmendmentsReportViewModel.Registrations /
    //     SelectedRegistration). This surface has no registration scope, so re-homing it would buy a period
    //     control at the price of registration scoping — and on a book with two GSTINs an amendment report
    //     folded over both registrations is a wrong-money document. Filed, not built. The same reasoning
    //     excludes ITC Reversal and the ITC Gate, which both scope by ScopedRegistrationId.
    //   · GST Offline Returns  WRITES files. It is not a read-only report.
    //   · Forex Gain/Loss  POSTS a revaluation Journal through _storage.Save. Whether a writing report may sit
    //     on the read-only shared surface is a USER decision this track was told not to take, and has not.

    /// <summary>
    /// The <b>ITC Set-Off (Rule 88A) projection</b> (census 6.x / 11.16), re-homed off
    /// <see cref="Screen.ItcSetOffReport"/>. Projects <see cref="ItcSetOffReportViewModel"/>'s own grid through
    /// its <c>ToMasterListSnapshot</c>, so the re-homed report is cell-for-cell the superseded page and the
    /// Rule-88A allocation is not computed a second time here.
    /// </summary>
    ItcSetOffProjection,

    /// <summary>
    /// The <b>QRMP / IFF cadence</b> report (census 6.x / 11.16), re-homed off <see cref="Screen.QrmpReport"/>.
    /// Projects <see cref="QrmpReportViewModel"/>'s own grid — the IFF window view and the PMT-06 advisory —
    /// through its <c>ToMasterListSnapshot</c>.
    /// </summary>
    QrmpIffCadence,

    /// <summary>
    /// The <b>Electronic Ledgers</b> report (census 6.x / 11.16), re-homed off
    /// <see cref="Screen.ElectronicLedgersReport"/>. Projects <see cref="ElectronicLedgersReportViewModel"/>'s
    /// own grid — the credit, cash and liability pools — through its <c>ToMasterListSnapshot</c>.
    /// </summary>
    ElectronicLedgers,
}

/// <summary>
/// Builds the report content for the current company, reading the numbers
/// straight from the <see cref="Apex.Ledger.Reports"/> pure projections. The as-of date is the
/// last voucher date (or the financial-year end when there are no vouchers), so a freshly loaded
/// demo shows its full picture. Exposes the row lists the report views bind to.
/// </summary>
public sealed partial class ReportsViewModel : ViewModelBase
{
    private readonly Company _company;

    /// <summary>The books-begin default as-of (last voucher date, or FY end when empty). Used to reset the
    /// period back to the legacy default (RQ-1) and as the fallback whenever no period is chosen.</summary>
    private readonly DateOnly _defaultAsOf;

    /// <summary>
    /// The Phase-5 report parameters (RQ-1 as-of/period, RQ-2 detailed↔summary, RQ-6 F12 config). Every Build*
    /// method reads from here, so changing it and re-running <see cref="Show"/> re-projects the report. It
    /// starts at the legacy default (as-of = last voucher date, detailed, nothing hidden, no percentages,
    /// closing stock as-posted), so an untouched report is byte-for-byte the pre-slice behaviour.
    /// </summary>
    private ReportOptions _options;

    /// <summary>
    /// The Phase-5 slice-2 report VIEW (RQ-3 sort &amp; filter). It is a pure view carried alongside the
    /// already-built rows: sort re-orders the row-bearing sections and filter hides out-of-range/name-mismatched
    /// rows, but neither adds, drops, nor recomputes any figure and it never touches a report's Grand Total
    /// (which is computed by the engine <c>Build</c> over the FULL set, then rendered untouched). It starts at
    /// <see cref="ReportSortFilter.None"/>, so an untouched report is byte-for-byte the pre-slice output.
    /// </summary>
    private ReportSortFilter _sortFilter = ReportSortFilter.None;

    /// <summary>
    /// The W2-13a Ctrl+B "Basis of Values" <b>Scale Factor</b> (census row 14.5). Like
    /// <see cref="_sortFilter"/> it is a pure PRESENTATION value carried alongside the engine options and
    /// never handed to the engine: the projection is built from the unscaled books and the divide is applied
    /// on the way into a row cell, so percentages, sort magnitudes and every Grand Total stay engine-computed.
    /// It starts at <see cref="ReportScale.Default"/>, so an untouched report is byte-for-byte the pre-slice
    /// output.
    /// </summary>
    private ReportScale _scale = ReportScale.Default;

    /// <summary>
    /// Census 11.13 / 11.9 (T2-24) — the <b>F6 Ageing Method</b> of the bills-outstanding views. Handed to the
    /// engine (<c>Outstandings.Build</c> / <c>OverdueBills.Build</c>), which buckets on it; it never re-nets a bill.
    /// Starts at <see cref="AgeingMethod.ByDueDate"/>, so an untouched report is the pre-slice output.
    /// </summary>
    private AgeingMethod _ageingMethod = AgeingMethod.ByDueDate;

    /// <summary>
    /// Census 11.13 / 11.9 (T2-24, IV-305) — the operator's F6 ageing windows, or null for the basis's own fixed
    /// set. Handed to the engine with <see cref="_ageingMethod"/>; reset with it when the viewer moves to a kind
    /// without F6, and not captured by Alt+K saved views (IV-308).
    /// </summary>
    private AgeingPeriod[]? _ageingPeriods;

    /// <summary>
    /// Census 11.13 — the Ctrl+B <b>Basis of Values &gt; Type of Bills</b> choice on Bills Receivable / Payable.
    /// Handed to <c>Outstandings.Build</c>, which applies the one overdue predicate; nothing here filters.
    /// </summary>
    private TypeOfBills _typeOfBills = TypeOfBills.AllBills;

    /// <summary>The effective as-of upper bound for the current report — the chosen period end, or the default.</summary>
    private DateOnly _asOf => _options.Period?.To ?? _options.AsOfDate;

    /// <summary>The stock item a Stock Item Movement report is scoped to (null for the other reports).</summary>
    private Guid? _movementItemId;

    /// <summary>
    /// The master a W2-12 scoped report hangs off: the accounting GROUP for
    /// <see cref="ReportKind.GroupSummary"/> / <see cref="ReportKind.GroupVouchers"/>, or the LEDGER for
    /// <see cref="ReportKind.LedgerMonthlySummary"/>. <see cref="Guid.Empty"/> for every other kind, and the
    /// scoped builders render an explanatory empty state rather than throwing when it is.
    /// <para>Not readonly since wave 18 nb (census 11.9, <c>T2-216</c> (6)): F4 (Ledger) on Ledger Outstandings changes
    /// the party in place (<see cref="SetLedgerOutstandingsScope"/>).</para>
    /// </summary>
    private Guid _scopeMasterId;

    /// <summary>
    /// True when a register report is showing its <b>drilled</b> (voucher-wise) level rather than its
    /// month-wise top level. Set only by the shell when it opens a month row's drill target, together with
    /// that month's period — so the two levels are two panes of the Miller cascade and Esc pops back to the
    /// month list for free.
    /// </summary>
    private readonly bool _registerVoucherLevel;

    [ObservableProperty] private ReportKind _kind;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _subtitle = string.Empty;

    /// <summary>
    /// 🔴 <b>RULING 18 provenance seam, producer side.</b> True when <see cref="Title"/> was built by concatenating
    /// a product-authored label with a MASTER NAME the user typed — "Ledger Monthly Summary — {ledger}", "Group
    /// Summary — {group}". Only this class, which builds the title, knows that; a downstream renderer handed the
    /// finished string cannot tell our heading from a customer's legal name, so it is stated here and carried to
    /// <see cref="Apex.Ledger.Io.PrintReport.TitleCarriesMasterName"/> (the PDF) and
    /// <see cref="Apex.Ledger.Io.TabularExport.TitleCarriesMasterName"/> (HTML / XML / JSON / XLSX) by the two
    /// projectors, so one flag decides all five formats and they cannot drift.
    ///
    /// <para><b>It is reset to <see langword="false"/> on every rebuild, before the builder for the new kind runs</b>
    /// — so a report that never sets it keeps the ER-11 guard on its heading. The fail-safe direction is the
    /// guarded one: forgetting the flag scrubs our own text (harmless), never leaks the brand.</para>
    /// </summary>
    [ObservableProperty] private bool _titleCarriesMasterName;
    [ObservableProperty] private bool _isTwoColumn; // Dr/Cr grid (TB, BS) vs single-amount (P&L, DayBook)

    public ObservableCollection<ReportRow> Rows { get; } = new();

    /// <summary>
    /// True when the current report projected NO rows at all — drives the reusable empty-state (UI-defect C7).
    /// Reports that always foot a Grand-Total (TB / BS / P&amp;L) are never empty in this sense; the register
    /// reports that used to park a "No entries…" message into a starved column now leave Rows empty and let the
    /// shared <c>EmptyState</c> component render the message across the whole body instead.
    /// <para>G1 fix: the payroll reports (Pay Sheet / Payroll Register / Attendance / Payment Advice / Payslip)
    /// keep their data in <see cref="PayrollRows"/> / the Payslip* collections, NOT in <see cref="Rows"/>, so a
    /// populated payroll matrix had <c>Rows.Count == 0</c> and the shared C7 overlay wrongly painted "No entries…"
    /// OVER the matrix. Payroll reports carry their OWN in-pane empty note (<see cref="IsPayrollEmpty"/> /
    /// <see cref="IsPayslipEmpty"/>), so they are excluded from the shared overlay entirely — for a payroll report
    /// this is always false and the C7 EmptyState never covers the payroll pane (a genuinely-empty payroll report
    /// still shows its own note). Note <see cref="PayrollRows"/> is unreliable as an emptiness signal because the
    /// matrix always foots a Grand-Total row even when there are no employees.</para>
    ///
    /// <para>🔴 W-V2 — <see cref="IsWideMatrixReport"/> IS EXCLUDED FOR THE IDENTICAL REASON, AND IT IS NOT A
    /// SYMMETRY TIDY-UP. The eight re-homed reports fill <see cref="PayrollColumns"/> / <see cref="PayrollRows"/>
    /// and leave <see cref="Rows"/> empty, exactly like a payroll matrix — but they are deliberately not
    /// <see cref="IsPayrollReport"/> (no wage-month picker), so the existing payroll exclusion does not cover
    /// them. Without this clause a fully populated Bills Receivable would have rendered under a "No entries for
    /// the selected period." overlay: the report is correct, the figures are on screen underneath, and the
    /// operator is told there is nothing there. They carry the matrix's own in-pane note
    /// (<see cref="IsPayrollEmpty"/>) when they are genuinely empty.</para>
    /// </summary>
    public bool IsEmpty => !IsPayrollReport && !IsWideMatrixReport && Rows.Count == 0;

    /// <summary>The one-line message the empty-state shows for a report with no data.</summary>
    public string EmptyMessage => "No entries for the selected period.";

    /// <summary>
    /// The highlighted grid row (two-way bound to the accounting/Stock-Summary ListBox <c>SelectedItem</c>).
    /// The shell reads this on Enter so the keyboard drill does not depend on which control holds focus (RQ-7
    /// defect-1): pressing Enter drills <see cref="SelectedRow"/> when it is drillable.
    /// </summary>
    [ObservableProperty] private ReportRow? _selectedRow;

    partial void OnSelectedRowChanged(ReportRow? oldValue, ReportRow? newValue) => Repaint(oldValue, newValue);

    private static void Repaint(HighlightableRow? oldValue, HighlightableRow? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null) newValue.IsSelected = true;
    }

    // ---- inventory-report layout flags (drive which DataTemplate the view shows; slice 3.4b) ----

    /// <summary>True for any of the nine inventory reports (they use the wide inventory grids, not the
    /// accounting Particulars/Dr/Cr/Amount grid).</summary>
    public bool IsInventoryReport => Kind is ReportKind.StockSummary or ReportKind.GodownSummary
        or ReportKind.StockItemMovement or ReportKind.ReceiptNoteRegister or ReportKind.DeliveryNoteRegister
        or ReportKind.RejectionRegister or ReportKind.PhysicalStockRegister or ReportKind.OrderRegister
        or ReportKind.ReorderStatus or ReportKind.Batchwise or ReportKind.BatchAgeAnalysis
        or ReportKind.PriceList
        or ReportKind.JobWorkInOrderBook or ReportKind.JobWorkOutOrderBook
        or ReportKind.MaterialInRegister or ReportKind.MaterialOutRegister
        // W-K1 (census 9.8 / 9.7 / 9.6): the six inventory costing & tracking reports. They belong to THIS
        // family, not the accounting one — omitting them here leaves the accounting Particulars/Dr/Cr grid
        // showing beside their own grid and the screen renders two tables at once.
        or ReportKind.PurchaseBillsPending or ReportKind.SalesBillsPending
        or ReportKind.StockItemCostAnalysis or ReportKind.StockGroupCostAnalysis
        or ReportKind.CostTrackBreakup or ReportKind.JobWorkAnalysis;

    /// <summary>True for either <b>Bills Pending</b> report (census 9.8) — both use the same six-column grid,
    /// because the two are the same netting with the goods and bill sides swapped.</summary>
    public bool IsBillsPending =>
        Kind is ReportKind.PurchaseBillsPending or ReportKind.SalesBillsPending;

    /// <summary>True for any of the three <b>Item Cost Analysis</b> reports (census 9.7) — they share the
    /// vendor's four money columns, so one grid serves all three.</summary>
    public bool IsItemCostAnalysis => Kind is ReportKind.StockItemCostAnalysis
        or ReportKind.StockGroupCostAnalysis or ReportKind.CostTrackBreakup;

    /// <summary>True for <b>Job Work Analysis</b> (census 9.6).</summary>
    public bool IsJobWorkAnalysis => Kind == ReportKind.JobWorkAnalysis;

    /// <summary>True for <b>VAT Computation</b> (census 15.5) — its own five-column grid.</summary>
    public bool IsVatComputation => Kind == ReportKind.VatComputation;

    /// <summary>True for either <b>Declaration Forms</b> report (census 15.6). Both use ONE grid, because the
    /// two are the same projection with the counterparty swapped; giving them separate grids is how the two
    /// would drift into showing different columns for the same fact.</summary>
    public bool IsCstForms =>
        Kind is ReportKind.CstFormsReceivable or ReportKind.CstFormsIssuable;

    /// <summary>True for any of the three Phase-4 GST reports (they use their own wide GST grids, slice 4d).</summary>
    public bool IsGstReport => Kind is ReportKind.TaxAnalysis or ReportKind.Gstr1 or ReportKind.Gstr3b;

    /// <summary>True for any of the nine Phase-7 slice-8 statutory TDS/TCS reports (they use their own wide
    /// statutory grids: outstandings, not-deducted/collected, interest, nature summary, ledgers-without-PAN).</summary>
    public bool IsStatutoryReport => Kind is ReportKind.TdsOutstanding or ReportKind.TdsNotDeducted
        or ReportKind.TdsInterest or ReportKind.TdsNatureSummary
        or ReportKind.TcsOutstanding or ReportKind.TcsNotCollected
        or ReportKind.TcsInterest or ReportKind.TcsNatureSummary or ReportKind.LedgersWithoutPan;

    /// <summary>
    /// True for the eight W-V2 reports re-homed off their own page Screens (census 11.9 Outstandings ×2 ·
    /// 11.10 Cost Centre ×3 · 11.11 Budget Variance · 7.13 Gratuity Provision · 7.14 Statutory Bonus).
    ///
    /// <para>They render through the SAME dynamic column/row matrix as the payroll family — see
    /// <see cref="IsPayrollMatrix"/>, which this flag feeds. The matrix is generic despite its payroll-era name:
    /// its columns carry their own caption, width and numeric flag, and BOTH egress projectors read that live
    /// column band rather than a per-kind caption table. Re-homing into the matrix is therefore the only shape
    /// that gives a report a correct screen, a correct export header row and a correct printed header band from
    /// one definition — a bespoke grid would have given the first and left the other two blank.</para>
    ///
    /// <para>Deliberately NOT part of <see cref="IsPayrollReport"/>, including for the two payroll registers:
    /// that flag also turns on the wage-MONTH picker, and none of these eight is scoped to a wage month. They
    /// are scoped by the ordinary report period (F2 / Alt+F2), which is one of the gestures the re-home exists
    /// to hand them.</para>
    /// </summary>
    public bool IsWideMatrixReport => Kind is ReportKind.ReceivablesOutstanding or ReportKind.PayablesOutstanding
        or ReportKind.CostCategorySummary or ReportKind.CostCentreBreakup or ReportKind.CostCentreLedgerBreakup
        or ReportKind.BudgetVariance
        or ReportKind.GratuityProvisionRegister or ReportKind.BonusRegister
        // W-Y4 — the three further re-homes. They join THIS list rather than getting grids of their own for the
        // reason the list's own doc gives: the matrix's live column band is what both egress projectors read, so a
        // kind added here has a correct screen, a correct export header row and a correct printed header band from
        // one declaration. A bespoke grid would have given the first and left the other two blank.
        or ReportKind.InterestCalculation
        or ReportKind.TdsChallanReconciliation or ReportKind.TcsChallanReconciliation
        // W-BJ — the two annual GST returns. Same reasoning again: the matrix's live column band is the ONE
        // list both egress projectors read, so screen, spreadsheet and printed page cannot disagree about a
        // statutory table's caption.
        or ReportKind.Gstr9AnnualReturn or ReportKind.Gstr9cReconciliation
        // Wave 15 (ka, IV-439) — the legacy credit-note finder beside the 9C it explains, for the same reason.
        or ReportKind.CreditNotesAgainstPurchases
        // Wave 19 (pb, IV-591) - the branch IGST exception list, the same matrix surface.
        or ReportKind.BranchIgstExceptions
        // W-BJ2 — the rest of the financial-year-ComboBox family, for the same reason again: the matrix's live
        // column band is the ONE list both egress projectors read, so a kind added here gets a correct screen, a
        // correct exported header row and a correct printed header band from one declaration.
        or ReportKind.ItcSetOffProjection or ReportKind.QrmpIffCadence or ReportKind.ElectronicLedgers;

    /// <summary>True for either side of the re-homed Outstandings report (census 11.9).</summary>
    public bool IsOutstandingsReport =>
        Kind is ReportKind.ReceivablesOutstanding or ReportKind.PayablesOutstanding;

    /// <summary>
    /// Census 11.13 — the reports the Ctrl+B <b>Type of Bills</b> choice acts on: Bills Receivable and Bills
    /// Payable. Vendor (help.tallysolutions.com/manage-receivables-outstanding-tally/, by content 2026-10-29), in
    /// both the Receivables and the Payables section: <i>"To view only overdue bills, use Basis of Values to select
    /// Overdue Bills in Type of Bills."</i>
    /// </summary>
    public bool SupportsTypeOfBills => IsOutstandingsReport;

    /// <summary>True when the Ctrl+B Basis of Values panel has at least one option to offer on this report.</summary>
    public bool SupportsBasisOfValues => SupportsScaleFactor || SupportsTypeOfBills;

    /// <summary>
    /// Census 11.13 / 11.9 (T2-24) — the reports <b>F6 (Ageing Method)</b> is bound on: Bills Receivable / Payable
    /// and Overdue Receivables / Payables. Vendor: <i>"Press F6 (Ageing Method) to configure the report view as per
    /// ageing by bill dates or by due dates and set the ageing windows."</i>
    /// (help.tallysolutions.com/manage-receivables-outstanding-tally/, by content 2026-10-29).
    /// </summary>
    public bool SupportsAgeingMethod => IsOutstandingsReport
        || Kind is ReportKind.OverdueReceivables or ReportKind.OverduePayables
        // Census 11.9 (wave 15, track kd): the vendor gives the Ledger and Group outstandings the same F6 sentence.
        || Kind is ReportKind.LedgerOutstandings or ReportKind.GroupOutstandings;

    /// <summary>The F6 ageing basis in force.</summary>
    public AgeingMethod AgeingMethod => _ageingMethod;

    /// <summary>The Ctrl+B Type of Bills in force.</summary>
    public TypeOfBills TypeOfBills => _typeOfBills;

    /// <summary>The vendor's wording for an ageing basis — the F6 picker's row and the report's ageing heading.</summary>
    public static string AgeingMethodLabel(AgeingMethod method) =>
        method == AgeingMethod.ByBillDate ? "Ageing by Bill Date" : "Ageing by Due Date";

    /// <summary>The vendor's wording for a Type of Bills value.</summary>
    public static string TypeOfBillsLabel(TypeOfBills type) =>
        type == TypeOfBills.OverdueBills ? "Overdue Bills" : "All Bills";

    /// <summary>Sets the ageing basis alone and re-projects; a no-op where F6 is not the Ageing Method. Not on the
    /// keyboard path: there F6 goes picker, then criteria (<c>MainWindowViewModel.OpenAgeingCriteria</c>), which
    /// accepts basis and windows together through <see cref="SetAgeingCriteria"/>. Operator windows in force are
    /// kept only on a same-basis call. A due-date set starts at day 1 and a bill-date set at day 0, so no set is
    /// valid on both bases and a real basis switch always falls back to the new basis's own windows (IV-307).</summary>
    public void SetAgeingMethod(AgeingMethod method)
    {
        var keep = _ageingPeriods is { } p && Outstandings.TryWindowsFor(method, p, out _) is not null ? p : null;
        SetAgeingCriteria(method, keep);
    }

    /// <summary>
    /// Census 11.13 / 11.9 (T2-24, IV-305) — the <b>F6 ageing criteria</b>: the operator's own windows, or null for
    /// the basis's fixed set. Handed to the engine with the basis; nothing here buckets a bill.
    /// </summary>
    public IReadOnlyList<AgeingPeriod>? AgeingPeriods => _ageingPeriods;

    /// <summary>
    /// F6 then the ageing criteria — sets the basis AND the windows, then re-projects. Periods equal to the basis's
    /// defaults are stored as null, so an unchanged accept is the untouched report. Returns the refusal text when
    /// the engine refuses the periods (nothing changes then), else an empty string. A no-op off the four views.
    /// </summary>
    public string SetAgeingCriteria(AgeingMethod method, IReadOnlyList<AgeingPeriod>? periods)
    {
        if (!SupportsAgeingMethod) return string.Empty;
        if (periods is not null)
        {
            if (Outstandings.TryWindowsFor(method, periods, out var error) is null) return error;
            if (Outstandings.SamePeriods(periods, Outstandings.DefaultPeriodsFor(method))) periods = null;
        }
        _ageingMethod = method;
        _ageingPeriods = periods is null ? null : periods.ToArray();
        OnPropertyChanged(nameof(AgeingMethod));
        OnPropertyChanged(nameof(AgeingPeriods));
        Show(Kind);
        return string.Empty;
    }

    /// <summary>Ctrl+B — sets the Type of Bills and re-projects. A no-op off Bills Receivable / Payable.</summary>
    public void SetTypeOfBills(TypeOfBills type)
    {
        if (!SupportsTypeOfBills) return;
        _typeOfBills = type;
        OnPropertyChanged(nameof(TypeOfBills));
        Show(Kind);
    }

    /// <summary>True for any of the three re-homed cost-centre reports (census 11.10).</summary>
    public bool IsCostCentreReport => Kind is ReportKind.CostCategorySummary
        or ReportKind.CostCentreBreakup or ReportKind.CostCentreLedgerBreakup;

    /// <summary>True to show the accounting (Particulars/Dr/Cr/Amount) grid — a report that is neither
    /// inventory, GST, statutory, payroll, nor one of the W-V2 wide-matrix reports (TB / BS / P&amp;L / Day Book
    /// + the accounting exception reports).
    /// <para>🔴 <see cref="IsWideMatrixReport"/> MUST be excluded here. It is not a tidiness point: this
    /// property is the accounting grid's own IsVisible, and a matrix report left inside it renders the empty
    /// Particulars/Dr/Cr table stacked on top of its own grid — two tables at once, which is the exact defect
    /// the W-K1 comment on <see cref="IsInventoryReport"/> records having already been shipped once.</para>
    ///
    /// <para>🔴 <b><see cref="IsVatComputation"/> AND <see cref="IsCstForms"/> ARE EXCLUDED FOR THE SAME REASON,
    /// AND THEIR OMISSION HAD ALREADY SHIPPED THAT DEFECT A THIRD TIME — IN A WORSE FORM.</b> This property is a
    /// NEGATION over the report families, so a family nobody added to the list falls into the accounting branch
    /// by default rather than failing loudly. VAT Computation and the two CST declaration-forms reports write
    /// <c>Col1..Col8</c> like every other wide report, but were in none of the five lists above, so they were
    /// treated as accounting reports everywhere at once:
    /// <list type="bullet">
    ///   <item>ON SCREEN the empty Particulars/Dr/Cr grid rendered stacked above their own grid, because
    ///   <see cref="ShowSingleAccountingGrid"/> is gated on this property.</item>
    ///   <item>IN PRINT AND EXPORT both projectors read <c>Particulars</c>/<c>Amount</c>/<c>Debit</c>/
    ///   <c>Credit</c> — none of which these builders ever set — so a printed or exported VAT Computation,
    ///   Forms Receivable or Forms Issuable was a page of <b>entirely blank cells</b>. Not a missing heading: a
    ///   statutory working paper that said nothing at all, with its row count and totals intact so it looked
    ///   like a real document.</item>
    /// </list>
    /// Nothing guarded it. <c>ReportColumnBandCoverageTests</c> now does, by asserting over EVERY
    /// <see cref="ReportKind"/> that the cells a builder populates are the cells its projected document
    /// actually renders — which fails on any future family added to a builder and forgotten here.</para></summary>
    public bool IsAccountingReport => !IsInventoryReport && !IsGstReport && !IsStatutoryReport
        && !IsPayrollReport && !IsWideMatrixReport
        && !IsVatComputation && !IsCstForms && !IsGstAnnualComputation
        && !IsMemorandumColumnar;   // wave 16 lb: the Columnar view renders through the generic Col cells

    // ---- statutory-report layout flags (drive which statutory DataTemplate the view shows; Phase 7 slice 8) ----
    // The TDS and TCS reports mirror each other, so each pair shares a column layout; the header labels that differ
    // (Section↔Coll. Code, Deducted↔Collected, Deduction↔Collection Date, TDS↔TCS, @1.5%↔@1%) come from the
    // Stat*Header properties below so one DataTemplate serves both members of a pair.

    /// <summary>True for the TDS/TCS Outstandings reports (R1/R5): Section/Code | Nature | Deducted/Collected |
    /// Deposited | Outstanding | Overdue days.</summary>
    public bool IsStatutoryOutstanding => Kind is ReportKind.TdsOutstanding or ReportKind.TcsOutstanding;

    /// <summary>True for the TDS Not-Deducted / TCS Not-Collected reports (R2/R6): the below-threshold
    /// assessments.</summary>
    public bool IsStatutoryNotWithheld => Kind is ReportKind.TdsNotDeducted or ReportKind.TcsNotCollected;

    /// <summary>True for the TDS §201(1A) / TCS §206C(7) interest reports (R3/R7).</summary>
    public bool IsStatutoryInterest => Kind is ReportKind.TdsInterest or ReportKind.TcsInterest;

    /// <summary>True for the TDS Nature-of-Payment / TCS Nature-of-Goods summary reports (R4/R8).</summary>
    public bool IsStatutoryNatureSummary => Kind is ReportKind.TdsNatureSummary or ReportKind.TcsNatureSummary;

    /// <summary>True for the Ledgers/Parties-without-PAN report (R9) — its own five-column layout.</summary>
    public bool IsLedgersWithoutPan => Kind == ReportKind.LedgersWithoutPan;

    /// <summary>True for the TCS side of a shared statutory template (drives the Stat*Header label choices).</summary>
    private bool IsTcsKind => Kind is ReportKind.TcsOutstanding or ReportKind.TcsNotCollected
        or ReportKind.TcsInterest or ReportKind.TcsNatureSummary;

    /// <summary>The first-column header on a shared statutory grid: "Section" (TDS) or "Coll. Code" (TCS).</summary>
    public string StatCodeHeader => IsTcsKind ? "Coll. Code" : "Section";

    /// <summary>The withheld-amount header on a shared statutory grid: "Deducted" (TDS) or "Collected" (TCS).</summary>
    public string StatWithheldHeader => IsTcsKind ? "Collected" : "Deducted";

    /// <summary>The event-date header on the interest grid: "Ded. Date" (TDS) or "Coll. Date" (TCS) — abbreviated
    /// to fit the narrow date column without clipping.</summary>
    public string StatEventDateHeader => IsTcsKind ? "Coll. Date" : "Ded. Date";

    /// <summary>The tax-amount header on the interest grid: "TDS" or "TCS".</summary>
    public string StatTaxHeader => IsTcsKind ? "TCS" : "TDS";

    /// <summary>The interest header on the interest grid: "Interest @1.5%" (TDS §201(1A)(ii)) or "Interest @1%"
    /// (TCS §206C(7)).</summary>
    public string StatInterestHeader => IsTcsKind ? "Interest @1%" : "Interest @1.5%";

    /// <summary>The one-line footnote shown beneath the TDS interest report — only the §201(1A)(ii) late-deposit
    /// limb is computed; the §201(1A)(i) late-deduction limb (1%) is not computable in this model. Empty for every
    /// other report, including TCS §206C(7) which is a single, fully-computed limb.</summary>
    public string StatutoryFootnote => Kind == ReportKind.TdsInterest ? TdsInterestReport.Footnote : string.Empty;

    /// <summary>True when <see cref="StatutoryFootnote"/> is non-empty (drives the footnote's visibility).</summary>
    public bool HasStatutoryFootnote => !string.IsNullOrEmpty(StatutoryFootnote);

    // The three single-column grids hide when the comparative (RQ-4) multi-column grid is showing; these
    // composite flags keep the XAML visibility bindings simple (a plain flag rather than an "A && !B" expression).

    /// <summary>Show the single-column accounting grid — an accounting report NOT currently in comparative mode.</summary>
    public bool ShowSingleAccountingGrid => IsAccountingReport && !IsComparative;

    /// <summary>
    /// Show the single-column grids that live inside <c>InventoryReportPane</c> — NOT currently in comparative
    /// mode.
    ///
    /// <para>🔴 <b>THAT PANE HOLDS MORE THAN THE INVENTORY GRIDS, AND MISSING THAT RENDERED THREE SHIPPED
    /// REPORTS AS A BLANK SCREEN.</b> The VAT Computation grid and the shared CST Declaration Forms grid are
    /// parented inside <c>InventoryReportPane</c> in <c>MainWindow.axaml</c> (they were added beside the
    /// inventory family because they render through the same generic <c>Col1..Col8</c> row template), but
    /// neither kind is in <see cref="IsInventoryReport"/> — so this flag was false and <b>the pane that
    /// contains their only grid was collapsed</b>. Measured on the populated fixture with State VAT enabled:
    /// VAT Computation built <b>10</b> rows, Forms Receivable <b>12</b> and Forms Issuable <b>12</b>, and
    /// <c>InventoryReportPane.IsEffectivelyVisible</c> was <c>false</c> for all three — every figure computed
    /// and none of it drawn. The operator saw the empty accounting Particulars/Dr/Cr table instead, because
    /// the <see cref="IsAccountingReport"/> negation also mis-claimed them; removing them from that negation
    /// fixes the printed and exported copies and, on its own, would have left the screen showing <i>nothing at
    /// all</i>. Both halves are required.</para>
    ///
    /// <para>The honest structural fix is to re-parent those two grids into a pane of their own; that is a
    /// layout move with its own star-column invariants to re-run, recorded as a follow-up rather than taken
    /// inside a column-captions change. Until then this flag names the PANE it gates, not one family.</para>
    /// </summary>
    public bool ShowSingleInventoryGrid =>
        (IsInventoryReport || IsVatComputation || IsCstForms || IsMemorandumColumnar) && !IsComparative;

    /// <summary>Show the GST grids — a GST report (GST reports are never comparative).</summary>
    public bool ShowGstGrid => IsGstReport;

    public bool IsStockSummary => Kind == ReportKind.StockSummary;
    public bool IsGodownSummary => Kind == ReportKind.GodownSummary;
    public bool IsStockMovement => Kind == ReportKind.StockItemMovement;
    public bool IsReorderStatus => Kind == ReportKind.ReorderStatus;
    public bool IsPhysicalStockRegister => Kind == ReportKind.PhysicalStockRegister;
    public bool IsOrderRegister => Kind == ReportKind.OrderRegister;

    /// <summary>True for the Batch-wise report (Phase 6 Cluster 1; RQ-8) — drives its wide batch DataTemplate.</summary>
    public bool IsBatchwise => Kind == ReportKind.Batchwise;

    /// <summary>True for the batch Age Analysis report (Phase 6 Cluster 1; RQ-8) — drives its wide batch DataTemplate.</summary>
    public bool IsBatchAgeAnalysis => Kind == ReportKind.BatchAgeAnalysis;

    /// <summary>True for the Price List report (Phase 6 slice 5; RQ-31) — drives its wide price-list DataTemplate.</summary>
    public bool IsPriceList => Kind == ReportKind.PriceList;

    // ---- GST-report layout flags (drive which GST DataTemplate the view shows; slice 4d) ----
    public bool IsTaxAnalysis => Kind == ReportKind.TaxAnalysis;
    public bool IsGstr1 => Kind == ReportKind.Gstr1;
    public bool IsGstr3b => Kind == ReportKind.Gstr3b;

    /// <summary>True for the three allocation registers (Receipt Note / Delivery Note / Rejection), which
    /// share the same wide Date | No. | Party | Item | Godown | Qty | Rate | Value | Batch layout.</summary>
    public bool IsAllocationRegister => Kind is ReportKind.ReceiptNoteRegister
        or ReportKind.DeliveryNoteRegister or ReportKind.RejectionRegister
        or ReportKind.MaterialInRegister or ReportKind.MaterialOutRegister;

    /// <summary>True for the two Job Work Order Books (Phase 6 slice 8; RQ-51) — drives the order-book
    /// DataTemplate (order header rows + tracked component rows with their pending figures).</summary>
    public bool IsJobWorkOrderBook => Kind is ReportKind.JobWorkInOrderBook or ReportKind.JobWorkOutOrderBook;

    // ---- Payroll-report layout flags (drive which payroll DataTemplate the view shows; Phase 8 slice 8) ----

    /// <summary>True for any of the five Phase-8 slice-8 payroll presentation reports (Payslip / Pay Sheet /
    /// Payroll Register / Attendance Register / Payment Advice) — they use their own payroll screens, not the
    /// accounting / inventory / GST / statutory grids, and carry the wage-month picker.</summary>
    public bool IsPayrollReport => Kind is ReportKind.Payslip or ReportKind.PaySheet
        or ReportKind.PayrollRegister or ReportKind.AttendanceRegister or ReportKind.PaymentAdvice
        || IsPayrollStatutoryForm || IsPayrollBreakupReport;

    /// <summary>True for the five W-J1 payroll reports of census rows 7.22–7.26 (Attendance Sheet · Pay Head
    /// Employee Breakup · Employee Pay Head Breakup · Payroll Statutory Summary · Income Tax Computation). They
    /// render through the same payroll matrix as everything else in this family and are scoped to a wage month;
    /// three of them additionally carry a scope picker (employee or pay head).</summary>
    public bool IsPayrollBreakupReport => Kind is ReportKind.AttendanceSheet
        or ReportKind.PayHeadEmployeeBreakup or ReportKind.EmployeePayHeadBreakup
        or ReportKind.PayrollStatutorySummary or ReportKind.IncomeTaxComputation;

    /// <summary>True for the eight W7-D2 payroll statutory forms (PF 3A/5/6A/10/12A — census 7.20; ESI 3/5/6 —
    /// census 7.21). They render through the same payroll matrix as the four presentation reports, so one
    /// DataTemplate serves all twelve; they differ only in which period picker they carry.</summary>
    public bool IsPayrollStatutoryForm => Kind is ReportKind.PfForm3A or ReportKind.PfForm5 or ReportKind.PfForm6A
        or ReportKind.PfForm10 or ReportKind.PfForm12A
        or ReportKind.EsiForm3 or ReportKind.EsiForm5 or ReportKind.EsiForm6;

    /// <summary>True for the statutory forms scoped to a MULTI-MONTH statutory period rather than a wage month:
    /// PF Forms 3A and 6A (the 1-Mar…28/29-Feb currency period) and ESI Forms 5 and 6 (the Apr–Sep / Oct–Mar
    /// contribution period). They carry <see cref="StatutoryPeriods"/> instead of the wage-month picker — the
    /// vendor's own pickers offer exactly these windows and no arbitrary date.</summary>
    public bool IsStatutoryPeriodForm => Kind is ReportKind.PfForm3A or ReportKind.PfForm6A
        or ReportKind.EsiForm5 or ReportKind.EsiForm6;

    /// <summary>True for the single-employee Payslip (RQ-16) — its own detail layout + employee picker + PDF.</summary>
    public bool IsPayslipReport => Kind == ReportKind.Payslip;

    /// <summary>True for the four wide tabular payroll reports (Pay Sheet / Payroll Register / Attendance Register /
    /// Payment Advice) — all rendered through the shared, horizontally-scrolling <see cref="PayrollColumns"/> /
    /// <see cref="PayrollRows"/> matrix so one DataTemplate serves every payroll grid.</summary>
    /// <para>W-V2: <see cref="IsWideMatrixReport"/> joins the same band, which is what hands the eight re-homed
    /// reports a captioned export header row and a captioned printed header band with no per-kind caption table
    /// to keep in step.</para>
    public bool IsPayrollMatrix => Kind is ReportKind.PaySheet or ReportKind.PayrollRegister
        or ReportKind.AttendanceRegister or ReportKind.PaymentAdvice
        || IsPayrollStatutoryForm || IsPayrollBreakupReport || IsWideMatrixReport;

    /// <summary>Show the wage-month picker — every payroll report is scoped to one wage month, EXCEPT the four
    /// statutory forms that run over a multi-month statutory period (see <see cref="IsStatutoryPeriodForm"/>).
    /// <para>🔴 Also excluded: the one report that carries <see cref="ShowPayrollPayHeadPicker"/>. That picker's
    /// row carries its OWN wage-month combo, and both rows live in the same grid cell — leaving this true would
    /// stack two pickers on top of each other in the same space.</para></summary>
    public bool ShowPayrollMonthPicker =>
        IsPayrollReport && !IsStatutoryPeriodForm && !ShowPayrollPayHeadPicker;

    /// <summary>Show the statutory-period picker (PF currency period / ESI contribution period).</summary>
    public bool ShowStatutoryPeriodPicker => IsStatutoryPeriodForm;

    /// <summary>Show the employee picker — the Payslip, the Pay Head Employee Breakup (census 7.23, whose vendor
    /// page opens on a <i>List of Employees</i>) and the Income Tax Computation (census 7.26, whose vendor page
    /// switches employee with F4) are each scoped to a single employee.</summary>
    public bool ShowPayrollEmployeePicker => IsPayslipReport
        || Kind is ReportKind.PayHeadEmployeeBreakup or ReportKind.IncomeTaxComputation;

    /// <summary>Show the pay-head picker — only the Employee Pay Head Breakup (census 7.24) is scoped to a single
    /// pay head, and its vendor page opens on a <i>List of Pay Heads</i>. It is a separate picker from the
    /// employee one on purpose: 7.23 and 7.24 transpose the same data, and a shared picker would let one silently
    /// answer for the other.</summary>
    public bool ShowPayrollPayHeadPicker => Kind == ReportKind.EmployeePayHeadBreakup;

    /// <summary>The company's pay heads, for the census-7.24 pay-head picker (ordered by display label).</summary>
    public ObservableCollection<PayrollPayHeadOption> PayrollPayHeads { get; } = new();

    /// <summary>The selected pay head; changing it re-projects the Employee Pay Head Breakup.</summary>
    [ObservableProperty] private PayrollPayHeadOption? _selectedPayrollPayHead;

    partial void OnSelectedPayrollPayHeadChanged(PayrollPayHeadOption? value)
    {
        if (Kind == ReportKind.EmployeePayHeadBreakup) Show(Kind);
    }

    /// <summary>The selectable wage months of the report's financial year (Apr … Mar), driving the payroll period.</summary>
    public ObservableCollection<PayrollMonthOption> PayrollMonths { get; } = new();

    /// <summary>The company's employees, for the Payslip employee picker (ordered by name then number).</summary>
    public ObservableCollection<PayrollEmployeeOption> PayrollEmployees { get; } = new();

    /// <summary>The selectable statutory periods for the four multi-month forms — the PF currency periods
    /// (1 Mar … 28/29 Feb) for Forms 3A / 6A and the ESI contribution periods (Apr–Sep / Oct–Mar) for ESI Forms
    /// 5 / 6. Rebuilt on every <see cref="Show"/> because the two families offer different windows.</summary>
    public ObservableCollection<StatutoryPeriodOption> StatutoryPeriods { get; } = new();

    /// <summary>The selected statutory period; changing it re-projects the current statutory form.</summary>
    [ObservableProperty] private StatutoryPeriodOption? _selectedStatutoryPeriod;

    partial void OnSelectedStatutoryPeriodChanged(StatutoryPeriodOption? value)
    {
        if (IsStatutoryPeriodForm && !_rebuildingStatutoryPeriods) Show(Kind);
    }

    /// <summary>Guards the period list rebuild inside <see cref="Show"/> from re-entering it through the selection
    /// change it necessarily causes — the same shape as the ctor's "Kind is not yet payroll" guard below.</summary>
    private bool _rebuildingStatutoryPeriods;

    /// <summary>The selected wage month; changing it re-projects the current payroll report for that month.</summary>
    [ObservableProperty] private PayrollMonthOption? _selectedPayrollMonth;

    /// <summary>The selected employee for the Payslip; changing it re-projects the payslip for that employee.</summary>
    [ObservableProperty] private PayrollEmployeeOption? _selectedPayrollEmployee;

    partial void OnSelectedPayrollMonthChanged(PayrollMonthOption? value) { if (IsPayrollReport) Show(Kind); }
    partial void OnSelectedPayrollEmployeeChanged(PayrollEmployeeOption? value) { if (IsPayslipReport) Show(Kind); }

    // ---- Payroll matrix (Pay Sheet / Payroll Register / Attendance Register / Payment Advice) ----

    /// <summary>The payroll matrix column headers (aligned to each row's <see cref="PayrollMatrixRowVm.Cells"/>);
    /// the first is the employee label column, the rest are per-report figure columns. Empty off a payroll matrix.</summary>
    public ObservableCollection<PayrollMatrixColumnVm> PayrollColumns { get; } = new();

    /// <summary>The payroll matrix rows (one per employee + a footing Grand-Total row). Empty off a payroll matrix.</summary>
    public ObservableCollection<PayrollMatrixRowVm> PayrollRows { get; } = new();

    /// <summary>True while a payroll matrix has no employee rows (drives the "nothing to show" note).</summary>
    [ObservableProperty] private bool _isPayrollEmpty;

    /// <summary>A one-line note shown when a payroll report has nothing to project (no salaried employee this month).</summary>
    [ObservableProperty] private string _payrollEmptyNote = string.Empty;

    /// <summary>
    /// The footnotes a payroll statutory form prints under its grid (W7-D2). These are NOT decoration: several
    /// columns on the PF and ESI forms are printed, ruled and left blank because this book does not maintain their
    /// source (Father's / Husband's Name, reason for leaving, the IP's dispensary) or because they are facts about a
    /// bank challan rather than about our books. The footnote is what stops a blank column reading as a bug — and
    /// what stops anyone inventing a value to fill it. Empty off a statutory form.
    /// </summary>
    public ObservableCollection<string> PayrollFootnotes { get; } = new();

    /// <summary>True while <see cref="PayrollFootnotes"/> has anything to show (drives the footnote panel).</summary>
    [ObservableProperty] private bool _hasPayrollFootnotes;

    // ---- The payroll matrix's optional SECOND section (W7-D2) ----
    // PF Form 6A is a two-PAGE form: page 1 is per member, page 2 is the twelve monthly challan remittances, and the
    // two pages have DIFFERENT columns. Rendering page 2's figures under page 1's headings would be exactly the
    // "wrong figure under a right heading" this track is written to avoid, so the matrix carries a second, fully
    // independent column band + row list, shown only when a report fills it.

    /// <summary>The second section's own column band (aligned to <see cref="PayrollRows2"/>). Empty for every
    /// report that has only one grid.</summary>
    public ObservableCollection<PayrollMatrixColumnVm> PayrollColumns2 { get; } = new();

    /// <summary>The second section's rows.</summary>
    public ObservableCollection<PayrollMatrixRowVm> PayrollRows2 { get; } = new();

    /// <summary>The heading printed above the second section (e.g. Form 6A's page-2 caption).</summary>
    [ObservableProperty] private string _payrollSection2Title = string.Empty;

    /// <summary>True while the second section has rows (drives its visibility).</summary>
    [ObservableProperty] private bool _hasPayrollSection2;

    // ---- Payslip (single-employee detail) presentation properties ----

    /// <summary>The current payslip projection (for the PDF/Print path); null when none is built.</summary>
    private Payslip? _currentPayslip;

    /// <summary>The current payslip projection, exposed so the Print path renders it through the PayslipPdf writer.</summary>
    public Payslip? CurrentPayslip => _currentPayslip;

    [ObservableProperty] private string _payslipEmployee = string.Empty;
    [ObservableProperty] private string _payslipMeta = string.Empty;
    [ObservableProperty] private string _payslipMeta2 = string.Empty;
    [ObservableProperty] private string _payslipPeriodText = string.Empty;
    [ObservableProperty] private string _payslipGross = string.Empty;
    [ObservableProperty] private string _payslipTotalDeductions = string.Empty;
    [ObservableProperty] private string _payslipNet = string.Empty;
    [ObservableProperty] private string _payslipNetWords = string.Empty;
    [ObservableProperty] private string _payslipAttendance = string.Empty;
    [ObservableProperty] private string _payslipYtd = string.Empty;

    /// <summary>The payslip earning lines (name + always-rendered amount); foot to <see cref="PayslipGross"/>.</summary>
    public ObservableCollection<PayslipLineVm> PayslipEarnings { get; } = new();

    /// <summary>The payslip deduction lines; foot to <see cref="PayslipTotalDeductions"/>.</summary>
    public ObservableCollection<PayslipLineVm> PayslipDeductions { get; } = new();

    /// <summary>The employer-contribution lines shown informationally (not part of net pay).</summary>
    public ObservableCollection<PayslipLineVm> PayslipEmployerContributions { get; } = new();

    /// <summary>True when the payslip carries employer contributions (drives that section's visibility).</summary>
    public bool HasPayslipEmployerContributions => PayslipEmployerContributions.Count > 0;

    /// <summary>True while the Payslip has no employee/structure to show (drives the empty note).</summary>
    [ObservableProperty] private bool _isPayslipEmpty;

    /// <summary>
    /// Raised when a Stock-Summary row is drilled into (Enter / double-click a stock item): carries the
    /// stock item id so the shell can open that item's Stock Item Movement report. The shell (not this VM)
    /// owns opening a new page column, so the drill is surfaced as an event.
    /// </summary>
    public event Action<Guid>? DrillToMovementRequested;

    /// <summary>
    /// Raised when a Trial-Balance / Balance-Sheet / Profit-&amp;-Loss ledger row is drilled into (Enter /
    /// double-click a drillable row): carries the owning ledger id, the report's current display window
    /// [<c>From</c>,<c>To</c>], and a <c>movement</c> flag so the shell opens that ledger's vouchers (a
    /// <c>LedgerBook</c>) reconciled to the clicked figure. <c>movement</c> is true for a Profit-&amp;-Loss
    /// (flow) drill — the ledger-book then shows the in-window period movement (running balance from 0) that
    /// equals the P&amp;L line — and false for a Trial-Balance / Balance-Sheet (point-in-time) drill, whose
    /// cumulative closing-as-at-To equals the displayed closing balance. The shell owns opening the column.
    /// </summary>
    public event Action<Guid, DateOnly, DateOnly, bool>? DrillToLedgerRequested;

    /// <summary>
    /// Raised when a Day Book row — or a ledger-vouchers row inside a drilled <c>LedgerBook</c> column — is
    /// drilled into (Enter): carries the underlying voucher id so the shell opens that voucher's read-only
    /// detail as a new cascading column.
    /// </summary>
    public event Action<Guid>? DrillToVoucherRequested;

    /// <summary>
    /// Census rows 4.9–4.16. Raised when a Day Book row standing for a <b>pure-stock</b> voucher (Stock Journal,
    /// Physical Stock, Delivery/Receipt Note, Sales/Purchase Order, Rejection In/Out) is drilled into (Enter):
    /// carries the <c>InventoryVoucher</c> id so the shell opens that voucher's read-only detail.
    /// <para>Separate from <see cref="DrillToVoucherRequested"/> because the two aggregates resolve through
    /// different lookups and render different columns — a stock movement has no debit and no credit.</para>
    /// </summary>
    public event Action<Guid>? DrillToInventoryVoucherRequested;

    /// <summary>
    /// W2-12 (census 11.6). Raised when a register's MONTH row is drilled: carries the register's kind and
    /// that month's window, so the shell opens the voucher-wise listing of exactly the vouchers footed into
    /// the clicked figure — the vendor's documented two-level register shape.
    /// </summary>
    public event Action<ReportKind, DateOnly, DateOnly>? DrillToRegisterMonthRequested;

    /// <summary>
    /// Census 4.17 clause (2), wave 15 track kc. Raised when a MEMORANDUM row of the Memorandum Register's
    /// voucher-wise level is drilled: the shell opens that memo on the accounting alteration screen, where a
    /// type key converts it (IV-450).
    /// </summary>
    public event Action<Guid>? AlterVoucherRequested;

    /// <summary>
    /// W2-12 (census 11.7). Raised when a Group-Summary SUB-GROUP row is drilled: carries that group's id so
    /// the shell opens its own Group Summary one column to the right.
    /// </summary>
    public event Action<Guid>? DrillToGroupSummaryRequested;

    /// <summary>
    /// Census 11.9 (wave 15, track kd). Raised when a Group Outstandings LEDGER row is drilled: carries the ledger id
    /// so the shell opens that ledger's Ledger Outstandings one column to the right (vendor: Enter on a ledger drills
    /// down to its outstanding transactions — help.tallysolutions.com/manage-receivables-outstanding-tally/).
    /// </summary>
    public event Action<Guid>? DrillToLedgerOutstandingsRequested;

    /// <summary>
    /// W2-12 (census 11.7 / T1-32). Raised when a Group-Summary LEDGER row is drilled: carries the ledger and
    /// the report's window so the shell opens that ledger's <b>Monthly Summary</b> — never the voucher list
    /// directly, because skipping the monthly level is precisely the shape defect row 11.5 already carries.
    /// </summary>
    public event Action<Guid, DateOnly, DateOnly>? DrillToLedgerMonthlyRequested;

    /// <summary>The report's effective display-window start — the chosen period's From, else books-begin (RQ-7).</summary>
    public DateOnly DrillFrom => _options.Period?.From ?? _company.BooksBeginFrom;

    /// <summary>
    /// The window start the two VAT/CST projections run over (census 15.5 / 15.6): the F2 period when one is
    /// set, otherwise the company's books-begin date.
    ///
    /// <para>Both are PERIOD reports, not as-at ones — a VAT computation and a pending-forms list are always
    /// "for the quarter", never "as at a date" — so neither may use the bare <c>_asOf</c> that the balance
    /// reports use. This is <see cref="DrillFrom"/>'s rule, named separately so the intent is legible where it
    /// is used rather than borrowed from a drill-down accessor.</para>
    /// </summary>
    private DateOnly VatPeriodFrom => _options.Period?.From ?? _company.BooksBeginFrom;

    /// <summary>The report's effective display-window end — the chosen period end or the as-of date (RQ-7).</summary>
    public DateOnly DrillTo => _asOf;

    /// <summary>
    /// The scenario picker options: "Actual (no scenario)" first (a null <see cref="ScenarioOption.Scenario"/>),
    /// then every scenario defined on the company. Only meaningful for the balance reports (TB / P&amp;L / BS);
    /// the Day Book always shows the real books. Empty of scenarios ⇒ only the Actual option is offered.
    /// </summary>
    public ObservableCollection<ScenarioOption> Scenarios { get; } = new();

    /// <summary>The chosen scenario option; changing it rebuilds the current report under that scenario.</summary>
    [ObservableProperty] private ScenarioOption? _selectedScenario;

    // =============================================================== RQ-4 comparative / columnar report

    /// <summary>
    /// The extra comparison-column specs added on top of the report's own base column (RQ-4). Empty in the
    /// normal single-column state; each entry is one added period/scenario column (Alt+C) or one member of an
    /// auto-generated axis (Alt+N by month / by scenario). When non-empty the report renders as a horizontal
    /// multi-column comparative grid via <see cref="ComparativeColumns"/> + <see cref="ComparativeRows"/>.
    /// </summary>
    private readonly List<ComparativeReport.ColumnSpec> _extraColumns = new();

    /// <summary>The built comparative columns (header + per-column total text), aligned left→right; empty in
    /// single-column mode. The base column is always first, then the added/auto columns.</summary>
    public ObservableCollection<ComparativeColumnVM> ComparativeColumns { get; } = new();

    /// <summary>The built comparative rows (line label + one formatted value cell per column), aligned to
    /// <see cref="ComparativeColumns"/>; empty in single-column mode. A blank cell = the key is absent there.</summary>
    public ObservableCollection<ComparativeRowVM> ComparativeRows { get; } = new();

    /// <summary>True once at least one extra column has been added — the report renders as the comparative
    /// multi-column grid instead of the plain single-column grid. Clearing all extra columns flips it back.</summary>
    public bool IsComparative => _extraColumns.Count > 0;

    /// <summary>True for the report kinds that can be shown comparatively (TB / BS / P&amp;L / Stock Summary /
    /// Cash Flow / Funds Flow) — the families the engine <see cref="ComparativeReport"/> composes. Alt+C / Alt+N
    /// are inert elsewhere.</summary>
    public bool SupportsComparative => ComparativeKind is not null;

    /// <summary>
    /// True when the current kind may carry a <b>scenario</b> column, as distinct from a period column. The two
    /// flow statements are scenario-blind in the engine, so Alt+C's scenario field and Alt+N's by-scenario axis
    /// must be refused there rather than producing a column that silently reproduces the actual books.
    /// </summary>
    public bool SupportsComparativeScenarioColumns =>
        ComparativeKind is { } k && ComparativeReport.SupportsScenarioColumns(k);

    /// <summary>
    /// The engine comparative kind for the current report, or null when this kind is not comparative.
    ///
    /// <para>🔴 <b>THE VENDOR'S CARVE-OUT IS ENFORCED BY THIS MAP'S SHAPE AND BY AN EXACT-SET TEST — NOT BY A
    /// FILTERING GUARD, BECAUSE THAT GUARD WAS DECORATIVE AND THE MEASUREMENT SAYS SO.</b> The shortcut
    /// reference gives both chords with the same carve-out — <i>"Alt+C — To add a new column (except in Day Book
    /// and GST Returns)"</i> and <i>"Alt+N — To auto repeat columns (except in Day Book and GST Returns)"</i>
    /// (<c>help.tallysolutions.com/tally-prime/keyboard-shortcuts/keyboard-shortcuts-tally-prime/</c>). An
    /// earlier version of this property opened with
    /// <c>IsVendorExcludedFromComparative(Kind) ? null :</c> and a commit message claiming the carve-out was now
    /// "a named, TESTED rule a later widening has to confront". It was neither: every kind the predicate named
    /// (Day Book, the three registers that are the Day Book under one flag each, Gstr1, Gstr3b, TaxAnalysis) is
    /// absent from the switch below anyway, so <b>mutation M6 deleted the guard outright and not one test
    /// reddened</b>, and the assertion that claimed to pin it — an <c>Assert.Empty</c> over the intersection of
    /// the working set with a provably disjoint set — could not fail. <b>A test that cannot fail is worse than
    /// no test</b>, and a guard whose removal nothing notices is worse than no guard, because it is read as
    /// cover that is not there.</para>
    ///
    /// <para><b>What enforces the carve-out instead, and reddens on exactly the mutation that matters.</b> The
    /// only way an excluded kind can become comparative is for someone to ADD it to the switch below.
    /// <c>ComparativeFlowKindsViewModelTests.Alt_C_coverage_is_counted_by_driving_every_report_kind</c> drives
    /// Alt+C on every <see cref="ReportKind"/> and asserts the working set is EXACTLY the six named here, and
    /// <c>The_vendors_Day_Book_and_GST_return_carve_out_holds_on_the_realised_screen</c> drives all three
    /// gestures on each carved-out kind and asserts the realised refusal. Both fail the instant a carved-out
    /// kind is added — which is what the deleted guard only claimed to do.</para>
    /// </summary>
    private ComparativeReportKind? ComparativeKind => Kind switch
    {
        ReportKind.TrialBalance => ComparativeReportKind.TrialBalance,
        ReportKind.BalanceSheet => ComparativeReportKind.BalanceSheet,
        ReportKind.ProfitAndLoss => ComparativeReportKind.ProfitAndLoss,
        ReportKind.StockSummary => ComparativeReportKind.StockSummary,
        ReportKind.CashFlow => ComparativeReportKind.CashFlow,
        ReportKind.FundsFlow => ComparativeReportKind.FundsFlow,
        _ => null,
    };

    /// <summary>True when this report kind can be viewed under a scenario (TB / P&amp;L / Balance Sheet).</summary>
    public bool SupportsScenario => Kind is ReportKind.TrialBalance or ReportKind.BalanceSheet or ReportKind.ProfitAndLoss;

    /// <summary>The scenario currently applied (null = actual books).</summary>
    private Scenario? CurrentScenario => SupportsScenario ? SelectedScenario?.Scenario : null;

    /// <summary>The company display name (for the header line).</summary>
    public string CompanyName => _company.Name;

    /// <summary>
    /// Builds the report of <paramref name="kind"/> for <paramref name="company"/>. For a
    /// <see cref="ReportKind.StockItemMovement"/> report, <paramref name="stockItemId"/> names the item to
    /// scope it to (the Stock-Summary drill target); it is ignored by the other report kinds.
    /// </summary>
    /// <param name="scopeMasterId">
    /// W2-12: the accounting GROUP a Group Summary / Group Vouchers report is scoped to, or the LEDGER a
    /// Ledger Monthly Summary is scoped to. Ignored by every other kind.
    /// </param>
    /// <param name="period">
    /// W2-12: an initial period window, applied before the first build. The register month-drill uses it to
    /// open the drilled pane already narrowed to the clicked month.
    /// </param>
    /// <param name="registerVoucherLevel">
    /// W2-12: opens a register at its VOUCHER-WISE level instead of its month-wise top level (the drill
    /// target of a month row).
    /// </param>
    public ReportsViewModel(
        Company company,
        ReportKind kind,
        Guid? stockItemId = null,
        Guid? scopeMasterId = null,
        PeriodRange? period = null,
        bool registerVoucherLevel = false)
    {
        _company = company ?? throw new ArgumentNullException(nameof(company));
        _defaultAsOf = ComputeAsOf(company);
        _options = ReportOptions.AsOf(_defaultAsOf);
        if (period is { } p && p.IsValid) _options = _options.WithPeriod(p);
        _movementItemId = stockItemId;
        _scopeMasterId = scopeMasterId ?? Guid.Empty;
        _registerVoucherLevel = registerVoucherLevel;

        Scenarios.Add(ScenarioOption.Actual);
        foreach (var s in company.Scenarios.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
            Scenarios.Add(new ScenarioOption(s));
        _selectedScenario = Scenarios[0];

        InitPayrollPickers();
        InitChequeBankPicker();
        InitCostCentrePicker();

        Show(kind);
    }

    /// <summary>Populates the payroll wage-month picker (the 12 months of the report's financial year) and the
    /// employee picker (for the Payslip), defaulting the month to the latest posted payroll voucher's month (else the
    /// financial-year start) and the employee to the first by name. Assigns the backing fields directly so the ctor
    /// does not trigger a premature rebuild before <see cref="Show"/> runs.</summary>
    private void InitPayrollPickers()
    {
        var first = new DateOnly(_company.FinancialYearStart.Year, _company.FinancialYearStart.Month, 1);
        for (int i = 0; i < 12; i++)
            PayrollMonths.Add(new PayrollMonthOption { FirstDay = first.AddMonths(i) });

        // Default to the month of the latest posted payroll voucher, else the financial-year start month.
        DateOnly? latest = null;
        foreach (var v in _company.Vouchers)
        {
            if (v.Cancelled) continue;
            if (!v.Lines.Any(l => l.Payroll is not null)) continue;
            if (latest is null || v.Date > latest.Value) latest = v.Date;
        }
        var target = latest ?? first;
        // Kind is still the ctor default here (not a payroll kind), so setting the properties does not trigger a
        // premature rebuild — OnSelectedPayroll*Changed guards on IsPayrollReport, which is false until Show runs.
        SelectedPayrollMonth = PayrollMonths.FirstOrDefault(m => m.FirstDay.Year == target.Year && m.FirstDay.Month == target.Month)
            ?? PayrollMonths.FirstOrDefault();

        foreach (var e in _company.Employees
            .OrderBy(e => e.Name, StringComparer.Ordinal)
            .ThenBy(e => e.EmployeeNumber, StringComparer.Ordinal))
        {
            var label = string.IsNullOrWhiteSpace(e.EmployeeNumber) ? e.Name : $"{e.Name} ({e.EmployeeNumber})";
            PayrollEmployees.Add(new PayrollEmployeeOption { EmployeeId = e.Id, Display = label });
        }
        SelectedPayrollEmployee = PayrollEmployees.FirstOrDefault();

        // W-J1 (census 7.24) — the vendor's "List of Pay Heads". Ordered by the SAME display label the reports
        // print, so the picker entry and the report title cannot read differently for the same head.
        foreach (var ph in _company.PayHeads
            .OrderBy(p => string.IsNullOrWhiteSpace(p.DisplayName) ? p.Name : p.DisplayName!.Trim(), StringComparer.Ordinal)
            .ThenBy(p => p.Id))
        {
            var label = string.IsNullOrWhiteSpace(ph.DisplayName) ? ph.Name : ph.DisplayName!.Trim();
            PayrollPayHeads.Add(new PayrollPayHeadOption { PayHeadId = ph.Id, Display = label });
        }
        SelectedPayrollPayHead = PayrollPayHeads.FirstOrDefault();
    }

    /// <summary>
    /// Populates the Cheque Printing report's <b>bank</b> picker — "All Banks" followed by every ledger whose
    /// <c>Enable Cheque Printing</c> is on, by name.
    ///
    /// <para><b>Vendor grounding.</b> <c>help.tallysolutions.com/print-cheques/</c>, section "Cheque Printing
    /// Report", scopes that report by a <b>List of Banks</b>. This is that scope.</para>
    ///
    /// <para><b>🔴 Why this exists at all.</b> <c>ChequePrinting.Build</c> has carried a <c>bankLedgerId</c>
    /// parameter, and a test proving it narrows the list, since the engine was written — with <b>no caller in
    /// <c>src/Apex.Desktop</c> that could ever pass a value</b>. A filter no operator can reach is the
    /// "capability that exists as a service method no user can reach" this project has already filed twice
    /// (<c>CostReports.BuildLedgerBreakup</c>, <c>MultiAccountPrintViewModel</c>). The picker is the route in.</para>
    ///
    /// <para>The default assignment cannot trigger a premature rebuild: <see cref="Kind"/> still holds the enum's
    /// zero value here (<see cref="ReportKind.TrialBalance"/>) because <see cref="Show"/> has not run, and
    /// <see cref="OnSelectedChequeBankChanged"/> guards on <see cref="ReportKind.ChequePrinting"/> — the same
    /// argument <see cref="InitPayrollPickers"/> makes for its two pickers.</para>
    /// </summary>
    private void InitChequeBankPicker()
    {
        ChequeBanks.Add(ChequeBankOption.AllBanks);
        // 🔴 EVERY BANK LEDGER, not only the cheque-printing ones. The picker started life scoped to the Cheque
        // Printing report, where "Enable Cheque Printing" is the right filter. It now also scopes the Cheque
        // Register (census 8.5) and the Deposit Slip (8.6), and a bank account you have never asked this product
        // to INK cheques for still receives cash and still holds a cheque book — narrowing to the flag would have
        // made those two reports permanently blank for that account with no way for the operator to tell why.
        foreach (var l in _company.Ledgers
            .Where(l => l.EnableChequePrinting || ClassificationRules.IsBankGroup(l.GroupId, _company))
            .OrderBy(l => l.Name, StringComparer.Ordinal))
            ChequeBanks.Add(new ChequeBankOption { LedgerId = l.Id, Display = l.Name });
        SelectedChequeBank = ChequeBanks[0];
    }

    /// <summary>
    /// Populates the census-11.10 <b>Cost Centre Monthly Summary</b> scope picker — every cost centre of the
    /// company, qualified by its cost category, in (category, centre) name order.
    ///
    /// <para>🔴 <b>There is NO "All Centres" head entry, and that is a fidelity decision rather than an
    /// omission.</b> The vendor's sentence is <i>"the monthly breakup … for the selected Cost Centre"</i> — a
    /// monthly summary of ALL centres at once is a different report the vendor does not describe, and a
    /// company-wide roll-up would additionally be WRONG arithmetic here: cost categories are parallel axes, so
    /// summing centres across categories double-counts one entry line (spec §4.2 rule C-27) and the closing
    /// column would not foot. The three company-wide cost reports carry an overlap warning for exactly that
    /// reason; this report avoids needing one by staying single-centre.</para>
    ///
    /// <para>The default assignment cannot trigger a premature rebuild, by the same argument
    /// <see cref="InitChequeBankPicker"/> makes: <see cref="Kind"/> still holds the enum's zero value
    /// (<see cref="ReportKind.TrialBalance"/>) because <see cref="Show"/> has not run, and
    /// <see cref="OnSelectedCostCentreChanged"/> guards on <see cref="ShowCostCentrePicker"/>.</para>
    /// </summary>
    private void InitCostCentrePicker()
    {
        foreach (var centre in _company.CostCentres
            .OrderBy(c => _company.FindCostCategory(c.CategoryId)?.Name ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(c => c.Name, StringComparer.Ordinal))
        {
            var category = _company.FindCostCategory(centre.CategoryId)?.Name;
            CostCentreOptions.Add(new CostCentreOption
            {
                CentreId = centre.Id,
                Display = string.IsNullOrEmpty(category) ? centre.Name : $"{centre.Name}  ({category})",
            });
        }

        SelectedCostCentre = CostCentreOptions.FirstOrDefault();
    }

    // =============================================================== RQ-1 / RQ-2 / RQ-6 report parameters

    /// <summary>The as-of / period-end date currently driving the report (RQ-1). Read-only; set via F2 / Alt+F2.</summary>
    public DateOnly AsOf => _asOf;

    /// <summary>The explicit period window when one is chosen (Alt+F2), else <c>null</c> (RQ-1).</summary>
    public PeriodRange? Period => _options.Period;

    /// <summary>True when a report shows ledger/item-level detail; false for the group-level summary (RQ-2).</summary>
    public bool Detailed => _options.Detailed;

    /// <summary>Hide exact-zero-balance rows (RQ-6 F12).</summary>
    public bool HideZeroBalances => _options.HideZeroBalances;

    /// <summary>Show each row's percentage of its section/column total (RQ-6 F12).</summary>
    public bool ShowPercentages => _options.ShowPercentages;

    /// <summary>Closing-stock valuation basis for P&amp;L / Balance Sheet (RQ-6 F12).</summary>
    public ClosingStockMode ClosingStock => _options.ClosingStock;

    /// <summary>The active sort/filter VIEW (RQ-3 Alt+F12). <see cref="ReportSortFilter.None"/> = the default view.</summary>
    public ReportSortFilter SortFilter => _sortFilter;

    // ---- W2-13a: Ctrl+B "Basis of Values" → Scale Factor (census row 14.5) ----

    /// <summary>The Scale Factor the figures are DISPLAYED in (Ctrl+B). <see cref="ReportScale.Default"/> = rupees.</summary>
    public ReportScale Scale => _scale;

    /// <summary>
    /// True for the reports this slice's Scale Factor acts on — the three accounting statements
    /// (Trial Balance / Balance Sheet / Profit &amp; Loss).
    ///
    /// <para>🔴 <b>The scope is NAMED rather than implied, and it is narrower than the reference product's.</b>
    /// The vendor offers Ctrl+B on the inventory and cash/funds-flow reports as well (and on Stock Summary it
    /// also carries a Stock Valuation Method and a Godown/Stock-Position basis, none of which this slice
    /// builds). Every report kind outside this set answers <c>false</c> and
    /// <see cref="ApplyScale"/> refuses on it, so nothing on screen can silently pretend to be scaled. Row 14.5
    /// is therefore NOT closed by this slice — see the slice artefact for the named residual.</para>
    /// </summary>
    public bool SupportsScaleFactor => Kind is ReportKind.TrialBalance or ReportKind.BalanceSheet
        or ReportKind.ProfitAndLoss;

    /// <summary>
    /// Ctrl+B — sets the Scale Factor and re-projects. A no-op on a report that does not support it (the state
    /// stays <see cref="ReportScale.Default"/>), so a refused scale can never leave a half-scaled grid.
    /// </summary>
    public void ApplyScale(ReportScale scale)
    {
        if (!SupportsScaleFactor) return;
        _scale = scale;
        OnPropertyChanged(nameof(Scale));
        Show(Kind);
    }

    /// <summary>
    /// The scale value of a figure, for display only (see <see cref="ReportScales.Apply"/>). Every accounting
    /// row cell goes through this; nothing else in the class does.
    /// </summary>
    private Money Scaled(Money money) => ReportScales.Apply(_scale, money);

    /// <summary>
    /// 🔴 The header clause that says which unit the figures are in, e.g. <c>"  —  ₹ in Thousands"</c>. Empty at
    /// <see cref="ReportScale.Default"/>.
    ///
    /// <para>This is not decoration. A Trial Balance that silently reads "105.00" where the books say
    /// ₹1,05,000 is a misstated financial statement, so a scaled report is required to declare its unit in its
    /// own subtitle — the same line that already declares the as-of, the scenario and the detail level.</para>
    /// </summary>
    private string ScaleSuffix => _scale == ReportScale.Default
        ? string.Empty
        : $"  —  ₹ in {ReportScales.Label(_scale)}";

    /// <summary>True for the reports RQ-2 detailed↔summary applies to (TB / BS / P&amp;L / Stock Summary).</summary>
    public bool SupportsDetailToggle => Kind is ReportKind.TrialBalance or ReportKind.BalanceSheet
        or ReportKind.ProfitAndLoss or ReportKind.StockSummary;

    /// <summary>
    /// True for the reports the RQ-3 sort/filter VIEW acts on (the row-bearing accounting + Stock
    /// Summary reports). On any other report kind the Alt+F12 view is inert (rows pass through unchanged).
    ///
    /// <para>🔴 <b>THE THREE Ctrl+J EXCEPTION REGISTERS WERE MISSING FROM THIS LIST, AND THE DEFECT IS THE
    /// MIRROR-IMAGE OF THE DEAD KNOB — A LIVE CAPABILITY BEHIND A DISABLED DOOR.</b>
    /// <c>BuildExceptionRegister</c> calls <c>_sortFilter.Apply</c> over the same two projections the Day Book
    /// uses and even renders the "No rows match the current filter." empty state, so the view demonstrably ACTS
    /// on all three — while this predicate excluded them, which made <c>ReportSortFilterViewModel.Apply</c> take
    /// its refusal branch and tell the operator the report cannot be sorted or filtered, and disabled every
    /// editable control on the Alt+F12 panel through <c>IsEnabled="{Binding SupportsSortFilter}"</c>.
    /// <b>The builder's own comment asserted the opposite in writing</b> — "the same sort/filter view the Day Book
    /// offers … so Alt+F12 behaves identically on a register and on the book it was opened from" — so this is a
    /// shipped comment that was simply false, the species this file has had to correct before. Adding the three
    /// makes the door agree with the capability rather than the other way round.</para>
    /// </summary>
    public bool SupportsSortFilter => Kind is ReportKind.TrialBalance or ReportKind.BalanceSheet
        or ReportKind.ProfitAndLoss or ReportKind.StockSummary || IsDayBookFamily;

    // =============================================================== census 11.4 gap (a): F4 (Voucher Type) + narration

    /// <summary>
    /// 🔴 <b>The four report kinds that render a <see cref="DayBookRow"/></b> — the Day Book and the three Ctrl+J
    /// exception registers, which <c>ExceptionVouchers</c> builds BY FILTERING the Day Book. Both controls this
    /// section adds are properties of that row shape, not of one report, so they are gated on the family rather
    /// than on <c>Kind == DayBook</c>: a register whose rows came out of <c>DayBook.Build</c> and then refused the
    /// book's own narrowing would be the "a register can never disagree with the Day Book" invariant broken from
    /// the presentation side.
    /// </summary>
    public bool IsDayBookFamily => Kind is ReportKind.DayBook or ReportKind.OptionalVouchersRegister
        or ReportKind.CancelledVouchersRegister or ReportKind.PostDatedVouchersRegister;

    /// <summary>
    /// True when the vendor's <b>F4 (Voucher Type)</b> narrowing acts on this report (census 11.4 gap (a),
    /// "no voucher-kind filter"). Vendor, verbatim and opened by content on 2026-10-09
    /// (<c>help.tallysolutions.com/tally-prime/accounting-financial-reports/day-book-tally/</c>):
    /// <i>"<b>Day Book</b> &gt; <b>F4</b> (Voucher Type), and select the <b>Debit Note</b> voucher type."</i>
    /// </summary>
    public bool SupportsVoucherTypeFilter => IsDayBookFamily;

    /// <summary>
    /// True when F12's <b>Show narration</b> acts on this report (census 11.4 gap (a), "no show-narration …
    /// toggles"). Vendor, same page: <i>"If you want to view more details of the transactions such as narration
    /// and cost centre, press <b>F12</b> (Configure) and enable the configurations as required."</i>
    /// <para>🔴 Gated on its OWN predicate rather than folded into <see cref="SupportsDisplayOptions"/>, for the
    /// reason that property's own remarks give: an F12 knob offered on a report that ignores it answers
    /// "Applied — report recomputed" and has changed nothing, which is the panel lying about what it did.</para>
    /// </summary>
    public bool SupportsNarration => IsDayBookFamily;

    /// <summary>The voucher TYPE the F4 filter is narrowed to, or <c>null</c> for the vendor's unfiltered book.</summary>
    public Guid? VoucherTypeFilterId => _voucherTypeFilterId;

    /// <summary>The name of the type <see cref="VoucherTypeFilterId"/> names — for the subtitle clause and the
    /// button-bar hint. Empty while unfiltered.</summary>
    public string VoucherTypeFilterName => _voucherTypeFilterName;

    /// <summary>True while F12's <b>Show narration</b> is on.</summary>
    public bool ShowNarration => _showNarration;

    private Guid? _voucherTypeFilterId;
    private string _voucherTypeFilterName = string.Empty;
    private bool _showNarration;

    /// <summary>
    /// <b>F4 (Voucher Type)</b> — narrows the Day-Book family to ONE voucher type and re-projects. Passing
    /// <c>null</c> is the picker's "All Vouchers" row and restores the unfiltered book.
    ///
    /// <para>🔴 <b>A no-op on a kind that does not support it, rather than storing a filter nothing applies.</b>
    /// A stored-but-inert narrowing is the dead-field shape (census T1-14): the subtitle would claim a filter the
    /// rows were never built under. The caller's own gate is <see cref="SupportsVoucherTypeFilter"/>, and this
    /// one restates it so no future caller can disagree with the badge.</para>
    /// </summary>
    public void SetVoucherTypeFilter(Guid? voucherTypeId, string? voucherTypeName)
    {
        if (!SupportsVoucherTypeFilter) return;

        _voucherTypeFilterId = voucherTypeId;
        _voucherTypeFilterName = voucherTypeId is null ? string.Empty : voucherTypeName ?? string.Empty;
        OnPropertyChanged(nameof(VoucherTypeFilterId));
        OnPropertyChanged(nameof(VoucherTypeFilterName));
        Show(Kind);
    }

    /// <summary>Clears the F4 narrowing back to the vendor's unfiltered book and re-projects.</summary>
    public void ClearVoucherTypeFilter() => SetVoucherTypeFilter(null, null);

    /// <summary>F12 — turns the <b>Show narration</b> detail on/off and re-projects. A no-op where it is inert.</summary>
    public void SetShowNarration(bool show)
    {
        if (!SupportsNarration || _showNarration == show) return;
        _showNarration = show;
        OnPropertyChanged(nameof(ShowNarration));
        Show(Kind);
    }

    /// <summary>
    /// True when F12's <b>Show Vertical Profit &amp; Loss</b> acts on this report: the Profit &amp; Loss A/c, while
    /// no comparative (Alt+C) column is open. Census 11.2 (wave 11, track hd, IV-330). Vendor (TallyPrime),
    /// help.tallysolutions.com/profit-and-loss-statement-tally/, opened by content 2026-11-19: <i>"By default, the
    /// Profit &amp; Loss A/c appears in the horizontal format."</i> and <i>"If your business prefers the vertical
    /// format, then you can set the option Show Vertical Profit &amp; Loss to Yes."</i>
    /// <para>Not offered over a comparative grid: that grid is built by its own projection, which this flag does not
    /// reshape (IV-333), and a knob that answers "Applied" and changes nothing is the defect the other F12 gates
    /// record.</para>
    /// </summary>
    public bool SupportsVerticalProfitAndLoss => Kind is ReportKind.ProfitAndLoss && !IsComparative;

    /// <summary>True while F12's <b>Show Vertical Profit &amp; Loss</b> is on (default off: the horizontal form).</summary>
    public bool ShowVerticalProfitAndLoss => _showVerticalProfitAndLoss;

    private bool _showVerticalProfitAndLoss;

    /// <summary>F12 — switches the Profit &amp; Loss A/c between its horizontal and vertical forms and re-projects.
    /// A no-op where it is inert.</summary>
    public void SetShowVerticalProfitAndLoss(bool show)
    {
        if (!SupportsVerticalProfitAndLoss || _showVerticalProfitAndLoss == show) return;
        _showVerticalProfitAndLoss = show;
        OnPropertyChanged(nameof(ShowVerticalProfitAndLoss));
        OnPropertyChanged(nameof(SupportsShowWithGrossProfit));
        Show(Kind);
    }

    /// <summary>
    /// True when F12's <b>Show with Gross Profit</b> acts on this report: the Profit &amp; Loss A/c in its HORIZONTAL
    /// form with no comparative (Alt+C) column open. Census 11.2 (wave 13, track ia, IV-333 / IV-360). Vendor
    /// (TallyPrime), help.tallysolutions.com/profit-and-loss-statement-tally/ (updated 2026-11-05), opened by content
    /// 2026-11-24: <i>"If you want to split the Profit &amp; Loss A/c to see the trading profit, then set Show with
    /// Gross Profit to Yes."</i> and <i>"This option is available only in the horizontal form of the Profit &amp; Loss
    /// A/c."</i>
    /// </summary>
    public bool SupportsShowWithGrossProfit => SupportsVerticalProfitAndLoss && !_showVerticalProfitAndLoss;

    /// <summary>True while F12's <b>Show with Gross Profit</b> is on (default off).</summary>
    public bool ShowWithGrossProfit => _showWithGrossProfit;

    private bool _showWithGrossProfit;

    /// <summary>F12 - splits the horizontal Profit &amp; Loss A/c at the Gross Profit line and re-projects. A no-op
    /// where it is inert (another report, a comparative grid, or the vertical form).</summary>
    public void SetShowWithGrossProfit(bool show)
    {
        if (!SupportsShowWithGrossProfit || _showWithGrossProfit == show) return;
        _showWithGrossProfit = show;
        OnPropertyChanged(nameof(ShowWithGrossProfit));
        Show(Kind);
    }

    /// <summary>
    /// The subtitle clause naming the active F4 narrowing, e.g. <c>"  —  Purchase only"</c>; empty when
    /// unfiltered.
    ///
    /// <para>🔴 <b>Not decoration, and it is the same argument <see cref="ScaleSuffix"/> makes.</b> A Day Book
    /// listing six of nineteen vouchers while its header still reads "Day Book — 01-Apr-2024 to 31-Mar-2025" is a
    /// register that misstates its own contents, and this report is printed, exported and shared. The clause is
    /// built into <see cref="Subtitle"/> rather than painted into the pane, so the PRINT and SHARE artefacts carry
    /// it (<c>ReportPrintProjector</c> reads <c>Subtitle</c>; the e-mail payload renders that same print artefact).
    ///
    /// <para>🔴 <b>CORRECTED 2026-10-09 (A12, wave 45) — THE EXPORT DOES NOT CARRY IT, AND THE ORIGINAL SENTENCE
    /// SAID IT DID.</b> This doc used to claim <c>Subtitle</c> is read by "every one of those surfaces". It is not:
    /// <c>ReportTabularProjector.Project</c> builds a <c>TabularExport</c>, and <c>TabularExport</c> has
    /// <b>NO <c>Subtitle</c> field at all</b> — measured, <c>grep -c Subtitle</c> returns <b>4</b> in
    /// <c>ReportPrintProjector</c> and <b>0</b> in both <c>ReportTabularProjector</c> and <c>TabularExport</c>. So
    /// <b>Ctrl+E / Alt+E of a narrowed Day Book emits the narrowed SUBSET under a bare "Day Book" heading</b>, in
    /// HTML, XML, JSON and XLSX alike — a subset with no sentence explaining it, which is the exact failure this
    /// clause exists to prevent, on the one channel that leaves the building as a file. The narrowed ROWS are
    /// right on every channel (the narrowing is applied in the engine); it is the CLAUSE that is missing. The
    /// export header never carried the period either, so this is a pre-existing shape and its repair is its own
    /// slice — filed, not fixed here.</para>
    /// </summary>
    private string VoucherTypeFilterSuffix => _voucherTypeFilterId is null || _voucherTypeFilterName.Length == 0
        ? string.Empty
        : $"  —  {_voucherTypeFilterName} only";

    // =============================================================== RQ-6: the three F12 DISPLAY knobs
    //
    // 🔴 A DEAD KNOB IS NOT A COSMETIC PROBLEM: IT IS THE PANEL LYING ABOUT WHAT IT DID. An operator who ticks
    // "Hide zero balances", presses Apply and is told "Applied — view updated" now believes the list in front of
    // them is filtered. That is worse than the option being absent.
    //
    // 🔴 AND THE FIRST ATTEMPT AT THIS FIX GOT THE PREDICATE WRONG IN THE SAFE-LOOKING DIRECTION, WHICH IS WHY
    // THERE ARE NOW THREE OF THEM. It was `!IsPayrollMatrix && !IsPayrollReport`, defended in a comment that said
    // the three options "are consumed in exactly one place — the row-bearing builders". They are not. MEASURED
    // by grepping every read of `_options.HideZeroBalances`, `_options.ShowPercentages` and `_options.ClosingStock`
    // in this file and naming the enclosing method:
    //   • hide-zero  — BuildTrialBalance, AddBalanceSheetSide, AddProfitAndLossSide, BuildStockSummary AND
    //                  BuildAttendanceSheet (which passes it straight into Report.BuildAttendanceSheet).
    //   • percentages — the same four, WITHOUT the Attendance Sheet.
    //   • closing stock — read through ReportOptions by BalanceSheet.Build and ProfitAndLoss.Build, and so ALSO
    //                  by every report BUILT OUT OF those two. Ratio Analysis is one: BuildRatioAnalysis passes
    //                  `_options` into RatioAnalysis.Build, which calls BalanceSheet.Build and ProfitAndLoss.Build
    //                  with the same options (RatioAnalysis.cs:86-87). A TRANSITIVE read is still a read.
    // Day Book is row-bearing and honours NONE of them — measured, a posted voucher's row is byte-identical
    // after hideZero + percentages + a closing-stock basis — and so is every register, GSTR-1, GSTR-3B and
    // Statistics. The old predicate therefore SHOWED all three on ~80 kinds that ignore them, and HID hide-zero
    // on the Attendance Sheet, which honours it. Both directions were wrong.
    //
    // So each knob is now gated on the kinds whose builder actually reads THAT knob. The lists are short,
    // explicit and checkable against the grep above; a kind that starts honouring one has to be added here,
    // which is a line of code rather than a silent lie on the panel.

    /// <summary>True when F12's <b>Hide zero balances</b> actually changes this report. TB / BS / P&amp;L /
    /// Stock Summary filter their rows on it; the Attendance Sheet passes it into the engine as the vendor's own
    /// "Remove zero-valued transactions".</summary>
    public bool SupportsHideZeroBalances => Kind is ReportKind.TrialBalance or ReportKind.BalanceSheet
        or ReportKind.ProfitAndLoss or ReportKind.StockSummary or ReportKind.AttendanceSheet;

    /// <summary>True when F12's <b>Show percentages</b> actually changes this report — the four row-bearing
    /// builders that compute a section/column share. The Attendance Sheet is excluded: it counts days, and a
    /// percentage of a day-count column is not a figure this product claims to produce.</summary>
    public bool SupportsPercentages => Kind is ReportKind.TrialBalance or ReportKind.BalanceSheet
        or ReportKind.ProfitAndLoss or ReportKind.StockSummary;

    /// <summary>
    /// True when F12's <b>closing-stock basis</b> actually changes this report — the Balance Sheet and the P&amp;L,
    /// which read it directly through <c>ReportOptions</c> (<c>BalanceSheet.Build</c> / <c>ProfitAndLoss.Build</c>),
    /// and the Ratio Analysis, which is BUILT OUT OF BOTH OF THEM under the caller's own options. The Stock
    /// Summary values stock directly and ignores the switch.
    ///
    /// <para>🔴 <b>RATIO ANALYSIS IS ON THIS LIST BECAUSE LEAVING IT OFF WAS A MEASURED REGRESSION AGAINST MAIN,
    /// NOT BECAUSE OF A JUDGEMENT CALL.</b> On <c>main</c> the closing-stock row carried no visibility binding at
    /// all, so the control was on screen and working on every report. The first draft of this predicate listed
    /// only the two kinds whose own <c>Build</c> names <c>options.ClosingStock</c> and defended that scope in a
    /// comment reading "only the Balance Sheet and the P&amp;L read it" — which is false:
    /// <c>BuildRatioAnalysis</c> passes <c>_options</c> into <c>RatioAnalysis.Build</c>, which rebuilds both of
    /// those reports from it. The effect was that an operator could set the inventory-derived basis on the Balance
    /// Sheet and the P&amp;L but not on the Ratio Analysis computed from them, so Working Capital, Current Assets,
    /// Nett Profit, the Current Ratio and Return on Investment all sat on the other basis with no control on the
    /// panel and no message. The rule is therefore the TRANSITIVE one: a kind belongs here when the basis moves
    /// its figures, whoever does the reading.</para>
    /// </summary>
    public bool SupportsClosingStockBasis => Kind is ReportKind.BalanceSheet or ReportKind.ProfitAndLoss
        or ReportKind.RatioAnalysis;

    /// <summary>
    /// True when AT LEAST ONE of the F12 display knobs acts on this report — the gate on the panel's
    /// "Display" section HEADING, so a heading never stands over nothing. Each individual control is gated on
    /// its OWN predicate, not on this one.
    /// <para>🔴 <see cref="SupportsNarration"/> is a DISJUNCT here, not a fourth knob left out of the roll-up.
    /// On the Day Book none of the other three is live, so without this clause the Show-narration box would have
    /// rendered with no "Display" heading above it — a knob floating under the period fields, which is the
    /// mirror of the defect this property's own remarks record (a heading standing over nothing).</para>
    /// </summary>
    public bool SupportsDisplayOptions =>
        SupportsHideZeroBalances || SupportsPercentages || SupportsClosingStockBasis || SupportsNarration
        || SupportsVerticalProfitAndLoss;

    /// <summary>F2 — sets the as-of date and clears any period window, then re-projects (RQ-1).</summary>
    public void SetAsOf(DateOnly asOf)
    {
        _options = _options with { AsOfDate = asOf, Period = null };
        NotifyParameterChanged();
        Show(Kind);
    }

    /// <summary>Alt+F2 — sets the explicit period window (ignored if inverted) and re-projects (RQ-1).</summary>
    public void SetPeriod(DateOnly from, DateOnly to)
    {
        var range = new PeriodRange(from, to);
        if (!range.IsValid) return; // reject an inverted window rather than corrupt the projection
        _options = _options.WithPeriod(range);
        NotifyParameterChanged();
        Show(Kind);
    }

    /// <summary>Clears the period window, restoring the default as-of (RQ-1).</summary>
    public void ClearPeriod()
    {
        _options = _options with { Period = null, AsOfDate = _defaultAsOf };
        NotifyParameterChanged();
        Show(Kind);
    }

    /// <summary>Alt+F1 — flips detailed↔summary and re-projects (RQ-2). A no-op on reports that do not roll up.</summary>
    public void ToggleDetailed()
    {
        if (!SupportsDetailToggle) return;
        _options = _options.WithDetailed(!_options.Detailed);
        NotifyParameterChanged();
        Show(Kind);
    }

    /// <summary>F12 — apply the hide-zero / percentages / closing-stock configuration and re-project (RQ-6).</summary>
    public void ApplyConfiguration(bool hideZero, bool showPercentages, ClosingStockMode closingStock)
    {
        _options = _options with
        {
            HideZeroBalances = hideZero,
            ShowPercentages = showPercentages,
            ClosingStock = closingStock,
        };
        NotifyParameterChanged();
        Show(Kind);
    }

    /// <summary>
    /// Alt+F12 — apply the RQ-3 sort/filter VIEW and re-project. The view is applied to the row-bearing
    /// sections after they are built; the figures and the Grand Total stay engine-computed over the full set.
    /// </summary>
    public void ApplySortFilter(ReportSortFilter view)
    {
        _sortFilter = view ?? ReportSortFilter.None;
        OnPropertyChanged(nameof(SortFilter));
        Show(Kind);
    }

    /// <summary>Clears the sort/filter VIEW back to the identity (Alt+F12 Clear) and re-projects.</summary>
    public void ClearSortFilter() => ApplySortFilter(ReportSortFilter.None);

    /// <summary>Notifies the parameter read-props so a bound status/header line refreshes after a change.</summary>
    private void NotifyParameterChanged()
    {
        OnPropertyChanged(nameof(AsOf));
        OnPropertyChanged(nameof(Period));
        OnPropertyChanged(nameof(Detailed));
        OnPropertyChanged(nameof(HideZeroBalances));
        OnPropertyChanged(nameof(ShowPercentages));
        OnPropertyChanged(nameof(ClosingStock));
    }

    /// <summary>Rebuilds the current report whenever the scenario picker changes.</summary>
    partial void OnSelectedScenarioChanged(ScenarioOption? value)
    {
        _options = _options.WithScenario(CurrentScenario);
        Show(Kind);
    }

    /// <summary>Switches the displayed report and rebuilds its rows (under the selected scenario, if any).</summary>
    public void Show(ReportKind kind)
    {
        Kind = kind;
        OnPropertyChanged(nameof(SupportsScenario));
        OnPropertyChanged(nameof(SupportsDetailToggle));
        // W2-13a: a kind that cannot scale must not inherit a scale from the kind before it — otherwise the
        // grid would silently show divided figures on a report whose header carries no unit clause.
        OnPropertyChanged(nameof(SupportsScaleFactor));
        if (!SupportsScaleFactor && _scale != ReportScale.Default)
        {
            _scale = ReportScale.Default;
            OnPropertyChanged(nameof(Scale));
        }
        // Census 11.13: the same rule for the F6 basis and the Ctrl+B Type of Bills — a kind that has neither must
        // not inherit them from the kind before it in this viewer.
        OnPropertyChanged(nameof(SupportsTypeOfBills));
        OnPropertyChanged(nameof(SupportsBasisOfValues));
        OnPropertyChanged(nameof(SupportsAgeingMethod));
        if (!SupportsAgeingMethod && _ageingMethod != AgeingMethod.ByDueDate)
        {
            _ageingMethod = AgeingMethod.ByDueDate;
            OnPropertyChanged(nameof(AgeingMethod));
        }
        // IV-305: the operator's windows follow the basis — a kind without F6 does not carry them to the next one.
        if (!SupportsAgeingMethod && _ageingPeriods is not null)
        {
            _ageingPeriods = null;
            OnPropertyChanged(nameof(AgeingPeriods));
        }
        // Wave 17 (mb): the F12 values, the Alt+F12 range, the Type of Bills and the Group level, on the same rule.
        ResetBillStateOnKindChange(kind);
        // census 11.4 gap (a): the same argument as the scale reset directly above, for the same reason. A kind
        // that has no F4 (Voucher Type) narrowing and no Show-narration knob must not INHERIT either from the kind
        // before it in this viewer — the rows would be built unfiltered while the subtitle still carried
        // "— Purchase only", which is the wrong-figures shape, not a cosmetic one.
        OnPropertyChanged(nameof(IsDayBookFamily));
        OnPropertyChanged(nameof(SupportsVoucherTypeFilter));
        OnPropertyChanged(nameof(SupportsNarration));
        // SupportsSortFilter was never raised here at all. It is a function of Kind, so a viewer that moved from
        // one kind to another left the Alt+F12 panel's IsEnabled bindings stale — benign only because the panel
        // is constructed per-open today. Raised now that this predicate is no longer a flat kind list.
        OnPropertyChanged(nameof(SupportsSortFilter));
        if (!SupportsVoucherTypeFilter && _voucherTypeFilterId is not null)
        {
            _voucherTypeFilterId = null;
            _voucherTypeFilterName = string.Empty;
            OnPropertyChanged(nameof(VoucherTypeFilterId));
            OnPropertyChanged(nameof(VoucherTypeFilterName));
        }
        if (!SupportsNarration && _showNarration)
        {
            _showNarration = false;
            OnPropertyChanged(nameof(ShowNarration));
        }
        // Census 11.2 (IV-330): the vertical P&L form is a P&L-only setting; another kind never inherits it.
        // Keyed on the KIND, not on SupportsVerticalProfitAndLoss, so closing the comparative columns brings the
        // operator's chosen form back rather than silently resetting it.
        OnPropertyChanged(nameof(SupportsVerticalProfitAndLoss));
        if (kind is not ReportKind.ProfitAndLoss && _showVerticalProfitAndLoss)
        {
            _showVerticalProfitAndLoss = false;
            OnPropertyChanged(nameof(ShowVerticalProfitAndLoss));
        }
        // Census 11.2 (IV-360): Show with Gross Profit is P&L-only too, reset on the same key.
        OnPropertyChanged(nameof(SupportsShowWithGrossProfit));
        if (kind is not ReportKind.ProfitAndLoss && _showWithGrossProfit)
        {
            _showWithGrossProfit = false;
            OnPropertyChanged(nameof(ShowWithGrossProfit));
        }
        // The layout flags are computed from Kind; notify the view so the right DataTemplate shows.
        OnPropertyChanged(nameof(IsInventoryReport));
        OnPropertyChanged(nameof(IsGstReport));
        OnPropertyChanged(nameof(IsGstAnnualComputation));
        OnPropertyChanged(nameof(IsGstAnnualComputationHsnView));
        OnPropertyChanged(nameof(IsAccountingReport));
        OnPropertyChanged(nameof(IsStockSummary));
        OnPropertyChanged(nameof(IsGodownSummary));
        OnPropertyChanged(nameof(IsStockMovement));
        OnPropertyChanged(nameof(IsReorderStatus));
        OnPropertyChanged(nameof(IsSupplierPaymentAdvice));
        // Without this the picker stays hidden when the operator arrives on the Cheque Printing report from
        // another report in the same viewer — the bug the whole block above exists to prevent.
        OnPropertyChanged(nameof(ShowChequeBankPicker));
        // Wave J2: the same argument for the two new banking guards — the F8 status filter and the F5 slip
        // switch are bound through these, so a viewer that arrives on the Cheque Register from another report
        // would otherwise leave both chords dead until the screen was re-entered.
        OnPropertyChanged(nameof(IsChequeRegister));
        // W-K1 (census 9.8 / 9.7 / 9.6): the same argument again — an operator who arrives on one of these six
        // reports FROM another report in the same viewer would otherwise see the previous report's grid, because
        // Kind changed but nothing told the view its layout flags had.
        OnPropertyChanged(nameof(IsBillsPending));
        OnPropertyChanged(nameof(IsItemCostAnalysis));
        OnPropertyChanged(nameof(IsJobWorkAnalysis));
        // W-N1 (census 15.5 / 15.6): these two were MISSING from this block, which is the very defect the
        // comment above describes — an operator arriving on VAT Computation or a CST declaration-forms report
        // from another report in the same viewer got no grid at all, because Kind had changed and nothing told
        // the view. They are additionally load-bearing now: both gate IsAccountingReport, so a stale value here
        // would leave the empty accounting table showing over their own.
        OnPropertyChanged(nameof(IsVatComputation));
        OnPropertyChanged(nameof(IsCstForms));
        // 🔴 AND THE TWO PANE GATES THEMSELVES, which this block never raised at all. They were previously
        // notified ONLY from NotifyComparativeVisibility, which a plain kind change does not call — and both
        // are now functions of the two flags above: ShowSingleInventoryGrid because the VAT and CST grids are
        // parented inside InventoryReportPane, ShowSingleAccountingGrid because IsAccountingReport no longer
        // mis-claims them. Leaving them stale is how an operator drilling from one report to another lands on a
        // collapsed pane (no grid at all) or on two stacked tables.
        OnPropertyChanged(nameof(ShowSingleInventoryGrid));
        OnPropertyChanged(nameof(ShowSingleAccountingGrid));
        OnPropertyChanged(nameof(IsDepositSlip));
        OnPropertyChanged(nameof(IsPhysicalStockRegister));
        OnPropertyChanged(nameof(IsOrderRegister));
        OnPropertyChanged(nameof(IsAllocationRegister));
        OnPropertyChanged(nameof(IsJobWorkOrderBook));
        OnPropertyChanged(nameof(IsBatchwise));
        OnPropertyChanged(nameof(IsBatchAgeAnalysis));
        OnPropertyChanged(nameof(IsTaxAnalysis));
        OnPropertyChanged(nameof(IsGstr1));
        OnPropertyChanged(nameof(IsGstr3b));
        OnPropertyChanged(nameof(SupportsComparative));
        OnPropertyChanged(nameof(ShowGstGrid));
        // Phase 7 slice 8 statutory-report flags + the pair-shared header labels + interest footnote.
        OnPropertyChanged(nameof(IsStatutoryReport));
        OnPropertyChanged(nameof(IsStatutoryOutstanding));
        OnPropertyChanged(nameof(IsStatutoryNotWithheld));
        OnPropertyChanged(nameof(IsStatutoryInterest));
        OnPropertyChanged(nameof(IsStatutoryNatureSummary));
        OnPropertyChanged(nameof(IsLedgersWithoutPan));
        OnPropertyChanged(nameof(StatCodeHeader));
        OnPropertyChanged(nameof(StatWithheldHeader));
        OnPropertyChanged(nameof(StatEventDateHeader));
        OnPropertyChanged(nameof(StatTaxHeader));
        OnPropertyChanged(nameof(StatInterestHeader));
        OnPropertyChanged(nameof(StatutoryFootnote));
        OnPropertyChanged(nameof(HasStatutoryFootnote));
        // Phase 8 slice 8 payroll-report flags + the wage-month / employee picker visibilities.
        OnPropertyChanged(nameof(IsPayrollReport));
        OnPropertyChanged(nameof(IsPayslipReport));
        OnPropertyChanged(nameof(IsPayrollMatrix));
        OnPropertyChanged(nameof(ShowPayrollMonthPicker));
        OnPropertyChanged(nameof(ShowPayrollEmployeePicker));
        // W7-D2 payroll statutory forms (census 7.20 / 7.21) + their statutory-period picker.
        OnPropertyChanged(nameof(IsPayrollStatutoryForm));
        OnPropertyChanged(nameof(IsStatutoryPeriodForm));
        OnPropertyChanged(nameof(ShowStatutoryPeriodPicker));
        // W-J1 (census 7.22–7.26) + the pay-head picker census 7.24 is scoped by. Without these the picker keeps
        // whatever visibility the PREVIOUS report left it with, which is how a scope control ends up on a report
        // it does not scope.
        OnPropertyChanged(nameof(IsPayrollBreakupReport));
        OnPropertyChanged(nameof(ShowPayrollPayHeadPicker));
        // W-V2 (census 11.9 / 11.10 / 11.11 / 7.13 / 7.14). Same argument as every block above, and it bites
        // harder here because IsWideMatrixReport gates BOTH the matrix pane and (through IsAccountingReport)
        // the accounting pane: an operator arriving on Bills Receivable from Trial Balance in the same viewer
        // would otherwise get the Trial Balance grid, empty, over the matrix's own rows.
        OnPropertyChanged(nameof(IsWideMatrixReport));
        OnPropertyChanged(nameof(IsOutstandingsReport));
        OnPropertyChanged(nameof(IsCostCentreReport));
        PayrollFootnotes.Clear();
        HasPayrollFootnotes = false;
        // W-V2: a message about what an ACTION did on the previous report must not survive onto the next one.
        ReportActionStatus = string.Empty;
        PayrollColumns2.Clear();
        PayrollRows2.Clear();
        PayrollSection2Title = string.Empty;
        HasPayrollSection2 = false;
        RebuildStatutoryPeriods(kind);
        // A kind change can invalidate the extra columns (e.g. switching to a non-comparative kind); the base
        // report always rebuilds below and, if comparative, the multi-column grid rebuilds after it.
        Rows.Clear();
        PayrollColumns.Clear();
        PayrollRows.Clear();
        // Wave 16 (lc): a rebuilt matrix has no row the old highlight could stand on.
        SelectedMatrixRow = null;
        SelectedLine = null;
        PayslipEarnings.Clear();
        PayslipDeductions.Clear();
        PayslipEmployerContributions.Clear();
        // 🔴 RULING 18: default the title back to GUARDED before the new kind's builder runs. Only a builder that
        // concatenates a master name into the heading sets it true, and it must do so on every rebuild.
        TitleCarriesMasterName = false;

        switch (kind)
        {
            case ReportKind.TrialBalance: BuildTrialBalance(); break;
            case ReportKind.BalanceSheet: BuildBalanceSheet(); break;
            case ReportKind.ProfitAndLoss: BuildProfitAndLoss(); break;
            case ReportKind.DayBook: BuildDayBook(); break;

            // W28 V3 (census 5.2 / 5.7 / 5.8) — the Day Book's three Ctrl+J exception registers.
            case ReportKind.OptionalVouchersRegister:
                BuildExceptionRegister(ExceptionVoucherKind.Optional); break;
            case ReportKind.CancelledVouchersRegister:
                BuildExceptionRegister(ExceptionVoucherKind.Cancelled); break;
            case ReportKind.PostDatedVouchersRegister:
                BuildExceptionRegister(ExceptionVoucherKind.PostDated); break;

            case ReportKind.StockSummary: BuildStockSummary(); break;
            case ReportKind.GodownSummary: BuildGodownSummary(); break;
            case ReportKind.StockItemMovement: BuildStockItemMovement(); break;
            case ReportKind.ReceiptNoteRegister: BuildAllocationRegister("Receipt Note Register", Report.BuildReceiptNoteRegister); break;
            case ReportKind.DeliveryNoteRegister: BuildAllocationRegister("Delivery Note Register", Report.BuildDeliveryNoteRegister); break;
            case ReportKind.RejectionRegister: BuildAllocationRegister("Rejection Register", Report.BuildRejectionRegister); break;
            case ReportKind.PhysicalStockRegister: BuildPhysicalStockRegister(); break;
            case ReportKind.OrderRegister: BuildOrderRegister(); break;
            case ReportKind.ReorderStatus: BuildReorderStatus(); break;
            case ReportKind.Batchwise: BuildBatchwise(); break;
            case ReportKind.BatchAgeAnalysis: BuildBatchAgeAnalysis(); break;
            case ReportKind.PriceList: BuildPriceList(); break;

            // W-K1 (census 9.8 / 9.7 / 9.6): inventory costing & tracking.
            case ReportKind.VatComputation: BuildVatComputation(); break;
            case ReportKind.CstFormsReceivable: BuildCstForms(CstFormsSide.Receivable); break;
            case ReportKind.CstFormsIssuable: BuildCstForms(CstFormsSide.Issuable); break;
            case ReportKind.PurchaseBillsPending: BuildBillsPending(purchase: true); break;
            case ReportKind.SalesBillsPending: BuildBillsPending(purchase: false); break;
            case ReportKind.StockItemCostAnalysis: BuildItemCostAnalysis(ReportKind.StockItemCostAnalysis); break;
            case ReportKind.StockGroupCostAnalysis: BuildItemCostAnalysis(ReportKind.StockGroupCostAnalysis); break;
            case ReportKind.CostTrackBreakup: BuildItemCostAnalysis(ReportKind.CostTrackBreakup); break;
            case ReportKind.JobWorkAnalysis: BuildJobWorkAnalysis(); break;

            // W-V2 — the five reports re-homed off dedicated page Screens (census 11.9 / 11.10 / 11.11 /
            // 7.13 / 7.14). Every one runs through RunStatutoryForm's guard, not because they are statutory
            // forms, but because three of them read payroll/budget masters that a half-configured company can
            // leave incomplete, and Show() has no handler of its own — an InvalidOperationException escaping
            // here takes the whole shell down rather than showing a message in the pane.
            case ReportKind.ReceivablesOutstanding: RunStatutoryForm(() => BuildOutstandingsReport(OutstandingsKind.Receivables)); break;
            case ReportKind.PayablesOutstanding: RunStatutoryForm(() => BuildOutstandingsReport(OutstandingsKind.Payables)); break;
            case ReportKind.LedgerOutstandings: RunScopedOutstandings(BuildLedgerOutstandings); break;
            case ReportKind.GroupOutstandings: RunScopedOutstandings(BuildGroupOutstandings); break;
            case ReportKind.CostCategorySummary: RunStatutoryForm(BuildCostCategorySummary); break;
            case ReportKind.CostCentreBreakup: RunStatutoryForm(BuildCostCentreBreakupReport); break;
            case ReportKind.CostCentreLedgerBreakup: RunStatutoryForm(BuildCostCentreLedgerBreakup); break;
            // NOT RunStatutoryForm: that wrapper drives the wide matrix. This kind renders on the Dr/Cr grid —
            // see the enum member's own note for why that is a reachability decision, not a styling one.
            case ReportKind.CostCentreMonthlySummary: BuildCostCentreMonthlySummary(); break;
            case ReportKind.BudgetVariance: RunStatutoryForm(BuildBudgetVarianceReport); break;
            case ReportKind.GratuityProvisionRegister: RunStatutoryForm(BuildGratuityProvisionRegister); break;
            case ReportKind.BonusRegister: RunStatutoryForm(BuildBonusRegister); break;

            // W-Y4 — the three further re-homes (census 11.11 Interest Calculation + the two challan
            // reconciliations). Through RunStatutoryForm for the same reason the W-V2 block gives: Show() has no
            // handler of its own, so an InvalidOperationException out of an engine reading a half-configured
            // company would take the whole shell down instead of putting a message in the pane. The TDS/TCS
            // reconciliations read recorded challans, which a part-filled Stat Payment voucher can leave
            // incomplete, so this is not a theoretical guard.
            case ReportKind.InterestCalculation: RunStatutoryForm(BuildInterestCalculationReport); break;
            case ReportKind.TdsChallanReconciliation:
                RunStatutoryForm(BuildTdsChallanReconciliationReport); break;
            case ReportKind.TcsChallanReconciliation:
                RunStatutoryForm(BuildTcsChallanReconciliationReport); break;

            case ReportKind.TaxAnalysis: BuildTaxAnalysis(); break;
            case ReportKind.Gstr1: BuildGstr1(); break;
            case ReportKind.Gstr3b: BuildGstr3b(); break;

            // W-BJ — the two annual GST returns re-homed off dedicated page Screens (census 6.12 / 11.16 /
            // 12.1). Through RunStatutoryForm for the reason the W-V2 and W-Y4 blocks give: both engines fold
            // through GSTR-1 / GSTR-3B, which REFUSE an unscoped build on a multi-registration company by
            // throwing InvalidOperationException, and Show() has no handler of its own — the dedicated pages
            // each caught that exception and surfaced its message, and the re-home must not be the thing that
            // turns it back into a shell crash.
            case ReportKind.Gstr9AnnualReturn: RunStatutoryForm(BuildGstr9AnnualReturn); break;
            case ReportKind.Gstr9cReconciliation: RunStatutoryForm(BuildGstr9cReconciliation); break;
            // Wave 16 la (census 6.12 O1-O4): its own grid, so a refusal lands as a grid row (see the builder).
            case ReportKind.GstAnnualComputation: BuildGstAnnualComputation(); break;
            case ReportKind.CreditNotesAgainstPurchases: RunStatutoryForm(BuildCreditNotesAgainstPurchases); break;
            case ReportKind.BranchIgstExceptions: RunStatutoryForm(BuildBranchIgstExceptions); break;   // T2-227

            // W-BJ2 — the rest of the financial-year-ComboBox family. Through RunStatutoryForm for the identical
            // reason: each page's own Rebuild() catches the multi-registration refusal GSTR-3B throws and shows
            // its message, and the re-home must not be what turns that back into a shell crash.
            case ReportKind.ItcSetOffProjection:
                RunStatutoryForm(() => BuildRehomedFyScopedGstPage(new ItcSetOffReportViewModel(_company)));
                break;
            case ReportKind.QrmpIffCadence:
                RunStatutoryForm(() => BuildRehomedFyScopedGstPage(new QrmpReportViewModel(_company)));
                break;
            case ReportKind.ElectronicLedgers:
                RunStatutoryForm(() => BuildRehomedFyScopedGstPage(new ElectronicLedgersReportViewModel(_company)));
                break;

            case ReportKind.CashFlow: BuildCashFlow(); break;
            case ReportKind.FundsFlow: BuildFundsFlow(); break;
            case ReportKind.RatioAnalysis: BuildRatioAnalysis(); break;

            case ReportKind.NegativeStock: BuildNegativeStock(); break;
            case ReportKind.NegativeCashBank: BuildNegativeCashBank(); break;
            case ReportKind.MemorandumRegister: BuildMemorandumRegister(); break;
            case ReportKind.ReversingJournalRegister: BuildReversingJournalRegister(); break;
            case ReportKind.OverdueReceivables: BuildOverdueBills(OutstandingKind.Receivable); break;
            case ReportKind.OverduePayables: BuildOverdueBills(OutstandingKind.Payable); break;
            case ReportKind.PosRegister: BuildPosRegister(); break;

            case ReportKind.JobWorkInOrderBook: BuildJobWorkOrderBook(JobWorkDirection.In); break;
            case ReportKind.JobWorkOutOrderBook: BuildJobWorkOrderBook(JobWorkDirection.Out); break;
            case ReportKind.MaterialInRegister:
                BuildMaterialRegister("Material In Register", VoucherBaseType.MaterialIn, StockDirection.Inward); break;
            case ReportKind.MaterialOutRegister:
                BuildMaterialRegister("Material Out Register", VoucherBaseType.MaterialOut, StockDirection.Outward); break;

            // ---- Phase 7 slice 8 statutory TDS/TCS exception & outstanding reports (R1–R9) ----
            case ReportKind.TdsOutstanding: BuildTdsOutstanding(); break;
            case ReportKind.TdsNotDeducted: BuildTdsNotDeducted(); break;
            case ReportKind.TdsInterest: BuildTdsInterest(); break;
            case ReportKind.TdsNatureSummary: BuildTdsNatureSummary(); break;
            case ReportKind.TcsOutstanding: BuildTcsOutstanding(); break;
            case ReportKind.TcsNotCollected: BuildTcsNotCollected(); break;
            case ReportKind.TcsInterest: BuildTcsInterest(); break;
            case ReportKind.TcsNatureSummary: BuildTcsNatureSummary(); break;
            case ReportKind.LedgersWithoutPan: BuildLedgersWithoutPan(); break;

            // ---- W2-12: the report families (census 11.6 / 11.7 / 11.8) ----
            case ReportKind.SalesRegister: BuildVoucherRegister(VoucherRegisterKind.Sales); break;
            case ReportKind.PurchaseRegister: BuildVoucherRegister(VoucherRegisterKind.Purchase); break;
            case ReportKind.JournalRegister: BuildVoucherRegister(VoucherRegisterKind.Journal); break;
            case ReportKind.CreditNoteRegister: BuildVoucherRegister(VoucherRegisterKind.CreditNote); break;
            case ReportKind.DebitNoteRegister: BuildVoucherRegister(VoucherRegisterKind.DebitNote); break;
            case ReportKind.GroupSummary: BuildGroupSummary(); break;
            case ReportKind.GroupVouchers: BuildGroupVouchers(); break;
            case ReportKind.LedgerMonthlySummary: BuildLedgerMonthlySummary(); break;
            case ReportKind.Statistics: BuildStatistics(); break;

            case ReportKind.Payslip: BuildPayslip(); break;
            case ReportKind.PaySheet: BuildPaySheet(); break;
            case ReportKind.PayrollRegister: BuildPayrollRegister(); break;
            case ReportKind.AttendanceRegister: BuildAttendanceRegister(); break;
            case ReportKind.PaymentAdvice: BuildPaymentAdvice(); break;

            // ---- Wave 7 D1: Banking documents (census 8.4 / 8.7) ----
            case ReportKind.ChequePrinting: BuildChequePrinting(); break;
            case ReportKind.SupplierPaymentAdvice: BuildSupplierPaymentAdvice(); break;

            // ---- Wave J2: the rest of the banking documents (census 8.5 / 8.6) ----
            case ReportKind.ChequeRegister: BuildChequeRegister(); break;
            case ReportKind.ChequeRegisterDetail: BuildChequeRegisterDetail(); break;
            case ReportKind.DepositSlip: BuildDepositSlip(); break;
            case ReportKind.EPayments: BuildEPayments(); break;

            // W7-D2 — the PF statutory forms beyond the ECR (census 7.20). Every one of these reaches an engine
            // that THROWS on an incompletely set-up payroll (see RunStatutoryForm), and Show() has no handler.
            case ReportKind.PfForm3A: RunStatutoryForm(BuildPfForm3A); break;
            case ReportKind.PfForm5: RunStatutoryForm(BuildPfForm5); break;
            case ReportKind.PfForm6A: RunStatutoryForm(BuildPfForm6A); break;
            case ReportKind.PfForm10: RunStatutoryForm(BuildPfForm10); break;
            case ReportKind.PfForm12A: RunStatutoryForm(BuildPfForm12A); break;

            // W7-D2 — the ESI statutory forms beyond the monthly contribution file (census 7.21).
            case ReportKind.EsiForm3: RunStatutoryForm(BuildEsiForm3); break;
            case ReportKind.EsiForm5: RunStatutoryForm(BuildEsiForm5); break;
            case ReportKind.EsiForm6: RunStatutoryForm(BuildEsiForm6); break;

            // W-J1 — census rows 7.22–7.26. Wrapped in RunStatutoryForm for the same reason the forms above are:
            // these reach engines that THROW on a half-set-up payroll (a missing employee/pay head master), and
            // Show() still has no handler of its own, so an unguarded throw takes the shell down on menu activation.
            case ReportKind.AttendanceSheet: RunStatutoryForm(BuildAttendanceSheet); break;
            case ReportKind.PayHeadEmployeeBreakup: RunStatutoryForm(BuildPayHeadEmployeeBreakup); break;
            case ReportKind.EmployeePayHeadBreakup: RunStatutoryForm(BuildEmployeePayHeadBreakup); break;
            case ReportKind.PayrollStatutorySummary: RunStatutoryForm(BuildPayrollStatutorySummary); break;
            case ReportKind.IncomeTaxComputation: RunStatutoryForm(BuildIncomeTaxComputation); break;
        }

        // RQ-4: after the single-column report is built, (re)build the comparative multi-column grid when any
        // extra columns are present. This composes the engine ComparativeReport over [base spec, …extras]; the
        // plain Rows above stay intact so a switch back to single column is instant and byte-for-byte the same.
        RebuildComparative();

        // The row set is final — refresh the reusable empty-state's visibility (UI-defect C7).
        OnPropertyChanged(nameof(IsEmpty));
    }

    // =============================================================== RQ-4 comparative build / mutate

    /// <summary>
    /// The base column spec for the comparative report — the report's OWN current period/scenario, so the
    /// first comparative column always equals the plain single-column report the user is looking at.
    /// </summary>
    private ComparativeReport.ColumnSpec BaseColumnSpec()
    {
        var label = _options.Period is { } p
            ? $"{FormatDate(p.From)}–{FormatDate(p.To)}"
            : $"as at {FormatDate(_asOf)}";
        if (CurrentScenario is { } s) label += $" · {s.Name}";
        // Carry the report's OWN full options (as-of, Detailed/HideZero/%/ClosingStock, period, scenario) so the base
        // column reproduces the exact single-column report. Period/Scenario ride inside Options; leaving the spec's
        // own Period/Scenario null means OptionsFor starts from _options verbatim rather than the FY-end fallback.
        //
        // 🔴 STRIP A STALE SCENARIO ON A SCENARIO-BLIND KIND. `_options` keeps whatever scenario the picker last
        // applied, and the picker only re-writes it when the PICKER changes — not when the report kind does. So
        // viewing a Trial Balance under a scenario and then switching to Cash Flow leaves a scenario sitting in
        // `_options` that the Cash Flow build already ignores (CashFlow.Build takes a window, not options). Passing
        // it to the comparative engine would hit the engine's scenario refusal and throw on the Alt+C keystroke.
        // Stripping it here makes the base column reproduce what is actually on screen, which is the contract.
        return new ComparativeReport.ColumnSpec(label, Period: null, Scenario: null, Options: ColumnOptions);
    }

    /// <summary>
    /// The report options EVERY comparative column (base and added alike) starts from.
    ///
    /// <para>🔴 <b>One accessor, because getting this right in one of the three call sites and not the others is
    /// exactly the bug it exists to prevent — and that bug was committed here once already.</b> <c>_options</c>
    /// retains whatever scenario the picker last applied, and the picker rewrites it only when the PICKER
    /// changes, not when the report kind does. So a Trial Balance viewed under a scenario, then switched to Cash
    /// Flow, leaves a scenario in <c>_options</c> that the Cash Flow build already ignores (it takes a window,
    /// not options) — and handing it to the comparative engine trips the engine's scenario refusal and throws on
    /// the Alt+C keystroke. Stripping it on a scenario-blind kind makes every column reproduce what is actually
    /// on screen. The base spec, Alt+C and the Alt+N axes all read it from here.</para>
    /// </summary>
    private ReportOptions ColumnOptions =>
        SupportsComparativeScenarioColumns ? _options : _options.WithScenario(null);

    /// <summary>
    /// Rebuilds <see cref="ComparativeColumns"/> + <see cref="ComparativeRows"/> from the base column spec plus
    /// the added extra columns. A no-op (clears both collections) when there are no extras or the current kind is
    /// not comparative, so the report stays single-column. Signed engine values are formatted per kind here.
    /// </summary>
    private void RebuildComparative()
    {
        ComparativeColumns.Clear();
        ComparativeRows.Clear();
        SelectedLine = null;
        NotifyComparativeVisibility();

        if (_extraColumns.Count == 0 || ComparativeKind is not { } kind) return;

        var specs = new List<ComparativeReport.ColumnSpec> { BaseColumnSpec() };
        specs.AddRange(_extraColumns);
        SelectedRow = null;   // the single-column row it marked is hidden now; Enter and Alt+X must not act on it

        var comparative = ComparativeReport.Build(_company, kind, specs);

        foreach (var c in comparative.Columns)
            ComparativeColumns.Add(new ComparativeColumnVM(c.Label, ColumnTotalLines(kind, c)));

        foreach (var row in comparative.Rows)
        {
            var cells = new List<string>(row.Values.Count);
            foreach (var v in row.Values)
                cells.Add(v is { } m ? FormatSignedByKind(kind, m) : string.Empty);
            ComparativeRows.Add(new ComparativeRowVM(row.Label, row.GroupName, cells));
        }

        NotifyComparativeVisibility();
    }

    /// <summary>Notifies the comparative-mode flags so the view swaps between the single-column and multi-column grids.</summary>
    private void NotifyComparativeVisibility()
    {
        OnPropertyChanged(nameof(IsComparative));
        OnPropertyChanged(nameof(ShowSingleAccountingGrid));
        OnPropertyChanged(nameof(ShowSingleInventoryGrid));
    }

    /// <summary>
    /// The per-column total appropriate to the kind, <b>as one metric-and-figure PAIR per metric</b> (TB: Dr and
    /// Cr; BS: Liab and Assets; P&amp;L: net; Cash Flow: open/net/close; Funds Flow: sources and applications;
    /// Stock: closing value). <see cref="ComparativeColumnVM.TotalText"/> joins them back into the single bold
    /// line the grid header shows, so the screen reads exactly as it always has.
    ///
    /// <para>🔴 <b>WHY THIS IS STRUCTURED AND NOT A STRING, MEASURED ON THE EMITTED PDF.</b> The joined line is
    /// a reconciliation SENTENCE — <c>"Open 1,00,000.00 · Net 45,000.00 · Close 55,000.00"</c>, fifty-odd
    /// characters. The print projector emitted it as a data row inside the comparison columns, which are
    /// right-aligned; <c>ReportPdf.IsFigureColumn</c> is <c>Align == Right</c> and a figure column's width FLOOR
    /// is its full requirement, so EVERY comparison column's floor became that sentence's width instead of a
    /// money figure's. Past a handful of columns the floors alone exceeded the sheet and the renderer took its
    /// own documented "not even the floors fit, nothing can be printed whole" branch: at the default Alt+N
    /// monthly Cash Flow every Particulars cell drew as <c>"..."</c> and every figure as <c>"37,000...."</c> —
    /// <b>with the In/Out suffix clipped off, so a clipped outflow was identical to an inflow.</b> A comparative
    /// Trial Balance printed 0 of 12 labels and 0 of 12 figures. Splitting the sentence into one short money row
    /// per metric is what lets the printed page carry money figures in money-width columns.</para>
    /// </summary>
    private static IReadOnlyList<ComparativeColumnTotal> ColumnTotalLines(
        ComparativeReportKind kind, ComparativeReport.Column c) => kind switch
    {
        ComparativeReportKind.TrialBalance => new ComparativeColumnTotal[]
        {
            new("Dr", IndianFormat.AmountAlways(c.TotalDebit)),
            new("Cr", IndianFormat.AmountAlways(c.TotalCredit)),
        },
        ComparativeReportKind.BalanceSheet => new ComparativeColumnTotal[]
        {
            new("Liab", IndianFormat.AmountAlways(c.TotalLiabilities)),
            new("Assets", IndianFormat.AmountAlways(c.TotalAssets)),
        },
        // The metric NAME carries the side here, because the figure is a magnitude: a column that lost money is
        // captioned "Net Loss" and one that made money "Net Profit", exactly as the single line always read.
        ComparativeReportKind.ProfitAndLoss => new ComparativeColumnTotal[]
        {
            new(c.NetProfit.Amount >= 0m ? "Net Profit" : "Net Loss",
                IndianFormat.AmountAlways(new Money(Math.Abs(c.NetProfit.Amount)))),
        },
        ComparativeReportKind.StockSummary => new ComparativeColumnTotal[]
        {
            new(string.Empty, IndianFormat.AmountAlways(c.StockClosingValue)),
        },
        // Cash Flow's column total is the statement's own reconciliation line: opening + net == closing. Showing
        // the net alone would leave the operator unable to tell a quiet month from a month that moved and came
        // back, which is the whole reason a cash column is read beside its neighbours.
        ComparativeReportKind.CashFlow => new ComparativeColumnTotal[]
        {
            new("Open", IndianFormat.AmountAlways(c.CashOpening)),
            new("Net", IndianFormat.AmountAlways(c.CashNetFlow)),
            new("Close", IndianFormat.AmountAlways(c.CashClosing)),
        },
        // Funds Flow balances by construction, so both sides are shown: a column where they differ is a defect
        // the operator can see rather than one the grid hides.
        ComparativeReportKind.FundsFlow => new ComparativeColumnTotal[]
        {
            new("Sources", IndianFormat.AmountAlways(c.TotalSources)),
            new("Applic.", IndianFormat.AmountAlways(c.TotalApplications)),
        },
        _ => System.Array.Empty<ComparativeColumnTotal>(),
    };

    /// <summary>
    /// Formats a SIGNED engine value for a comparative cell. The sign carries the side (TB +Dr/−Cr, P&amp;L
    /// +income/−expense, BS +liability/−asset, Stock = closing value ≥ 0). The magnitude is shown Indian-style;
    /// a Dr/Cr suffix is appended for the balance kinds so the side reads without a separate column.
    /// </summary>
    private static string FormatSignedByKind(ComparativeReportKind kind, Money value)
    {
        var magnitude = IndianFormat.Amount(new Money(Math.Abs(value.Amount)));
        return kind switch
        {
            ComparativeReportKind.TrialBalance => value.Amount >= 0m ? $"{magnitude} Dr" : $"{magnitude} Cr",
            ComparativeReportKind.BalanceSheet => magnitude, // side implied by the row's group; keep it clean
            ComparativeReportKind.ProfitAndLoss => magnitude,
            // 🔴 The two flow statements MUST show their side on the cell, because the side is the whole reading
            // and it is NOT implied by the row: the same counterparty releases cash one month and absorbs it the
            // next, and the same ledger sources funds one quarter and applies them the next. A bare magnitude
            // here would render an outflow identically to an inflow — the reader would see a number that is
            // exactly as wrong as it is plausible. The single-column statements carry the side as a section
            // heading; a comparative grid has no sections to carry it, so the cell does.
            ComparativeReportKind.CashFlow =>
                value.Amount >= 0m ? $"{magnitude} In" : $"{magnitude} Out",
            ComparativeReportKind.FundsFlow =>
                value.Amount >= 0m ? $"{magnitude} Src" : $"{magnitude} App",
            _ => magnitude,
        };
    }

    /// <summary>
    /// Alt+C — appends one comparison column (a period window and/or a scenario with a display label) and
    /// re-renders the report as a multi-column comparative grid. A no-op on a non-comparative report kind or on
    /// an inverted period window (rejected, matching the single-column period-set behaviour). Returns whether the
    /// column was actually added, so the panel can surface a validation failure instead of a false success.
    /// </summary>
    public bool AddComparisonColumn(string label, PeriodRange? period, Scenario? scenario)
    {
        if (!SupportsComparative) return false;
        if (period is { } p && !p.IsValid) return false; // reject an inverted window
        // 🔴 Refuse a scenario column on a scenario-blind kind HERE as well as in the engine. The engine throws,
        // which is right for a programming error, but this is a user gesture: it must come back as a declined
        // action the panel can explain, not an exception — and above all not as a column that quietly shows the
        // actual books under a scenario's name.
        if (scenario is not null && !SupportsComparativeScenarioColumns) return false;

        var text = string.IsNullOrWhiteSpace(label) ? DefaultColumnLabel(period, scenario) : label.Trim();
        // Carry the report's OWN display options (Detailed/HideZero/%/ClosingStock) so every column renders
        // consistently with the base; the spec's own period/scenario are overlaid on top of them by the engine.
        // ColumnOptions — not _options — so a scenario left over from a previous kind cannot ride in here. The
        // guard above only sees the scenario ARGUMENT; this one is hiding inside the carried options.
        _extraColumns.Add(new ComparativeReport.ColumnSpec(text, period, scenario, Options: ColumnOptions));
        RebuildComparative();
        return true;
    }

    /// <summary>A sensible default label for an added column when the user leaves the label blank.</summary>
    private string DefaultColumnLabel(PeriodRange? period, Scenario? scenario)
    {
        var label = period is { } p ? $"{FormatDate(p.From)}–{FormatDate(p.To)}" : $"as at {FormatDate(_asOf)}";
        if (scenario is { } s) label += $" · {s.Name}";
        return label;
    }

    /// <summary>
    /// Alt+N (by month) — replaces the extra columns with one column per calendar month across the current
    /// period (or books-begin → as-of when no explicit period is set). The base column stays first, so the
    /// months read alongside the whole-period base. A no-op on a non-comparative kind.
    /// </summary>
    public bool AutoColumnsByMonth() => AutoColumnsByPeriodicity(ColumnPeriodicity.Monthly);

    /// <summary>
    /// Alt+N (by period) — replaces the extra columns with one column per <paramref name="periodicity"/> bucket
    /// across the current period (or books-begin → as-of when no explicit period is set). The base column stays
    /// first, so the buckets read alongside the whole-period base. A no-op on a non-comparative kind, or when the
    /// window yields no buckets.
    ///
    /// <para>The periodicity list is the vendor's own — <i>"add periodic columns like monthly, quarterly, weekly,
    /// and so on"</i> (<c>help.tallysolutions.com/funds-flow-report-tally/</c>) and <i>"you can configure the
    /// columns to appear quarterly, weekly, daily, fortnightly, and so on"</i>
    /// (<c>help.tallysolutions.com/cash-flow-and-projection-report-tally/</c>), both opened by content
    /// 2026-10-20. Before this, the only axes were monthly and by-scenario.</para>
    /// </summary>
    public bool AutoColumnsByPeriodicity(ColumnPeriodicity periodicity)
    {
        if (!SupportsComparative) return false;
        var period = _options.Period ?? new PeriodRange(_company.BooksBeginFrom, _asOf);
        var specs = ComparativeReport.PeriodicColumns(period, periodicity);
        // An inverted or empty window yields no buckets; say so rather than silently clearing the grid.
        if (specs.Count == 0) return false;

        _extraColumns.Clear();
        // Inherit the report's display flags on every column (each bucket overlays its own period).
        //
        // 🔴 WHAT ColumnOptions ACTUALLY DOES WITH A CARRIED SCENARIO, STATED CORRECTLY. The previous comment
        // here read "An auto-column axis is a PERIOD axis, so strip it" — and that is NOT what happens.
        // ColumnOptions strips the scenario only on a scenario-BLIND kind; on a kind that supports one it passes
        // `_options` through untouched. So on a Trial Balance being viewed under a scenario, EVERY Alt+N bucket
        // is a scenario column — the axis is the period, but the basis stays the scenario the operator is
        // looking at. That is the defensible behaviour (the buckets reproduce what is on screen, which is the
        // whole contract of the base spec), and it is the comment that was wrong rather than the code. What the
        // strip is for is the OTHER case: a scenario left in `_options` by a previous kind, which on Cash Flow
        // or Funds Flow the engine refuses outright and would turn the Alt+N keystroke into an exception.
        foreach (var spec in specs)
            _extraColumns.Add(spec with { Options = ColumnOptions });
        RebuildComparative();
        return true;
    }

    /// <summary>
    /// Alt+N (by scenario) — replaces the extra columns with one column per scenario defined on the company,
    /// over the current period/as-of window. Returns false (and adds nothing) when the company has no scenarios,
    /// so the panel can report that there is nothing to compare. A no-op on a non-comparative kind.
    /// </summary>
    public bool AutoColumnsByScenario()
    {
        if (!SupportsComparative) return false;
        // 🔴 Scenario-blind kinds decline the axis instead of generating columns that reproduce the actuals.
        if (!SupportsComparativeScenarioColumns) return false;
        if (_company.Scenarios.Count == 0) return false;

        var period = _options.Period ?? new PeriodRange(_company.BooksBeginFrom, _asOf);
        _extraColumns.Clear();
        // The base column already carries the actual books, so generate the scenario columns WITHOUT the engine's
        // leading "Actual" column (it would duplicate the base). One extra column per scenario. Inherit the
        // report's display flags on each (each column overlays its own period + scenario).
        foreach (var spec in ComparativeReport.ScenarioColumns(_company, period, includeActualColumn: false))
            _extraColumns.Add(spec with { Options = _options });
        RebuildComparative();
        return true;
    }

    /// <summary>Clears every extra column, returning the report to its plain single-column view (Alt+C/Alt+N reset).</summary>
    public void ClearComparative()
    {
        _extraColumns.Clear();
        RebuildComparative();
    }

    /// <summary>The number of extra (non-base) comparison columns currently added — for the shell/tests.</summary>
    public int ExtraColumnCount => _extraColumns.Count;

    // =============================================================== RQ-8 Save View (config tuple only)

    /// <summary>
    /// The stable, opaque report-kind tokens that the persisted <see cref="SavedReportView.ReportKind"/> string
    /// carries — one per <see cref="ReportKind"/>. These are frozen forever: renaming the Desktop enum must NOT
    /// change a token (an already-saved view still resolves), so the map is authored by hand, not <c>ToString()</c>.
    /// </summary>
    private static readonly IReadOnlyDictionary<ReportKind, string> KindTokens = new Dictionary<ReportKind, string>
    {
        [ReportKind.TrialBalance] = "TrialBalance",
        [ReportKind.BalanceSheet] = "BalanceSheet",
        [ReportKind.ProfitAndLoss] = "ProfitAndLoss",
        [ReportKind.DayBook] = "DayBook",
        [ReportKind.OptionalVouchersRegister] = "OptionalVouchersRegister",
        [ReportKind.CancelledVouchersRegister] = "CancelledVouchersRegister",
        [ReportKind.PostDatedVouchersRegister] = "PostDatedVouchersRegister",
        [ReportKind.StockSummary] = "StockSummary",
        [ReportKind.GodownSummary] = "GodownSummary",
        [ReportKind.StockItemMovement] = "StockItemMovement",
        [ReportKind.ReceiptNoteRegister] = "ReceiptNoteRegister",
        [ReportKind.DeliveryNoteRegister] = "DeliveryNoteRegister",
        [ReportKind.RejectionRegister] = "RejectionRegister",
        [ReportKind.PhysicalStockRegister] = "PhysicalStockRegister",
        [ReportKind.OrderRegister] = "OrderRegister",
        [ReportKind.ReorderStatus] = "ReorderStatus",
        [ReportKind.Batchwise] = "Batchwise",
        [ReportKind.BatchAgeAnalysis] = "BatchAgeAnalysis",
        [ReportKind.PriceList] = "PriceList",
        [ReportKind.TaxAnalysis] = "TaxAnalysis",
        [ReportKind.Gstr1] = "Gstr1",
        [ReportKind.Gstr3b] = "Gstr3b",
        [ReportKind.CashFlow] = "CashFlow",
        [ReportKind.FundsFlow] = "FundsFlow",
        [ReportKind.RatioAnalysis] = "RatioAnalysis",
        [ReportKind.NegativeStock] = "NegativeStock",
        [ReportKind.NegativeCashBank] = "NegativeCashBank",
        [ReportKind.MemorandumRegister] = "MemorandumRegister",
        [ReportKind.ReversingJournalRegister] = "ReversingJournalRegister",
        [ReportKind.OverdueReceivables] = "OverdueReceivables",
        [ReportKind.OverduePayables] = "OverduePayables",
        [ReportKind.PosRegister] = "PosRegister",
        [ReportKind.JobWorkInOrderBook] = "JobWorkInOrderBook",
        [ReportKind.JobWorkOutOrderBook] = "JobWorkOutOrderBook",
        [ReportKind.MaterialInRegister] = "MaterialInRegister",
        [ReportKind.MaterialOutRegister] = "MaterialOutRegister",
        [ReportKind.TdsOutstanding] = "TdsOutstanding",
        [ReportKind.TdsNotDeducted] = "TdsNotDeducted",
        [ReportKind.TdsInterest] = "TdsInterest",
        [ReportKind.TdsNatureSummary] = "TdsNatureSummary",
        [ReportKind.TcsOutstanding] = "TcsOutstanding",
        [ReportKind.TcsNotCollected] = "TcsNotCollected",
        [ReportKind.TcsInterest] = "TcsInterest",
        [ReportKind.TcsNatureSummary] = "TcsNatureSummary",
        [ReportKind.LedgersWithoutPan] = "LedgersWithoutPan",
        [ReportKind.Payslip] = "Payslip",
        [ReportKind.PaySheet] = "PaySheet",
        [ReportKind.PayrollRegister] = "PayrollRegister",
        [ReportKind.AttendanceRegister] = "AttendanceRegister",
        [ReportKind.PaymentAdvice] = "PaymentAdvice",
        [ReportKind.SalesRegister] = "SalesRegister",
        [ReportKind.PurchaseRegister] = "PurchaseRegister",
        [ReportKind.JournalRegister] = "JournalRegister",
        [ReportKind.CreditNoteRegister] = "CreditNoteRegister",
        [ReportKind.DebitNoteRegister] = "DebitNoteRegister",
        [ReportKind.GroupSummary] = "GroupSummary",
        [ReportKind.GroupVouchers] = "GroupVouchers",
        [ReportKind.LedgerMonthlySummary] = "LedgerMonthlySummary",
        [ReportKind.Statistics] = "Statistics",
        [ReportKind.ChequePrinting] = "ChequePrinting",
        [ReportKind.SupplierPaymentAdvice] = "SupplierPaymentAdvice",
        [ReportKind.ChequeRegister] = "ChequeRegister",
        [ReportKind.ChequeRegisterDetail] = "ChequeRegisterDetail",
        [ReportKind.DepositSlip] = "DepositSlip",
        [ReportKind.EPayments] = "EPayments",
        // W7-D2 payroll statutory forms (census 7.20 / 7.21). Every ReportKind MUST appear here: TokenFor indexes
        // this dictionary directly, so a kind with no token throws KeyNotFoundException the moment an operator
        // presses Alt+K to save the view — which is what these eight did before this line existed.
        // The tokens are PERSISTED in saved views, so they are frozen: rename a kind and this string stays.
        [ReportKind.PfForm3A] = "PfForm3A",
        [ReportKind.PfForm5] = "PfForm5",
        [ReportKind.PfForm6A] = "PfForm6A",
        [ReportKind.PfForm10] = "PfForm10",
        [ReportKind.PfForm12A] = "PfForm12A",
        [ReportKind.EsiForm3] = "EsiForm3",
        [ReportKind.EsiForm5] = "EsiForm5",
        [ReportKind.EsiForm6] = "EsiForm6",
        // W-J1 — census rows 7.22–7.26. Same rule as the block above: a kind with no token here throws
        // KeyNotFoundException the moment an operator presses Alt+K on it. The tokens are PERSISTED, so frozen.
        [ReportKind.AttendanceSheet] = "AttendanceSheet",
        [ReportKind.PayHeadEmployeeBreakup] = "PayHeadEmployeeBreakup",
        [ReportKind.EmployeePayHeadBreakup] = "EmployeePayHeadBreakup",
        [ReportKind.PayrollStatutorySummary] = "PayrollStatutorySummary",
        [ReportKind.IncomeTaxComputation] = "IncomeTaxComputation",
        // W-K1 (census 9.8 / 9.7 / 9.6). Frozen tokens — see this map's doc comment: a saved view stores the
        // STRING, so renaming the enum member must never change what is written here.
        [ReportKind.VatComputation] = "VatComputation",
        [ReportKind.CstFormsReceivable] = "CstFormsReceivable",
        [ReportKind.CstFormsIssuable] = "CstFormsIssuable",
        [ReportKind.PurchaseBillsPending] = "PurchaseBillsPending",
        [ReportKind.SalesBillsPending] = "SalesBillsPending",
        [ReportKind.StockItemCostAnalysis] = "StockItemCostAnalysis",
        [ReportKind.StockGroupCostAnalysis] = "StockGroupCostAnalysis",
        [ReportKind.CostTrackBreakup] = "CostTrackBreakup",
        [ReportKind.JobWorkAnalysis] = "JobWorkAnalysis",
        // W-V2 (census 11.9 / 11.10 / 11.11 / 7.13 / 7.14). Same rule as every block above and it is not
        // optional: TokenFor indexes this dictionary DIRECTLY, so a kind missing from it throws
        // KeyNotFoundException the moment an operator presses Alt+K on that report — and Alt+K saved views is
        // one of the gestures the re-home exists to hand these reports, so omitting a token here would have
        // turned the fix into a crash. Frozen strings: a saved view persists the STRING, so renaming the enum
        // member must never change what is written here.
        [ReportKind.ReceivablesOutstanding] = "ReceivablesOutstanding",
        [ReportKind.PayablesOutstanding] = "PayablesOutstanding",
        [ReportKind.LedgerOutstandings] = "LedgerOutstandings",
        [ReportKind.GroupOutstandings] = "GroupOutstandings",
        [ReportKind.CostCategorySummary] = "CostCategorySummary",
        [ReportKind.CostCentreBreakup] = "CostCentreBreakup",
        [ReportKind.CostCentreLedgerBreakup] = "CostCentreLedgerBreakup",
        [ReportKind.CostCentreMonthlySummary] = "CostCentreMonthlySummary",
        [ReportKind.BudgetVariance] = "BudgetVariance",
        [ReportKind.GratuityProvisionRegister] = "GratuityProvisionRegister",
        [ReportKind.BonusRegister] = "BonusRegister",
        // W-Y4 (census 11.11 + the two challan reconciliations). Same rule, and it is load-bearing for the same
        // reason: TokenFor indexes this dictionary DIRECTLY, so a kind missing from it throws
        // KeyNotFoundException the instant an operator presses Alt+K on that report — and Alt+K saved views is one
        // of the gestures these re-homes exist to hand these reports, so an omission here would turn the fix into
        // a crash on the feature being delivered. Frozen strings: a saved view persists the STRING.
        [ReportKind.InterestCalculation] = "InterestCalculation",
        [ReportKind.TdsChallanReconciliation] = "TdsChallanReconciliation",
        [ReportKind.TcsChallanReconciliation] = "TcsChallanReconciliation",
        // W-BJ (census 6.12 / 11.16 / 12.1) — the two annual GST returns. Same rule, same reason: TokenFor
        // indexes this dictionary DIRECTLY, so an omission turns Ctrl+H (Change View) > Save View into a
        // KeyNotFoundException on the very gesture the re-home delivers. Frozen strings.
        [ReportKind.Gstr9AnnualReturn] = "Gstr9AnnualReturn",
        [ReportKind.Gstr9cReconciliation] = "Gstr9cReconciliation",
        // Wave 16 (la, IV-458) — GST Annual Computation. A saved view reopens its overall summary. Frozen string.
        [ReportKind.GstAnnualComputation] = "GstAnnualComputation",
        [ReportKind.CreditNotesAgainstPurchases] = "CreditNotesAgainstPurchases",
        [ReportKind.BranchIgstExceptions] = "BranchIgstExceptions",   // T2-227 (wave 19). Frozen string.
        // W-BJ2 — the rest of the financial-year-ComboBox family. Same rule, same reason. Frozen strings.
        [ReportKind.ItcSetOffProjection] = "ItcSetOffProjection",
        [ReportKind.QrmpIffCadence] = "QrmpIffCadence",
        [ReportKind.ElectronicLedgers] = "ElectronicLedgers",
    };

    private static readonly IReadOnlyDictionary<string, ReportKind> TokenKinds =
        KindTokens.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal);

    /// <summary>Maps a Desktop <see cref="ReportKind"/> to its stable persisted token.</summary>
    public static string TokenFor(ReportKind kind) => KindTokens[kind];

    /// <summary>Resolves a persisted token back to a Desktop <see cref="ReportKind"/>, or null when unknown
    /// (a view saved by a newer build the engine token no longer maps — the caller skips it rather than crash).</summary>
    public static ReportKind? KindFor(string token) =>
        TokenKinds.TryGetValue(token, out var kind) ? kind : null;

    /// <summary>
    /// Captures the report's CURRENT configuration as a config-only <see cref="SavedReportView"/> (RQ-8) — its
    /// kind token, period/as-of, detailed flag, F12 options, scenario NAME, sort/filter thresholds and the
    /// comparative columns. No computed figure is captured: applying the view later recomputes the report from
    /// the live company (ER-9), so a saved view can never go stale.
    /// </summary>
    public SavedReportView ToSavedView() => new()
    {
        ReportKind = TokenFor(Kind),
        AsOfDate = _options.AsOfDate,
        PeriodFrom = _options.Period?.From,
        PeriodTo = _options.Period?.To,
        Detailed = _options.Detailed,
        HideZeroBalances = _options.HideZeroBalances,
        ShowPercentages = _options.ShowPercentages,
        ClosingStock = _options.ClosingStock,
        ScenarioName = _options.Scenario?.Name,
        SortKey = _sortFilter.SortKey,
        SortAscending = _sortFilter.Ascending,
        FilterMinRupees = _sortFilter.Min?.Amount,
        FilterMaxRupees = _sortFilter.Max?.Amount,
        FilterNameContains = _sortFilter.NameContains,
        // 🔴 T2-125(iv): the two parameters Save View used to DROP. A view saved as "Purchases only, with
        // narration" re-opened as the whole book without narration, and nothing said so. Captured
        // UNCONDITIONALLY — the backing fields are already reset to their defaults by Show(Kind) whenever the
        // viewer moves to a kind that does not support them, so there is no inert value here to capture.
        VoucherTypeFilterId = _voucherTypeFilterId,
        ShowNarration = _showNarration,
        // Census 11.2 (IV-330): captured unconditionally for the same reason as the two above - Show(Kind) resets
        // it on every kind but the P&L, so there is no inert value to capture.
        ShowVerticalProfitAndLoss = _showVerticalProfitAndLoss,
        ShowWithGrossProfit = _showWithGrossProfit, // census 11.2 (IV-360), same reasoning
        ComparativeColumns = _extraColumns.Count == 0
            ? null
            : _extraColumns.Select(c => new SavedComparativeColumn
            {
                Label = c.Label,
                PeriodFrom = c.Period?.From,
                PeriodTo = c.Period?.To,
                ScenarioName = c.Scenario?.Name,
            }).ToList(),
    };

    /// <summary>
    /// Re-applies a saved <paramref name="view"/> (RQ-8) to this report and RECOMPUTES it: rebuilds the
    /// <see cref="ReportOptions"/> (period/as-of/detail/F12/scenario), the <see cref="ReportSortFilter"/> view
    /// (sort + rupee thresholds + name filter) and the comparative columns, re-binding every scenario NAME to a
    /// live scenario on this company (an unknown name → the actual books, ER-9). The report kind is assumed to
    /// already match this view model's <see cref="Kind"/> (the shell opens a fresh report of the saved kind).
    /// Never loads figures — the projection re-runs through the engine so the on-screen numbers are identical to
    /// configuring the same options by hand.
    /// </summary>
    public void ApplySavedView(SavedReportView view)
    {
        if (view is null) throw new ArgumentNullException(nameof(view));

        // ---- ReportOptions (RQ-1/2/6) ----
        var options = ReportOptions.AsOf(view.AsOfDate)
            .WithDetailed(view.Detailed)
            .WithHideZeroBalances(view.HideZeroBalances)
            .WithShowPercentages(view.ShowPercentages)
            .WithClosingStock(view.ClosingStock)
            .WithScenario(ScenarioByName(view.ScenarioName));
        if (view.PeriodFrom is { } from && view.PeriodTo is { } to)
        {
            var range = new PeriodRange(from, to);
            if (range.IsValid) options = options.WithPeriod(range);
        }
        _options = options;

        // Keep the scenario picker in step so the header/subtitle and a later re-save reflect the applied scenario.
        // Assign the BACKING FIELD (not the SelectedScenario property): the property setter fires
        // OnSelectedScenarioChanged, which would overwrite the _options we just built from the view and recompute
        // twice. We already rebuild _options above and Show(Kind) below, so bypass the side-effect and just notify.
#pragma warning disable MVVMTK0034
        _selectedScenario = Scenarios.FirstOrDefault(o => o.Scenario == _options.Scenario) ?? Scenarios[0];
#pragma warning restore MVVMTK0034
        OnPropertyChanged(nameof(SelectedScenario));

        // ---- ReportSortFilter (RQ-3) ----
        _sortFilter = ReportSortFilter.None
            .WithSort(view.SortKey, view.SortAscending)
            .WithRange(
                view.FilterMinRupees is { } min ? Money.FromRupees(min) : null,
                view.FilterMaxRupees is { } max ? Money.FromRupees(max) : null)
            .WithNameContains(view.FilterNameContains);

        // ---- the two Day-Book-family parameters (T2-125(iv)) ----
        // 🔴 RE-BOUND TO THE LIVE COMPANY, NOT RESTORED BLIND — the same ER-9 rule the scenario NAME follows a
        // few lines up. A saved voucher-type id whose type has since been DELETED falls back to the vendor's
        // unfiltered book, because a filter that matches nothing would render an empty Day Book under a subtitle
        // claiming "— Purchase only", which is the wrong-figures shape and not a cosmetic one. The type's NAME is
        // re-read from the live company rather than stored, so a renamed type shows its current name.
        //
        // 🔴 AND BOTH ARE GATED ON THE SAME PREDICATES THE SETTERS USE. A view saved on a Day Book is applied to
        // a report of the saved kind (the shell opens one), so the gates normally agree — but honouring a
        // narrowing on a kind that cannot apply it is precisely the dead-field defect census T1-14 records.
        //
        // The BACKING FIELDS are assigned, not the public setters: SetVoucherTypeFilter / SetShowNarration each
        // call Show(Kind), and this method ends with its own Show(Kind). That is the identical reasoning — and
        // the identical #pragma — the _selectedScenario assignment above documents.
        var savedTypeId = SupportsVoucherTypeFilter ? view.VoucherTypeFilterId : null;
        var savedType = savedTypeId is { } stid ? _company.FindVoucherType(stid) : null;
        _voucherTypeFilterId = savedType?.Id;
        _voucherTypeFilterName = savedType?.Name ?? string.Empty;
        _showNarration = SupportsNarration && view.ShowNarration;
        OnPropertyChanged(nameof(VoucherTypeFilterId));
        OnPropertyChanged(nameof(VoucherTypeFilterName));
        OnPropertyChanged(nameof(ShowNarration));
        // Census 11.2 (IV-330): keyed on the kind, as the Show(Kind) reset is.
        _showVerticalProfitAndLoss = Kind is ReportKind.ProfitAndLoss && view.ShowVerticalProfitAndLoss;
        OnPropertyChanged(nameof(ShowVerticalProfitAndLoss));
        _showWithGrossProfit = Kind is ReportKind.ProfitAndLoss && view.ShowWithGrossProfit;
        OnPropertyChanged(nameof(ShowWithGrossProfit));
        OnPropertyChanged(nameof(SupportsShowWithGrossProfit));

        // ---- comparative columns (RQ-4) ----
        _extraColumns.Clear();
        if (view.ComparativeColumns is { Count: > 0 } cols)
            foreach (var c in cols)
            {
                PeriodRange? period = c.PeriodFrom is { } cf && c.PeriodTo is { } ct
                    ? new PeriodRange(cf, ct) : null;
                // 🔴 THE FOURTH COLUMN-SPEC SITE. ColumnOptions exists so that no site hands the engine a
                // scenario on a scenario-blind kind, and its own summary names three — the base spec, Alt+C and
                // the Alt+N axes. THIS one was missed, and it is the only site that can carry a scenario in
                // from OUTSIDE the session: a saved view restores `_options` straight from its stored
                // ScenarioName with no SupportsScenario gate, and the per-column ScenarioName with none either.
                // Either one on a Cash Flow / Funds Flow view with columns reached the engine's scenario refusal
                // and threw ArgumentException out of Alt+K, which the shell does not catch.
                _extraColumns.Add(new ComparativeReport.ColumnSpec(
                    c.Label,
                    period,
                    SupportsComparativeScenarioColumns ? ScenarioByName(c.ScenarioName) : null,
                    Options: ColumnOptions));
            }

        NotifyParameterChanged();
        OnPropertyChanged(nameof(SortFilter));
        Show(Kind); // RECOMPUTE — figures are never loaded from the view (ER-9).
    }

    /// <summary>Resolves a scenario NAME to a live scenario on this company, or null (actual books) when the
    /// name is null/empty or matches no scenario — the ER-9 re-bind-on-apply rule.</summary>
    private Scenario? ScenarioByName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        return _company.Scenarios.FirstOrDefault(s =>
            string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The RQ-7 universal drill: Enter (or double-click) on the highlighted report row drills into the
    /// appropriate target, dispatched by report kind. It is deliberately a SAFE NO-OP on any non-drillable row
    /// (section headers, totals, folded Net Profit, derived Stock-in-Hand, ratio/statement computed lines) —
    /// those carry no drill key, so the engine is never called with <see cref="Guid.Empty"/>:
    /// <list type="bullet">
    /// <item>Stock Summary → the existing <see cref="DrillToMovementRequested"/> (item's movement report).</item>
    /// <item>Trial Balance / Balance Sheet / Profit &amp; Loss → <see cref="DrillToLedgerRequested"/> (that
    /// ledger's vouchers, a <c>LedgerBook</c>, for the report's current period).</item>
    /// <item>Day Book → <see cref="DrillToVoucherRequested"/> (that voucher's read-only detail).</item>
    /// </list>
    /// </summary>
    public void Drill(ReportRow? row)
    {
        if (row is null) return;

        switch (Kind)
        {
            case ReportKind.StockSummary:
            case ReportKind.ReorderStatus:
                // Both carry the row's stock item so Enter / double-click opens that item's Stock Item Movement.
                if (row.DrillStockItemId is { } itemId)
                    DrillToMovementRequested?.Invoke(itemId);
                break;

            case ReportKind.TrialBalance:
            case ReportKind.BalanceSheet:
            case ReportKind.ProfitAndLoss:
                if (row.DrillLedgerId != Guid.Empty)
                    // A P&L line is a flow figure (period movement) — drill it as movement-in-window so the
                    // opened ledger-book reconciles to the clicked figure; TB/BS lines are point-in-time.
                    DrillToLedgerRequested?.Invoke(row.DrillLedgerId, DrillFrom, DrillTo,
                        Kind == ReportKind.ProfitAndLoss);
                break;

            case ReportKind.DayBook:
            // W28 V3 — the three Ctrl+J exception registers drill EXACTLY as the Day Book does, because they are
            // the Day Book filtered by one flag and carry its rows verbatim. Sharing the arm rather than copying
            // it is what stops one of the three quietly losing the pure-stock branch below, which is the defect
            // census rows 4.9–4.16 record against every earlier consumer of a DayBookRow.
            case ReportKind.OptionalVouchersRegister:
            case ReportKind.CancelledVouchersRegister:
            case ReportKind.PostDatedVouchersRegister:
                if (row.DrillVoucherId != Guid.Empty)
                    DrillToVoucherRequested?.Invoke(row.DrillVoucherId);
                // Census rows 4.9–4.16: the Day Book now lists the pure-stock aggregate too, and a row nobody
                // can open is only half a listing. Its own event because its own drill target is a different
                // shape — stock lines, not Dr/Cr lines — so one handler could not render both.
                else if (row.DrillInventoryVoucherId != Guid.Empty)
                    DrillToInventoryVoucherRequested?.Invoke(row.DrillInventoryVoucherId);
                break;

            // ---- Census 9.2 — THE FOUR JOB WORK REGISTERS. Enter drills to the pure-stock voucher the row
            // stands for. These four carry ONLY DrillInventoryVoucherId (a Job Work order and a Material movement
            // are InventoryVouchers, never accounting ones), so there is no DrillVoucherId branch to try first —
            // and putting a pure-stock id in the accounting slot would be a dead key, which is the defect
            // ReportRow.DrillInventoryVoucherId exists to keep apart.
            //
            // 🔴 WITHOUT THIS ARM Enter WAS A SILENT NO-OP on all four, even though the builders set the drill id:
            // this switch has no default, so a kind with no case falls straight out and the keystroke does
            // nothing. Carrying the id enabled Ctrl+Enter, Alt+X and Alt+D (which resolve it through the shell,
            // not through this switch) but NOT Enter, and three shipped comments claimed otherwise. ----
            case ReportKind.JobWorkInOrderBook:
            case ReportKind.JobWorkOutOrderBook:
            case ReportKind.MaterialInRegister:
            case ReportKind.MaterialOutRegister:
                if (row.DrillInventoryVoucherId != Guid.Empty)
                    DrillToInventoryVoucherRequested?.Invoke(row.DrillInventoryVoucherId);
                break;

            // ---- Census 9.8 / 4.13 / 4.14 — BILLS PENDING. Enter drills to the document that made the row
            // pending: a "Goods Recd. but Bills not Recd." row to its NOTE (an InventoryVoucher), a "Bills
            // Recd. but Goods not Recd." row to its BILL (an accounting Voucher). Unlike the four job-work
            // registers above, this report carries BOTH shapes — on different rows — so both branches exist
            // and each row populates exactly one slot (see AddBillsPendingSection).
            //
            // 🔴 THIS ARM IS WHY THE DRILL IS REACHABLE RATHER THAN MERELY PRESENT, and it is written because
            // the job-work comment immediately above records the identical trap biting once already: this
            // switch has NO default, so carrying a drill id on a kind with no case here enables Ctrl+Enter,
            // Alt+X and Alt+D (which resolve through the shell) while leaving Enter a SILENT NO-OP.
            case ReportKind.PurchaseBillsPending:
            case ReportKind.SalesBillsPending:
                if (row.DrillInventoryVoucherId != Guid.Empty)
                    DrillToInventoryVoucherRequested?.Invoke(row.DrillInventoryVoucherId);
                else if (row.DrillVoucherId != Guid.Empty)
                    DrillToVoucherRequested?.Invoke(row.DrillVoucherId);
                break;

            // ---- W2-12 (census 11.6): a register drills month → voucher-wise → the voucher itself. ----
            case ReportKind.SalesRegister:
            case ReportKind.PurchaseRegister:
            case ReportKind.JournalRegister:
            case ReportKind.CreditNoteRegister:
            case ReportKind.DebitNoteRegister:
                if (row.DrillVoucherId != Guid.Empty)
                    DrillToVoucherRequested?.Invoke(row.DrillVoucherId);
                else if (row.DrillPeriod is { } month)
                    DrillToRegisterMonthRequested?.Invoke(Kind, month.From, month.To);
                break;

            // ---- W2-12 (census 11.7): a sub-group drills to its own summary, a ledger to its MONTHLY
            // summary. Never straight to the voucher list — that is 11.5's shape defect. ----
            case ReportKind.GroupSummary:
                if (row.DrillGroupId != Guid.Empty)
                    DrillToGroupSummaryRequested?.Invoke(row.DrillGroupId);
                else if (row.DrillLedgerId != Guid.Empty)
                    DrillToLedgerMonthlyRequested?.Invoke(row.DrillLedgerId, DrillFrom, DrillTo);
                break;

            case ReportKind.GroupVouchers:
                if (row.DrillVoucherId != Guid.Empty)
                    DrillToVoucherRequested?.Invoke(row.DrillVoucherId);
                break;

            // ---- Wave 7 D1 (census 8.4 / 8.7): both banking lists drill to the voucher that made the payment.
            // For 8.4 that drill IS the print route — Ctrl+P on the opened voucher inks the cheque leaf. ----
            case ReportKind.ChequePrinting:
            case ReportKind.SupplierPaymentAdvice:
            case ReportKind.DepositSlip:
            // Census 8.10 — an e-Payments row drills to the payment that raised it, which is how an operator
            // reaches the entry an exception row is complaining about.
            case ReportKind.EPayments:
                if (row.DrillVoucherId != Guid.Empty)
                    DrillToVoucherRequested?.Invoke(row.DrillVoucherId);
                break;

            // Census 8.5 — "View More Details in Cheque Register": a book row opens its leaf list, IN PLACE, so
            // the drill needs no shell event and works wherever the report is hosted. Escape re-shows the
            // summary; a register whose summary has no drill is half a report.
            case ReportKind.ChequeRegister:
                if (row.DrillChequeBookId != Guid.Empty)
                {
                    _chequeRegisterBookId = row.DrillChequeBookId;
                    Show(ReportKind.ChequeRegisterDetail);
                }
                break;

            // On the leaf list the drill is the paying voucher — an unissued leaf has none, so Enter is a no-op
            // on exactly the rows where there is nothing to open.
            case ReportKind.ChequeRegisterDetail:
                if (row.DrillVoucherId != Guid.Empty)
                    DrillToVoucherRequested?.Invoke(row.DrillVoucherId);
                break;

            // Wave 16 la (census 6.12 O1): every level drills one level down — a voucher row to the voucher, any
            // other drillable row to the next level of the annual computation as its own cascade column.
            case ReportKind.GstAnnualComputation:
                if (row.DrillVoucherId != Guid.Empty)
                    DrillToVoucherRequested?.Invoke(row.DrillVoucherId);
                else if (row.DrillInventoryVoucherId != Guid.Empty)   // wave 17 mc: a stock voucher under Total Vouchers
                    DrillToInventoryVoucherRequested?.Invoke(row.DrillInventoryVoucherId);
                else if (_gacNextByRow.TryGetValue(row, out var next))
                    DrillToGstAnnualComputationRequested?.Invoke(next);
                break;

            // A monthly-summary month row opens that MONTH's ledger vouchers — the window is the month's,
            // not the report's, so the opened book foots to the clicked row.
            case ReportKind.LedgerMonthlySummary:
                if (row.DrillPeriod is { } ledgerMonth && _scopeMasterId != Guid.Empty)
                    DrillToLedgerRequested?.Invoke(_scopeMasterId, ledgerMonth.From, ledgerMonth.To, false);
                break;

            // ---- Census 11.13 (cluster C2) — THE TWO PROVISIONAL-VOUCHER EXCEPTION REGISTERS.
            //
            // 🔴 Enter was a SILENT NO-OP on both, and on the Memorandum Register it was a no-op even though the
            // builder already sets the row's drill id. `Drill` has no `default` arm (see the Job Work note above),
            // so a kind with no case here falls straight out of the switch and the keystroke does nothing —
            // carrying the id lights up Ctrl+Enter / Alt+2 / Alt+X / Alt+D, which resolve it through the shell
            // rather than through this switch, but NOT Enter. That is the same split the census records against
            // the four Job Work registers, repeated one family over.
            //
            // The vendor attests the gesture generically for every report rather than per report:
            // "you can drill down from any report line to view detailed information for deeper analysis."
            // (help.tallysolutions.com/working-with-reports/, last updated October 30, 2026, opened by content
            // 2026-12-20.) The page names no key for it; Enter is the key this product's other reports drill with.
            //
            // 🔴 BOTH ARE PROVISIONAL VOUCHERS (LedgerBalances.IsProvisionalBaseType) — a memo and a reversing
            // journal never touch the real books. The drill therefore opens the voucher DETAIL, exactly as the
            // Day Book arm does, and changes no balance: the register stays a read-only window onto an entry that
            // is outside the books, which is the whole point of listing it on an exception report. ----
            case ReportKind.ReversingJournalRegister:
                if (row.DrillVoucherId != Guid.Empty)
                    DrillToVoucherRequested?.Invoke(row.DrillVoucherId);
                break;

            // ---- Census 4.17 clause (2), wave 15 track kc — THE VENDOR'S MEMORANDUM ROUTE. A month row opens that
            // month's list of memoranda; a memorandum row opens the memo IN ALTERATION, because the vendor's next
            // step from the list is to "record the actual transaction by changing the voucher type and entering
            // the required amount" (help.tallysolutions.com/memorandum-voucher/, by content) — a step the
            // read-only detail column cannot take. The month-then-list shape is the vendor's; opening the
            // alteration screen (rather than the read-only detail) on Enter is ours (IV-449). The total and the
            // empty-state rows carry neither key, so Enter stays a safe no-op on them. ----
            case ReportKind.MemorandumRegister:
                // Wave 16 lb: a CANCELLED memo (Ctrl+J > Cancelled Vouchers) opens read-only — it is not altered
                // or converted from here.
                if (row.DrillVoucherId != Guid.Empty && MemorandumView == MemorandumRegisterView.Cancelled)
                    DrillToVoucherRequested?.Invoke(row.DrillVoucherId);
                else if (row.DrillVoucherId != Guid.Empty)
                    AlterVoucherRequested?.Invoke(row.DrillVoucherId);
                else if (row.DrillPeriod is { } memoMonth)
                    DrillToRegisterMonthRequested?.Invoke(Kind, memoMonth.From, memoMonth.To);
                break;

            // ---- Census 11.13 / 11.9 (wave 16, track lc) — OVERDUE RECEIVABLES / PAYABLES and LEDGER OUTSTANDINGS.
            // Vendor (help.tallysolutions.com/manage-receivables-outstanding-tally/, by content, last updated
            // 2026-11-23): "Select any outstanding line and press Enter to show/hide the transaction details." and
            // "Press Enter on the transaction details to view the voucher in alteration mode." So: Enter on a BILL row
            // shows / hides its transactions IN PLACE (this replaces IV-246's open-the-invoice-in-a-new-column drill);
            // Enter on a TRANSACTION row opens that voucher in alteration. A party row (Overdue) and the On Account
            // row (Ledger Outstandings) still open the ledger's vouchers. Without these arms Enter would be a silent
            // no-op whatever the rows carry — the switch has no default. ----
            //
            // 🔴 The ledger drill runs from BOOKS-BEGIN, not DrillFrom. These reports are AS-AT (the period end is the
            // as-of date) and list a bill whatever its bill date, so an Alt+F2 period starting after the invoice
            // would otherwise open a ledger window that omits the very voucher that made the party overdue (wave 8
            // review, track ed, LOW-1).
            case ReportKind.OverdueReceivables:
            case ReportKind.OverduePayables:
            case ReportKind.LedgerOutstandings:
                if (row.IsBillLine)
                    ToggleBillTransactions(row);
                else if (row.IsBillTransaction && row.DrillVoucherId != Guid.Empty)
                    AlterVoucherRequested?.Invoke(row.DrillVoucherId);
                else if (row.DrillVoucherId != Guid.Empty)
                    DrillToVoucherRequested?.Invoke(row.DrillVoucherId);
                else if (row.DrillLedgerId != Guid.Empty)
                    DrillToLedgerRequested?.Invoke(row.DrillLedgerId, _company.BooksBeginFrom, DrillTo, false);
                break;

            // Census 11.9 (wave 15, track kd) — a Group Outstandings ledger row opens that ledger's Ledger
            // Outstandings, the vendor's next level down ("Press Enter on a ledger to drill down and view the list of
            // outstanding transactions.", same page); the show/hide then happens on that level.
            case ReportKind.GroupOutstandings:
                // Wave 17 (mb): on the bill-wise level (Ctrl+F8) a bill row shows / hides its details, as above.
                if (row.IsBillLine)
                    ToggleBillTransactions(row);
                else if (row.IsBillTransaction && row.DrillVoucherId != Guid.Empty)
                    AlterVoucherRequested?.Invoke(row.DrillVoucherId);
                else if (row.DrillLedgerId != Guid.Empty)
                    DrillToLedgerOutstandingsRequested?.Invoke(row.DrillLedgerId);
                break;

            // ---- Census 15.6 — THE TWO CST DECLARATION-FORMS REPORTS, the last two kinds in the tree with the
            // MEMORANDUM-REGISTER SHAPE: the builder already sets the row's drill id and Enter still did nothing.
            //
            // 🔴 MEASURED, not inferred. `AddCstFormsSection` stamps `DrillVoucherId = r.VoucherId` on every form
            // row and says in its own comment that the id is "the drill key Alt+S acts on" — so Alt+S (Set/Alter
            // Form No.) resolved the row to its voucher through the shell while Enter, which resolves through
            // THIS switch, fell out of it and did nothing. That is the identical split the census records against
            // the four Job Work registers and against the Memorandum Register, one family over; a sweep of every
            // dispatched `ReportKind` against every builder that assigns a drill id found exactly these two left.
            //
            // The vendor attests the gesture generically for every report rather than per report:
            // "Select a line > press Enter." — and the same page separates it from Shift+Enter, which
            // "expands or collapses details within the same report view"
            // (help.tallysolutions.com/working-with-reports/, opened by content 2026-10-16).
            //
            // 🔴 THE TARGET IS THE VOUCHER DETAIL, not the Set/Alter editor. A declaration-form row stands for an
            // inter-State sale or purchase, and the figure the operator is chasing (the concessional-rate
            // exposure behind a pending form) is on the VOUCHER. Routing Enter to the form editor instead would
            // make the drill key a second spelling of Alt+S and leave the voucher unreachable from here — and it
            // would mutate a master from a navigation keystroke, which no other arm in this switch does.
            //
            // The heading, "(none)" and Total rows carry Guid.Empty, so Enter stays a safe no-op on them.
            case ReportKind.CstFormsReceivable:
            case ReportKind.CstFormsIssuable:
                if (row.DrillVoucherId != Guid.Empty)
                    DrillToVoucherRequested?.Invoke(row.DrillVoucherId);
                break;
        }
    }

    /// <summary>" under scenario <name>" suffix for the subtitle, or empty when showing the actual books.</summary>
    private string ScenarioSuffix =>
        CurrentScenario is { } s ? $"  —  under scenario “{s.Name}”" : string.Empty;

    /// <summary>The RQ-2 detailed/summary suffix for the subtitle ("(Summary)" when rolled up).</summary>
    private string DetailSuffix => _options.Detailed ? string.Empty : "  —  (Summary)";

    /// <summary>
    /// The "as at DATE" clause for the closing-balance statements (Trial Balance). The Trial Balance is a
    /// CLOSING-balance statement as-at the report date (opening carried forward): with a period window it
    /// closes as-at Period.To, so Period.From has no effect on the figures. The clause therefore always reads
    /// "as at {To}" (like the Balance Sheet) — never "for the period …", which would misleadingly imply an
    /// in-window movement. See TrialBalance.Build's closing-as-at-To dispatch.
    /// </summary>
    private string AsOfOrPeriodClause => $"as at {FormatDate(_asOf)}";

    /// <summary>Formats a percentage share (RQ-6) rounded to 2 dp — e.g. " (42.86%)".</summary>
    private static string PercentSuffix(decimal share) =>
        $"  ({share.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}%)";

    // --------------------------------------------------------------- Trial Balance

    private void BuildTrialBalance()
    {
        // RQ-1: the Trial Balance is a CLOSING-balance statement as-at the report date (opening carried
        // forward), like the Balance Sheet. With a period window (Alt+F2) it closes as-at Period.To; with
        // no window it closes as-at the as-of date. The engine ReportOptions dispatcher picks the date; the
        // scenario rides along.
        var tb = TrialBalance.Build(_company, _options);
        Title = "Trial Balance";
        Subtitle = $"{CompanyName}  —  {AsOfOrPeriodClause}{ScenarioSuffix}{DetailSuffix}{ScaleSuffix}";
        IsTwoColumn = true;

        var detailRows = tb.Rows.OrderBy(r => r.GroupName).ThenBy(r => r.LedgerName).ToList();

        if (_options.Detailed)
        {
            // RQ-6: hide exact-zero rows (net Dr − Cr == 0). RQ-6: percentage of the Dr column total.
            var kept = _options.HideZeroBalances
                ? ReportConfig.HideZeroBalances(detailRows, r => Net(r.Debit, r.Credit))
                : (IReadOnlyList<TrialBalanceRow>)detailRows;

            // RQ-3: the sort/filter VIEW re-orders/hides these ledger rows (magnitude = |Dr − Cr|). Percentages
            // are computed over what the view keeps, so a filtered view's shares still sum to 100%.
            var shown = _sortFilter.Apply(kept, r => r.LedgerName, r => Magnitude(r.Debit, r.Credit));

            var pct = _options.ShowPercentages
                ? ReportConfig.Percentages(shown, r => Magnitude(r.Debit, r.Credit))
                : null;

            for (var i = 0; i < shown.Count; i++)
            {
                var r = shown[i];
                var particulars = pct is null ? r.LedgerName : r.LedgerName + PercentSuffix(pct[i]);
                // RQ-7: carry the owning ledger id so Enter drills into that ledger's vouchers (LedgerBook).
                // W2-13a: Scaled() is the Ctrl+B display divide — the ROW CELL is scaled, never the projection.
                Rows.Add(DrCrLedgerLine(particulars, Scaled(r.Debit), Scaled(r.Credit), r.GroupName, r.LedgerId));
            }
        }
        else
        {
            // RQ-2: group-level roll-up. Sum the signed (Dr − Cr) net per group, then place in the Dr/Cr column.
            // Defect C: a group whose ledgers net to exactly zero must NOT render a blank Dr/Cr row — the
            // legacy detailed TB suppresses zero rows, so the summary roll-up suppresses net-zero groups too,
            // regardless of the RQ-6 hide-zero flag (Grand Total is unaffected; it stays balanced).
            var groups = ReportGrouping.RollUp(detailRows, r => r.GroupName, r => Net(r.Debit, r.Credit));
            var kept = ReportConfig.HideZeroBalances(groups, g => g.Amount);
            // RQ-3: the view re-orders/hides the group rows too (magnitude = |net|).
            var shown = _sortFilter.Apply(kept, g => g.Key, g => new Money(Math.Abs(g.Amount.Amount)));
            foreach (var g in shown)
            {
                var (dr, cr) = SplitSigned(g.Amount);
                Rows.Add(ReportRow.DrCrLine(g.Key, Scaled(dr), Scaled(cr)));
            }
        }

        // The Grand Total is scaled by the SAME divide as the rows above it, or the column would not foot.
        Rows.Add(ReportRow.DrCrTotal("Grand Total", Scaled(tb.TotalDebit), Scaled(tb.TotalCredit)));
    }

    // --------------------------------------------------------------- Balance Sheet

    private void BuildBalanceSheet()
    {
        // RQ-1 as-of + RQ-6 closing-stock basis pass through ReportOptions; scenario rides along.
        var bs = BalanceSheet.Build(_company, _asOf, _options);
        Title = "Balance Sheet";
        Subtitle = $"{CompanyName}  —  as at {FormatDate(_asOf)}{ScenarioSuffix}{DetailSuffix}{ScaleSuffix}";
        IsTwoColumn = false;

        AddBalanceSheetSide("Liabilities", "Total Liabilities",
            bs.Liabilities.Select(l => (l.Name, l.GroupName, l.Amount, l.LedgerId)), bs.TotalLiabilities);
        AddBalanceSheetSide("Assets", "Total Assets",
            bs.Assets.Select(a => (a.Name, a.GroupName, a.Amount, a.LedgerId)), bs.TotalAssets);
    }

    /// <summary>Adds one Balance-Sheet side (Liabilities/Assets) honouring RQ-2 summary + RQ-6 hide-zero/percent.</summary>
    private void AddBalanceSheetSide(
        string header, string totalLabel,
        IEnumerable<(string Name, string GroupName, Money Amount, Guid LedgerId)> lines, Money total)
    {
        Rows.Add(new ReportRow { Particulars = header, IsHeader = true });

        var all = lines.ToList();
        if (_options.Detailed)
        {
            // Legacy view hides the exact-zero lines; RQ-6 hide-zero is therefore already the default here.
            var kept = all.Where(l => l.Amount != Money.Zero).ToList();
            // RQ-3: the sort/filter VIEW acts within this side, so the group structure (Liabilities vs Assets)
            // is preserved. Percentages are computed over the kept rows.
            var shown = _sortFilter.Apply(kept, l => l.Name, l => l.Amount);
            var pct = _options.ShowPercentages ? ReportConfig.Percentages(shown, l => l.Amount) : null;
            for (var i = 0; i < shown.Count; i++)
            {
                var particulars = pct is null ? shown[i].Name : shown[i].Name + PercentSuffix(pct[i]);
                // RQ-7: carry the owning ledger id (Guid.Empty for the synthetic heads → not drillable).
                // W2-13a: the Ctrl+B display divide (percentages above were computed over the UNSCALED set).
                Rows.Add(LedgerLine(particulars, Scaled(shown[i].Amount), shown[i].GroupName, shown[i].LedgerId));
            }
        }
        else
        {
            // RQ-2: roll each side up to one row per group.
            var groups = ReportGrouping.RollUp(all, l => l.GroupName, l => l.Amount);
            var kept = _options.HideZeroBalances
                ? ReportConfig.HideZeroBalances(groups, g => g.Amount)
                : groups.Where(g => g.Amount != Money.Zero).ToList();
            // RQ-3: view within the side (magnitude = |group amount|).
            var shown = _sortFilter.Apply(kept, g => g.Key, g => new Money(Math.Abs(g.Amount.Amount)));
            var pct = _options.ShowPercentages ? ReportConfig.Percentages(shown, g => g.Amount) : null;
            for (var i = 0; i < shown.Count; i++)
            {
                var particulars = pct is null ? shown[i].Key : shown[i].Key + PercentSuffix(pct[i]);
                Rows.Add(ReportRow.Line(particulars, Scaled(shown[i].Amount)));
            }
        }

        Rows.Add(ReportRow.Total(totalLabel, Scaled(total)));
    }

    // --------------------------------------------------------------- Profit & Loss

    private void BuildProfitAndLoss()
    {
        // RQ-1 as-of/period-end + RQ-6 closing-stock basis pass through ReportOptions; scenario rides along.
        var pl = ProfitAndLoss.Build(_company, _asOf, _options);
        Title = "Profit & Loss A/c";
        var plClause = _options.Period is { } p
            ? $"for the period {FormatDate(p.From)} to {FormatDate(p.To)}"
            : $"for the period ending {FormatDate(_asOf)}";
        Subtitle = $"{CompanyName}  —  {plClause}{ScenarioSuffix}{DetailSuffix}{ScaleSuffix}";
        IsTwoColumn = false;

        if (_showVerticalProfitAndLoss)
        {
            BuildVerticalProfitAndLoss(pl);
            return;
        }

        if (_showWithGrossProfit && !IsComparative)
        {
            BuildHorizontalProfitAndLossWithGrossProfit(pl);
            return;
        }

        // Census 11.2 (wave 11, track hd fix pass, IV-333): the default form must FOOT — Total Income minus Total
        // Expenses IS the Net Profit row. The engine charges opening stock and (inventory-derived basis) credits the
        // derived closing stock OUTSIDE its ledger lines, so both are shown here as synthetic, non-drillable lines
        // and carried into the side totals. Vendor, help.tallysolutions.com/stock-valuation-faq/ (updated
        // 2026-06-05, opened by content 2026-11-20): "the manually entered opening and closing stock balances will
        // be displayed in the Profit & Loss Account." On the books (as-posted) basis the closing stock is already an
        // income line — its own Direct Income adjustment ledger — so it is NOT added again (that would double it).
        var (incomeLines, totalIncome, expenseLines, totalExpenses) = HorizontalProfitAndLossSides(pl);
        AddProfitAndLossSide("Income", "Total Income", incomeLines, totalIncome);
        AddProfitAndLossSide("Expenses", "Total Expenses", expenseLines, totalExpenses);

        var isProfit = pl.NetProfit.Amount >= 0m;
        var label = isProfit ? "Net Profit" : "Net Loss";
        var magnitude = new Money(Math.Abs(pl.NetProfit.Amount));
        Rows.Add(ReportRow.Total(label, Scaled(magnitude)));
    }

    /// <summary>Label of the synthetic opening-stock line on the horizontal P&amp;L (also its condensed roll-up key).</summary>
    internal const string OpeningStockLine = "Opening Stock";

    /// <summary>Label of the synthetic closing-stock line on the horizontal P&amp;L (inventory-derived basis only).</summary>
    internal const string ClosingStockLine = "Closing Stock";

    /// <summary>
    /// The two sides of the horizontal P&amp;L with the stock lines placed and the totals widened to match, so that
    /// <c>income total - expense total == pl.NetProfit</c> on both closing-stock bases (IV-333). Opening Stock heads the
    /// expense side; the inventory-derived Closing Stock follows the last trading income line (Sales Accounts /
    /// Direct Incomes), or heads the income side when there is none. Both carry <see cref="Guid.Empty"/> (not
    /// drillable) and their own label as group, so Alt+F1 keeps each as its own row.
    /// </summary>
    private (List<(string LedgerName, Money Amount, Guid LedgerId, string GroupName)> Income, Money TotalIncome,
        List<(string LedgerName, Money Amount, Guid LedgerId, string GroupName)> Expenses, Money TotalExpenses)
        HorizontalProfitAndLossSides(ProfitAndLoss pl)
    {
        var income = pl.Income.Select(i => (i.LedgerName, i.Amount, i.LedgerId, i.GroupName)).ToList();
        var totalIncome = pl.TotalIncome;
        if (_options.ClosingStock == ClosingStockMode.InventoryDerived && pl.ClosingStock != Money.Zero)
        {
            var lastTrading = -1;
            for (var i = 0; i < pl.Income.Count; i++)
                if (pl.Income[i].IsTrading) lastTrading = i;
            income.Insert(lastTrading + 1, (ClosingStockLine, pl.ClosingStock, Guid.Empty, ClosingStockLine));
            totalIncome = new Money(totalIncome.Amount + pl.ClosingStock.Amount);
        }

        var expenses = pl.Expenses.Select(e => (e.LedgerName, e.Amount, e.LedgerId, e.GroupName)).ToList();
        var totalExpenses = pl.TotalExpenses;
        if (pl.OpeningStock != Money.Zero)
        {
            expenses.Insert(0, (OpeningStockLine, pl.OpeningStock, Guid.Empty, OpeningStockLine));
            totalExpenses = new Money(totalExpenses.Amount + pl.OpeningStock.Amount);
        }

        return (income, totalIncome, expenses, totalExpenses);
    }

    /// <summary>
    /// Census 11.2 (wave 11, track hd, IV-330..332): the VERTICAL Profit &amp; Loss A/c, chosen by F12 <i>Show Vertical
    /// Profit &amp; Loss</i>. Vendor, help.tallysolutions.com/profit-and-loss-statement-tally/ (opened by content
    /// 2026-11-19): in the vertical form the groups appear under <i>"Trading Account and Income Statements"</i>.
    /// The page does not draw the rows, so the order below is OURS (IV-331):
    /// <code>
    /// Trading Account
    ///   [trading income]                 Sales Accounts, Direct Incomes
    ///   Add: Closing Stock               inventory-derived basis only; as posted it is already a Direct Income line
    ///   Less: Opening Stock
    ///   Less: [trading expenses]         Purchase Accounts, Direct Expenses
    ///   Gross Profit | Gross Loss        = ProfitAndLoss.GrossProfit
    /// Income Statements
    ///   Gross Profit b/f | Less: Gross Loss b/f
    ///   [indirect income]
    ///   Less: [indirect expenses]
    ///   Net Profit | Net Loss            = ProfitAndLoss.NetProfit
    /// </code>
    /// One Amount column, every amount a magnitude, a deduction marked by "Less:" in Particulars. Both totals are the
    /// engine's own figures, never re-summed here; the split is <see cref="ProfitAndLossLine.IsTrading"/>, the same
    /// set <c>ComputeGrossProfit</c> walks, so Net = Gross + indirect income - indirect expenses holds. Alt+F1 rolls
    /// each block up to its primary groups exactly as the horizontal form does; F12 hide-zero, percentages and the
    /// Alt+F12 sort/filter act within each block (IV-332).
    /// </summary>
    private void BuildVerticalProfitAndLoss(ProfitAndLoss pl)
    {
        static IEnumerable<(string, Money, Guid, string)> Of(IEnumerable<ProfitAndLossLine> lines) =>
            lines.Select(l => (l.LedgerName, l.Amount, l.LedgerId, l.GroupName));

        Rows.Add(new ReportRow { Particulars = "Trading Account", IsHeader = true });
        AddVerticalBlock(Of(pl.Income.Where(l => l.IsTrading)), "Sales Accounts", string.Empty);
        if (_options.ClosingStock == ClosingStockMode.InventoryDerived && pl.ClosingStock != Money.Zero)
            Rows.Add(ReportRow.Line("Add: Closing Stock", Scaled(pl.ClosingStock)));
        if (pl.OpeningStock != Money.Zero)
            Rows.Add(ReportRow.Line("Less: Opening Stock", Scaled(pl.OpeningStock)));
        AddVerticalBlock(Of(pl.Expenses.Where(l => l.IsTrading)), "Purchase Accounts", "Less: ");
        var isGrossProfit = pl.GrossProfit.Amount >= 0m;
        var gross = new Money(Math.Abs(pl.GrossProfit.Amount));
        Rows.Add(ReportRow.Total(isGrossProfit ? "Gross Profit" : "Gross Loss", Scaled(gross)));

        Rows.Add(new ReportRow { Particulars = "Income Statements", IsHeader = true });
        Rows.Add(ReportRow.Line(isGrossProfit ? "Gross Profit b/f" : "Less: Gross Loss b/f", Scaled(gross)));
        AddVerticalBlock(Of(pl.Income.Where(l => !l.IsTrading)), "Indirect Incomes", string.Empty);
        AddVerticalBlock(Of(pl.Expenses.Where(l => !l.IsTrading)), "Indirect Expenses", "Less: ");
        var isProfit = pl.NetProfit.Amount >= 0m;
        Rows.Add(ReportRow.Total(isProfit ? "Net Profit" : "Net Loss",
            Scaled(new Money(Math.Abs(pl.NetProfit.Amount)))));
    }

    /// <summary>One block of the vertical form: detailed ledgers or (Alt+F1) primary-group roll-ups, honouring
    /// hide-zero, the sort/filter view and percentages within the block, each Particulars prefixed with
    /// <paramref name="prefix"/>.</summary>
    private void AddVerticalBlock(
        IEnumerable<(string LedgerName, Money Amount, Guid LedgerId, string GroupName)> lines,
        string fallbackGroup, string prefix)
    {
        var all = lines.ToList();
        IReadOnlyList<(string Name, Money Amount, Guid LedgerId)> shown = _options.Detailed
            ? all.Select(l => (l.LedgerName, l.Amount, l.LedgerId)).ToList()
            : ReportGrouping.RollUp(all, l => string.IsNullOrEmpty(l.GroupName) ? fallbackGroup : l.GroupName,
                    l => l.Amount)
                .Select(g => (g.Key, g.Amount, Guid.Empty)).ToList();

        if (_options.HideZeroBalances)
            shown = ReportConfig.HideZeroBalances(shown, l => l.Amount);
        shown = _sortFilter.Apply(shown, l => l.Name, l => new Money(Math.Abs(l.Amount.Amount)));

        var pct = _options.ShowPercentages ? ReportConfig.Percentages(shown, l => l.Amount) : null;
        for (var i = 0; i < shown.Count; i++)
        {
            var name = prefix + shown[i].Name;
            var particulars = pct is null ? name : name + PercentSuffix(pct[i]);
            Rows.Add(LedgerLine(particulars, Scaled(shown[i].Amount), string.Empty, shown[i].LedgerId));
        }
    }

    /// <summary>Label of the Gross Profit carried down from the Trading Account (horizontal, Show with Gross Profit).</summary>
    internal const string GrossProfitCarriedDown = "Gross Profit c/o";

    /// <summary>Label of the Gross Profit brought forward into the Profit &amp; Loss A/c.</summary>
    internal const string GrossProfitBroughtForward = "Gross Profit b/f";

    /// <summary>Label of a Gross Loss carried down from the Trading Account.</summary>
    internal const string GrossLossCarriedDown = "Gross Loss c/o";

    /// <summary>Label of a Gross Loss brought forward into the Profit &amp; Loss A/c.</summary>
    internal const string GrossLossBroughtForward = "Gross Loss b/f";

    /// <summary>
    /// Census 11.2 (wave 13, track ia, IV-333 / IV-360): the HORIZONTAL Profit &amp; Loss A/c split at the Gross Profit
    /// line, chosen by F12 <i>Show with Gross Profit</i>. Vendor, help.tallysolutions.com/profit-and-loss-statement-tally/
    /// (opened by content 2026-11-24): <i>"If you want to split the Profit &amp; Loss A/c to see the trading profit,
    /// then set Show with Gross Profit to Yes."</i> The page does not draw the rows; the layout and the c/o / b/f
    /// labels below are OURS (IV-360):
    /// <code>
    /// Trading Account
    ///   Income    [trading income], Closing Stock (derived basis)   [+ Gross Loss c/o]   Total Income
    ///   Expenses  Opening Stock, [trading expenses]                  [+ Gross Profit c/o] Total Expenses
    /// Profit &amp; Loss A/c
    ///   Income    [Gross Profit b/f], [indirect income]                                  Total Income
    ///   Expenses  [Gross Loss b/f], [indirect expenses]                                  Total Expenses
    /// Net Profit | Net Loss
    /// </code>
    /// The Trading Account's two totals are equal (the c/o line balances it), and the Profit &amp; Loss A/c's Total
    /// Income minus Total Expenses IS the Net Profit row. The c/o and b/f amounts are the engine's own
    /// <see cref="ProfitAndLoss.GrossProfit"/>; the split is <see cref="ProfitAndLossLine.IsTrading"/>, the same set the
    /// engine computes Gross Profit over. Alt+F1 rolls each block up to its primary groups; hide-zero, percentages and
    /// the Alt+F12 view act within each block and never on the synthetic c/o / b/f lines.
    /// </summary>
    private void BuildHorizontalProfitAndLossWithGrossProfit(ProfitAndLoss pl)
    {
        static List<(string LedgerName, Money Amount, Guid LedgerId, string GroupName)> Of(
            IEnumerable<ProfitAndLossLine> lines) =>
            lines.Select(l => (l.LedgerName, l.Amount, l.LedgerId, l.GroupName)).ToList();

        var tradingIncome = Of(pl.Income.Where(l => l.IsTrading));
        if (_options.ClosingStock == ClosingStockMode.InventoryDerived && pl.ClosingStock != Money.Zero)
            tradingIncome.Add((ClosingStockLine, pl.ClosingStock, Guid.Empty, ClosingStockLine));
        var tradingExpenses = Of(pl.Expenses.Where(l => l.IsTrading));
        if (pl.OpeningStock != Money.Zero)
            tradingExpenses.Insert(0, (OpeningStockLine, pl.OpeningStock, Guid.Empty, OpeningStockLine));

        var isGrossProfit = pl.GrossProfit.Amount >= 0m;
        var gross = new Money(Math.Abs(pl.GrossProfit.Amount));
        var tradingIncomeTotal = tradingIncome.Sum(l => l.Amount.Amount) + (isGrossProfit ? 0m : gross.Amount);
        var tradingExpenseTotal = tradingExpenses.Sum(l => l.Amount.Amount) + (isGrossProfit ? gross.Amount : 0m);

        Rows.Add(new ReportRow { Particulars = "Trading Account", IsHeader = true });
        AddProfitAndLossSide("Income", "Total Income", tradingIncome, new Money(tradingIncomeTotal),
            tail: isGrossProfit ? null : (GrossLossCarriedDown, gross));
        AddProfitAndLossSide("Expenses", "Total Expenses", tradingExpenses, new Money(tradingExpenseTotal),
            tail: isGrossProfit ? (GrossProfitCarriedDown, gross) : null);

        var indirectIncome = Of(pl.Income.Where(l => !l.IsTrading));
        var indirectExpenses = Of(pl.Expenses.Where(l => !l.IsTrading));
        var incomeTotal = indirectIncome.Sum(l => l.Amount.Amount) + (isGrossProfit ? gross.Amount : 0m);
        var expenseTotal = indirectExpenses.Sum(l => l.Amount.Amount) + (isGrossProfit ? 0m : gross.Amount);

        Rows.Add(new ReportRow { Particulars = "Profit & Loss A/c", IsHeader = true });
        AddProfitAndLossSide("Income", "Total Income", indirectIncome, new Money(incomeTotal),
            lead: isGrossProfit ? (GrossProfitBroughtForward, gross) : null);
        AddProfitAndLossSide("Expenses", "Total Expenses", indirectExpenses, new Money(expenseTotal),
            lead: isGrossProfit ? null : (GrossLossBroughtForward, gross));

        var isProfit = pl.NetProfit.Amount >= 0m;
        Rows.Add(ReportRow.Total(isProfit ? "Net Profit" : "Net Loss",
            Scaled(new Money(Math.Abs(pl.NetProfit.Amount)))));
    }

    /// <summary>Adds one P&amp;L side (Income/Expenses) honouring RQ-2 summary + RQ-6 hide-zero/percent. The optional
    /// <paramref name="lead"/> / <paramref name="tail"/> are synthetic, non-drillable lines (Gross Profit b/f / c/o,
    /// IV-360) placed first / last and exempt from the roll-up, hide-zero, percentages and the sort/filter view.</summary>
    private void AddProfitAndLossSide(
        string header, string totalLabel,
        IEnumerable<(string LedgerName, Money Amount, Guid LedgerId, string GroupName)> lines, Money total,
        (string Label, Money Amount)? lead = null, (string Label, Money Amount)? tail = null)
    {
        Rows.Add(new ReportRow { Particulars = header, IsHeader = true });
        if (lead is { } ld) Rows.Add(ReportRow.Line(ld.Label, Scaled(ld.Amount)));

        // Census 11.2 (wave 10, track gc, IV-309): the condensed (Alt+F1) view rolls each side up to one row per
        // PRIMARY group — Sales Accounts, Direct Incomes, Purchase Accounts, Indirect Expenses, ... — the key the
        // projection now carries (ProfitAndLossLine.GroupName). Vendor: "Press Alt+F1 or Alt+F5 (Detailed/Condensed)
        // to view the next level of details for all line entries" (help.tallysolutions.com/working-with-reports/).
        // Before wave 10 the key was the section header, so each side collapsed to ONE row. A line with no group
        // still falls back to the header. Σ of the group rows == the side total == Σ detailed. A rolled-up row is
        // NOT a single ledger, so it carries Guid.Empty (not drillable); a detailed row keeps its ledger id so
        // Enter (RQ-7) drills into that ledger's vouchers.
        var all = lines.ToList();
        IReadOnlyList<(string Name, Money Amount, Guid LedgerId)> shown = _options.Detailed
            ? all.Select(l => (l.LedgerName, l.Amount, l.LedgerId)).ToList()
            : ReportGrouping.RollUp(all, l => string.IsNullOrEmpty(l.GroupName) ? header : l.GroupName, l => l.Amount)
                .Select(g => (g.Key, g.Amount, Guid.Empty)).ToList();

        if (_options.HideZeroBalances)
            shown = ReportConfig.HideZeroBalances(shown, l => l.Amount);

        // RQ-3: the sort/filter VIEW acts within this side (Income vs Expenses), preserving the two-section
        // structure. Magnitude = |amount|.
        shown = _sortFilter.Apply(shown, l => l.Name, l => new Money(Math.Abs(l.Amount.Amount)));

        var pct = _options.ShowPercentages ? ReportConfig.Percentages(shown, l => l.Amount) : null;
        for (var i = 0; i < shown.Count; i++)
        {
            var particulars = pct is null ? shown[i].Name : shown[i].Name + PercentSuffix(pct[i]);
            Rows.Add(LedgerLine(particulars, Scaled(shown[i].Amount), string.Empty, shown[i].LedgerId));
        }

        if (tail is { } tl) Rows.Add(ReportRow.Line(tl.Label, Scaled(tl.Amount)));
        Rows.Add(ReportRow.Total(totalLabel, Scaled(total)));
    }

    // ---- Dr/Cr signed helpers (Money is unsigned magnitude + side; TB rows split across two columns) ----

    /// <summary>The signed net of a Dr/Cr pair (Dr positive, Cr negative) as integer paisa.</summary>
    private static Money Net(Money debit, Money credit) => new(debit.Amount - credit.Amount);

    /// <summary>The magnitude (|Dr − Cr|) of a Dr/Cr pair — used for a percentage-of-total share.</summary>
    private static Money Magnitude(Money debit, Money credit) => new(Math.Abs(debit.Amount - credit.Amount));

    /// <summary>Splits a signed net back into (Dr, Cr) columns: positive → Dr, negative → Cr.</summary>
    private static (Money Debit, Money Credit) SplitSigned(Money net) =>
        net.Amount >= 0m ? (new Money(net.Amount), Money.Zero) : (Money.Zero, new Money(-net.Amount));

    // ---- RQ-7 drill-carrying row factories (mirror ReportRow.DrCrLine/Line but stamp the drill ledger id) ----

    /// <summary>A Trial-Balance Dr/Cr row that carries its owning ledger id so Enter drills into its vouchers.</summary>
    private static ReportRow DrCrLedgerLine(string particulars, Money debit, Money credit, string secondary, Guid ledgerId)
        => new()
        {
            Particulars = particulars,
            Secondary = secondary,
            Debit = IndianFormat.Amount(debit),
            Credit = IndianFormat.Amount(credit),
            IsTwoColumn = true,
            DrillLedgerId = ledgerId,
        };

    /// <summary>A single-amount (BS/P&amp;L) row that carries its owning ledger id so Enter drills into its vouchers.</summary>
    private static ReportRow LedgerLine(string particulars, Money amount, string secondary, Guid ledgerId)
        => new()
        {
            Particulars = particulars,
            Secondary = secondary,
            Amount = IndianFormat.Amount(amount),
            DrillLedgerId = ledgerId,
        };

    // --------------------------------------------------------------- Day Book

    private void BuildDayBook()
    {
        // RQ-1: the Day Book already filters [from,to]; feed the chosen period (else books-begin → as-of).
        var from = _options.Period?.From ?? _company.BooksBeginFrom;
        // census 11.4 gap (a): the vendor's F4 (Voucher Type) narrowing is applied IN THE ENGINE, so the
        // projection, the Alt+F12 view beneath it, the print artefact, the export and the share payload all see
        // the same ROWS. Filtering in the loop below instead would have left every output channel to re-derive it.
        // 🔴 "The same rows" is all this sentence claims, and it is measured. It does NOT extend to the subtitle
        // CLAUSE: the export carries no Subtitle at all — see VoucherTypeFilterSuffix's own corrected remarks.
        var built = DayBook.Build(_company, from, _asOf, _voucherTypeFilterId);
        Title = "Day Book";
        Subtitle = $"{CompanyName}  —  {FormatDate(from)} to {FormatDate(_asOf)}{VoucherTypeFilterSuffix}";
        IsTwoColumn = false;

        // RQ-3: the sort/filter VIEW acts on the Day Book entries. The Name filter/sort must match the SAME text
        // the row RENDERS as its particulars ("{VoucherTypeName} No. {Number}") — matching a hidden internal
        // string would hide rows whose visible text matches (e.g. "No.") and match text that is never shown. We
        // also fold in the party/particulars so a party-name filter still works. Magnitude = the voucher amount;
        // the default view leaves the date-ordered list untouched.
        //
        // 🔴 A CANCELLED ROW KEEPS ITS FULL MAGNITUDE HERE, DELIBERATELY. This comment used to claim "cancelled
        // rows carry Money.Zero so a positive range filter naturally excludes them", and that was simply false:
        // `DayBook.Build` passes `v.TotalDebit` regardless of `v.Cancelled`, and `Voucher.TotalDebit` sums the
        // debit-line magnitudes with no cancelled test — so a cancelled ₹20,000 receipt survives an amount range of
        // 15,000–100,000, measured. Nothing zeroes it and nothing should: the Day Book LISTS cancelled vouchers by
        // design (that is the whole evidence value of Cancel over Delete), and a row that vanishes from a filtered
        // view but not from the unfiltered one would be the worse behaviour. The claim was untestable before
        // Phase 10.11 S3, because until then no voucher in the product could be cancelled at all; it is testable
        // now, so it is stated as it is rather than as it was wished to be.
        var rows = _sortFilter.Apply(
            built,
            // 🔴 REVIEW W45 (track AD): the selector reads DayBookSecondary(r), NOT r.PartyOrParticulars, and
            // that is this comment block's own invariant being KEPT rather than widened. The F12 Show-narration
            // knob added in this same slice puts the narration INTO the rendered secondary text; leaving the
            // selector on PartyOrParticulars made the name filter match "a hidden internal string" in the exact
            // sense forbidden above — a row whose visible text contained the typed word was silently dropped.
            // With the knob off, DayBookSecondary returns PartyOrParticulars, so the unfiltered and filtered
            // projections are unchanged byte for byte.
            r => $"{DayBookParticulars(r)} {DayBookSecondary(r)}",
            r => new Money(Math.Abs(r.Amount.Amount)));

        foreach (var r in rows)
        {
            var secondary = DayBookSecondary(r);
            var amt = IndianFormat.Amount(r.Amount);
            Rows.Add(new ReportRow
            {
                Particulars = $"{FormatDate(r.Date)}  {DayBookParticulars(r)}",
                Secondary = r.IsCancelled ? "(Cancelled) " + secondary : secondary,
                Amount = amt,
                // Phase 10.11 S3: carry the engine row's cancelled flag into presentation so the row renders in
                // the muted ink (CancelledRowToBrushConverter). The "(Cancelled)" text above stays — colour alone
                // is never the only carrier of a fact this material.
                IsCancelled = r.IsCancelled,
                // RQ-7: Enter opens this voucher's read-only detail. 🔴 The engine row says WHICH AGGREGATE its
                // id addresses and the two go to DIFFERENT slots — see ReportRow.DrillInventoryVoucherId for why
                // putting a pure-stock id in the accounting slot would make six existing routes silent no-ops.
                DrillVoucherId = r.IsInventory ? Guid.Empty : r.VoucherId,
                DrillInventoryVoucherId = r.IsInventory ? r.VoucherId : Guid.Empty,
            });
        }

        // Distinguish a genuinely empty period from a period whose vouchers were all removed by the current
        // filter view: pre-filter count 0 → the period is empty; pre-filter > 0 with post-filter 0 → the filter
        // emptied it (a different, accurate message).
        if (rows.Count == 0)
            Rows.Add(new ReportRow
            {
                Particulars = built.Count == 0
                    ? "No vouchers in this period."
                    : "No rows match the current filter.",
                IsHeader = true,
            });
    }

    /// <summary>The particulars text a Day Book row renders (voucher type + number) — the SAME string used for
    /// the RQ-3 name filter/sort so a filter on visible text matches what the user actually sees.</summary>
    private static string DayBookParticulars(DayBookRow r) => $"{r.VoucherTypeName} No. {r.FormattedNumber}";

    /// <summary>
    /// The secondary (grey) text of a Day-Book-family row: the party or particulars, plus the voucher's
    /// NARRATION appended when F12's <b>Show narration</b> is on (census 11.4 gap (a)).
    ///
    /// <para>🔴 <b>The narration is appended rather than given a line of its own, and that is a layout fact, not
    /// a preference.</b> The accounting row template is a fixed <c>Height="24"</c> single-line grid whose
    /// particulars + secondary are ONE trimmed run — the template's own comment records that an inner
    /// <c>"*,Auto"</c> grid was tried there and silently ERASED the Day Book dates. Adding a second text line
    /// would change that row's height for every report sharing the template.</para>
    ///
    /// <para><b>It de-duplicates against the party text, deliberately.</b> <c>DayBook.Build</c> already falls back
    /// to the narration when a voucher has no party, so on a Journal or a Contra the narration IS the particulars;
    /// appending it again would render "Opening balance b/f · Opening balance b/f" on exactly the vouchers an
    /// operator turns the knob on for.</para>
    /// </summary>
    private string DayBookSecondary(DayBookRow r)
    {
        var secondary = r.PartyOrParticulars ?? string.Empty;
        if (!_showNarration) return secondary;

        var narration = r.Narration?.Trim() ?? string.Empty;
        if (narration.Length == 0) return secondary;
        if (string.Equals(narration, secondary.Trim(), StringComparison.Ordinal)) return secondary;

        return secondary.Length == 0 ? narration : $"{secondary}  ·  {narration}";
    }

    // --------------------------------------------------------------- W28 V3: the three Ctrl+J exception registers

    /// <summary>
    /// One of the Day Book's three <b>Exception Reports</b> — Optional / Cancelled / Post-Dated Vouchers
    /// (census 5.2(c), 5.7(c), 5.8), reached with <b>Ctrl+J</b> on the Day Book.
    ///
    /// <para><b>The gap it closes.</b> All three flags were settable and persisted, and all three were
    /// <i>invisible</i>: the only surface listing a flagged voucher was the Day Book, mixed in with every
    /// ordinary voucher of the same day. An operator who marked a voucher Optional and moved on had no screen
    /// that would ever tell them it was still Optional — still outside the books. A flag with no register is a
    /// liability the book cannot show you.</para>
    ///
    /// <para>Rendered through the SAME row shape and the SAME period as the Day Book, deliberately: these
    /// registers are the Day Book filtered by one flag, and the operator will compare them against it.</para>
    /// </summary>
    private void BuildExceptionRegister(ExceptionVoucherKind kind)
    {
        var from = _options.Period?.From ?? _company.BooksBeginFrom;
        var built = ExceptionVouchers.Build(_company, kind, from, _asOf, _voucherTypeFilterId);

        Title = ExceptionVouchers.TitleFor(kind);
        Subtitle = $"{CompanyName}  —  {FormatDate(from)} to {FormatDate(_asOf)}{VoucherTypeFilterSuffix}";
        IsTwoColumn = false;

        // The same sort/filter view the Day Book offers, over the same projections — so Alt+F12 behaves
        // identically on a register and on the book it was opened from.
        var rows = _sortFilter.Apply(
            built,
            // 🔴 REVIEW W45 (track AD): the selector reads DayBookSecondary(r), NOT r.PartyOrParticulars — the
            // SAME correction as the Day Book's own selector, for the reason stated there, and it has to be made
            // in both places because "Alt+F12 behaves identically on a register and on the book" is the clause
            // directly above. The F12 Show-narration knob added in this same slice puts the narration INTO the
            // rendered secondary text; leaving the selector on PartyOrParticulars let the name filter drop a row
            // whose VISIBLE text contained the typed word. With the knob off, DayBookSecondary returns
            // PartyOrParticulars, so the projection is unchanged byte for byte.
            r => $"{DayBookParticulars(r)} {DayBookSecondary(r)}",
            r => new Money(Math.Abs(r.Amount.Amount)));

        foreach (var r in rows)
        {
            var secondary = DayBookSecondary(r);
            Rows.Add(new ReportRow
            {
                Particulars = $"{FormatDate(r.Date)}  {DayBookParticulars(r)}",
                // 🔴 The "(Cancelled)" prefix is kept on the CANCELLED register too, and that is not redundant:
                // Alt+F12 can leave this list showing rows from a filter the operator forgot, and the muted ink
                // is a colour-only signal. Every other register shows it for the same reason the Day Book does.
                Secondary = r.IsCancelled ? "(Cancelled) " + secondary : secondary,
                Amount = IndianFormat.Amount(r.Amount),
                IsCancelled = r.IsCancelled,
                // The two-aggregate discipline, carried over verbatim from the Day Book — see
                // ReportRow.DrillInventoryVoucherId for why a pure-stock id in the accounting slot is a dead key.
                DrillVoucherId = r.IsInventory ? Guid.Empty : r.VoucherId,
                DrillInventoryVoucherId = r.IsInventory ? r.VoucherId : Guid.Empty,
            });
        }

        if (rows.Count == 0)
            Rows.Add(new ReportRow
            {
                Particulars = built.Count == 0
                    ? ExceptionVouchers.EmptyNoteFor(kind)
                    : "No rows match the current filter.",
                IsHeader = true,
            });

        // ~~THE OPTIONAL REGISTER'S SCOPE LIMIT IS A ROW ON THE REGISTER~~ — 🔴 STRUCK AT SCHEMA v69 (census 5.7).
        // A trailing row here used to say a stock/order voucher could not be marked Optional. Since v69 it can
        // (inventory_vouchers.optional) and ExceptionVouchers asks both aggregates, so that sentence would now be
        // false on every register it was printed on; it is removed, not reworded.
    }

    // =============================================================== inventory reports (slice 3.4b)

    private DateOnly BooksFrom => _company.BooksBeginFrom;

    // --------------------------------------------------------------- Stock Summary  (Item | Closing Qty | Rate | Value)

    private void BuildStockSummary()
    {
        // RQ-1: the engine Stock Summary already takes [from,to]; feed the chosen period (else books-begin → as-of).
        var from = _options.Period?.From ?? BooksFrom;
        var ss = Report.BuildStockSummary(_company, _asOf, from);
        Title = "Stock Summary";
        Subtitle = _options.Period is { } p
            ? $"{CompanyName}  —  for the period {FormatDate(p.From)} to {FormatDate(p.To)}{DetailSuffix}"
            : $"{CompanyName}  —  as at {FormatDate(_asOf)}{DetailSuffix}";

        if (_options.Detailed)
        {
            // RQ-6: hide exact-zero closing-value rows; percentages of the total closing value.
            var kept = _options.HideZeroBalances
                ? ReportConfig.HideZeroBalances(ss.Rows, r => r.ClosingValue)
                : (IReadOnlyList<StockSummaryRow>)ss.Rows;
            // RQ-3: the sort/filter VIEW re-orders/hides the item rows (magnitude = closing value).
            var shown = _sortFilter.Apply(kept, r => r.ItemName, r => r.ClosingValue);
            var pct = _options.ShowPercentages ? ReportConfig.Percentages(shown, r => r.ClosingValue) : null;

            for (var i = 0; i < shown.Count; i++)
            {
                var r = shown[i];
                var unitRate = r.ClosingQuantity != 0m
                    ? IndianFormat.Amount(r.ClosingValue.Amount / r.ClosingQuantity)
                    : string.Empty;
                var itemName = pct is null ? r.ItemName : r.ItemName + PercentSuffix(pct[i]);
                Rows.Add(new ReportRow
                {
                    // Col1 Item, Col2 Inward, Col3 Outward, Col4 Closing Qty, Col5 Rate, Col6 Closing Value.
                    Col1 = itemName,
                    Col2 = IndianFormat.Quantity(r.InwardQuantity),
                    Col3 = IndianFormat.Quantity(r.OutwardQuantity),
                    Col4 = IndianFormat.Quantity(r.ClosingQuantity),
                    Col5 = unitRate,
                    Col6 = IndianFormat.Amount(r.ClosingValue),
                    DrillStockItemId = r.StockItemId,   // Enter / double-click → Stock Item Movement
                });
            }
        }
        else
        {
            // RQ-2: roll up to one row per stock group by closing value (Σ == the detailed total).
            var groups = ReportGrouping.RollUp(ss.Rows, r => r.GroupName, r => r.ClosingValue);
            var kept = _options.HideZeroBalances
                ? ReportConfig.HideZeroBalances(groups, g => g.Amount)
                : groups;
            // RQ-3: view the group rows (magnitude = |group closing value|).
            var shown = _sortFilter.Apply(kept, g => g.Key, g => new Money(Math.Abs(g.Amount.Amount)));
            var pct = _options.ShowPercentages ? ReportConfig.Percentages(shown, g => g.Amount) : null;
            for (var i = 0; i < shown.Count; i++)
            {
                var label = pct is null ? shown[i].Key : shown[i].Key + PercentSuffix(pct[i]);
                Rows.Add(new ReportRow { Col1 = label, Col6 = IndianFormat.Amount(shown[i].Amount) });
            }
        }

        Rows.Add(new ReportRow
        {
            Col1 = "Grand Total",
            Col6 = IndianFormat.AmountAlways(ss.TotalClosingValue),
            IsTotal = true,
        });
    }

    // --------------------------------------------------------------- Godown Summary  (Godown | Item | Qty | Value)

    private void BuildGodownSummary()
    {
        var gs = Report.BuildGodownSummary(_company, _asOf);
        Title = "Godown Summary";
        Subtitle = $"{CompanyName}  —  as at {FormatDate(_asOf)}";

        foreach (var r in gs.Rows)
            Rows.Add(new ReportRow
            {
                Col1 = r.GodownName,
                Col2 = r.ItemName,
                Col3 = IndianFormat.Quantity(r.ClosingQuantity),
                Col4 = IndianFormat.Amount(r.ClosingValue),
            });

        Rows.Add(new ReportRow
        {
            Col1 = "Grand Total",
            Col4 = IndianFormat.AmountAlways(gs.TotalClosingValue),
            IsTotal = true,
        });
    }

    // ------------------------------------------ W-N1 · census 15.5 — VAT Computation
    //   Particulars | Assessable Value | Tax | Transactions

    /// <summary>
    /// Builds <b>VAT Computation</b> (census 15.5) — the vendor's <i>Particulars of Computation Details</i>, in
    /// the vendor's own sections: Sales, Purchases, VAT Payable or Refundable, CST Payable.
    ///
    /// <para>🔴 <b>The report states three limits ON ITSELF rather than leaving them to be discovered.</b> The
    /// tax is computed here and is not posted to any ledger; the vendor's Adjustments sections are absent
    /// because this build has no adjustment mechanism that could fill them; and the state return FORMS are not
    /// built. All three go into the printed output, because a working paper that travels away from this screen
    /// takes its caveats with it or it misleads whoever reads it next.</para>
    ///
    /// <para>🔴 <b>An empty section still prints its heading and an explicit "(none)".</b> Dropping it would
    /// make "no inter-State sales" indistinguishable from "the report forgot to look" — and on a tax working
    /// paper the empty answer is the one most often relied on.</para>
    /// </summary>
    private void BuildVatComputation()
    {
        Title = "VAT Computation";
        Subtitle = $"{CompanyName}  —  {FormatDate(VatPeriodFrom)} to {FormatDate(_asOf)}";

        if (_company.Vat is not { Enabled: true })
        {
            // The honest empty state, naming the vendor's own F11 caption so the operator knows which switch.
            Rows.Add(new ReportRow
            {
                Col1 = "State VAT is not enabled. Turn on F11 → \"Enable Value Added Tax (VAT)\" to use this "
                    + "report. VAT applies only to goods outside GST.",
                IsHeader = true,
            });
            return;
        }

        var vc = Apex.Ledger.Reports.VatComputation.Build(_company, VatPeriodFrom, _asOf);

        AddVatSection(Apex.Ledger.Reports.VatComputation.SalesCaption, vc.Sales);
        AddVatSection(Apex.Ledger.Reports.VatComputation.PurchasesCaption, vc.Purchases);

        Rows.Add(new ReportRow
        {
            Col1 = Apex.Ledger.Reports.VatComputation.PayableCaption,
            IsHeader = true,
        });
        Rows.Add(new ReportRow
        {
            Col1 = vc.IsPayable ? "VAT payable" : "VAT refundable",
            Col3 = IndianFormat.AmountAlways(Abs(vc.PayableOrRefundable)),
            IsTotal = true,
        });

        Rows.Add(new ReportRow
        {
            Col1 = Apex.Ledger.Reports.VatComputation.CstPayableCaption,
            IsHeader = true,
        });
        if (vc.CstPayable is { } cst)
        {
            Rows.Add(new ReportRow
            {
                Col1 = "CST on inter-State sales, against Form C",
                Col3 = IndianFormat.AmountAlways(cst),
                IsTotal = true,
            });
        }
        else
        {
            // 🔴 NOT a zero row. Zero reads as "you owe nothing"; this says the rate was never supplied, which
            // is the truth — no statutory Form-C rate is asserted anywhere in this build.
            Rows.Add(new ReportRow
            {
                Col1 = "CST Rate Against Form C is not set (F11 → Enable Value Added Tax (VAT)). "
                    + "No CST is computed.",
            });
        }

        Rows.Add(new ReportRow { Col1 = Apex.Ledger.Reports.VatComputation.Disclosure, IsHeader = true });
        Rows.Add(new ReportRow
        {
            Col1 = "Not in this build: "
                + string.Join(" · ", Apex.Ledger.Reports.VatComputation.OmittedSections)
                + " · the state VAT return forms.",
        });
    }

    /// <summary>One half (Sales or Purchases) of the VAT Computation, in the vendor's four subsections.</summary>
    private void AddVatSection(string heading, IReadOnlyList<VatComputationLine> lines)
    {
        Rows.Add(new ReportRow { Col1 = heading, IsHeader = true });

        var value = Money.Zero;
        var tax = Money.Zero;
        var any = false;
        foreach (var l in lines)
        {
            if (l.TransactionCount == 0) continue;
            any = true;
            value += l.AssessableValue;
            tax += l.Tax;
            Rows.Add(new ReportRow
            {
                Col1 = VatBucketCaption(l.Bucket),
                Col2 = IndianFormat.AmountAlways(l.AssessableValue),
                Col3 = IndianFormat.AmountAlways(l.Tax),
                Col4 = l.TransactionCount.ToString(CultureInfo.InvariantCulture),
            });
        }

        if (!any)
        {
            Rows.Add(new ReportRow { Col1 = "(none)" });
            return;
        }
        Rows.Add(new ReportRow
        {
            Col1 = "Total",
            Col2 = IndianFormat.AmountAlways(value),
            Col3 = IndianFormat.AmountAlways(tax),
            IsTotal = true,
        });
    }

    /// <summary>The vendor's subsection captions, in the vendor's own words ("Local Sales / Interstate Sales
    /// (divided into Taxable and Exempt)").</summary>
    private static string VatBucketCaption(VatComputationBucket bucket) => bucket switch
    {
        VatComputationBucket.LocalTaxable => "Local — taxable",
        VatComputationBucket.LocalExempt => "Local — exempt",
        VatComputationBucket.InterstateTaxable => "Interstate — taxable",
        VatComputationBucket.InterstateExempt => "Interstate — exempt",
        _ => bucket.ToString(),
    };

    private static Money Abs(Money m) => m.Amount < 0m ? new Money(-m.Amount) : m;

    // ------------------------------------------ W-N1 · census 15.6 — CST Declaration Forms
    //   Date | Voucher No. | Party | CST No. | Gross Amount | Form | Form No. | Form Date

    /// <summary>
    /// Builds <b>Forms Receivable</b> or <b>Forms Issuable</b> (census 15.6) in two headed blocks: the PENDING
    /// forms first, because they are what the report exists to surface, then the ones already received/issued.
    ///
    /// <para>🔴 <b>Pending comes FIRST and carries its own money total.</b> A declaration form that never
    /// arrives costs the dealer the difference between the concessional inter-State rate and the full one, so
    /// the exposure is the headline figure, not a subtotal buried under a completed list.</para>
    /// </summary>
    private void BuildCstForms(CstFormsSide side)
    {
        var report = CstDeclarationFormsReport.Build(_company, side, VatPeriodFrom, _asOf);

        Title = report.Title;
        Subtitle = $"{CompanyName}  —  {FormatDate(VatPeriodFrom)} to {FormatDate(_asOf)}";

        if (_company.Vat is not { Enabled: true })
        {
            Rows.Add(new ReportRow
            {
                Col1 = "State VAT is not enabled. Turn on F11 → \"Enable Value Added Tax (VAT)\" to use this "
                    + "report. CST declaration forms apply only to inter-State trade in goods outside GST.",
                IsHeader = true,
            });
            return;
        }

        // 🔴 ORDER IS DELIBERATE AND IS THE REPORT'S ARGUMENT. Pending first — an outstanding declaration form
        // costs the dealer the difference between the concessional inter-State rate and the full one, so the
        // exposure is the headline. Then the candidates an operator still has to mark. Completed last.
        AddCstFormsSection(
            side == CstFormsSide.Receivable ? "Forms pending from customers" : "Forms pending to suppliers",
            report.Pending,
            report.PendingValue);
        AddCstFormsSection(
            "No declaration form recorded — press Alt+S on a row to set one",
            report.NotRecorded,
            null);
        AddCstFormsSection(
            side == CstFormsSide.Receivable ? "Forms received" : "Forms issued",
            report.Completed,
            null);
    }

    private void AddCstFormsSection(string heading, IReadOnlyList<CstFormRow> rows, Money? total)
    {
        Rows.Add(new ReportRow { Col1 = heading, IsHeader = true });

        if (rows.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = "(none)" });
            return;
        }

        var sum = Money.Zero;
        foreach (var r in rows)
        {
            sum += r.GrossAmount;
            Rows.Add(new ReportRow
            {
                Col1 = FormatDate(r.Date),
                Col2 = r.VoucherNumber.ToString(CultureInfo.InvariantCulture),
                Col3 = r.PartyName ?? string.Empty,
                // ⚠️ Col4 IS SKIPPED ON PURPOSE — do not "tidy" the numbering. It held the party's CST No.
                // until XamlLayoutInvariantTests caught eight columns starving the party-name star column to
                // 6px; the CST No. moved to the Set/Alter Form No. caption and this slot has no renderer.
                // Renumbering would silently shift every column after it in the grid template.
                Col5 = IndianFormat.AmountAlways(r.GrossAmount),
                Col6 = r.FormType is { } ft ? CstDeclarationForms.Caption(ft) : string.Empty,
                Col7 = r.FormNumber ?? string.Empty,
                Col8 = r.FormDate is { } d ? FormatDate(d) : string.Empty,
                // The drill key Alt+S acts on. Without it the Set/Alter editor has no way to resolve a row back
                // to the voucher it stands for, which is exactly the gap that left Stock Item alteration with
                // zero production callers (see StockItemListRow.StockItemId).
                DrillVoucherId = r.VoucherId,
            });
        }

        Rows.Add(new ReportRow
        {
            Col1 = "Total",
            Col5 = IndianFormat.AmountAlways(total ?? sum),
            IsTotal = true,
        });
    }

    // ------------------------------------------ W-K1 · census 9.8 — Bills Pending
    //   Date | Tracking No. | Stock Item | Party | Received | Billed | Pending

    /// <summary>
    /// Builds <b>Purchase Bills Pending</b> (<paramref name="purchase"/> true) or <b>Sales Bills Pending</b>
    /// (false) — census 9.8. The two of the vendor's sections become two headed blocks in one list.
    /// <para>🔴 <b>A section with no rows still prints its heading, followed by an explicit "(none)".</b>
    /// Silently dropping an empty section makes "nothing is pending here" indistinguishable from "this report
    /// forgot to look", and the empty case is the one an operator most needs to be able to trust — it is the
    /// answer to "have I billed everything I received?".</para>
    /// </summary>
    private void BuildBillsPending(bool purchase)
    {
        var rows = purchase
            ? Report.BuildPurchaseBillsPending(_company, _asOf)
            : Report.BuildSalesBillsPending(_company, _asOf);

        Title = purchase ? "Purchase Bills Pending" : "Sales Bills Pending";
        Subtitle = $"{CompanyName}  —  as at {FormatDate(_asOf)}";

        if (!_company.UseTrackingNumbers)
        {
            // The honest empty state. Naming the F11 caption verbatim tells the operator exactly which switch
            // to turn on rather than leaving them with a blank grid.
            Rows.Add(new ReportRow
            {
                Particulars = "Tracking numbers are not enabled. Turn on F11 → "
                    + "\"Use tracking numbers (enables delivery and receipt notes)\" to use this report.",
                IsHeader = true,
            });
            return;
        }

        // 🔴 R7 — ALL FOUR CAPTIONS ARE THE VENDOR'S, VERBATIM. THE SALES PAIR WAS *OURS* UNTIL 2026-10-23 AND
        // THE REASON IT WAS OURS WAS A FAILED SEARCH, NOT A SILENT VENDOR.
        // PURCHASE — help.tallysolutions.com/purchase-order-tally/ prints "Goods Recd. but Bills not Recd.:" and
        // "Bills Recd. but Goods not Recd.:" as the two section headings.
        // SALES — the struck comment here used to say the sales page "never gives a caption pair", on the
        // strength of two PROSE sentences it did quote correctly ("goods may have been delivered but not
        // invoiced"; "invoices raised but against which goods have not been delivered"). 🔴 THAT NEGATIVE WAS
        // FALSE AND IT HAD SHIPPED: the same page's F12 (Configure) table for the Sales Bills Pending report
        // names BOTH sections outright — "Display the Goods Delivered but Bills not Made section with
        // transaction details." and "Display the Bills Made but Goods not Delivered section with transaction
        // details." The report's own summary sentence agrees ("This report lists transactions of Goods Delivered
        // but bills not Made ..."), as does a third appearance elsewhere on the page ("appears as Bills made but
        // goods not delivered in the Sales Bill Pending report"). Two of three appearances agree word for word
        // and the F12 rows say "section" explicitly, so the pair IS derivable; only the loose "Sales bills to
        // make" is the outlier. Opened BY CONTENT twice, 2026-10-23, by the wave-6 review.
        // 🔴 SO WE SHIPPED "Raised" WHERE THE VENDOR SAYS "Made" — on a CLONE — and the register entry that
        // recorded the divergence (IV-152) justified it with "no single caption can be derived from it". A
        // negative is not a ground. Corrected here; IV-152 is retracted rather than deleted.
        AddBillsPendingSection(rows, BillsPendingSection.GoodsNotBilled,
            purchase ? "Goods Recd. but Bills not Recd." : "Goods Delivered but Bills not Made");
        AddBillsPendingSection(rows, BillsPendingSection.BilledNotReceived,
            purchase ? "Bills Recd. but Goods not Recd." : "Bills Made but Goods not Delivered");
    }

    private void AddBillsPendingSection(
        IReadOnlyList<BillsPendingRow> all, BillsPendingSection section, string heading)
    {
        Rows.Add(new ReportRow { Col1 = heading, IsHeader = true });

        var any = false;
        var pending = 0m;
        foreach (var r in all)
        {
            if (r.Section != section) continue;
            any = true;
            pending += r.PendingQuantity;
            Rows.Add(new ReportRow
            {
                Col1 = FormatDate(r.Date),
                Col2 = r.TrackingNumber,
                Col3 = r.ItemName,
                Col4 = r.PartyName ?? string.Empty,
                Col5 = IndianFormat.Quantity(r.ReceivedQuantity),
                Col6 = IndianFormat.Quantity(r.BilledQuantity),
                Col7 = IndianFormat.Quantity(r.PendingQuantity),

                // 🔴 Census 9.8's third named gap — "no drill from a pending row to its voucher" — closes
                // here. A pending row drills to the document that MADE IT PENDING, which is the same document
                // the row's date and party already come from: a GoodsNotBilled row is pending because of a
                // note (an InventoryVoucher), a BilledNotReceived row because of a bill (an accounting
                // Voucher). The two slots are distinct precisely because the two aggregates must never be
                // confused — see MainWindowViewModel's inventory-alteration arm and census row 4.9.
                //
                // 🔴 EXACTLY ONE SLOT IS SET PER ROW, AND THAT IS NOT TIDINESS. MainWindowViewModel:9299
                // tests DrillInventoryVoucherId FIRST and returns on it, so a BilledNotReceived row carrying
                // both ids would answer Alt+X by offering to cancel the NOTE while the operator is standing
                // on a row about the BILL — a destructive verb aimed at the wrong voucher.
                DrillInventoryVoucherId = section == BillsPendingSection.GoodsNotBilled
                    ? r.GoodsVoucherId ?? Guid.Empty
                    : Guid.Empty,
                DrillVoucherId = section == BillsPendingSection.BilledNotReceived
                    ? r.BillVoucherId ?? Guid.Empty
                    : Guid.Empty,
            });
        }

        if (!any)
        {
            Rows.Add(new ReportRow { Col2 = "(none)" });
            return;
        }
        Rows.Add(new ReportRow
        {
            Col1 = "Total",
            Col7 = IndianFormat.Quantity(pending),
            IsTotal = true,
        });
    }

    // ------------------------------------------ W-K1 · census 9.7 — Item Cost Analysis
    //   Name | Cost (Expense) | Revenue (Income) | Balance at Cost | Profit/Loss

    /// <summary>
    /// Builds one of the three <b>Item Cost Analysis</b> reports (census 9.7). The four money column captions
    /// are the vendor's, verbatim; see <see cref="ItemCostAnalysis"/> for what each holds.
    /// </summary>
    private void BuildItemCostAnalysis(ReportKind kind)
    {
        Title = kind switch
        {
            ReportKind.StockItemCostAnalysis => "Stock Item Cost Analysis",
            ReportKind.StockGroupCostAnalysis => "Stock Group Cost Analysis",
            _ => "Cost Track Break-up",
        };
        Subtitle = $"{CompanyName}  —  as at {FormatDate(_asOf)}";

        if (!_company.EnableCostTracking)
        {
            Rows.Add(new ReportRow
            {
                Particulars = "Cost tracking is not enabled. Turn on F11 → \"Enable Cost Tracking\" to use "
                    + "this report.",
                IsHeader = true,
            });
            return;
        }

        var rows = kind switch
        {
            ReportKind.StockItemCostAnalysis => Report.BuildStockItemCostAnalysis(_company, _asOf),
            ReportKind.StockGroupCostAnalysis => Report.BuildStockGroupCostAnalysis(_company, _asOf),
            _ => Report.BuildCostTrackBreakup(_company, _asOf),
        };

        var cost = Money.Zero;
        var revenue = Money.Zero;
        var balance = Money.Zero;
        var profit = Money.Zero;
        foreach (var r in rows)
        {
            cost += r.Cost;
            revenue += r.Revenue;
            balance += r.BalanceAtCost;
            profit += r.ProfitOrLoss;
            Rows.Add(new ReportRow
            {
                Col1 = r.Name,
                Col2 = IndianFormat.Amount(r.Cost),
                Col3 = IndianFormat.Amount(r.Revenue),
                Col4 = IndianFormat.Amount(r.BalanceAtCost),
                Col5 = IndianFormat.AmountAlways(r.ProfitOrLoss),
            });
        }

        if (rows.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = "(no cost-tracked movements)" });
            return;
        }
        Rows.Add(new ReportRow
        {
            Col1 = "Grand Total",
            Col2 = IndianFormat.AmountAlways(cost),
            Col3 = IndianFormat.AmountAlways(revenue),
            Col4 = IndianFormat.AmountAlways(balance),
            Col5 = IndianFormat.AmountAlways(profit),
            IsTotal = true,
        });
    }

    // ------------------------------------------ W-K1 · census 9.6 — Job Work Analysis
    //   Particulars | Amount, in the vendor's Revenue / Cost / Nett Profit sections per job

    /// <summary>
    /// Builds <b>Job Work Analysis</b> (census 9.6) — per job/project, the vendor's Revenue (Income) and Cost
    /// (Expenses) sections and the Nett Profit/Loss.
    /// </summary>
    private void BuildJobWorkAnalysis()
    {
        Title = "Job Work Analysis";
        var period = _options.Period;
        Subtitle = period is { } p
            ? $"{CompanyName}  —  {FormatDate(p.From)} to {FormatDate(p.To)}"
            : $"{CompanyName}  —  as at {FormatDate(_asOf)}";

        if (!_company.EnableJobCosting)
        {
            Rows.Add(new ReportRow
            {
                Particulars = "Job costing is not enabled. Turn on F11 → \"Enable Job Costing\", then set a "
                    + "job/project on a godown, to use this report.",
                IsHeader = true,
            });
            return;
        }

        // The engine takes a window; with no period chosen the window runs from the books-begin date so a job's
        // whole life is counted. Starting at _asOf instead would report every job as empty, which reads as a
        // broken feature rather than as an unset period.
        var from = period?.From ?? _company.BooksBeginFrom;
        var jobs = Report.BuildJobWorkAnalysis(_company, from, _asOf);

        if (jobs.Count == 0)
        {
            Rows.Add(new ReportRow
            {
                Particulars = "No godown has been set as a job/project. Set one on the Godown master under "
                    + "\"Set job/project for job costing\".",
                IsHeader = true,
            });
            return;
        }

        foreach (var job in jobs)
        {
            var sites = job.GodownNames.Count > 0 ? $"  ({string.Join(", ", job.GodownNames)})" : string.Empty;
            Rows.Add(new ReportRow { Col1 = job.JobName + sites, IsHeader = true });

            Rows.Add(new ReportRow { Col1 = "  Revenue (Income)" });
            foreach (var l in job.Revenue)
                Rows.Add(new ReportRow { Col1 = "    " + l.LedgerName, Col2 = IndianFormat.Amount(l.Amount) });
            if (job.Revenue.Count == 0) Rows.Add(new ReportRow { Col1 = "    (none)" });
            Rows.Add(new ReportRow
            {
                Col1 = "  Total Revenue", Col2 = IndianFormat.AmountAlways(job.TotalRevenue), IsTotal = true,
            });

            Rows.Add(new ReportRow { Col1 = "  Cost (Expenses)" });
            foreach (var l in job.Cost)
                Rows.Add(new ReportRow { Col1 = "    " + l.LedgerName, Col2 = IndianFormat.Amount(l.Amount) });
            if (job.Cost.Count == 0) Rows.Add(new ReportRow { Col1 = "    (none)" });
            Rows.Add(new ReportRow
            {
                Col1 = "  Total Cost", Col2 = IndianFormat.AmountAlways(job.TotalCost), IsTotal = true,
            });

            Rows.Add(new ReportRow
            {
                Col1 = "  Nett Profit/Loss",
                Col2 = IndianFormat.AmountAlways(job.NettProfit),
                IsTotal = true,
            });
        }
    }

    // --------------------------------------------------------------- Stock Item Movement  (Date | Voucher | In | Out | Balance | Value)

    private void BuildStockItemMovement()
    {
        var itemId = _movementItemId ?? _company.StockItems.FirstOrDefault()?.Id;
        if (itemId is not { } id)
        {
            Title = "Stock Item Movement";
            Subtitle = $"{CompanyName}  —  no stock items";
            Rows.Add(new ReportRow { Particulars = "No stock items.", IsHeader = true });
            return;
        }

        var mv = Report.BuildStockItemMovement(_company, id, _asOf);
        Title = "Stock Item Movement";
        Subtitle = $"{CompanyName}  —  {mv.ItemName}  —  {FormatDate(mv.From)} to {FormatDate(mv.To)}";

        // Opening line so the running balance reads from the carried-forward on-hand.
        Rows.Add(new ReportRow
        {
            Col1 = FormatDate(mv.From),
            Col2 = "Opening Balance",
            Col5 = IndianFormat.Quantity(mv.OpeningQuantity),
            IsHeader = true,
        });

        foreach (var r in mv.Rows)
        {
            var voucher = r.Number > 0 ? $"{r.VoucherTypeName} No. {r.FormattedNumber}" : r.VoucherTypeName;
            Rows.Add(new ReportRow
            {
                Col1 = FormatDate(r.Date),
                Col2 = voucher,
                Col3 = r.InwardQuantity != 0m ? IndianFormat.Quantity(r.InwardQuantity) : string.Empty,
                Col4 = r.OutwardQuantity != 0m ? IndianFormat.Quantity(r.OutwardQuantity) : string.Empty,
                Col5 = IndianFormat.Quantity(r.RunningQuantity),
                Col6 = IndianFormat.Amount(r.RunningValue),
            });
        }

        Rows.Add(new ReportRow
        {
            Col1 = "Closing Balance",
            Col5 = IndianFormat.Quantity(mv.ClosingQuantity),
            Col6 = IndianFormat.AmountAlways(mv.ClosingValue),
            IsTotal = true,
        });
    }

    // --------------------------------------------------------------- Allocation registers (Receipt/Delivery/Rejection)
    //   Date | No. | Party | Item | Godown | Qty | Rate | Value | Batch

    private void BuildAllocationRegister(
        string title, Func<Company, DateOnly, DateOnly, IReadOnlyList<InventoryRegisterRow>> build)
    {
        var rows = build(_company, BooksFrom, _asOf);
        Title = title;
        Subtitle = $"{CompanyName}  —  {FormatDate(BooksFrom)} to {FormatDate(_asOf)}";

        var total = Money.Zero;
        foreach (var r in rows)
        {
            var qtySigned = r.Direction == StockDirection.Inward ? r.Quantity : -r.Quantity;
            Rows.Add(new ReportRow
            {
                Col1 = FormatDate(r.Date),
                Col2 = r.FormattedNumber,
                Col3 = r.PartyName ?? string.Empty,
                Col4 = r.ItemName,
                Col5 = r.GodownName,
                Col6 = IndianFormat.Quantity(qtySigned),
                Col7 = r.Rate is { } rate ? IndianFormat.Amount(rate) : string.Empty,
                Col8 = IndianFormat.Amount(r.Value),
                Secondary = r.BatchLabel ?? string.Empty,
            });
            total += r.Value;
        }

        // An empty register leaves Rows empty so the shared EmptyState component renders the "no entries"
        // message across the whole body (UI-defect C6/C7) — not parked into the starved "*" Item column.
        if (rows.Count > 0)
            Rows.Add(new ReportRow { Col4 = "Grand Total", Col8 = IndianFormat.AmountAlways(total), IsTotal = true });
    }

    // --------------------------------------------------------------- Physical Stock register (Date | Item | Godown | Book | Counted | Variance)

    private void BuildPhysicalStockRegister()
    {
        var rows = Report.BuildPhysicalStockRegister(_company, BooksFrom, _asOf);
        Title = "Physical Stock Register";
        Subtitle = $"{CompanyName}  —  {FormatDate(BooksFrom)} to {FormatDate(_asOf)}";

        foreach (var r in rows)
            Rows.Add(new ReportRow
            {
                Col1 = FormatDate(r.Date),
                Col2 = r.ItemName,
                Col3 = r.GodownName,
                Col4 = IndianFormat.Quantity(r.BookQuantity),
                Col5 = IndianFormat.Quantity(r.CountedQuantity),
                Col6 = IndianFormat.Quantity(r.Variance),
                Secondary = r.BatchLabel ?? string.Empty,
            });

        if (rows.Count == 0)
            Rows.Add(new ReportRow { Col2 = "No physical-stock counts in this period.", IsHeader = true });
    }

    // --------------------------------------------------------------- Order register (Date | No. | Party | Item | Godown | Ordered | Pending | Rate)

    private void BuildOrderRegister()
    {
        var rows = Report.BuildOrderRegister(_company, BooksFrom, _asOf);
        Title = "Order Register";
        Subtitle = $"{CompanyName}  —  {FormatDate(BooksFrom)} to {FormatDate(_asOf)}";

        foreach (var r in rows)
            Rows.Add(new ReportRow
            {
                Col1 = FormatDate(r.Date),
                Col2 = $"{r.VoucherTypeName} No. {r.FormattedNumber}",
                Col3 = r.PartyName ?? string.Empty,
                Col4 = r.ItemName,
                Col5 = r.GodownName,
                Col6 = IndianFormat.Quantity(r.OrderedQuantity),
                Col7 = IndianFormat.Quantity(r.OutstandingQuantity),
                Col8 = r.Rate is { } rate ? IndianFormat.Amount(rate) : string.Empty,
            });

        // Empty ⇒ leave Rows empty so the shared EmptyState renders the message (UI-defect C6/C7).
    }

    // --------------------------------------------------------------- Job Work Order Book (Phase 6 slice 8; RQ-51)
    //   Order header row (Date | Order No. | Party | FG × qty) + tracked component rows
    //   (Item | Track | Ordered | Fulfilled | Pending), pending = ordered − Σ fulfilling material movements.

    private void BuildJobWorkOrderBook(JobWorkDirection direction)
    {
        var rows = direction == JobWorkDirection.In
            ? JobWorkReports.BuildInOrderBook(_company, BooksFrom, _asOf)
            : JobWorkReports.BuildOutOrderBook(_company, BooksFrom, _asOf);
        Title = direction == JobWorkDirection.In ? "Job Work In Order Book" : "Job Work Out Order Book";
        Subtitle = $"{CompanyName}  —  {FormatDate(BooksFrom)} to {FormatDate(_asOf)}";

        foreach (var o in rows)
        {
            // Order header row (bold): Date | Order No. | Party | Finished good × quantity.
            Rows.Add(new ReportRow
            {
                Col1 = FormatDate(o.Date),
                Col2 = o.OrderNo,
                Col3 = o.PartyName ?? string.Empty,
                Col4 = $"{o.VoucherTypeName} No. {o.FormattedNumber} — {o.FinishedGoodName} × {IndianFormat.Quantity(o.FinishedGoodQuantity)}",
                IsHeader = true,
                // 🔴 Census 9.2 — THE ROW IS REACHABLE. Until this line the Job Work Order Books showed a
                // voucher the operator could see but could not act on: Ctrl+Enter, Alt+X and Alt+D were SILENT
                // no-ops because all three resolve through DrillInventoryVoucherId and this builder never set it.
                // The id goes in the INVENTORY slot, never the accounting one — a Job Work order is an
                // InventoryVoucher, and a pure-stock id in the accounting slot is a dead key (see
                // ReportRow.DrillInventoryVoucherId).
                //
                // 🔴 ENTER IS A SEPARATE WIRE AND THIS COMMENT USED TO CLAIM THE ID CLOSED IT TOO. Enter routes
                // through Drill's switch on report kind, which has no default arm, so it stayed a no-op until
                // that switch gained a case for these four kinds — see the census 9.2 arm in Drill.
                DrillInventoryVoucherId = o.VoucherId,
            });
            foreach (var c in o.Components)
                Rows.Add(new ReportRow
                {
                    Col4 = c.ComponentName,
                    Col5 = TrackLabel(c.Track),
                    Col6 = IndianFormat.Quantity(c.OrderedQuantity),
                    Col7 = IndianFormat.Quantity(c.FulfilledQuantity),
                    Col8 = IndianFormat.Quantity(c.PendingQuantity),
                    // The component lines belong to the same order voucher, so standing on one and pressing a
                    // lifecycle verb acts on the order — which is what the operator means. Leaving them blank
                    // would make the verb work on the header row and die one arrow-key away.
                    DrillInventoryVoucherId = o.VoucherId,
                });
        }

        // Empty ⇒ leave Rows empty so the shared EmptyState renders the message (UI-defect C6/C7).
    }

    private static string TrackLabel(JobWorkComponentTrack track) =>
        track == JobWorkComponentTrack.PendingToReceive ? "To Receive" : "To Issue";

    // --------------------------------------------------------------- Material In/Out Register (Phase 6 slice 8; RQ-51)
    //   Date | No. | Party | Item | Godown | Qty (signed) | Rate | Value — one row per source/destination line.

    private void BuildMaterialRegister(string title, VoucherBaseType baseType, StockDirection primary)
    {
        var rows = baseType == VoucherBaseType.MaterialIn
            ? JobWorkReports.BuildMaterialInRegister(_company, BooksFrom, _asOf)
            : JobWorkReports.BuildMaterialOutRegister(_company, BooksFrom, _asOf);
        Title = title;
        Subtitle = $"{CompanyName}  —  {FormatDate(BooksFrom)} to {FormatDate(_asOf)}";

        var total = Money.Zero;
        foreach (var r in rows)
        {
            var qtySigned = r.Direction == StockDirection.Inward ? r.Quantity : -r.Quantity;
            Rows.Add(new ReportRow
            {
                Col1 = FormatDate(r.Date),
                Col2 = r.FormattedNumber,
                Col3 = r.PartyName ?? string.Empty,
                Col4 = r.ItemName,
                Col5 = r.GodownName,
                Col6 = IndianFormat.Quantity(qtySigned),
                Col7 = r.Rate is { } rate ? IndianFormat.Amount(rate) : string.Empty,
                Col8 = IndianFormat.Amount(r.Value),
                Secondary = r.BatchLabel ?? string.Empty,
                // 🔴 Census 9.2 — same fix, same reason as the Order Books above, including that Enter needs its
                // own arm in Drill and the id alone never gave it one. Without this the Material In/Out registers
                // carried rows no keyboard verb could reach. A voucher with N allocation lines shows N rows all
                // carrying the SAME id, which is correct — the lifecycle verbs act on the voucher, not on the
                // line.
                DrillInventoryVoucherId = r.VoucherId,
            });
            // Head-line value = the register's primary direction (received for In, dispatched for Out), so a
            // balanced transfer is not double-counted across its source + destination legs.
            if (r.Direction == primary) total += r.Value;
        }

        // An empty register leaves Rows empty so the shared EmptyState renders the message across the whole
        // body (UI-defect C6/C7) — not parked into the starved "*" Item column.
        if (rows.Count > 0)
            Rows.Add(new ReportRow { Col4 = "Grand Total", Col8 = IndianFormat.AmountAlways(total), IsTotal = true });
    }

    // ------------------ Reorder Status (Item | Closing | Reorder Level | Pending POs | SOs Due | Shortfall | Order to be Placed)

    /// <summary>
    /// F8 "Reorder only" filter (RQ-53): when on, the Reorder-Status report shows only rows that genuinely need
    /// ordering (<c>OrderToBePlaced &gt; 0</c>); when off, every item resolved to a reorder level shows. False for
    /// every other report.
    /// </summary>
    [ObservableProperty] private bool _reorderOnlyFilter;

    /// <summary>F8 on the Reorder-Status report: toggles the "reorder only" filter and re-projects the report.</summary>
    public void ToggleReorderOnly()
    {
        if (Kind != ReportKind.ReorderStatus) return;
        ReorderOnlyFilter = !ReorderOnlyFilter;
        Rows.Clear();
        BuildReorderStatus();
    }

    private void BuildReorderStatus()
    {
        var rs = Report.BuildReorderStatus(_company, _asOf);
        Title = "Reorder Status";
        Subtitle = $"{CompanyName}  —  as at {FormatDate(_asOf)}"
                   + (ReorderOnlyFilter ? "  —  reorder only (F8)" : string.Empty);

        var shown = 0;
        foreach (var r in rs.Rows)
        {
            if (ReorderOnlyFilter && r.OrderToBePlaced <= 0m) continue;   // F8: hide rows with nothing to order
            shown++;
            Rows.Add(new ReportRow
            {
                Col1 = r.ItemName,
                Col2 = IndianFormat.Quantity(r.ClosingQuantity),
                Col3 = IndianFormat.Quantity(r.ReorderLevel),
                Col4 = IndianFormat.Quantity(r.PendingPurchaseOrders),
                Col5 = IndianFormat.Quantity(r.SalesOrdersDue),
                Col6 = IndianFormat.Quantity(r.Shortfall),
                Col7 = IndianFormat.Quantity(r.OrderToBePlaced),
                DrillStockItemId = r.StockItemId,        // Enter/double-click → Stock Item Movement; Ctrl+F9 → PO
                ReorderOrderQuantity = r.OrderToBePlaced, // raw qty for the Ctrl+F9 Purchase-Order prefill
            });
        }

        if (shown == 0)
            Rows.Add(new ReportRow
            {
                Col1 = ReorderOnlyFilter
                    ? "No items need ordering."
                    : "All items are above their reorder levels.",
                IsHeader = true,
            });
    }

    // =============================================================== batch reports (Phase 6 Cluster 1; RQ-8)

    // --------------------------------------------------------------- Batch-wise report
    //   Item | Batch | Mfg | Expiry | Godown | Opening | Inward | Outward | Closing ... (via Col1..Col8 + Secondary)

    /// <summary>
    /// Builds the Batch-wise report (Reports → Inventory Books → Batch → Batch-wise; RQ-8) over the report's
    /// [from, to] window — per item, per batch, its opening/inward/outward/closing quantities with mfg &amp;
    /// expiry and its closing value at the batch's authoritative cost (DP-8). A pure projection over the engine
    /// <see cref="Report.BuildBatchwiseReport"/>; the on-screen numbers derive from the same
    /// <see cref="Apex.Ledger.Services.BatchStockService"/> the batch engine uses (ER-4).
    /// </summary>
    private void BuildBatchwise()
    {
        var from = _options.Period?.From ?? BooksFrom;
        var report = Report.BuildBatchwiseReport(_company, _asOf, from);
        Title = "Batch-wise";
        Subtitle = $"{CompanyName}  —  {FormatDate(from)} to {FormatDate(_asOf)}";

        var total = Money.Zero;
        foreach (var r in report.Rows)
        {
            total += r.ClosingValue;
            Rows.Add(new ReportRow
            {
                // Col1 Item | Col2 Batch | Col3 Mfg | Col4 Expiry | Col5 Godown | Col6 Inward |
                // Col7 Outward | Col8 Closing-Qty ; Secondary carries the closing value.
                Col1 = r.ItemName,
                Col2 = r.Batch,
                Col3 = r.ManufacturingDate is { } m ? FormatDate(m) : "—",
                Col4 = r.ExpiryDate is { } e ? FormatDate(e) : "—",
                Col5 = r.GodownName,
                Col6 = IndianFormat.Quantity(r.InwardQuantity),
                Col7 = IndianFormat.Quantity(r.OutwardQuantity),
                Col8 = IndianFormat.Quantity(r.ClosingQuantity),
                Secondary = IndianFormat.Amount(r.ClosingValue),
            });
        }

        if (report.Rows.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = "No batch-tracked stock in this period.", IsHeader = true });
            return;
        }

        Rows.Add(new ReportRow
        {
            Col1 = "Grand Total",
            Secondary = IndianFormat.AmountAlways(total),
            IsTotal = true,
        });
    }

    // --------------------------------------------------------------- Batch Age Analysis
    //   Item | Batch | Mfg | Expiry | Days | Godown | Qty | Value ; past-expiry rows flagged distinctly (IsExpired).

    /// <summary>
    /// Builds the Age Analysis of expiring batches (Reports → Inventory Books → Batch → Age Analysis; RQ-8) as of
    /// the report date: every batch with on-hand stock whose resolved expiry is past OR within the near-expiry
    /// window (30 days), soonest-expiry first, with the whole-day gap to expiry (negative once past). Past-expiry
    /// rows are flagged <b>distinctly</b> (<see cref="ReportRow.IsExpired"/> → a red foreground). A pure
    /// projection over the engine <see cref="Report.BuildBatchAgeAnalysis"/>.
    /// </summary>
    private void BuildBatchAgeAnalysis()
    {
        const int withinDays = 30;
        var report = Report.BuildBatchAgeAnalysis(_company, _asOf, withinDays);
        Title = "Age Analysis of Expiring Batches";
        Subtitle = $"{CompanyName}  —  as at {FormatDate(_asOf)}  —  next {withinDays} days (past-expiry flagged)";

        var total = Money.Zero;
        foreach (var r in report.Rows)
        {
            total += r.Value;
            var days = r.DaysToExpiry;
            var daysText = r.IsExpired
                ? $"expired {(-days)}d ago"
                : days == 0 ? "expires today" : $"in {days}d";
            Rows.Add(new ReportRow
            {
                // Col1 Item | Col2 Batch | Col3 Mfg | Col4 Expiry | Col5 Days | Col6 Godown | Col7 Qty ;
                // Secondary carries the value.
                Col1 = r.ItemName,
                Col2 = r.Batch,
                Col3 = r.ManufacturingDate is { } m ? FormatDate(m) : "—",
                Col4 = FormatDate(r.ExpiryDate),
                Col5 = daysText,
                Col6 = r.GodownName,
                Col7 = IndianFormat.Quantity(r.Quantity),
                Secondary = IndianFormat.Amount(r.Value),
                IsExpired = r.IsExpired,   // past-expiry rows render in the distinct alert colour (RQ-8)
            });
        }

        if (report.Rows.Count == 0)
        {
            Rows.Add(new ReportRow
            {
                Col1 = "No batches are expired or expiring within the next 30 days.",
                IsHeader = true,
            });
            return;
        }

        Rows.Add(new ReportRow
        {
            Col1 = "Total (expiring / expired)",
            Secondary = IndianFormat.AmountAlways(total),
            IsTotal = true,
        });
    }

    // --------------------------------------------------------------- Price List report (slice 5; RQ-31)
    //   Level | Item | Applicable From | From Qty | To Qty | Rate | Discount % | Net Rate (via Col1..Col7 + Secondary)

    /// <summary>
    /// Builds the Price List report (Reports → Inventory Books → Price List; Phase 6 slice 5; RQ-31; Tally-Book
    /// p.35): per price <b>Level</b>, per <b>inventory item</b>, per <see cref="Apex.Ledger.Domain.PriceList.ApplicableFrom"/>
    /// version, the quantity slabs (From / To / Rate / Discount % / net rate). <b>Inventory items only</b> — a
    /// ledger never appears. A pure projection over the engine <see cref="PriceListReport.Build"/>; the Level and
    /// item repeat only at the top of each group so the nesting reads. De-branded (never any "Tally" text).
    /// </summary>
    private void BuildPriceList()
    {
        var report = PriceListReport.Build(_company);
        Title = "Price List";
        Subtitle = $"{CompanyName}  —  price levels & dated slabs";

        if (report.Items.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = "No price lists defined.", IsHeader = true });
            return;
        }

        foreach (var item in report.Items)
        {
            var firstVersion = true;
            foreach (var version in item.Versions)
            {
                var applicable = ApexDate.Format(version.ApplicableFrom);
                var firstSlab = true;
                foreach (var slab in version.Slabs)
                {
                    Rows.Add(new ReportRow
                    {
                        // Level + item only on the group's first row; Applicable-From only on the version's first slab.
                        Col1 = firstVersion && firstSlab ? item.PriceLevelName : string.Empty,
                        Col2 = firstVersion && firstSlab ? item.StockItemName : string.Empty,
                        Col3 = firstSlab ? applicable : string.Empty,
                        Col4 = IndianFormat.Quantity(slab.FromQty),
                        Col5 = slab.ToQty is { } to ? IndianFormat.Quantity(to) : "onwards",
                        Col6 = IndianFormat.Amount(slab.Rate),
                        Col7 = slab.DiscountPercent > 0m
                            ? slab.DiscountPercent.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "%"
                            : "—",
                        Secondary = IndianFormat.Amount(slab.EffectiveUnitRate),
                        IsHeader = firstVersion && firstSlab,
                    });
                    firstSlab = false;
                    firstVersion = false;
                }
            }
        }
    }

    // =============================================================== GST reports (slice 4d)

    /// <summary>Formats GST basis points as a percent label (1800 → "18%", 900 → "9%", 0 → "0%").</summary>
    private static string RatePercent(int basisPoints)
    {
        var pct = basisPoints / 100m;
        return pct.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>The head name for a Tax-Analysis rate row (CGST / SGST / IGST / Cess).</summary>
    private static string HeadName(GstTaxHead head) => head switch
    {
        GstTaxHead.Central => "CGST",
        GstTaxHead.State => "SGST",
        GstTaxHead.Integrated => "IGST",
        GstTaxHead.Cess => "Cess",
        _ => head.ToString(),
    };

    /// <summary>
    /// 🔴 <b>THE REGISTRATION EVERY GST PROJECTION ON THIS SHARED SURFACE IS FOLDED OVER (census 6.23).</b>
    /// Five GST reports live on this surface — Tax Analysis, GSTR-1, GSTR-3B and the two re-homed annual returns
    /// — and every one of them called its engine with NO registration. <c>GstReportSupport.EnsureRegistrationScoped</c>
    /// <b>REFUSES</b> an unscoped GST projection the moment a company holds a second registration, so on a
    /// multi-registration book all five were unreachable: GSTR-9 / GSTR-9C surfaced the refusal text through
    /// <see cref="RunStatutoryForm"/>, and Tax Analysis / GSTR-1 / GSTR-3B are NOT routed through it, so the
    /// <c>InvalidOperationException</c> left <c>Show()</c> unhandled — a shell crash on the headline GST report.
    ///
    /// <para><b>Why the PRIMARY registration and not a picker.</b> This surface has no F3 registration control
    /// (the comment on <see cref="ReportKind.ItcSetOffProjection"/>'s block says so, and that is still true), and
    /// inventing one is a shell change, not a report change. Defaulting to the primary is what every screen that
    /// DOES have a picker already defaults to — <c>GstAmendmentsReportViewModel.ScopedRegistrationId</c>,
    /// <c>GstOfflineReturnsViewModel</c>, <c>ItcGateReportViewModel</c>, <c>ItcReversalReportViewModel</c> and
    /// <c>PostItcReversalViewModel</c> are each <c>_selectedRegistration?.Id ?? GstRegistration.PrimaryId</c> — so
    /// this is the repository's own established default, not a new rule.</para>
    ///
    /// <para><b>A single-registration book is byte-identical (ER-13), and that is structural rather than hoped
    /// for:</b> <c>GstConfig.FindRegistration</c> normalises <c>null</c> AND
    /// <see cref="GstRegistration.PrimaryId"/> to the primary, and <c>GstReportSupport.RegistrationOf</c> reads a
    /// voucher's <c>null</c> registration as <see cref="GstRegistration.PrimaryId"/> — so naming the primary and
    /// naming nothing select exactly the same voucher set and resolve exactly the same GSTIN.</para>
    ///
    /// <para>⚠️ <b>On a multi-registration book this report now shows ONE registration's figures, and it says
    /// so on the face of the report</b> (<see cref="GstRegistrationScopeNote"/>). A branch's own return is
    /// reached through GST Offline Returns, which carries the picker. A silent fold over every registration —
    /// the one thing that would be a wrong figure rather than a narrower one — remains impossible, because the
    /// engine's refusal is untouched.</para>
    /// </summary>
    private Guid GstScopedRegistrationId =>
        _company.Gst?.PrimaryRegistration?.Id ?? GstRegistration.PrimaryId;

    /// <summary>The GSTIN <see cref="GstScopedRegistrationId"/> resolves to, or null when none can be.</summary>
    private string? GstScopedGstin =>
        _company.Gst?.FindRegistration(GstScopedRegistrationId)?.Gstin ?? _company.Gst?.Gstin;

    /// <summary>
    /// The one sentence that keeps the narrowed scope honest, or <c>null</c> on a single-registration book —
    /// where there is nothing to disclose and emitting a line would move a figure-free report's shape for no
    /// reason (ER-13). Rendered as a grid header row by the three <c>Rows</c>-based GST reports and as a
    /// footnote by the two matrix annual returns, because the footnote panel lives inside the matrix body.
    ///
    /// <para>🔴 <b>IT IS KEPT SHORT ON PURPOSE, AND THE BUDGET IS A MEASUREMENT RATHER THAN A FEELING.</b> On
    /// the <c>Rows</c> grid it is an <c>IsHeader</c> row, which the template renders as a single
    /// <c>Grid.ColumnSpan="9"</c> <c>TextBlock</c> carrying <c>TextTrimming="CharacterEllipsis"</c> inside a
    /// grid whose <c>MinWidth</c> is <b>950</b> with an 8px margin. At the template's 11.5px font the
    /// repository's own metric in that same file is 13 characters = 85.8px, i.e. <b>6.6px per character</b>, so
    /// the readable budget is (950 − 8) / 6.6 ≈ <b>142 characters</b>. A longer sentence is silently cut off at
    /// the one width every reader has, which would be a disclosure that does not disclose — the exact failure
    /// this product's UI defect catalogue records across its fixed-track grids.
    /// <see cref="GstRegistrationScopeNoteBudget"/> is the pinned limit and a test asserts against it.</para>
    /// </summary>
    private string? GstRegistrationScopeNote =>
        _company.Gst is { IsMultiRegistration: true }
            ? $"Scoped to GSTIN {GstScopedGstin ?? "—"} (primary of {_company.Gst.AllRegistrations.Count}) "
              + "— use GST Offline Returns for another registration."
            : null;

    /// <summary>
    /// The character budget <see cref="GstRegistrationScopeNote"/> must fit inside to render un-ellipsised on
    /// the shared 9-column GST grid at its own <c>MinWidth</c> — see that member for the derivation. Exposed
    /// internally so the assertion lives next to the number it is asserting, rather than being re-derived in a
    /// test where it would drift out of agreement with the template.
    /// </summary>
    internal const int GstRegistrationScopeNoteBudget = 142;

    /// <summary>
    /// Puts <see cref="GstRegistrationScopeNote"/> on a <c>Rows</c>-based GST report as its first line, or does
    /// nothing at all on a single-registration book — so every pre-existing book's grid is row-for-row what it
    /// was (ER-13) and only the book that actually has something to disclose gains a line.
    /// </summary>
    private void AddGstRegistrationScopeRow()
    {
        if (GstRegistrationScopeNote is not { } note) return;
        Rows.Add(new ReportRow { Col1 = note, IsHeader = true });
    }

    /// <summary>The empty-state row shown when GST is off (no crash — the returns are simply empty).</summary>
    private bool GstOffGuard(string title)
    {
        Title = title;
        Subtitle = $"{CompanyName}  —  GST is not enabled for this company";
        if (!_company.GstEnabled)
        {
            Rows.Add(new ReportRow { Col1 = "GST is not enabled. Enable it under F11 Features → GST.", IsHeader = true });
            return true;
        }
        Subtitle = $"{CompanyName}  —  {FormatDate(BooksFrom)} to {FormatDate(_asOf)}";
        return false;
    }

    // --------------------------------------------------------------- Tax Analysis
    //   Outward then Inward section; each rows by (rate, head): Rate | CGST | SGST | IGST | Taxable | Tax.

    private void BuildTaxAnalysis()
    {
        if (GstOffGuard("Tax Analysis")) return;

        // census 6.23: NAMED, not folded over every registration. Unscoped this threw
        // EnsureRegistrationScoped's refusal, and this kind is dispatched WITHOUT RunStatutoryForm, so the
        // exception left Show() unhandled. See GstScopedRegistrationId.
        var ta = Report.BuildTaxAnalysis(_company, BooksFrom, _asOf, GstScopedRegistrationId);
        Title = "Tax Analysis";
        AddGstRegistrationScopeRow();

        AddTaxAnalysisSide("Outward Supplies (Output Tax)", ta.Outward);
        AddTaxAnalysisSide("Inward Supplies (Input Tax / ITC)", ta.Inward);

        // Grand total across both sides.
        var grandTax = new Money(ta.Outward.TotalTax.Amount + ta.Inward.TotalTax.Amount);
        Rows.Add(new ReportRow
        {
            Col1 = "Grand Total (Output + Input)",
            Col2 = IndianFormat.AmountAlways(ta.Outward.TotalCgst.Amount + ta.Inward.TotalCgst.Amount),
            Col3 = IndianFormat.AmountAlways(ta.Outward.TotalSgst.Amount + ta.Inward.TotalSgst.Amount),
            Col4 = IndianFormat.AmountAlways(ta.Outward.TotalIgst.Amount + ta.Inward.TotalIgst.Amount),
            Col6 = IndianFormat.AmountAlways(grandTax),
            IsTotal = true,
        });
    }

    /// <summary>Adds one Tax-Analysis side (Outward/Inward): a section header, its rate/head rows and a subtotal.</summary>
    private void AddTaxAnalysisSide(string sectionTitle, TaxAnalysisSide side)
    {
        // Col1 Rate/Head | Col2 CGST | Col3 SGST | Col4 IGST | Col5 Taxable | Col6 Tax.
        Rows.Add(new ReportRow { Col1 = sectionTitle, IsHeader = true });

        foreach (var r in side.RateRows)
        {
            Rows.Add(new ReportRow
            {
                Col1 = $"{RatePercent(r.RateBasisPoints)}  {HeadName(r.Head)}",
                // Place the head's tax under its own column so the grid reads as a rate×head matrix.
                Col2 = r.Head == GstTaxHead.Central ? IndianFormat.Amount(r.Tax) : string.Empty,
                Col3 = r.Head == GstTaxHead.State ? IndianFormat.Amount(r.Tax) : string.Empty,
                Col4 = r.Head == GstTaxHead.Integrated ? IndianFormat.Amount(r.Tax) : string.Empty,
                Col5 = IndianFormat.Amount(r.TaxableValue),
                Col6 = IndianFormat.Amount(r.Tax),
            });
        }

        if (side.RateRows.Count == 0)
            Rows.Add(new ReportRow { Col1 = "No supplies in this period.", Col6 = string.Empty });

        Rows.Add(new ReportRow
        {
            Col1 = "Sub-total",
            Col2 = IndianFormat.AmountAlways(side.TotalCgst),
            Col3 = IndianFormat.AmountAlways(side.TotalSgst),
            Col4 = IndianFormat.AmountAlways(side.TotalIgst),
            Col6 = IndianFormat.AmountAlways(side.TotalTax),
            IsTotal = true,
        });
    }

    // --------------------------------------------------------------- GSTR-1 (outward supplies)
    //   Sections: B2B, Exports (6A), SEZ (6B), B2C, Rate-wise summary, HSN/SAC summary, plus Exempt line + grand totals.

    private void BuildGstr1()
    {
        if (GstOffGuard("GSTR-1")) return;

        // census 6.23: see GstScopedRegistrationId. Unscoped, a multi-registration book crashed the shell here.
        var r = Report.BuildGstr1(_company, BooksFrom, _asOf, GstScopedRegistrationId);
        Title = "GSTR-1";
        AddGstRegistrationScopeRow();

        // --- B2B: Party/GSTIN | Invoice No/Date | POS | Rate | Taxable | CGST | SGST | IGST ---
        Rows.Add(new ReportRow { Col1 = "B2B — Registered (party-wise invoices)", IsHeader = true });
        foreach (var b in r.Table4A)
        {
            Rows.Add(new ReportRow
            {
                Col1 = b.PartyName,
                Col2 = b.PartyGstin ?? string.Empty,
                Col3 = $"No. {b.InvoiceNumber}  {FormatDate(b.InvoiceDate)}",
                Col4 = b.PlaceOfSupplyStateCode ?? string.Empty,
                Col5 = IndianFormat.Amount(b.TaxableValue),
                Col6 = IndianFormat.Amount(b.Cgst),
                Col7 = IndianFormat.Amount(b.Sgst),
                Col8 = IndianFormat.Amount(b.Igst),
            });
        }
        if (r.Table4A.Count == 0)
            Rows.Add(new ReportRow { Col1 = "No B2B invoices.", Col2 = string.Empty });

        // --- Table 6 (wave 20 qa, T2-239): Party | GSTIN | Invoice No/Date | POS | Taxable | - | - | IGST | Cess, a row per rate ---
        AddZeroRatedSection("Exports — 6A", "No exports.", r.Table6A);
        AddZeroRatedSection("Supplies to SEZ units or developers — 6B", "No supplies to SEZ units or developers.", r.Table6B);

        // --- B2C: rate-wise consolidation | Taxable | CGST | SGST | IGST ---
        Rows.Add(new ReportRow { Col1 = "B2C — Consumer (rate-wise)", IsHeader = true });
        foreach (var b in r.B2C)
        {
            Rows.Add(new ReportRow
            {
                Col1 = $"At {RatePercent(b.RateBasisPoints)}",
                Col5 = IndianFormat.Amount(b.TaxableValue),
                Col6 = IndianFormat.Amount(b.Cgst),
                Col7 = IndianFormat.Amount(b.Sgst),
                Col8 = IndianFormat.Amount(b.Igst),
            });
        }
        if (r.B2C.Count == 0)
            Rows.Add(new ReportRow { Col1 = "No B2C supplies.", Col2 = string.Empty });

        // --- Rate-wise summary | Taxable | Tax ---
        Rows.Add(new ReportRow { Col1 = "Rate-wise summary", IsHeader = true });
        foreach (var rr in r.RateSummary)
        {
            Rows.Add(new ReportRow
            {
                Col1 = $"At {RatePercent(rr.RateBasisPoints)}",
                Col5 = IndianFormat.Amount(rr.TaxableValue),
                Col8 = IndianFormat.Amount(rr.TotalTax),   // total tax shown in the last amount column
            });
        }

        // --- HSN/SAC summary: HSN | Description | UQC | Qty | Taxable | CGST | SGST | IGST | Cess ---
        // Cess is a statutory Table-12 column that this grid could not show at all until Col9 existed, so a
        // cess-bearing supply displayed — and filed — a BLANK cess cell.
        Rows.Add(new ReportRow { Col1 = "HSN / SAC summary", IsHeader = true });
        foreach (var h in r.HsnSummary)
        {
            Rows.Add(new ReportRow
            {
                Col1 = h.HsnSac,
                Col2 = h.Description,
                Col3 = h.Uqc ?? string.Empty,
                Col4 = IndianFormat.Quantity(h.Quantity),
                Col5 = IndianFormat.Amount(h.TaxableValue),
                Col6 = IndianFormat.Amount(h.Cgst),
                Col7 = IndianFormat.Amount(h.Sgst),
                Col8 = IndianFormat.Amount(h.Igst),
                Col9 = IndianFormat.Amount(h.Cess),
            });
        }

        // --- Exempt/Nil/Non-GST outward value line ---
        Rows.Add(new ReportRow
        {
            Col1 = "Exempt / Nil-rated / Non-GST outward",
            Col5 = IndianFormat.AmountAlways(r.ExemptNilNonGstValue),
        });

        // --- Grand totals (output tax by head) ---
        Rows.Add(new ReportRow
        {
            Col1 = "Grand Total (Output Tax)",
            Col6 = IndianFormat.AmountAlways(r.TotalCgst),
            Col7 = IndianFormat.AmountAlways(r.TotalSgst),
            Col8 = IndianFormat.AmountAlways(r.TotalIgst),
            IsTotal = true,
        });
    }

    /// <summary>One of GSTR-1's Table 6 sections (T2-239): the invoices supplied on payment of IGST, then those supplied
    /// without, a row for each rate of each invoice. Whether tax was paid is in the heading, which spans the grid, and the rate
    /// comes first in the party's cell, so neither is lost where a long name is cut off in a narrow pane.</summary>
    private void AddZeroRatedSection(string heading, string none, IReadOnlyList<Gstr1ZeroRatedRow> rows)
    {
        if (rows.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = heading, IsHeader = true });
            Rows.Add(new ReportRow { Col1 = none, Col2 = string.Empty });
            return;
        }

        foreach (var group in rows.GroupBy(z => z.WithPayment).OrderByDescending(g => g.Key))
        {
            Rows.Add(new ReportRow
            {
                Col1 = $"{heading} ({(group.Key ? "with" : "without")} payment of tax)",
                IsHeader = true,
            });
            foreach (var z in group)
                Rows.Add(new ReportRow
                {
                    Col1 = $"{RatePercent(z.RateBasisPoints)}  {z.PartyName}",
                    Col2 = z.PartyGstin ?? string.Empty,
                    Col3 = $"No. {z.InvoiceNumber}  {FormatDate(z.InvoiceDate)}",
                    Col4 = z.PlaceOfSupplyStateCode ?? string.Empty,
                    Col5 = IndianFormat.Amount(z.TaxableValue),
                    Col8 = IndianFormat.Amount(z.Igst),
                    Col9 = IndianFormat.Amount(z.Cess),
                });
        }
    }

    // --------------------------------------------------------------- GSTR-3B (summary return)
    //   3.1 Outward supplies; 4 Eligible ITC; Net tax payable per head (display-only, no set-off).

    /// <summary>
    /// <b>GSTR-3B on screen (census 6.9).</b> Renders Table 3.1 and Table 4 of the form.
    ///
    /// <para>🔴 <b>WHAT THIS METHOD USED TO DO, AND WHY IT WAS A MONEY DEFECT RATHER THAN A MISSING FEATURE.</b>
    /// It rendered six figures and captioned two of them <i>"Total output tax"</i> and <i>"Total eligible ITC"</i>.
    /// Neither caption was true of the figure beneath it. The first summed Table 3.1(a) ONLY, silently dropping the
    /// whole of 3.1(d) — the reverse-charge liability, which the projection has always carried in
    /// <c>RcmOutward*</c> and which <c>Gstr3b.ReadRcm</c> deliberately keeps OUT of <c>ReadSide</c>, so it could
    /// never have reached the old total. The second summed Table 4(A)(5) ONLY, dropping 4(A)(2), 4(A)(3) and —
    /// the expensive half — every ITC reversal in 4(B)(1)/(2). An operator reading this screen to key a return
    /// into the portal therefore <b>under-declared output tax and over-claimed input credit</b>, in both
    /// directions at once, with nothing on the screen to hint that a figure was missing.</para>
    ///
    /// <para><b>Sources, both retrieved by content.</b> Table-4 arithmetic: CBIC Circular No. 170/02/2022-GST
    /// (<c>cbic-gst.gov.in/pdf/Circular-170-02-2022-GST.pdf</c>) — para 4.3(D) and the Annexure row
    /// <i>"(C) Net ITC Available (A)-(B)"</i>, whose formula column reads <c>C=A1+A2+A3+A4+A5-B1-B2</c>; and para
    /// 4.3(C) for the reclaim being reported inside 4(A)(5) as well as in 4(D)(1). The cash-only character of the
    /// 3.1(d) liability: CGST Act §2(82) + §49(4), quoted on <see cref="Gstr3b.OutwardAndRcmTaxCgst"/>.</para>
    ///
    /// <para>🔴 <b>WHAT IS STILL NOT MODELLED IS SAID IN WORDS, NOT RENDERED AS A ZERO.</b> ~~3.1(b) zero-rated,~~
    /// (3.1(b) is modelled from wave 19 pa, T2-225, and has its row) 3.1(e) non-GST, 3.1.1, 3.2, ~~4(A)(1)~~ (modelled from wave 19 pa, T2-230 (1)), 4(A)(4), 4(D)(2), Table 5 and Table 5.1 have no figure in this book.
    /// A blank cell under a real caption reads as "nil" to an operator, which is the same failure in the other
    /// direction; so the unmodelled tables are named on an advisory line and given no row of their own. Census
    /// row 6.9 therefore stays <b>PARTIAL</b> — this slice removes the wrong figures, it does not complete the form.</para>
    /// </summary>
    private void BuildGstr3b()
    {
        if (GstOffGuard("GSTR-3B")) return;

        // census 6.23: see GstScopedRegistrationId. Unscoped, a multi-registration book crashed the shell here.
        var r = Report.BuildGstr3b(_company, BooksFrom, _asOf, GstScopedRegistrationId);
        Title = "GSTR-3B";
        AddGstRegistrationScopeRow();

        // Col1 label | Col2 Taxable value | Col3 CGST | Col4 SGST | Col5 IGST | Col6 Cess.
        Rows.Add(new ReportRow
        {
            Col1 = "3.1  Details of outward supplies and inward supplies liable to reverse charge",
            IsHeader = true,
        });
        Rows.Add(new ReportRow
        {
            // Wave 19 pa (T2-224 / T2-225): the form's cut, as filed — net advances in, zero-rated supplies out.
            Col1 = "(a) Outward taxable supplies (other than zero rated, nil rated and exempted)",
            Col2 = IndianFormat.Amount(r.Filed31aTaxableValue),
            Col3 = IndianFormat.Amount(r.Filed31aCgst),
            Col4 = IndianFormat.Amount(r.Filed31aSgst),
            Col5 = IndianFormat.Amount(r.Filed31aIgst),
        });
        Rows.Add(new ReportRow
        {
            Col1 = "(b) Outward taxable supplies (zero rated)",
            Col2 = IndianFormat.Amount(r.Filed31bTaxableValue),
            Col5 = IndianFormat.Amount(r.Filed31bIgst),
        });
        Rows.Add(new ReportRow
        {
            Col1 = "(c) Other outward supplies (nil rated, exempted)",
            Col2 = IndianFormat.Amount(r.Filed31cValue),
        });
        Rows.Add(new ReportRow
        {
            Col1 = "(d) Inward supplies (liable to reverse charge)",
            Col3 = IndianFormat.Amount(r.RcmOutwardCgst),
            Col4 = IndianFormat.Amount(r.RcmOutwardSgst),
            Col5 = IndianFormat.Amount(r.RcmOutwardIgst),
            Col6 = IndianFormat.Amount(r.RcmOutwardCess),
        });
        Rows.Add(new ReportRow
        {
            // Wave 19 pa: 3.1(b) charges tax too (a zero-rated supply on payment of IGST), and 3.1(a) now holds the
            // net advance tax, so the total is the three rows' tax (Gstr3b.Filed31Tax*).
            Col1 = "Total tax payable  3.1(a) + 3.1(b) + 3.1(d)",
            Col3 = IndianFormat.AmountAlways(r.Filed31TaxCgst),
            Col4 = IndianFormat.AmountAlways(r.Filed31TaxSgst),
            Col5 = IndianFormat.AmountAlways(r.Filed31TaxIgst),
            Col6 = IndianFormat.Amount(r.RcmOutwardCess),
            IsTotal = true,
        });
        Rows.Add(new ReportRow { Col1 = NotModelled31, IsHeader = true });

        Rows.Add(new ReportRow { Col1 = "4  Eligible ITC", IsHeader = true });
        // Wave 19 pa (T2-230 (1)): 4(A)(1) is a computed figure now (a purchase flagged as an import of goods).
        Rows.Add(new ReportRow
        {
            Col1 = "(A)(1) ITC available — import of goods",
            Col5 = IndianFormat.Amount(r.Itc4A1ImportOfGoodsIgst),
        });
        Rows.Add(new ReportRow
        {
            Col1 = "(A)(2) ITC available — import of services",
            Col5 = IndianFormat.Amount(r.RcmItcImportIgst),
        });
        Rows.Add(new ReportRow
        {
            Col1 = "(A)(3) ITC available — inward supplies liable to reverse charge (other than 1 & 2 above)",
            Col3 = IndianFormat.Amount(r.RcmItcOtherCgst),
            Col4 = IndianFormat.Amount(r.RcmItcOtherSgst),
            Col5 = IndianFormat.Amount(r.RcmItcOtherIgst),
            Col6 = IndianFormat.Amount(r.RcmItcOtherCess),
        });
        // 🔴 REVIEW FIX (wave 46, track gstscope). 4(A)(4) IS NOW A REAL ROW AND MUST BE RENDERED. The ISD
        // receipt slice wired Itc4A4Isd* into Gstr3b.NetItcAvailable*, so (C) below MOVES by the ISD credit —
        // but the screen rendered no (A)(4) row and the advisory beneath still named 4(A)(4) among the tables
        // this book "does not model". On a book with one ISD receipt the operator therefore read (C) 500.00
        // over (A) rows that summed to nil, with a sentence above it saying the missing table was absent. A
        // shown total that its own shown parts do not reach is the same class of defect as the old "Total
        // output tax" that excluded 3.1(d).
        Rows.Add(new ReportRow
        {
            Col1 = "(A)(4) ITC available — inward supplies from ISD",
            Col3 = IndianFormat.Amount(r.Itc4A4IsdCgst),
            Col4 = IndianFormat.Amount(r.Itc4A4IsdSgst),
            Col5 = IndianFormat.Amount(r.Itc4A4IsdIgst),
            Col6 = IndianFormat.Amount(r.Itc4A4IsdCess),
        });
        Rows.Add(new ReportRow
        {
            Col1 = "(A)(5) ITC available — all other ITC",
            Col3 = IndianFormat.Amount(r.ItcReportedAllOtherCgst),
            Col4 = IndianFormat.Amount(r.ItcReportedAllOtherSgst),
            Col5 = IndianFormat.Amount(r.ItcReportedAllOtherIgst),
        });
        Rows.Add(new ReportRow
        {
            Col1 = "(B)(1) ITC reversed — rules 38, 42 and 43 and section 17(5)",
            Col3 = IndianFormat.Amount(r.ItcReversed4B1Cgst),
            Col4 = IndianFormat.Amount(r.ItcReversed4B1Sgst),
            Col5 = IndianFormat.Amount(r.ItcReversed4B1Igst),
            Col6 = IndianFormat.Amount(r.ItcReversed4B1Cess),
        });
        Rows.Add(new ReportRow
        {
            Col1 = "(B)(2) ITC reversed — others (rule 37 / 37A)",
            Col3 = IndianFormat.Amount(r.ItcReversed4B2Cgst),
            Col4 = IndianFormat.Amount(r.ItcReversed4B2Sgst),
            Col5 = IndianFormat.Amount(r.ItcReversed4B2Igst),
            Col6 = IndianFormat.Amount(r.ItcReversed4B2Cess),
        });
        Rows.Add(new ReportRow
        {
            Col1 = "(C) Net ITC available  (A) − (B)",
            Col3 = IndianFormat.AmountAlways(r.NetItcAvailableCgst),
            Col4 = IndianFormat.AmountAlways(r.NetItcAvailableSgst),
            Col5 = IndianFormat.AmountAlways(r.NetItcAvailableIgst),
            IsTotal = true,
        });
        Rows.Add(new ReportRow
        {
            Col1 = "(D)(1) ITC reclaimed, reversed under 4(B)(2) in an earlier period (information only)",
            Col3 = IndianFormat.Amount(r.ItcReclaimed4D1Cgst),
            Col4 = IndianFormat.Amount(r.ItcReclaimed4D1Sgst),
            Col5 = IndianFormat.Amount(r.ItcReclaimed4D1Igst),
            Col6 = IndianFormat.Amount(r.ItcReclaimed4D1Cess),
        });
        Rows.Add(new ReportRow { Col1 = NotModelled4, IsHeader = true });

        // The indicative discharge. Split because the two halves are paid differently: only the 3.1(a) half can be
        // met from the credit ledger (CGST Act §2(82) + §49(4) — reverse-charge tax is not "output tax"), so
        // netting the two together would offer the operator a set-off the statute does not allow.
        Rows.Add(new ReportRow
        {
            Col1 = "Indicative discharge  (no Rule-88A set-off is applied here)",
            IsHeader = true,
        });
        Rows.Add(new ReportRow
        {
            // Wave 19 pa: 3.1(a) + 3.1(b) as filed (the net advance tax is payable too; the zero-rated IGST is only moved).
            Col1 = "Payable other than reverse charge  3.1(a) + 3.1(b) − 4(C)",
            Col3 = IndianFormat.AmountAlways(new Money(r.Filed31aCgst.Amount - r.NetItcAvailableCgst.Amount)),
            Col4 = IndianFormat.AmountAlways(new Money(r.Filed31aSgst.Amount - r.NetItcAvailableSgst.Amount)),
            Col5 = IndianFormat.AmountAlways(new Money(
                r.Filed31aIgst.Amount + r.Filed31bIgst.Amount - r.NetItcAvailableIgst.Amount)),
            IsTotal = true,
        });
        Rows.Add(new ReportRow
        {
            Col1 = "Payable under reverse charge, in cash  3.1(d)",
            Col3 = IndianFormat.AmountAlways(r.RcmOutwardCgst),
            Col4 = IndianFormat.AmountAlways(r.RcmOutwardSgst),
            Col5 = IndianFormat.AmountAlways(r.RcmOutwardIgst),
            Col6 = IndianFormat.Amount(r.RcmOutwardCess),
            IsTotal = true,
        });
    }

    /// <summary>The Table-3.1 tables this book does not model, named in words rather than shown as a blank row
    /// an operator would read as nil (census 6.9). Public so the test asserts the SHIPPED text, not a copy.</summary>
    public const string NotModelled31 =
        "Not modelled in this book — 3.1(e) non-GST outward (it is inside 3.1(c)), 3.1.1 supplies u/s 9(5), " +
        "3.2 inter-State supplies to unregistered / composition / UIN holders. These are NOT nil; they are absent.";

    /// <summary>The Table-4 / Table-5 rows this book does not model (census 6.9). See <see cref="NotModelled31"/>.
    /// <para>🔴 <b>REVIEW FIX (wave 46, track gstscope): 4(A)(4) WAS STRUCK FROM THIS LIST BECAUSE IT IS NOW
    /// MODELLED.</b> The ISD-receipt slice made 4(A)(4) a computed, filed figure that enters 4(C); leaving it
    /// named here told the operator in words that a figure the same screen had just added into their Net ITC
    /// Available was absent. The sentence is a claim about the book, so it moves when the book does.</para></summary>
    public const string NotModelled4 =
        "Not modelled in this book — " +
        "4(D)(2) ITC unavailable u/s 16(4), Table 5 exempt/nil/non-GST inward, Table 5.1 interest and late fee. " +
        "These are NOT nil; they are absent.";

    // =============================================================== statutory TDS/TCS reports (Phase 7 slice 8)
    //   Pure projections over the S8 Report facades; every amount renders in WHOLE rupees (the returns are filed so).
    //   The TDS and TCS members of each pair share a DataTemplate, so the Build* methods populate the SAME Col slots
    //   (only the pair-shared Stat*Header labels differ). Deterministic engine ordering is preserved verbatim.

    /// <summary>Formats an overdue-days count for the outstandings grid: the number when overdue, else "—".</summary>
    private static string OverdueText(int days) => days > 0 ? days.ToString() : "—";

    // --------------------------------------------------------------- R1 TDS Outstandings
    //   Section | Nature | Deducted | Deposited | Outstanding | Overdue days
    private void BuildTdsOutstanding()
    {
        var report = Report.BuildTdsOutstanding(_company, _asOf);
        Title = "TDS Outstandings";
        Subtitle = $"{CompanyName}  —  deducted, not yet deposited as at {FormatDate(_asOf)}";

        foreach (var r in report.Rows)
            Rows.Add(new ReportRow
            {
                Col1 = r.Section,
                Col2 = r.Nature,
                Col3 = IndianFormat.Rupees(r.Deducted),
                Col4 = IndianFormat.Rupees(r.Deposited),
                Col5 = IndianFormat.Rupees(r.Outstanding),
                Col6 = OverdueText(r.OverdueDays),
            });

        if (report.Rows.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = "No TDS deducted in this period.", IsHeader = true });
            return;
        }

        Rows.Add(new ReportRow
        {
            Col1 = "Grand Total",
            Col3 = FootedRupees(report.Rows, r => r.Deducted),
            Col4 = FootedRupees(report.Rows, r => r.Deposited),
            Col5 = FootedRupees(report.Rows, r => r.Outstanding),
            IsTotal = true,
        });
    }

    // --------------------------------------------------------------- R5 TCS Outstandings (mirror of R1)
    private void BuildTcsOutstanding()
    {
        var report = Report.BuildTcsOutstanding(_company, _asOf);
        Title = "TCS Outstandings";
        Subtitle = $"{CompanyName}  —  collected, not yet deposited as at {FormatDate(_asOf)}";

        foreach (var r in report.Rows)
            Rows.Add(new ReportRow
            {
                Col1 = r.Code,
                Col2 = r.Nature,
                Col3 = IndianFormat.Rupees(r.Collected),
                Col4 = IndianFormat.Rupees(r.Deposited),
                Col5 = IndianFormat.Rupees(r.Outstanding),
                Col6 = OverdueText(r.OverdueDays),
            });

        if (report.Rows.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = "No TCS collected in this period.", IsHeader = true });
            return;
        }

        Rows.Add(new ReportRow
        {
            Col1 = "Grand Total",
            Col3 = FootedRupees(report.Rows, r => r.Collected),
            Col4 = FootedRupees(report.Rows, r => r.Deposited),
            Col5 = FootedRupees(report.Rows, r => r.Outstanding),
            IsTotal = true,
        });
    }

    // --------------------------------------------------------------- R2 TDS Not Deducted
    //   Date | Party | Section / Nature | Assessable | Aggregate in window | Threshold | Shortfall
    //   The aggregate column is FY-to-date on every section but §194-I, whose threshold window is the CALENDAR
    //   MONTH (first proviso: rent "for a month or part of a month" against ₹50,000, and no annual limb at all),
    //   which is why the shared header reads "Cumulative" rather than "Cumul. (FY)".
    private void BuildTdsNotDeducted()
    {
        var report = Report.BuildTdsNotDeducted(_company, _asOf);
        Title = "TDS Not Deducted";
        Subtitle = $"{CompanyName}  —  applicable but below threshold, up to {FormatDate(_asOf)}";

        foreach (var r in report.Rows)
            Rows.Add(new ReportRow
            {
                Col1 = FormatDate(r.Date),
                Col2 = r.Party,
                Col3 = StatSectionNature(r.Section, r.Nature),
                Col4 = IndianFormat.Rupees(r.Assessable),
                Col5 = IndianFormat.Rupees(r.AggregateInWindow),
                Col6 = IndianFormat.Rupees(r.Threshold),
                Col7 = IndianFormat.Rupees(r.Shortfall),
            });

        if (report.Rows.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = "No below-threshold TDS assessments.", IsHeader = true });
            return;
        }

        Rows.Add(new ReportRow
        {
            Col2 = "Grand Total",
            Col4 = FootedRupees(report.Rows, r => r.Assessable),
            IsTotal = true,
        });
    }

    // --------------------------------------------------------------- R6 TCS Not Collected (mirror of R2)
    private void BuildTcsNotCollected()
    {
        var report = Report.BuildTcsNotCollected(_company, _asOf);
        Title = "TCS Not Collected";
        // A tax that rounds to nil is listed too (wave 21, T2-246 (3)); it is below no threshold, so the line says neither.
        Subtitle = $"{CompanyName}  —  applicable, nothing collected, up to {FormatDate(_asOf)}";

        foreach (var r in report.Rows)
            Rows.Add(new ReportRow
            {
                Col1 = FormatDate(r.Date),
                Col2 = r.Party,
                Col3 = StatSectionNature(r.Code, r.Nature),
                Col4 = IndianFormat.Rupees(r.Assessable),
                Col5 = IndianFormat.Rupees(r.CumulativeInFy),
                Col6 = IndianFormat.Rupees(r.Threshold),
                Col7 = r.RoundsToNil ? "Rounds to nil" : IndianFormat.Rupees(r.Shortfall),
            });

        if (report.Rows.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = "No TCS assessment without a collection.", IsHeader = true });
            return;
        }

        Rows.Add(new ReportRow
        {
            Col2 = "Grand Total",
            Col4 = FootedRupees(report.Rows, r => r.Assessable),
            IsTotal = true,
        });
    }

    /// <summary>Combines a section/collection code with its nature name for the middle column of the
    /// not-withheld grid, folding a duplicate (code == nature) down to just the code.</summary>
    private static string StatSectionNature(string code, string nature)
        => string.Equals(code, nature, StringComparison.OrdinalIgnoreCase) ? code : $"{code} — {nature}";

    /// <summary>The whole-rupee grand total that FOOTS to the displayed (per-row rounded) amounts (F5): the round-
    /// half-up rupee value of each row is summed, so the total never differs by ₹1 from the visible column (rows can
    /// carry paisa, e.g. a GST-inclusive TCS base), unlike <c>RupeesAlways</c> of the paisa-exact Σ.</summary>
    private static string FootedRupees<T>(IEnumerable<T> rows, Func<T, Money> amount)
        => IndianFormat.RupeesAlways(rows.Sum(r => IndianFormat.WholeRupees(amount(r))));

    // --------------------------------------------------------------- R3 TDS Interest u/s 201(1A)
    //   Party | Section | TDS | Deduction Date | Deposit Date | Due Date | Months | Interest @1.5%
    private void BuildTdsInterest()
    {
        var report = Report.BuildTdsInterest201(_company, _asOf);
        Title = "TDS Interest u/s 201(1A)";
        Subtitle = $"{CompanyName}  —  late-deposit interest up to {FormatDate(_asOf)}";

        foreach (var r in report.Rows)
            Rows.Add(new ReportRow
            {
                Col1 = r.Party,
                Col2 = r.Section,
                Col3 = IndianFormat.Rupees(r.Tds),
                Col4 = FormatDate(r.DeductionDate),
                Col5 = r.DepositDate is { } d ? FormatDate(d) : "Undeposited",
                Col6 = FormatDate(r.DueDate),
                Col7 = r.Months.ToString(),
                Col8 = IndianFormat.Rupees(r.Interest),
            });

        if (report.Rows.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = "No late-deposited TDS — no interest accrues.", IsHeader = true });
            return;
        }

        Rows.Add(new ReportRow
        {
            Col1 = "Grand Total",
            Col3 = FootedRupees(report.Rows, r => r.Tds),
            Col8 = FootedRupees(report.Rows, r => r.Interest),
            IsTotal = true,
        });
    }

    // --------------------------------------------------------------- R7 TCS Interest u/s 206C(7) (mirror of R3)
    private void BuildTcsInterest()
    {
        var report = Report.BuildTcsInterest206C7(_company, _asOf);
        Title = "TCS Interest u/s 206C(7)";
        Subtitle = $"{CompanyName}  —  late-deposit interest up to {FormatDate(_asOf)}";

        foreach (var r in report.Rows)
            Rows.Add(new ReportRow
            {
                Col1 = r.Party,
                Col2 = r.Code,
                Col3 = IndianFormat.Rupees(r.Tcs),
                Col4 = FormatDate(r.CollectionDate),
                Col5 = r.DepositDate is { } d ? FormatDate(d) : "Undeposited",
                Col6 = FormatDate(r.DueDate),
                Col7 = r.Months.ToString(),
                Col8 = IndianFormat.Rupees(r.Interest),
            });

        if (report.Rows.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = "No late-deposited TCS — no interest accrues.", IsHeader = true });
            return;
        }

        Rows.Add(new ReportRow
        {
            Col1 = "Grand Total",
            Col3 = FootedRupees(report.Rows, r => r.Tcs),
            Col8 = FootedRupees(report.Rows, r => r.Interest),
            IsTotal = true,
        });
    }

    // --------------------------------------------------------------- R4 TDS Nature-of-Payment summary
    //   Section | Nature | Assessable | Deducted | Deposited | Outstanding | Below-threshold count
    private void BuildTdsNatureSummary()
    {
        var report = Report.BuildTdsNatureSummary(_company, _asOf);
        Title = "TDS Nature of Payment Summary";
        Subtitle = $"{CompanyName}  —  section-wise activity as at {FormatDate(_asOf)}";

        foreach (var r in report.Rows)
            Rows.Add(new ReportRow
            {
                Col1 = r.Section,
                Col2 = r.Nature,
                Col3 = IndianFormat.Rupees(r.Assessable),
                Col4 = IndianFormat.Rupees(r.Deducted),
                Col5 = IndianFormat.Rupees(r.Deposited),
                Col6 = IndianFormat.Rupees(r.Outstanding),
                Col7 = r.BelowThresholdCount.ToString(),
            });

        if (report.Rows.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = "No TDS activity in this period.", IsHeader = true });
            return;
        }

        Rows.Add(new ReportRow
        {
            Col1 = "Grand Total",
            // G8: foot Assessable (Col3) and Deposited (Col5) too — the detail rows carry both, so leaving the
            // total-row cells blank under populated columns read as an incomplete footing.
            Col3 = FootedRupees(report.Rows, r => r.Assessable),
            Col4 = FootedRupees(report.Rows, r => r.Deducted),
            Col5 = FootedRupees(report.Rows, r => r.Deposited),
            Col6 = FootedRupees(report.Rows, r => r.Outstanding),
            IsTotal = true,
        });
    }

    // --------------------------------------------------------------- R8 TCS Nature-of-Goods summary (mirror of R4)
    private void BuildTcsNatureSummary()
    {
        var report = Report.BuildTcsNatureSummary(_company, _asOf);
        Title = "TCS Nature of Goods Summary";
        Subtitle = $"{CompanyName}  —  code-wise activity as at {FormatDate(_asOf)}";

        foreach (var r in report.Rows)
            Rows.Add(new ReportRow
            {
                Col1 = r.Code,
                Col2 = r.Nature,
                Col3 = IndianFormat.Rupees(r.Assessable),
                Col4 = IndianFormat.Rupees(r.Collected),
                Col5 = IndianFormat.Rupees(r.Deposited),
                Col6 = IndianFormat.Rupees(r.Outstanding),
                Col7 = r.BelowThresholdCount.ToString(),
            });

        if (report.Rows.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = "No TCS activity in this period.", IsHeader = true });
            return;
        }

        Rows.Add(new ReportRow
        {
            Col1 = "Grand Total",
            // G8: foot Assessable (Col3) and Deposited (Col5) too (mirror of the TDS summary above).
            Col3 = FootedRupees(report.Rows, r => r.Assessable),
            Col4 = FootedRupees(report.Rows, r => r.Collected),
            Col5 = FootedRupees(report.Rows, r => r.Deposited),
            Col6 = FootedRupees(report.Rows, r => r.Outstanding),
            IsTotal = true,
        });
    }

    // --------------------------------------------------------------- R9 Ledgers / Parties without PAN
    //   Party | Deductee/Collectee type | PAN present? | Sections / Codes | Tax at no-PAN rate (this FY)
    private void BuildLedgersWithoutPan()
    {
        var report = Report.BuildLedgersWithoutPan(_company, _asOf);
        Title = "Ledgers without PAN";
        Subtitle = $"{CompanyName}  —  deductee / collectee parties missing a PAN (FY of {FormatDate(_asOf)})";

        foreach (var r in report.Rows)
            Rows.Add(new ReportRow
            {
                Col1 = r.Party,
                Col2 = r.PartyType,
                Col3 = r.PanPresent ? "Yes" : "No",
                Col4 = r.Codes,
                Col5 = IndianFormat.Rupees(r.TaxAtNoPanRate),
            });

        if (report.Rows.Count == 0)
        {
            Rows.Add(new ReportRow { Col1 = "Every deductee / collectee party has a PAN.", IsHeader = true });
            return;
        }

        Rows.Add(new ReportRow
        {
            Col1 = "Grand Total",
            Col5 = FootedRupees(report.Rows, r => r.TaxAtNoPanRate),
            IsTotal = true,
        });
    }

    // =============================================================== statements reports (RQ-5 part 1)

    /// <summary>The period window driving a statement report: the chosen [From,To] (Alt+F2), else
    /// books-begin → the effective as-of. The cash-flow / funds-flow statements are period movements,
    /// so an unset window spans the whole books-to-date (matching the Day Book / Stock Summary default).</summary>
    private PeriodRange StatementPeriod =>
        _options.Period ?? new PeriodRange(BooksFrom, _asOf);

    // --------------------------------------------------------------- Cash Flow
    //   Opening Balance header · Inflows section (+ Total Inflows) · Outflows section (+ Total Outflows) ·
    //   Net Cash Flow · Closing Balance.  Particulars = ledger, Secondary = group, single Amount column.

    private void BuildCashFlow()
    {
        var period = StatementPeriod;
        var cf = CashFlow.Build(_company, period);
        Title = "Cash Flow";
        Subtitle = $"{CompanyName}  —  for the period {FormatDate(period.From)} to {FormatDate(period.To)}";
        IsTwoColumn = false;

        Rows.Add(ReportRow.Total("Opening Balance", cf.OpeningBalance));

        Rows.Add(new ReportRow { Particulars = "Inflows", IsHeader = true });
        foreach (var line in cf.Inflows)
            Rows.Add(ReportRow.Line(line.Name, line.Amount, line.GroupName));
        if (cf.Inflows.Count == 0)
            Rows.Add(new ReportRow { Particulars = "No inflows in this period.", IsHeader = true });
        Rows.Add(ReportRow.Total("Total Inflows", cf.TotalInflows));

        Rows.Add(new ReportRow { Particulars = "Outflows", IsHeader = true });
        foreach (var line in cf.Outflows)
            Rows.Add(ReportRow.Line(line.Name, line.Amount, line.GroupName));
        if (cf.Outflows.Count == 0)
            Rows.Add(new ReportRow { Particulars = "No outflows in this period.", IsHeader = true });
        Rows.Add(ReportRow.Total("Total Outflows", cf.TotalOutflows));

        Rows.Add(ReportRow.Total("Net Cash Flow", cf.NetCashFlow));
        Rows.Add(ReportRow.Total("Closing Balance", cf.ClosingBalance));
    }

    // --------------------------------------------------------------- Funds Flow
    //   Sources of Funds section (+ Total Sources) · Applications of Funds section (+ Total Applications).
    //   Funds From Operations / Funds Lost In Operations lead their side. Two-column statement that balances.

    private void BuildFundsFlow()
    {
        var period = StatementPeriod;
        var ff = FundsFlow.Build(_company, period);
        Title = "Funds Flow";
        Subtitle = $"{CompanyName}  —  for the period {FormatDate(period.From)} to {FormatDate(period.To)}";
        IsTwoColumn = false;

        Rows.Add(new ReportRow { Particulars = "Sources of Funds", IsHeader = true });
        foreach (var line in ff.Sources)
            Rows.Add(ReportRow.Line(line.Name, line.Amount, line.GroupName));
        if (ff.Sources.Count == 0)
            Rows.Add(new ReportRow { Particulars = "No sources in this period.", IsHeader = true });
        Rows.Add(ReportRow.Total("Total Sources", ff.TotalSources));

        Rows.Add(new ReportRow { Particulars = "Applications of Funds", IsHeader = true });
        foreach (var line in ff.Applications)
            Rows.Add(ReportRow.Line(line.Name, line.Amount, line.GroupName));
        if (ff.Applications.Count == 0)
            Rows.Add(new ReportRow { Particulars = "No applications in this period.", IsHeader = true });
        Rows.Add(ReportRow.Total("Total Applications", ff.TotalApplications));
    }

    // --------------------------------------------------------------- Ratio Analysis
    //   A flat label/value dashboard grouped into Working-Capital / Capital-Structure / Profitability /
    //   Efficiency blocks. Money via IndianFormat; decimal? ratios show their value or "N/A" (null).

    private void BuildRatioAnalysis()
    {
        // Balances are as-at the effective as-of; the P&L / sales window follows the RQ-1 period (rides in _options).
        var ra = RatioAnalysis.Build(_company, _asOf, _options);
        Title = "Ratio Analysis";
        Subtitle = _options.Period is { } p
            ? $"{CompanyName}  —  as at {FormatDate(_asOf)}  (period {FormatDate(p.From)} to {FormatDate(p.To)})"
            : $"{CompanyName}  —  as at {FormatDate(_asOf)}";
        IsTwoColumn = false;

        // The reference product's Ratio Analysis is a two-column report: Principal Groups (key figures) on the
        // left, Principal Ratios (the ratios relating those figures) on the right. We render them as two
        // labelled sections one under the other (the report grid is single-column here).
        Rows.Add(new ReportRow { Particulars = "Principal Groups", IsHeader = true });
        foreach (var g in ra.PrincipalGroups)
            AddRatioMoney(g.Label, g.Value, g.UnavailableReason);

        Rows.Add(new ReportRow { Particulars = "Principal Ratios", IsHeader = true });
        foreach (var r in ra.PrincipalRatios)
            AddRatioLine(r);
    }

    /// <summary>
    /// Adds a Principal-Ratio row, formatting per its unit (ratio / percent / days; null → "N/A").
    /// <para>🔴 A withheld ratio that carries a <see cref="PrincipalRatioLine.UnavailableReason"/> renders THAT
    /// sentence instead of the bare "N/A" (user ruling 27): "N/A" alone cannot tell an operator that the book
    /// records no bills apart from a zero denominator, and the two are not the same fact.</para>
    /// </summary>
    private void AddRatioLine(PrincipalRatioLine ratio)
    {
        if (ratio.Value is null && ratio.UnavailableReason is { } reason)
        {
            Rows.Add(new ReportRow { Particulars = ratio.Label, Amount = reason });
            return;
        }

        switch (ratio.Unit)
        {
            case RatioUnit.Percent: AddRatioPercent(ratio.Label, ratio.Value); break;
            case RatioUnit.Days: AddRatioDays(ratio.Label, ratio.Value); break;
            default: AddRatioValue(ratio.Label, ratio.Value); break;
        }
    }

    /// <summary>Adds a label → days row; null renders "N/A", else 0 dp with a " days" suffix.</summary>
    private void AddRatioDays(string label, decimal? days)
        => Rows.Add(new ReportRow
        {
            Particulars = label,
            Amount = days is { } v
                ? Math.Round(v, MidpointRounding.AwayFromZero).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " days"
                : "N/A",
        });

    /// <summary>
    /// Adds a label → money row to the Ratio-Analysis dashboard (always rendered, even zero).
    /// <para>🔴 A Principal-Group figure the book cannot measure renders its
    /// <see cref="PrincipalGroupLine.UnavailableReason"/> instead of the number (user ruling 27, all three
    /// figures). "0.00" is read as a measured zero, so a nil that only means "no bills" may not be printed as
    /// one. A <c>null</c> reason is the ordinary case and formats exactly as before.</para>
    /// </summary>
    private void AddRatioMoney(string label, Money value, string? unavailableReason = null)
        => Rows.Add(new ReportRow
        {
            Particulars = label,
            Amount = unavailableReason ?? IndianFormat.AmountAlways(value),
        });

    /// <summary>Adds a label → ratio row; a null (zero-denominator) ratio renders "N/A", else 2 dp.</summary>
    private void AddRatioValue(string label, decimal? ratio)
        => Rows.Add(new ReportRow { Particulars = label, Amount = FormatRatio(ratio) });

    /// <summary>Adds a label → percentage row; null renders "N/A", else 2 dp with a "%" suffix (value is ×100 already).</summary>
    private void AddRatioPercent(string label, decimal? percent)
        => Rows.Add(new ReportRow
        {
            Particulars = label,
            Amount = percent is { } v
                ? v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "%"
                : "N/A",
        });

    /// <summary>Formats a nullable ratio to 2 dp, or "N/A" when null (a guarded divide-by-zero).</summary>
    private static string FormatRatio(decimal? ratio)
        => ratio is { } v ? v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "N/A";

    // =============================================================== exception reports (RQ-5 part 2)
    //   All four render through the single-amount accounting grid (Particulars | Secondary | Amount): the
    //   extra columns (godown / dates / voucher no.) ride in Particulars + Secondary, the money/quantity in
    //   the Amount cell. Grounded in the catalog §17 Exception Reports. Keyboard-first (the grid is the same
    //   focusable report grid the other reports use). No print/export/drill — per slice scope.

    // --------------------------------------------------------------- Negative Stock  (Item | Godown | Qty | Value, as-at)

    private void BuildNegativeStock()
    {
        var report = NegativeStock.Build(_company, _asOf);
        Title = "Negative Stock";
        Subtitle = $"{CompanyName}  —  as at {FormatDate(_asOf)}";
        IsTwoColumn = false;

        foreach (var r in report.Rows)
        {
            // Particulars = item; Secondary = godown + negative qty; Amount = (negative) value.
            Rows.Add(new ReportRow
            {
                Particulars = r.ItemName,
                Secondary = $"{r.GodownName}  ·  Qty {IndianFormat.Quantity(r.Quantity)}",
                Amount = IndianFormat.Amount(r.Value),
            });
        }

        if (report.Rows.Count == 0)
            Rows.Add(new ReportRow { Particulars = "No negative stock as at this date.", IsHeader = true });
    }

    // --------------------------------------------------------------- Negative Cash / Bank  (Ledger | As-At | Balance)

    private void BuildNegativeCashBank()
    {
        var report = NegativeCashBank.Build(_company, _asOf);
        Title = "Negative Cash / Bank";
        Subtitle = $"{CompanyName}  —  as at {FormatDate(_asOf)}";
        IsTwoColumn = false;

        foreach (var r in report.Rows)
        {
            // The balance is on the credit side (negative cash / bank OD); show the magnitude with a "Cr" side.
            var side = r.Balance.Side == DrCr.Debit ? "Dr" : "Cr";
            Rows.Add(new ReportRow
            {
                Particulars = r.LedgerName,
                Secondary = $"as at {FormatDate(r.AsOf)}",
                Amount = $"{IndianFormat.Amount(r.Balance.Amount)} {side}",
            });
        }

        if (report.Rows.Count == 0)
            Rows.Add(new ReportRow { Particulars = "No negative cash / bank balances as at this date.", IsHeader = true });
    }

    // --------------------------------------------------------------- Overdue Receivables / Payables (census 11.13)

    /// <summary>
    /// Census 11.13 — <b>Overdue Receivables</b> / <b>Overdue Payables</b>: the open bills on one side whose due
    /// date has passed as of the report date (F2 as-of; with an Alt+F2 period the period's end), grouped under
    /// their party.
    ///
    /// <para>Vendor (TallyPrime, help.tallysolutions.com/manage-receivables-outstanding-tally/, by content
    /// 2026-10-26): <i>"Alternatively, you can use Alt+G (Go To) &gt; Overdue Receivables."</i> and <i>"Review the
    /// outstanding bills, party names, pending amounts, due dates, overdue days, and other details."</i> Those
    /// five facts are the five on each bill row: the reference, the party (its heading row), the pending amount,
    /// the due date and the overdue days. The bill date rides beside the due date as one of the "other details".</para>
    ///
    /// <para><b>Drill.</b> The same page: <i>"Select any outstanding line and press Enter to show/hide the
    /// transaction details."</i> Since wave 16 (track lc) a bill row's Enter shows / hides its transaction details
    /// in place (<see cref="ToggleBillTransactions"/>, IV-479; IV-246 is superseded) and Enter on a detail opens
    /// that voucher in alteration; a party row's Enter opens that party's ledger vouchers.</para>
    ///
    /// <para>🔴 <b>A bill due exactly ON the as-of date is NOT listed</b> (<see cref="OutstandingBill.IsOverdue"/>,
    /// IV-245). It has fallen due, it is not yet late.</para>
    /// </summary>
    private void BuildOverdueBills(OutstandingKind side)
    {
        var asOf = _asOf;
        var method = _ageingMethod;
        // IV-305: the operator's F6 windows ride into the same engine call as the basis.
        var report = OverdueBills.Build(_company, asOf, side, scenario: null, ageingMethod: method,
            ageingPeriods: _ageingPeriods);
        var receivable = side == OutstandingKind.Receivable;
        Title = receivable ? "Overdue Receivables" : "Overdue Payables";
        Subtitle = $"{CompanyName}  —  as at {FormatDate(asOf)}  —  {AgeingMethodLabel(method)}{BillRangeSuffix}";
        IsTwoColumn = false;
        LoadBillLookups(BillWiseLedgers(side));

        // Wave 17 (mb): the Alt+F12 range and the F12 sorting act on the bills; a party keeps the report's own order
        // unless the sorting is by name or amount, where the parties are ordered too (the amount is the party's total).
        var parties = report.Parties
            .Select(p => (p.LedgerId, p.LedgerName, Bills: Listed(p.Bills)))
            .Where(p => p.Bills.Count > 0)
            .Select(p => (p.LedgerId, p.LedgerName, p.Bills, Total: new Money(p.Bills.Sum(b => b.Pending.Amount))))
            .ToList();
        parties = _billConfig.Sorting switch
        {
            BillSorting.AlphabeticalIncreasing => parties.OrderBy(p => PartyName(p.LedgerId, p.LedgerName), StringComparer.OrdinalIgnoreCase).ToList(),
            BillSorting.AlphabeticalDecreasing => parties.OrderByDescending(p => PartyName(p.LedgerId, p.LedgerName), StringComparer.OrdinalIgnoreCase).ToList(),
            BillSorting.AmountIncreasing => parties.OrderBy(p => p.Total.Amount).ToList(),
            BillSorting.AmountDecreasing => parties.OrderByDescending(p => p.Total.Amount).ToList(),
            _ => parties,
        };
        var listed = parties.SelectMany(p => p.Bills).ToList();

        foreach (var party in parties)
        {
            var count = party.Bills.Count;
            Rows.Add(new ReportRow
            {
                Particulars = PartyName(party.LedgerId, party.LedgerName),
                Secondary = count == 1 ? "1 overdue bill" : $"{count.ToString(CultureInfo.InvariantCulture)} overdue bills",
                Amount = IndianFormat.Amount(party.Total),
                DrillLedgerId = party.LedgerId,
            });

            foreach (var b in party.Bills)
            {
                var days = b.OverdueDays(asOf);
                Rows.Add(new ReportRow
                {
                    // The overdue days sit in Particulars, not Secondary: the grid trims the label as one run
                    // with leftmost priority, so the fact this report exists for must not be the part trimmed.
                    Particulars = _billConfig.ShowOverdueDays
                        ? $"{Or(b.Reference)}  ·  {days.ToString(CultureInfo.InvariantCulture)} "
                          + (days == 1 ? "day overdue" : "days overdue")
                        : Or(b.Reference),
                    // Census 11.13 F6: the bill's ageing window under the chosen basis rides last, so the basis
                    // switch is visible on every bill row and not only in the summary band below the total.
                    Secondary = BillFacts(b, openingLast: false, $"Bill date {FormatDate(b.Date)}",
                        Outstandings.BucketLabel(b, asOf, method, report.Windows)),
                    Amount = IndianFormat.Amount(b.Pending),
                    Indent = 18,
                    DrillVoucherId = b.OpeningVoucherId,
                    // Wave 16 (lc): the bill's key — Enter shows / hides its transaction details in place.
                    BillLedgerId = b.LedgerId,
                    BillReference = b.Reference,
                });
            }
        }

        if (parties.Count == 0)
        {
            Rows.Add(new ReportRow
            {
                Particulars = !_billRange.IsEmpty
                    ? NoBillsText
                    : receivable
                    ? "No overdue receivable bills as at this date."
                    : "No overdue payable bills as at this date.",
                IsHeader = true,
            });
            AddPostDatedNotes(listed);
            return;
        }

        Rows.Add(new ReportRow
        {
            Particulars = RangedLabel(receivable ? "Total Overdue Receivables" : "Total Overdue Payables"),
            Amount = IndianFormat.AmountAlways(parties.Sum(p => p.Total.Amount)),
            IsTotal = true,
        });
        AddPostDatedNotes(listed);

        // Census 11.13 / 11.9 (T2-24) — the ageing summary of the overdue bills under the F6 basis. The heading
        // names the basis in the vendor's words, so a printed or exported page says which one it is on. The
        // buckets are the engine's (OverdueBills.Ageing), over the same bills as the rows above.
        Rows.Add(new ReportRow { Particulars = AgeingMethodLabel(method), IsHeader = true });
        var ageing = _billRange.IsEmpty ? report.Ageing : Outstandings.AgeingOf(listed, asOf, method, report.Windows);
        foreach (var bucket in ageing)
            Rows.Add(new ReportRow
            {
                Particulars = bucket.Label,
                Amount = IndianFormat.AmountAlways(bucket.Pending),
                Indent = 18,
            });
    }

    // --------------------------------------------------------------- Memorandum Register  (Date | Vch No | Party | Amount)

    /// <summary>
    /// Census 4.17 clause (2), wave 15 track kc — <b>the Memorandum Register is MONTH-WISE, and a month drills to
    /// its list of memoranda.</b> Vendor, read by content (<c>help.tallysolutions.com/memorandum-voucher/</c>, last
    /// updated October 22, 2026): <i>"The Memorandum Register in TallyPrime provides a month-wise view of all
    /// recorded memorandum vouchers."</i> and <i>"Drill down from a particular month to view the list of
    /// Memorandum Vouchers."</i> Before this the register was one flat list (no month layer at all).
    ///
    /// <para>The top level is one row per calendar month of the window (<see cref="MonthAxis"/>, the same buckets
    /// every other register uses), each carrying its <see cref="ReportRow.DrillPeriod"/>; Enter on it raises
    /// <see cref="DrillToRegisterMonthRequested"/> and the shell opens the voucher-wise level
    /// (<see cref="_registerVoucherLevel"/>) as its own cascade column. The voucher-wise level is the list this
    /// builder used to draw, and each of its rows still carries the memo's id — the handle Enter (alteration),
    /// bare C (the convert chooser, ours, IV-428) and Alt+X / Alt+D resolve.</para>
    /// </summary>
    private void BuildMemorandumRegister()
    {
        var period = StatementPeriod;
        IsTwoColumn = false;
        switch (MemorandumView)
        {
            case MemorandumRegisterView.Columnar: BuildMemorandumColumnar(period); return;
            case MemorandumRegisterView.Extract: BuildMemorandumExtract(period); return;
            case MemorandumRegisterView.Cancelled:
                BuildMemorandumExceptionList(period, MemorandumScope.Cancelled, "Cancelled Vouchers",
                    "No cancelled memorandum vouchers in this period.");
                return;
            case MemorandumRegisterView.PostDated:
                BuildMemorandumExceptionList(period, MemorandumScope.PostDated, "Post-Dated Vouchers",
                    "No post-dated memorandum vouchers in this period.");
                return;
        }

        var report = MemorandumRegister.Build(_company, period.From, period.To);

        if (!_registerVoucherLevel)
        {
            Title = "Memorandum Register";
            Subtitle = $"{CompanyName}  —  for the period {FormatDate(period.From)} to {FormatDate(period.To)}";

            // Wave 15 (kc, finish) — a window with NO memorandum at all says so in one structural (IsHeader) row
            // rather than twelve "0 memoranda" month rows: twelve data rows on an empty book made the register's
            // empty state indistinguishable from content (ReportEmptyStateShapeTests, ReportContentGuard). Empty
            // months are still listed beside months that DO hold a memorandum (IV-448).
            if (report.Rows.Count == 0)
            {
                Rows.Add(new ReportRow { Particulars = "No memorandum vouchers in this period.", IsHeader = true });
                return;
            }

            var months = MonthAxis.Months(period.From, period.To);
            foreach (var m in months)
            {
                var count = 0;
                var value = Money.Zero;
                foreach (var r in report.Rows)
                {
                    if (r.Date < m.From || r.Date > m.To) continue;
                    count++;
                    value += r.Amount;
                }

                Rows.Add(new ReportRow
                {
                    Particulars = m.Label,
                    Secondary = count == 1 ? "1 memorandum" : $"{count} memoranda",
                    Amount = IndianFormat.Amount(value),
                    // The month IS the drill key, as on every other register: an empty month drills too and
                    // shows "No memorandum vouchers in this period.", which is more honest than an inert row.
                    DrillPeriod = new PeriodRange(m.From, m.To),
                });
            }

            if (months.Count == 0)
                Rows.Add(new ReportRow { Particulars = "No months in this period.", IsHeader = true });
            else
                Rows.Add(ReportRow.Total("Total", report.Total));
            return;
        }

        var listMonths = MonthAxis.Months(period.From, period.To);
        var listLabel = listMonths.Count == 1
            ? listMonths[0].Label
            : $"{FormatDate(period.From)} to {FormatDate(period.To)}";
        Title = $"Memorandum Register — {listLabel}";
        Subtitle = $"{CompanyName}  —  memorandum vouchers for {FormatDate(period.From)} to {FormatDate(period.To)}";

        foreach (var r in report.Rows)
            Rows.Add(new ReportRow
            {
                Particulars = $"{FormatDate(r.Date)}  Memo No. {r.FormattedNumber}",
                Secondary = r.PartyOrParticulars ?? string.Empty,
                Amount = IndianFormat.Amount(r.Amount),
                // 🔴 CENSUS 4.17 — THE ROW NOW CARRIES ITS VOUCHER ID, AND THAT ONE FIELD IS WHAT MAKES THE MEMO
                // ADDRESSABLE AT ALL. `MemorandumRegisterRow` has always carried `VoucherId` (it is the record's
                // first component); this projection dropped it, so every memo on this report resolved to
                // `Guid.Empty` and the shell's `Reports.SelectedRow.DrillVoucherId` — the SAME resolution Alt+X,
                // Alt+D, Alt+2 and Ctrl+Enter all use — could never name one. That is the identical
                // "the list row type carries no Guid, so no row can address a unit" blocker the census records
                // against the master lists, repeated on a report. With it set, the memo gains the ordinary drill
                // and alteration verbs for free, and `RequestConvertHighlightedMemorandum` has something to convert.
                DrillVoucherId = r.VoucherId,
            });

        if (report.Rows.Count == 0)
            Rows.Add(new ReportRow { Particulars = "No memorandum vouchers in this period.", IsHeader = true });
        else
            Rows.Add(ReportRow.Total("Total", report.Total));
    }

    // ---- Census 4.17, wave 16 track lb (T2-198) — THE VENDOR'S THREE VIEWS ON THE MEMORANDUM REGISTER. ----
    //
    // help.tallysolutions.com/memorandum-voucher/ (last updated 2026-10-22), opened by content: "To view the Voucher
    // Register in column-based format, press F8 (Columnar) and enable the options you want to view.", "Alternatively,
    // press Ctrl+H (Change View) and select Columnar.", "To view the extract of all Memorandum vouchers, press Ctrl+H
    // and select Extract." and "To view the list of cancelled vouchers and post-dated vouchers, press Ctrl+J
    // (Exception Reports)." Each view is a re-projection of THIS report (same kind, same period, same cascade column),
    // so it works on the month level and on a month's list level alike; on either it covers that level's own period.
    // The views list vouchers, not months, so a month row exists only in the Register view.

    /// <summary>The view this register is showing (wave 16 lb). <see cref="MemorandumRegisterView.Register"/> on open.</summary>
    public MemorandumRegisterView MemorandumView { get; private set; } = MemorandumRegisterView.Register;

    /// <summary>True while this is the Memorandum Register in its Columnar view — the one view that renders through
    /// the generic <c>Col1..Col9</c> grid (<see cref="IsAccountingReport"/> is false for it).</summary>
    public bool IsMemorandumColumnar =>
        Kind == ReportKind.MemorandumRegister && MemorandumView == MemorandumRegisterView.Columnar;

    /// <summary>
    /// Switches this register to <paramref name="view"/> and re-projects it in place. A no-op on any other report.
    /// The highlight is cleared, because the rows it pointed at are gone.
    /// </summary>
    public void SetMemorandumView(MemorandumRegisterView view)
    {
        if (Kind != ReportKind.MemorandumRegister) return;
        MemorandumView = view;
        SelectedRow = null;
        Rows.Clear();
        BuildMemorandumRegister();
        OnPropertyChanged(nameof(MemorandumView));
        OnPropertyChanged(nameof(IsMemorandumColumnar));
        OnPropertyChanged(nameof(IsAccountingReport));
        OnPropertyChanged(nameof(ShowSingleAccountingGrid));
        OnPropertyChanged(nameof(ShowSingleInventoryGrid));
        OnPropertyChanged(nameof(IsTwoColumn));
    }

    /// <summary>Extract: one row per ledger with the gross debit and credit the period's memoranda post to it; the
    /// totals equal the register's own total on both sides.</summary>
    private void BuildMemorandumExtract(PeriodRange period)
    {
        var extract = MemorandumRegister.BuildExtract(_company, period.From, period.To);
        Title = "Memorandum Register (Extract)";
        Subtitle = $"{CompanyName}  —  for the period {FormatDate(period.From)} to {FormatDate(period.To)}";
        IsTwoColumn = true;

        if (extract.Count == 0)
        {
            Rows.Add(new ReportRow { Particulars = "No memorandum vouchers in this period.", IsHeader = true });
            return;
        }

        var dr = Money.Zero;
        var cr = Money.Zero;
        foreach (var r in extract)
        {
            Rows.Add(ReportRow.DrCrLine(r.LedgerName, r.Debit, r.Credit));
            dr += r.Debit;
            cr += r.Credit;
        }
        Rows.Add(ReportRow.DrCrTotal("Grand Total", dr, cr));
    }

    /// <summary>Ctrl+J: the cancelled, or the post-dated, memoranda of the period, listed as the list level lists
    /// them. A cancelled row drills to the read-only voucher detail (it cannot be altered or converted); a
    /// post-dated row opens in alteration like any live memo, but bare C on it is refused by name (IV-474: the
    /// conversion would drop the mark).</summary>
    private void BuildMemorandumExceptionList(PeriodRange period, MemorandumScope scope, string heading, string empty)
    {
        var report = MemorandumRegister.Build(_company, period.From, period.To, scope);
        Title = $"Memorandum Register — {heading}";
        Subtitle = $"{CompanyName}  —  memorandum vouchers for {FormatDate(period.From)} to {FormatDate(period.To)}";

        foreach (var r in report.Rows)
            Rows.Add(new ReportRow
            {
                Particulars = $"{FormatDate(r.Date)}  Memo No. {r.FormattedNumber}",
                Secondary = scope == MemorandumScope.Cancelled
                    ? "(Cancelled) " + (r.PartyOrParticulars ?? string.Empty)
                    : r.PartyOrParticulars ?? string.Empty,
                Amount = IndianFormat.Amount(r.Amount),
                IsCancelled = scope == MemorandumScope.Cancelled,
                DrillVoucherId = r.VoucherId,
            });

        if (report.Rows.Count == 0)
            Rows.Add(new ReportRow { Particulars = empty, IsHeader = true });
        else
            Rows.Add(ReportRow.Total("Total", report.Total));
    }

    /// <summary>
    /// Census 4.17 clause (2), wave 15 track kc — Up / Down on the Memorandum Register move the row highlight
    /// Enter drills and bare C converts. <b>Measured before this:</b> on a report page the window's key tunnel sends
    /// the arrows to <c>MainWindowViewModel.StepActive</c>, which has no report arm, so the highlight could not be
    /// moved by keyboard at all (probe on main: Trial Balance, three Down presses, <c>SelectedRow</c> stayed null) —
    /// the vendor route "drill down from a particular month" was mouse-only. Steps over the rows that carry no drill
    /// key (the total, the empty-state note); from no highlight, Down takes the first drillable row and Up the last.
    /// Clamps at either end rather than wrapping. Scoped to this register (IV-451): the same gap on every other
    /// report is NOT fixed here.
    /// </summary>
    public void MoveMemorandumRegisterHighlight(int direction)
    {
        if (Kind != ReportKind.MemorandumRegister || direction == 0) return;
        var drillable = Rows.Where(r => r.CanDrill).ToList();
        if (drillable.Count == 0) return;

        var at = SelectedRow is { } current ? drillable.IndexOf(current) : -1;
        var next = at < 0
            ? (direction > 0 ? 0 : drillable.Count - 1)
            : Math.Clamp(at + Math.Sign(direction), 0, drillable.Count - 1);
        SelectedRow = drillable[next];
    }

    // --------------------------------------------------------------- wave 16 (lc): report arrows + bill details

    /// <summary>
    /// Wave 16 (track lc, T2-195) — the keyboard highlight on a <b>matrix</b> report (Bills Receivable / Payable, the
    /// cost-centre and payroll matrices, the credit-note finder …), whose rows live in <see cref="PayrollRows"/> and
    /// render through an ItemsControl with no selection of its own. Setting it flips the rows'
    /// <see cref="PayrollMatrixRowVm.IsSelected"/>, which the row template paints.
    /// </summary>
    [ObservableProperty] private PayrollMatrixRowVm? _selectedMatrixRow;

    partial void OnSelectedMatrixRowChanged(PayrollMatrixRowVm? oldValue, PayrollMatrixRowVm? newValue) =>
        Repaint(oldValue, newValue);

    /// <summary>
    /// T2-195 (wave 17, md) — the keyboard highlight on the two reports whose lines are in collections of their own:
    /// a comparative report's <see cref="ComparativeRows"/>, and the Payslip's earnings, deductions and employer
    /// contributions (read in that order). Neither line drills; the highlight marks the line being read.
    /// </summary>
    [ObservableProperty] private HighlightableRow? _selectedLine;

    partial void OnSelectedLineChanged(HighlightableRow? oldValue, HighlightableRow? newValue) =>
        Repaint(oldValue, newValue);

    /// <summary>The line the highlight is on, whichever collection it lives in; the window scrolls it into view.</summary>
    public HighlightableRow? HighlightedLine =>
        (HighlightableRow?)SelectedLine ?? (HighlightableRow?)SelectedMatrixRow ?? SelectedRow;

    /// <summary>
    /// Wave 16 (track lc, T2-195) — Up / Down on ANY report page. <b>Measured before this</b> (T2-195, and the probe
    /// <see cref="MoveMemorandumRegisterHighlight"/>'s own note records): on a report page the window's key tunnel
    /// sends the arrows to <c>MainWindowViewModel.StepActive</c>, which had a report arm for the Memorandum Register
    /// alone, so on Day Book, Trial Balance, Bills Receivable and every other report the highlight Enter drills could
    /// not be moved by keyboard at all.
    ///
    /// <para>A comparative report and the Payslip move <see cref="SelectedLine"/>. A matrix report moves
    /// <see cref="SelectedMatrixRow"/> over its <see cref="PayrollRows"/> and then its second section's
    /// <see cref="PayrollRows2"/>; every other report moves <see cref="SelectedRow"/> over <see cref="Rows"/>. Totals, headings and blank spacer rows are
    /// stepped over (<see cref="IsKeyboardRow"/>). From no highlight, Down takes the first row and Up the last; the
    /// highlight clamps at either end rather than wrapping — the Memorandum Register's existing rule, kept so the two
    /// arms cannot disagree. Vendor (help.tallysolutions.com/working-with-reports/, re-opened by content 2026-12-09,
    /// last updated October 30, 2026): <i>"you can drill down from any report line to view detailed information for
    /// deeper analysis."</i> — which needs the line to be reachable first.</para>
    /// </summary>
    public void MoveReportHighlight(int direction)
    {
        if (direction == 0) return;
        if (Kind == ReportKind.MemorandumRegister)
        {
            MoveMemorandumRegisterHighlight(direction);
            return;
        }

        if (IsComparative)
            SelectedLine = Next(ComparativeRows, SelectedLine);
        else if (IsPayslipReport)
            SelectedLine = Next(PayslipEarnings.Concat(PayslipDeductions).Concat(PayslipEmployerContributions), SelectedLine);
        else if (IsPayrollMatrix && PayrollRows.Count > 0)
            SelectedMatrixRow = Next(PayrollRows.Concat(PayrollRows2).Where(r => !r.IsTotal), SelectedMatrixRow);
        else
            SelectedRow = Next(Rows.Where(IsKeyboardRow), SelectedRow);

        T? Next<T>(IEnumerable<T> stops, T? current) where T : HighlightableRow
        {
            var list = stops.ToList();
            return list.Count == 0 ? null : list[Step(current is null ? -1 : list.IndexOf(current), direction, list.Count)];
        }
    }

    private static int Step(int at, int direction, int count) => at < 0
        ? (direction > 0 ? 0 : count - 1)
        : Math.Clamp(at + Math.Sign(direction), 0, count - 1);

    /// <summary>A row the report arrows stop on: anything that drills, and every content line that is not a total,
    /// a heading or a blank spacer. An inventory or tax report's line has its text in the Col cells alone, and a line
    /// styled as a heading that carries figures there (the Price List's first slab of an item) is a content line.</summary>
    public static bool IsKeyboardRow(ReportRow row)
    {
        if (row.CanDrill) return true;
        if (row.IsTotal) return false;
        string[] cells = { row.Col1, row.Col2, row.Col3, row.Col4, row.Col5, row.Col6, row.Col7, row.Col8, row.Col9 };
        return row.IsHeader
            ? cells.Skip(3).Any(c => c.Any(char.IsDigit))
            : !string.IsNullOrWhiteSpace(row.Particulars) || cells.Any(c => !string.IsNullOrWhiteSpace(c));
    }

    /// <summary>
    /// Census 11.9 / 11.13 (wave 16, track lc) — Enter on an outstanding BILL row of Overdue Receivables / Payables or
    /// Ledger Outstandings: shows its transaction details IN PLACE under it, or hides them when they are showing.
    /// Vendor (help.tallysolutions.com/manage-receivables-outstanding-tally/, by content, last updated 2026-11-23):
    /// <i>"Select any outstanding line and press Enter to show/hide the transaction details."</i> The details are
    /// <see cref="Outstandings.TransactionsOf"/> — the bill projection's own voucher rule — so they foot to the bill's
    /// pending amount. The highlight stays on the bill row. The detail rows' layout (date, voucher type and number,
    /// the allocation's ref type, its amount on its side) is ours (IV-479).
    /// </summary>
    public void ToggleBillTransactions(ReportRow bill)
    {
        ArgumentNullException.ThrowIfNull(bill);
        if (!bill.IsBillLine) return;
        var at = Rows.IndexOf(bill);
        if (at < 0) return;

        // Hide: the rows directly under the bill that are its transaction details.
        if (at + 1 < Rows.Count && Rows[at + 1].IsBillTransaction)
        {
            while (at + 1 < Rows.Count && Rows[at + 1].IsBillTransaction) Rows.RemoveAt(at + 1);
            SelectedRow = bill;
            return;
        }

        var insert = at + 1;
        foreach (var t in DetailLinesOf(bill.BillLedgerId, bill.BillReference))
        {
            var amount = IndianFormat.Amount(t.Amount);
            Rows.Insert(insert++, new ReportRow
            {
                Particulars = t.Date is { } date ? $"{FormatDate(date)}  {t.Label}" : t.Label,
                Secondary = t.Note,
                Debit = bill.IsTwoColumn && t.Side == DrCr.Debit ? amount : string.Empty,
                Credit = bill.IsTwoColumn && t.Side == DrCr.Credit ? amount : string.Empty,
                Amount = bill.IsTwoColumn ? string.Empty : IndianFormat.Signed(t.Amount, t.Side),
                IsTwoColumn = bill.IsTwoColumn,
                // A quantity or narration line (no date) sits one step in from the transaction it belongs to.
                Indent = bill.Indent + (t.Date is null ? 36 : 18),
                IsBillTransaction = true,
                DrillVoucherId = t.VoucherId,
            });
        }
        SelectedRow = bill;
    }

    /// <summary>"Sales No. 3" — the voucher behind a transaction-detail row.</summary>
    private string VoucherIdentity(BillTransaction t)
    {
        var typeName = _company.FindVoucherType(t.VoucherTypeId)?.Name ?? "Voucher";
        var number = _company.FindVoucher(t.VoucherId) is { } v ? _company.FormatVoucherNumber(v) : string.Empty;
        return string.IsNullOrWhiteSpace(number) ? typeName : $"{typeName} No. {number}";
    }

    private static string BillRefTypeLabel(BillRefType type) => type switch
    {
        BillRefType.NewRef => "New Ref",
        BillRefType.AgstRef => "Agst Ref",
        BillRefType.Advance => "Advance",
        BillRefType.OnAccount => "On Account",
        _ => type.ToString(),
    };

    /// <summary>Stamps a Bills Receivable / Payable matrix row with its bill's key (wave 16, lc).</summary>
    private static PayrollMatrixRowVm KeyedAsBill(OutstandingBill bill, PayrollMatrixRowVm row) => new()
    {
        Cells = row.Cells,
        IsTotal = row.IsTotal,
        BillLedgerId = bill.LedgerId,
        BillReference = bill.Reference,
    };

    /// <summary>
    /// Census 11.9 / 11.13 (wave 16, track lc) — the same show / hide on a <b>Bills Receivable / Payable</b> bill row
    /// (a matrix row). The transaction rows go in under the bill: the voucher identity in the Party column, the ref
    /// type in Ref. No., the voucher date in Date, and the allocation's amount with its side in Original (ours,
    /// IV-479) — or in Pending while F12 hides the Original column.
    /// </summary>
    public void ToggleMatrixBillTransactions(PayrollMatrixRowVm bill)
    {
        ArgumentNullException.ThrowIfNull(bill);
        if (bill.BillLedgerId == Guid.Empty) return;
        var at = PayrollRows.IndexOf(bill);
        if (at < 0) return;

        if (at + 1 < PayrollRows.Count && PayrollRows[at + 1].IsBillTransaction)
        {
            while (at + 1 < PayrollRows.Count && PayrollRows[at + 1].IsBillTransaction) PayrollRows.RemoveAt(at + 1);
            SelectedMatrixRow = bill;
            return;
        }

        var insert = at + 1;
        var amountColumn = _billConfig.ShowOpeningAmount ? BillColumn.Original : BillColumn.Pending;
        foreach (var t in DetailLinesOf(bill.BillLedgerId, bill.BillReference))
        {
            // A transaction is one row; a narration is as many as its text needs in the fixed-width Party column.
            var labels = t.Date is null ? WrapForPartyColumn(t.Label, 30).ToList() : new List<string> { t.Label };
            for (var i = 0; i < labels.Count; i++)
            {
                var first = i == 0;
                var label = (t.Date is null ? "          " : "      ") + labels[i];
                PayrollRows.Insert(insert++, new PayrollMatrixRowVm
                {
                    Cells = BillMatrixRow(false, column =>
                        column == BillColumn.Party ? label
                        : !first ? string.Empty
                        : column == BillColumn.Reference ? t.Note
                        : column == BillColumn.Date && t.Date is { } date ? FormatDate(date)
                        : column == amountColumn ? IndianFormat.Signed(t.Amount, t.Side)
                        : string.Empty).Cells,
                    IsBillTransaction = true,
                    DrillVoucherId = t.VoucherId,
                });
            }
        }
        SelectedMatrixRow = bill;
    }

    /// <summary>
    /// Wave 16 (track lc) — Enter on the highlighted MATRIX row. A Bills Receivable / Payable bill row shows / hides
    /// its transactions; a transaction row opens its voucher in alteration (vendor: <i>"Press Enter on the
    /// transaction details to view the voucher in alteration mode."</i>); a row that names a voucher (the credit-note
    /// finder, T2-197) opens that voucher. Returns true when the key was consumed.
    /// </summary>
    public bool ActivateSelectedMatrixRow()
    {
        if (!IsPayrollMatrix || SelectedMatrixRow is not { } row || !PayrollRows.Contains(row)) return false;
        if (row.BillLedgerId != Guid.Empty)
        {
            ToggleMatrixBillTransactions(row);
            return true;
        }
        if (row.DrillVoucherId == Guid.Empty) return false;
        if (row.IsBillTransaction) AlterVoucherRequested?.Invoke(row.DrillVoucherId);
        else DrillToVoucherRequested?.Invoke(row.DrillVoucherId);
        return true;
    }

    // --------------------------------------------------------------- Reversing Journal Register
    //   Date | Applicable Upto | Vch No | Particulars | Amount

    private void BuildReversingJournalRegister()
    {
        var period = StatementPeriod;
        var report = ReversingJournalRegister.Build(_company, period.From, period.To);
        Title = "Reversing Journal Register";
        Subtitle = $"{CompanyName}  —  for the period {FormatDate(period.From)} to {FormatDate(period.To)}";
        IsTwoColumn = false;

        foreach (var r in report.Rows)
        {
            var applicable = r.ApplicableUpto is { } d ? $"Applicable upto {FormatDate(d)}" : "Applicable upto —";
            var particulars = string.IsNullOrEmpty(r.Particulars) ? applicable : $"{r.Particulars}  ·  {applicable}";
            Rows.Add(new ReportRow
            {
                Particulars = $"{FormatDate(r.Date)}  Rev. Jrnl No. {r.FormattedNumber}",
                Secondary = particulars,
                Amount = IndianFormat.Amount(r.Amount),
                // 🔴 CENSUS 11.13 (cluster C2) — the projection dropped the id the engine row has always carried.
                // `ReversingJournalRegisterRow.VoucherId` is the record's FIRST component, exactly as on
                // `MemorandumRegisterRow`, yet this loop never copied it — so every reversing journal on this
                // report resolved to `Guid.Empty` and NOTHING that goes through `SelectedRow.DrillVoucherId`
                // (Enter, Ctrl+Enter, Alt+2, Alt+X, Alt+D) could name the voucher the operator was looking at.
                // The memorandum projection had this same hole and census 4.17 closed it there only; this is the
                // other half of the one defect, and the Drill arm above is useless without it.
                DrillVoucherId = r.VoucherId,
            });
        }

        if (report.Rows.Count == 0)
            Rows.Add(new ReportRow { Particulars = "No reversing journals in this period.", IsHeader = true });
        else
            Rows.Add(ReportRow.Total("Total", report.Total));
    }

    // --------------------------------------------------------------- POS Register (RQ-44; DP-6)
    //   Date | Vch No | Party | Gift · Card · Cheque · Cash | Bill Total

    private void BuildPosRegister()
    {
        var period = StatementPeriod;
        var report = PosRegister.Build(_company, period.From, period.To);
        Title = "POS Register";
        Subtitle = $"{CompanyName}  —  for the period {FormatDate(period.From)} to {FormatDate(period.To)}";
        IsTwoColumn = false;

        static string Tenders(PosRegisterRow r)
        {
            var parts = new List<string>();
            if (r.Gift.Amount != 0m) parts.Add($"Gift {IndianFormat.Amount(r.Gift)}");
            if (r.Card.Amount != 0m) parts.Add($"Card {IndianFormat.Amount(r.Card)}");
            if (r.Cheque.Amount != 0m) parts.Add($"Cheque {IndianFormat.Amount(r.Cheque)}");
            if (r.Cash.Amount != 0m) parts.Add($"Cash {IndianFormat.Amount(r.Cash)}");
            return parts.Count == 0 ? "—" : string.Join("  ·  ", parts);
        }

        foreach (var r in report.Rows)
            Rows.Add(new ReportRow
            {
                Particulars = $"{FormatDate(r.Date)}  Bill No. {r.FormattedNumber}  ·  {r.Party}",
                Secondary = Tenders(r),
                Amount = IndianFormat.Amount(r.BillTotal),
            });

        if (report.Rows.Count == 0)
            Rows.Add(new ReportRow { Particulars = "No POS bills in this period.", IsHeader = true });
        else
        {
            Rows.Add(new ReportRow
            {
                Particulars = "Tenders",
                Secondary = $"Gift {IndianFormat.Amount(report.TotalGift)}  ·  Card {IndianFormat.Amount(report.TotalCard)}" +
                            $"  ·  Cheque {IndianFormat.Amount(report.TotalCheque)}  ·  Cash {IndianFormat.Amount(report.TotalCash)}",
                IsHeader = true,
            });
            Rows.Add(ReportRow.Total("Total", report.TotalBill));
        }
    }

    // =============================================================== Wave 7 D1 — Banking documents (8.4 / 8.7)

    /// <summary>Show the bank picker — the vendor's "List of Banks" scope
    /// (<c>help.tallysolutions.com/print-cheques/</c>, "Cheque Printing Report"; the same scope is
    /// "View Cheques with Status for Specific Banks" on the Cheque Register and <b>F4</b> on the Deposit Slip).
    /// False on every other report.</summary>
    public bool ShowChequeBankPicker =>
        Kind is ReportKind.ChequePrinting
             or ReportKind.ChequeRegister
             or ReportKind.ChequeRegisterDetail
             or ReportKind.DepositSlip
             // census 8.10 - F4 scopes the e-Payments report to one remitting bank, or leaves it on All Banks.
             or ReportKind.EPayments;

    /// <summary>"All Banks", then every ledger with cheque printing enabled. Built once in the ctor.</summary>
    public ObservableCollection<ChequeBankOption> ChequeBanks { get; } = new();

    /// <summary>The bank the Cheque Printing report is scoped to; changing it re-projects the report.</summary>
    [ObservableProperty] private ChequeBankOption? _selectedChequeBank;

    partial void OnSelectedChequeBankChanged(ChequeBankOption? value)
    {
        if (ShowChequeBankPicker) Show(Kind);
    }

    /// <summary>
    /// True on the one report scoped to a single cost centre — census 11.10's <b>Cost Centre Monthly Summary</b>.
    /// The vendor's own route is <i>"Press Alt+G (Go To) &gt; type Cost Centre Monthly Summary"</i>, i.e. the
    /// report opens without a centre already chosen, so it needs a scope control of its own
    /// (help.tallysolutions.com/tally-prime/financial-controlling/cost-centre-or-profit-centre-tally/, by content
    /// 2026-10-13). The other three 11.10 reports are company-wide and show no picker.
    ///
    /// <para>It shares its Grid row with the scenario, bank and payroll pickers and stays mutually exclusive with
    /// all three: this kind is not in <c>SupportsScenario</c> (TB / BS / P&amp;L), not in
    /// <see cref="ShowChequeBankPicker"/>'s five, and not <c>IsPayrollReport</c>.</para>
    /// </summary>
    public bool ShowCostCentrePicker => Kind is ReportKind.CostCentreMonthlySummary;

    /// <summary>Every cost centre of the company, by name. Built once in the ctor.</summary>
    public ObservableCollection<CostCentreOption> CostCentreOptions { get; } = new();

    /// <summary>The cost centre the monthly summary is scoped to; changing it re-projects the report.</summary>
    [ObservableProperty] private CostCentreOption? _selectedCostCentre;

    partial void OnSelectedCostCentreChanged(CostCentreOption? value)
    {
        if (ShowCostCentrePicker) Show(Kind);
    }

    /// <summary>
    /// <b>Cheque Printing</b> (census row 8.4) — <c>help.tallysolutions.com/print-cheques/</c>, section "Cheque
    /// Printing Report": the cheques pending for printing, showing the favouring name with the instrument number
    /// and date. Enter on a row drills to the paying voucher, where Ctrl+P inks the leaf.
    ///
    /// <para>🔴 <b>THE CHEQUE NUMBER RIDES IN <c>Particulars</c>, AND THAT IS THE WHOLE POINT.</b> It used to sit only in <c>ReportRow.Secondary</c>, which NEITHER egress carries — <c>ReportPrintProjector</c> emits Particulars + Amount, <c>ReportTabularProjector</c> emits label + money — so the printed, PDF-exported, CSV/XLSX-exported and emailed Cheque Printing report was a list of cheques <b>with no cheque numbers on it</b>, the one field that identifies the leaf being printed. This is the Day Book's "(Cancelled)" fix applied again: put the load-bearing fact in the cell the projections can see, rather than growing a Secondary column on every accounting report. <c>Secondary</c> keeps the bank and the instrument date, which are context, not identity.</para>
    /// <para>The report lists cheques on banks whose <c>Enable Cheque Printing</c> is on — the two v5 columns that
    /// had seventeen references in the engine and not one in the UI until this slice.</para>
    /// </summary>
    private void BuildChequePrinting()
    {
        var period = StatementPeriod;
        // The picker's "All Banks" entry carries Guid.Empty, which the engine reads as "no bank filter" — the
        // same shape its default argument has, so an unpicked report projects exactly what it always did.
        var bankId = SelectedChequeBank?.LedgerId is { } id && id != Guid.Empty ? id : (Guid?)null;
        var rows = ChequePrinting.Build(_company, period, bankId);
        Title = "Cheque Printing";
        Subtitle = $"{CompanyName}  —  cheques drawn {FormatDate(period.From)} to {FormatDate(period.To)}"
                   + (bankId is null ? string.Empty : $"  —  {SelectedChequeBank!.Display}");
        IsTwoColumn = false;

        foreach (var r in rows)
            Rows.Add(new ReportRow
            {
                Particulars = $"{FormatDate(r.Date)}  Cheque No. {r.InstrumentNumber}  ·  {r.FavouringName}  ·  Vch No. {r.FormattedNumber}",
                Secondary = $"{r.BankName}" +
                            (r.InstrumentDate is { } d ? $"  ·  dated {FormatDate(d)}" : string.Empty),
                Amount = IndianFormat.Amount(r.Amount),
                // The drill is what makes the row PRINTABLE: Enter opens the voucher, and Ctrl+P there yields the
                // cheque. A list with no drill would be a list of cheques nobody can print.
                DrillVoucherId = r.VoucherId,
            });

        if (rows.Count == 0)
            Rows.Add(new ReportRow
            {
                // When a FILTER is what emptied the list, the empty state has to say so, or the operator cannot
                // tell "nothing drawn anywhere" from "nothing drawn on the bank I picked" — the same rule the
                // supplier advice's empty state keeps below.
                Particulars = bankId is not null
                    ? $"No cheques pending for printing on {SelectedChequeBank!.Display}. Choose \"All Banks\" "
                      + "above to see the cheques drawn on the other banks."
                    : "No cheques pending for printing. A cheque appears here once a Payment voucher pays "
                      + "a bank ledger with Enable Cheque Printing on, by Cheque/DD, carrying a cheque number.",
                IsHeader = true,
            });
        else
            Rows.Add(ReportRow.Total("Total", rows.Aggregate(Money.Zero, (acc, r) => acc + r.Amount)));
    }

    // =============================================================== Wave J2 — Cheque Register (census 8.5)

    /// <summary>The cheque book the detail view is scoped to, or <see cref="Guid.Empty"/> for every book.
    /// Set by the summary drill and cleared when the summary is re-shown.</summary>
    private Guid _chequeRegisterBookId = Guid.Empty;

    /// <summary>
    /// The vendor's <b>Cheque Status Filter</b> (<b>F8</b>) — <c>help.tallysolutions.com/cheque-register/</c>,
    /// "View Cheques with Specific Statuses". Empty ⇒ every bucket, which is how the report opens.
    ///
    /// <para>It cycles rather than presenting a multi-select, because the button bar carries one key: <b>all →
    /// Available → Blank → Cancelled → Unreconciled → Reconciled → Out of Period → all</b>. The caption always
    /// says which one is on, so the operator can never be looking at a filtered register that looks complete.</para>
    /// </summary>
    private ChequeRegisterStatus? _chequeStatusFilter;

    /// <summary>True on either half of the Cheque Register — drives the F8 status filter's availability.</summary>
    public bool IsChequeRegister => Kind is ReportKind.ChequeRegister or ReportKind.ChequeRegisterDetail;

    /// <summary>
    /// Which cheque leaf each detail row stands for. Kept as a side map rather than as two more fields on
    /// <c>ReportRow</c>, because <c>ReportRow</c> is shared by ~60 reports and a leaf number means nothing on any
    /// of the others; a row identity that only one report populates belongs beside that report.
    /// </summary>
    private readonly Dictionary<ReportRow, (Guid Book, string Leaf)> _chequeLeafByRow = new();

    /// <summary>
    /// <b>Alt+A — "Alter Status"</b> on the Cheque Register's leaf list
    /// (<c>help.tallysolutions.com/cheque-register/</c>). Cycles the highlighted leaf
    /// <b>Available → Blank → Cancelled → Available</b> and re-projects.
    ///
    /// <para>🔴 <b>THIS IS THE ONLY WRITER OF AN OPERATOR CHEQUE STATUS IN THE PRODUCT.</b> Without it the
    /// <c>cheque_status_overrides</c> table has storage, the register has three buckets that read it, and nothing
    /// an operator can press ever writes one — which is the dead-capability shape this whole track exists to
    /// close, reproduced one slice later.</para>
    ///
    /// <para><b>A SPENT LEAF IS REFUSED, and the refusal is the safety.</b> Marking a cheque you have already
    /// paid out as "Blank" would put a leaf that is gone back into the issuable pile. The projection already
    /// ignores such a status; refusing to record it means the stored data cannot disagree with the report either.</para>
    /// </summary>
    public bool AlterHighlightedChequeStatus(out string message)
    {
        message = string.Empty;
        if (Kind != ReportKind.ChequeRegisterDetail) return false;
        if (SelectedRow is not { } row || !_chequeLeafByRow.TryGetValue(row, out var leaf))
        {
            message = "Move to a cheque leaf first — Alt+A alters the status of the highlighted cheque.";
            return false;
        }
        if (leaf.Book == Guid.Empty)
        {
            message = "This cheque belongs to no cheque book, so it has no status to alter. Record a cheque book "
                    + "covering its number on the bank ledger master first.";
            return false;
        }
        if (row.DrillVoucherId != Guid.Empty)
        {
            message = $"Cheque No. {leaf.Leaf} has already been paid out, so its status follows the books and "
                    + "cannot be set by hand. Cancel or delete the voucher if the cheque was never issued.";
            return false;
        }

        var current = _company.FindChequeStatus(leaf.Book, leaf.Leaf)?.Status ?? ChequeStatus.Available;
        var next = current switch
        {
            ChequeStatus.Available => ChequeStatus.Blank,
            ChequeStatus.Blank => ChequeStatus.Cancelled,
            _ => ChequeStatus.Available,
        };
        _company.SetChequeStatus(leaf.Book, leaf.Leaf, next);
        message = $"Cheque No. {leaf.Leaf} is now {next}.";
        Show(Kind);
        return true;
    }

    // ============================================================ W-N1 · census 15.6 — Set/Alter Form No.
    // The vendor's own action on these two reports: "Alt+S activates Set/Alter Form No to enter or modify the
    // three form-related fields" (help.tallysolutions.com/tally-prime/reports/forms-receivables-tally/).
    //
    // 🔴 THIS IS THE HALF OF ROW 15.6 THAT MAKES IT A FEATURE RATHER THAN A DISPLAY. Without a way in, the two
    // reports could only ever show an empty list: nothing else in this build writes a declaration form. That is
    // the dead-capability shape this project has filed three times, the largest of them ~625 lines of cheque
    // rendering whose only writers were test files.

    /// <summary>True while the Set/Alter Form No. editor is open over the highlighted row.</summary>
    [ObservableProperty] private bool _cstFormEditorOpen;

    /// <summary>Which row the editor is acting on, spelled out so the operator can see it has not drifted.</summary>
    [ObservableProperty] private string _cstFormEditorCaption = string.Empty;

    /// <summary>The picked form type; the "(no form)" entry removes the block.</summary>
    [ObservableProperty] private CstFormTypeOption? _cstEditFormType;

    /// <summary>Vendor field <i>"Form Series Number"</i>.</summary>
    [ObservableProperty] private string _cstEditSeries = string.Empty;

    /// <summary>Vendor field <i>"Form Number"</i>. Blank = the form has not changed hands yet, which is the
    /// vendor's own pending state — NOT an error.</summary>
    [ObservableProperty] private string _cstEditNumber = string.Empty;

    /// <summary>Vendor field <i>"Form Date"</i>, keyed as <c>dd-MM-yyyy</c>; blank = not set.</summary>
    [ObservableProperty] private string _cstEditDateText = string.Empty;

    /// <summary>Operator feedback for the editor.</summary>
    [ObservableProperty] private string? _cstFormEditorMessage;

    /// <summary>The picker's entries: "(no form)" first, then the vendor's seven, each with the vendor's own
    /// one-line description so the operator picks the right form rather than the first letter they know.</summary>
    public IReadOnlyList<CstFormTypeOption> CstFormTypeOptions { get; } =
        new[] { new CstFormTypeOption { Value = null, Display = "◦ (no form)" } }
            .Concat(CstDeclarationForms.All.Select(f => new CstFormTypeOption
            {
                Value = f,
                Display = $"{CstDeclarationForms.Caption(f)} — {CstDeclarationForms.Description(f)}",
            }))
            .ToList();

    /// <summary>
    /// Alt+S — opens the editor over the highlighted transaction, seeded from whatever it already carries.
    /// Returns false with a message when there is no transaction under the cursor.
    /// </summary>
    public bool BeginSetCstForm(out string message)
    {
        message = string.Empty;
        if (!IsCstForms) return false;
        if (SelectedRow is not { } row || row.DrillVoucherId == Guid.Empty)
        {
            message = "Move to a transaction first — Alt+S sets or alters the declaration form on the "
                    + "highlighted row.";
            return false;
        }

        var voucher = _company.Vouchers.FirstOrDefault(v => v.Id == row.DrillVoucherId);
        if (voucher is null)
        {
            message = "That transaction is no longer in the books.";
            return false;
        }

        CstEditFormType = CstFormTypeOptions.FirstOrDefault(o => o.Value == voucher.CstFormType)
            ?? CstFormTypeOptions[0];
        CstEditSeries = voucher.CstFormSeriesNumber ?? string.Empty;
        CstEditNumber = voucher.CstFormNumber ?? string.Empty;
        CstEditDateText = voucher.CstFormDate is { } d
            ? d.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)
            : string.Empty;
        // 🔴 The party's CST No. is here rather than in the grid, and that is where it earns its place: the
        // operator reads it while CHASING the form, not while scanning the list. It came off the grid because
        // eight columns starved the party-name star column to 6px — see the note on that grid in
        // MainWindow.axaml. Without this line ledgers.party_cst_number would have no reader at all.
        var party = voucher.PartyId is { } pid
            ? _company.Ledgers.FirstOrDefault(l => l.Id == pid)
            : null;
        var cstNo = string.IsNullOrWhiteSpace(party?.PartyCstNumber)
            ? string.Empty
            : $"  ·  CST No. {party!.PartyCstNumber}";
        CstFormEditorCaption =
            $"{FormatDate(voucher.Date)}  ·  Vch No. {voucher.Number}  ·  "
            + $"{(row.Col3.Length > 0 ? row.Col3 : "(no party)")}{cstNo}";
        CstFormEditorMessage = null;
        CstFormEditorOpen = true;
        return true;
    }

    /// <summary>Closes the editor without writing anything.</summary>
    public void CancelSetCstForm()
    {
        CstFormEditorOpen = false;
        CstFormEditorMessage = null;
    }

    /// <summary>
    /// Applies the editor to the highlighted transaction through <see cref="VatService"/> and re-projects.
    /// Returns false (with the reason in <see cref="CstFormEditorMessage"/>) when the input will not parse, so
    /// the caller knows not to persist.
    ///
    /// <para>🔴 <b>It does NOT save.</b> Persisting is the shell's job — <c>ReportsViewModel</c> has no
    /// storage, exactly as <see cref="AlterHighlightedChequeStatus"/> has none. Giving the report a storage
    /// handle so it could save itself is how a read-only projection quietly becomes a writer.</para>
    /// </summary>
    public bool ApplySetCstForm()
    {
        CstFormEditorMessage = null;
        if (!IsCstForms || !CstFormEditorOpen) return false;
        if (SelectedRow is not { } row || row.DrillVoucherId == Guid.Empty) return false;

        var voucher = _company.Vouchers.FirstOrDefault(v => v.Id == row.DrillVoucherId);
        if (voucher is null) { CstFormEditorMessage = "That transaction is no longer in the books."; return false; }

        DateOnly? formDate = null;
        var dateText = CstEditDateText?.Trim();
        if (!string.IsNullOrEmpty(dateText))
        {
            // InvariantCulture and an EXACT format: the gate runs on ubuntu and macos, where a bare
            // DateOnly.Parse would read 03-04-2026 as 3 April or 4 March depending on the host culture.
            if (!DateOnly.TryParseExact(dateText, "dd-MM-yyyy", CultureInfo.InvariantCulture,
                                        DateTimeStyles.None, out var parsed))
            {
                CstFormEditorMessage = "Form Date must be a date in dd-MM-yyyy form — or left blank.";
                return false;
            }
            formDate = parsed;
        }

        new VatService(_company).SetCstDeclarationForm(
            voucher,
            CstEditFormType?.Value,
            CstEditSeries,
            CstEditNumber,
            formDate);

        CstFormEditorOpen = false;
        Show(Kind);
        return true;
    }

    /// <summary>F8 on the Cheque Register: advances the status filter and re-projects.</summary>
    public void CycleChequeStatusFilter()
    {
        if (!IsChequeRegister) return;
        _chequeStatusFilter = _chequeStatusFilter switch
        {
            null => ChequeRegisterStatus.Available,
            ChequeRegisterStatus.Available => ChequeRegisterStatus.Blank,
            ChequeRegisterStatus.Blank => ChequeRegisterStatus.Cancelled,
            ChequeRegisterStatus.Cancelled => ChequeRegisterStatus.Unreconciled,
            ChequeRegisterStatus.Unreconciled => ChequeRegisterStatus.Reconciled,
            ChequeRegisterStatus.Reconciled => ChequeRegisterStatus.OutOfPeriod,
            _ => null,
        };
        Show(Kind);
    }

    /// <summary>The caption for the current F8 filter, or blank when every bucket is showing.</summary>
    private string ChequeStatusFilterCaption =>
        _chequeStatusFilter is { } s ? $"  —  {StatusCaption(s)} only (F8)" : string.Empty;

    /// <summary>One summary row's count in a given bucket — the single place the six columns are addressed by
    /// enum, so the F8 narrowing and the row's own caption cannot name different numbers.</summary>
    private static int BucketCount(ChequeRegisterSummaryRow r, ChequeRegisterStatus s) => s switch
    {
        ChequeRegisterStatus.Available => r.Available,
        ChequeRegisterStatus.Unreconciled => r.Unreconciled,
        ChequeRegisterStatus.Reconciled => r.Reconciled,
        ChequeRegisterStatus.Blank => r.Blank,
        ChequeRegisterStatus.Cancelled => r.Cancelled,
        _ => r.OutOfPeriod,
    };

    /// <summary>The vendor's own wording for a bucket (<c>help.tallysolutions.com/cheque-register/</c>).</summary>
    private static string StatusCaption(ChequeRegisterStatus s) => s switch
    {
        ChequeRegisterStatus.Available => "Available",
        ChequeRegisterStatus.Unreconciled => "Unreconciled",
        ChequeRegisterStatus.Reconciled => "Reconciled",
        ChequeRegisterStatus.Blank => "Blank",
        ChequeRegisterStatus.Cancelled => "Cancelled",
        _ => "Out of Period",
    };

    /// <summary>
    /// <b>Cheque Register</b> summary (census row 8.5) —
    /// <c>help.tallysolutions.com/docs/te9rel65/Banking/Cheque_Register.htm</c>: one row per cheque book with its
    /// six status counts. Enter drills to the leaf list ("View More Details in Cheque Register").
    ///
    /// <para>🔴 <b>THE COUNTS RIDE IN <c>Particulars</c> AND <c>Secondary</c> BECAUSE ONE EGRESS CANNOT SEE THE
    /// OTHER.</b> <c>ReportPrintProjector</c> emits Particulars + Amount only, so a bucket count that lived
    /// anywhere else would print as a blank register — the same defect the Cheque Printing report had to fix for
    /// its cheque numbers. The book name and the range go in Particulars, which every projection carries.</para>
    /// </summary>
    private void BuildChequeRegister()
    {
        _chequeRegisterBookId = Guid.Empty;
        var period = StatementPeriod;
        var bankId = SelectedChequeBank?.LedgerId is { } id && id != Guid.Empty ? id : (Guid?)null;
        var all = ChequeRegister.Summary(_company, period, bankId);
        // F8 narrows the SUMMARY to the books that actually hold a leaf in the chosen bucket, and says so in the
        // caption. 🔴 It has to do something visible here: the operator presses F8 on the report they are
        // looking at, and a chord that silently only affects the drill-down view reads as a broken key. The
        // per-book counts themselves are never filtered — a count of Available leaves is a count of Available
        // leaves whatever the filter says, and filtering it would make the summary contradict the leaf list.
        // (Narrowing the SET of books is ours; the vendor documents the filter over the cheque list itself.)
        var rows = _chequeStatusFilter is { } bucket
            ? all.Where(r => BucketCount(r, bucket) > 0).ToList()
            : all;

        Title = "Cheque Register";
        Subtitle = $"{CompanyName}  —  {FormatDate(period.From)} to {FormatDate(period.To)}"
                   + (bankId is null ? string.Empty : $"  —  {SelectedChequeBank!.Display}")
                   + ChequeStatusFilterCaption;
        IsTwoColumn = false;

        foreach (var r in rows)
            Rows.Add(new ReportRow
            {
                Particulars = $"{r.BankName}  ·  {r.ChequeBookName}  ({r.FromNumber}–{r.ToNumber}, {r.Total} leaves)"
                              + $"  ·  Available {r.Available}  ·  Blank {r.Blank}  ·  Cancelled {r.Cancelled}",
                Secondary = $"Unreconciled {r.Unreconciled}  ·  Reconciled {r.Reconciled}"
                            + $"  ·  Out of period {r.OutOfPeriod}",
                DrillChequeBookId = r.ChequeBookId,
            });

        if (rows.Count == 0)
            Rows.Add(new ReportRow
            {
                // The empty state has to name the route that fills it, or the operator is looking at a report
                // they cannot tell apart from a broken one.
                Particulars = bankId is not null
                    ? $"No cheque books recorded for {SelectedChequeBank!.Display}. Record one on the bank ledger "
                      + "master — Masters > Ledgers > alter the bank > Cheque Books."
                    : "No cheque books recorded. A cheque book is the range of leaf numbers your bank issued you; "
                      + "record one on the bank ledger master (Masters > Ledgers > Cheque Books) and the register "
                      + "can then tell you which leaves are still available.",
                IsHeader = true,
            });
    }

    /// <summary>
    /// <b>Cheque Register</b> detail (census row 8.5) — the leaf-by-leaf view. One row per cheque number, in the
    /// bucket it falls in, drilling to the paying voucher where one exists.
    ///
    /// <para>The vendor's "cheques which do not belong to any cheque range" case appears here as its own
    /// <see cref="ChequeRegister.NotInRangeCaption"/> rows rather than being dropped — a cheque you actually
    /// wrote that the register cannot see is worse than an untidy register.</para>
    /// </summary>
    private void BuildChequeRegisterDetail()
    {
        var period = StatementPeriod;
        var bankId = SelectedChequeBank?.LedgerId is { } id && id != Guid.Empty ? id : (Guid?)null;
        var filter = _chequeStatusFilter is { } s ? new[] { s } : null;
        var all = ChequeRegister.Build(_company, period, bankId, filter);
        var rows = _chequeRegisterBookId == Guid.Empty
            ? all
            : all.Where(r => r.ChequeBookId == _chequeRegisterBookId).ToList();

        var book = _chequeRegisterBookId == Guid.Empty ? null : _company.FindChequeBook(_chequeRegisterBookId);
        Title = book is null ? "Cheque Register — all leaves" : $"Cheque Register — {book.Name}";
        Subtitle = $"{CompanyName}  —  {FormatDate(period.From)} to {FormatDate(period.To)}"
                   + (bankId is null ? string.Empty : $"  —  {SelectedChequeBank!.Display}")
                   + ChequeStatusFilterCaption;
        IsTwoColumn = false;

        _chequeLeafByRow.Clear();
        foreach (var r in rows)
        {
            var reportRow = new ReportRow
            {
                // The leaf number and its bucket are the two facts this report exists to state, so both ride in
                // Particulars where every egress (print, PDF, CSV/XLSX, e-mail) carries them.
                Particulars = $"Cheque No. {r.ChequeNumber}  ·  {StatusCaption(r.Status)}"
                              + (r.VoucherDate is { } d ? $"  ·  {FormatDate(d)}" : string.Empty)
                              + (string.IsNullOrEmpty(r.FavouringName) ? string.Empty : $"  ·  {r.FavouringName}"),
                Secondary = $"{r.BankName}  ·  {r.ChequeBookName}"
                            + (string.IsNullOrEmpty(r.FormattedNumber) ? string.Empty : $"  ·  Vch No. {r.FormattedNumber}"),
                Amount = r.Amount == Money.Zero ? string.Empty : IndianFormat.Amount(r.Amount),
                DrillVoucherId = r.VoucherId ?? Guid.Empty,
            };
            _chequeLeafByRow[reportRow] = (r.ChequeBookId, r.ChequeNumber);
            Rows.Add(reportRow);
        }

        if (rows.Count == 0)
            Rows.Add(new ReportRow
            {
                Particulars = _chequeStatusFilter is { } only
                    ? $"No cheques in the {StatusCaption(only)} bucket. Press F8 to move the status filter on."
                    : "No cheque leaves to show. Record a cheque book on the bank ledger master "
                      + "(Masters > Ledgers > Cheque Books) first.",
                IsHeader = true,
            });
    }

    // =============================================================== Wave J2 — Deposit Slip (census 8.6)

    /// <summary>True on the Deposit Slip — drives the F5 Cash/Cheque switch's availability.</summary>
    public bool IsDepositSlip => Kind == ReportKind.DepositSlip;

    /// <summary>The vendor's F5 mode switch (<c>help.tallysolutions.com/deposit-slips/</c>). Cheque is the
    /// default because the cheque slip is the one with per-instrument lines to check.</summary>
    private DepositSlipKind _depositSlipKind = DepositSlipKind.Cheque;

    /// <summary>F5 on the Deposit Slip: switches between the Cash and the Cheque slip and re-projects.</summary>
    public void ToggleDepositSlipKind()
    {
        if (!IsDepositSlip) return;
        _depositSlipKind = _depositSlipKind == DepositSlipKind.Cheque ? DepositSlipKind.Cash : DepositSlipKind.Cheque;
        Show(ReportKind.DepositSlip);
    }

    /// <summary>
    /// <b>Deposit Slip</b> (census row 8.6) — <c>help.tallysolutions.com/deposit-slips/</c>: the pay-in slip for
    /// the cash or the cheques being banked, with the bank's own header block.
    ///
    /// <para>🔴 <b>A bank must be PICKED.</b> Unlike the Cheque Printing report there is no "All Banks" slip: a
    /// deposit slip is a piece of paper handed to one teller at one branch, and totalling three banks onto one
    /// would produce a document nobody can present. "All Banks" therefore asks the operator to choose rather than
    /// silently picking one for them.</para>
    ///
    /// <para><b>Two fields the vendor's slip has and ours does not print, stated rather than faked:</b> the
    /// company's telephone number (no column exists on <c>companies</c>) and the cash denomination breakdown
    /// (not in the books and not derivable). Neither is captioned, because a caption over permanent blank is the
    /// dead-field defect this project has filed three times.</para>
    /// </summary>
    private void BuildDepositSlip()
    {
        var period = StatementPeriod;
        IsTwoColumn = false;
        var kindLabel = _depositSlipKind == DepositSlipKind.Cash ? "Cash Deposit Slip" : "Cheque Deposit Slip";
        Title = kindLabel;

        var bankId = SelectedChequeBank?.LedgerId is { } id && id != Guid.Empty ? id : (Guid?)null;
        if (bankId is null || _company.FindLedger(bankId.Value) is not { } bank)
        {
            Subtitle = $"{CompanyName}  —  {FormatDate(period.From)} to {FormatDate(period.To)}";
            Rows.Add(new ReportRow
            {
                Particulars = "Choose the bank account you are paying into (F4). A deposit slip is presented at "
                              + "one branch, so it is drawn for one bank account at a time.",
                IsHeader = true,
            });
            return;
        }

        var slip = DepositSlip.Build(_company, bank, period, _depositSlipKind);
        Subtitle = $"{CompanyName}  —  {FormatDate(period.From)} to {FormatDate(period.To)}"
                   + $"  —  {kindLabel} (F5 switches)";

        // The header block the vendor prints. Each field is shown only when it HAS a value: an "Account number:"
        // caption over a blank is exactly the shape that got three features filed as dead here.
        var header = new List<string> { $"Bank: {slip.BankName}" };
        if (!string.IsNullOrEmpty(slip.AccountNumber)) header.Add($"A/c No. {slip.AccountNumber}");
        if (!string.IsNullOrEmpty(slip.BranchName)) header.Add($"Branch: {slip.BranchName}");
        header.Add($"Account holder: {slip.AccountHolderName}");
        Rows.Add(new ReportRow { Particulars = string.Join("  ·  ", header), IsHeader = true });

        if (string.IsNullOrEmpty(slip.AccountNumber) || string.IsNullOrEmpty(slip.BranchName))
            Rows.Add(new ReportRow
            {
                Particulars = "Tip: the account number and branch print on this slip once they are recorded on "
                              + "the bank ledger master (Masters > Ledgers > Bank Identity).",
                IsHeader = true,
            });

        foreach (var l in slip.Lines)
            Rows.Add(new ReportRow
            {
                Particulars = FormatDate(l.Date)
                              + (string.IsNullOrEmpty(l.InstrumentNumber)
                                  ? string.Empty
                                  : $"  Cheque No. {l.InstrumentNumber}")
                              + (l.InstrumentDate is { } id2 ? $"  dated {FormatDate(id2)}" : string.Empty)
                              + $"  ·  {l.ReceivedFrom}",
                Secondary = $"Vch No. {l.FormattedNumber}",
                Amount = IndianFormat.Amount(l.Amount),
                DrillVoucherId = l.VoucherId,
            });

        if (slip.Lines.Count == 0)
            Rows.Add(new ReportRow
            {
                Particulars = _depositSlipKind == DepositSlipKind.Cash
                    ? $"No cash was banked into {slip.BankName} in this period. Press F5 for the cheque slip."
                    : $"No cheques were banked into {slip.BankName} in this period. Press F5 for the cash slip.",
                IsHeader = true,
            });
        else
            Rows.Add(ReportRow.Total("Total deposited", slip.Total));
    }

    // =============================================================== census 8.10 — e-Payments

    /// <summary>True on the e-Payments report — drives its Ctrl+A export and the status line under the grid.</summary>
    public bool IsEPayments => Kind == ReportKind.EPayments;

    /// <summary>The last e-Payments projection, kept so Ctrl+A exports exactly the rows on screen rather than
    /// re-deriving them from parameters that may have moved.</summary>
    private EPaymentsReport? _ePayments;

    /// <summary>Where the last payment-instruction export went, or why it did not. Shown on the report.</summary>
    [ObservableProperty] private string _ePaymentsExportStatus = string.Empty;

    /// <summary>
    /// What the report's own primary ACTION just did, or why it did nothing — shown on the report header
    /// (W-V2). Today its only writer is the Ctrl+A gratuity provision post that came across with census row
    /// 7.13 when that register was re-homed off its page Screen.
    ///
    /// <para>Kept generic rather than named for gratuity because the shape recurs: a report with a primary
    /// action needs somewhere to say what the keystroke did, and a keystroke with no visible result is
    /// indistinguishable from a broken one. <see cref="EPaymentsExportStatus"/> is the same idea arrived at
    /// once already; this one is the reusable slot so the third such report does not add a third property.</para>
    ///
    /// <para>🔴 Cleared by <see cref="Show"/>, so a caller that rebuilds the report and then wants the message
    /// to survive must set it AFTER the rebuild. Setting it first and refreshing second silently discards it.</para>
    /// </summary>
    [ObservableProperty] private string _reportActionStatus = string.Empty;

    /// <summary>
    /// <b>e-Payments</b> (census row 8.10) — <c>help.tallysolutions.com/e-payments-report/</c>. The electronic
    /// payments in the period, under the vendor's own section headings: <b>Ready for Sending to Bank</b> first,
    /// then <b>Incomplete/Incorrect Bank Ledger Master Details</b> and <b>Incomplete/Incorrect Transaction
    /// Details</b>. Each exception row carries the sentence that says what to fix and on which master.
    ///
    /// <para><b>F4</b> scopes it to one remitting bank; the default is All Banks, which is what the vendor's
    /// report shows. <b>Ctrl+A</b> exports the payment-instruction file for the ready rows.</para>
    ///
    /// <para>Two of the vendor's sections are deliberately ABSENT and the report says so on its own face rather
    /// than leaving an operator to wonder: "Sent to Bank (Unreconciled)" with its In Progress / Successful /
    /// Unsuccessful split needs a stored export-and-response state that this schema has no column for, and
    /// "Mismatch in Bank Details (With Masters)" needs a per-transaction copy of the payee's account to compare
    /// against the master. See <see cref="EPayments"/> for the full statement.</para>
    /// </summary>
    private void BuildEPayments()
    {
        var period = StatementPeriod;
        IsTwoColumn = false;
        Title = "e-Payments";
        EPaymentsExportStatus = string.Empty;

        var bankId = SelectedChequeBank?.LedgerId is { } id && id != Guid.Empty ? id : (Guid?)null;
        var bank = bankId is null ? null : _company.FindLedger(bankId.Value);
        var scope = bank?.Name ?? "All Banks";

        var report = EPayments.Build(_company, bank, period);
        _ePayments = report;

        Subtitle = $"{CompanyName}  —  {FormatDate(period.From)} to {FormatDate(period.To)}"
                   + $"  —  {scope} (F4 switches)  —  NEFT and RTGS payments";

        Section("Ready for Sending to Bank", report.ReadyForSendingToBank, showReason: false);
        Section("Incomplete/Incorrect Bank Ledger Master Details", report.IncompleteBankLedgerMaster,
            showReason: true);
        Section("Incomplete/Incorrect Transaction Details", report.IncompleteTransactionDetails,
            showReason: true);

        if (report.Rows.Count == 0)
            Rows.Add(new ReportRow
            {
                Particulars = $"No NEFT or RTGS payment left {scope} in this period. A payment is an e-payment "
                              + "when its bank allocation records the transfer as NEFT or RTGS.",
                IsHeader = true,
            });

        Rows.Add(new ReportRow
        {
            Particulars = "Ctrl+A exports a payment instruction file for the rows that are ready. The layout is "
                          + "Apex's own documented CSV — no bank publishes one this product could clone — so "
                          + "check it against your bank's upload template before you use it.",
            IsHeader = true,
        });
        Rows.Add(new ReportRow
        {
            Particulars = "Not shown: whether a payment has already been sent to the bank, and whether the bank "
                          + "accepted it. Neither is recorded anywhere in this product, so no section claims it.",
            IsHeader = true,
        });

        void Section(string heading, IReadOnlyList<EPaymentRow> section, bool showReason)
        {
            if (section.Count == 0) return;
            Rows.Add(new ReportRow { Particulars = heading, IsHeader = true });
            foreach (var r in section)
                Rows.Add(new ReportRow
                {
                    Particulars = FormatDate(r.Date)
                                  + $"  ·  {(r.PayeeName.Length == 0 ? "(no single beneficiary)" : r.PayeeName)}"
                                  + $"  ·  {r.TransactionType} from {r.BankLedgerName}"
                                  + (showReason ? $"  —  {r.Reason}" : string.Empty),
                    Secondary = $"Vch No. {r.FormattedNumber}",
                    Amount = IndianFormat.Amount(r.Amount),
                    DrillVoucherId = r.VoucherId,
                });
            if (!showReason)
                Rows.Add(ReportRow.Total("Total ready for sending to bank", report.ReadyTotal));
        }
    }

    /// <summary>
    /// <b>Ctrl+A on the e-Payments report</b> — writes the payment-instruction file for the rows that are ready
    /// (the vendor's <b>Export &gt; Payment Instructions</b>). Refuses, with a reason, when there is nothing
    /// ready: a zero-row instruction file uploaded to a bank portal is a support call, not an export.
    ///
    /// <para>Ctrl+A rather than the vendor's Alt+E because Alt+E on this product is the generic report Export
    /// panel (CSV / XLSX / PDF / HTML / XML / JSON / ASCII), which this report needs as much as any other;
    /// taking it would have removed a working route to add one. Ctrl+A is this codebase's own established key for
    /// "write this return's file" — the Kerala Flood Cess return, Form 24Q's FVU and Form 16's PDF all sit on
    /// it — so the chord is a divergence from the vendor and a match for the product it is in.</para>
    /// </summary>
    public string? ExportPaymentInstructions()
    {
        if (!IsEPayments || _ePayments is not { } report)
        {
            EPaymentsExportStatus = "Payment instructions are exported from the e-Payments report.";
            return null;
        }

        if (report.ReadyForSendingToBank.Count == 0)
        {
            EPaymentsExportStatus =
                "Nothing is ready to send. Every e-payment in this period is missing a bank account number or an "
                + "IFS code — fix the masters named above and the rows will move into 'Ready for Sending to Bank'.";
            return null;
        }

        var text = EPayments.BuildPaymentInstructionFile(_company, report);
        var folder = Apex.Desktop.Services.ExportFolderDefault.Resolve();
        var file = $"PaymentInstructions-{report.From:yyyyMMdd}-{report.To:yyyyMMdd}.csv";

        try
        {
            System.IO.Directory.CreateDirectory(folder);
            var path = System.IO.Path.Combine(folder, file);
            System.IO.File.WriteAllText(path, text);
            EPaymentsExportStatus =
                $"Saved {path} — {report.ReadyForSendingToBank.Count} payment(s), "
                + $"{IndianFormat.Amount(report.ReadyTotal)} in total.";
            return path;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException
                                      or NotSupportedException or ArgumentException)
        {
            EPaymentsExportStatus = $"Could not write the payment instruction file: {ex.Message}";
            return null;
        }
    }

    /// <summary>The supplier advices the current report holds, so Ctrl+P can render the LETTER rather than the
    /// grid. Empty off this report.</summary>
    public IReadOnlyList<SupplierPaymentAdviceRow> CurrentSupplierAdvices { get; private set; }
        = Array.Empty<SupplierPaymentAdviceRow>();

    /// <summary>True for the supplier Payment Advice (census 8.7) — drives the Ctrl+P letter branch. Deliberately
    /// distinct from <see cref="ReportKind.PaymentAdvice"/>, the PAYROLL bank advice.</summary>
    public bool IsSupplierPaymentAdvice => Kind == ReportKind.SupplierPaymentAdvice;

    /// <summary>
    /// The vendor's <b>reconciled-only</b> filter on the Payment Advice
    /// (<c>help.tallysolutions.com/payment-advice/</c> — the report shows each payment as "matched (reconciled) or
    /// not" and can be narrowed to the reconciled ones). Off by default, so the report opens on everything.
    ///
    /// <para>It is on <b>F8</b>, the key this product already scopes to a report through the same door the
    /// Reorder-Status "reorder only" filter uses. Note the engine has carried this parameter since it was
    /// written; without this toggle it had no caller that could ever set it, which is the "capability no user can
    /// reach" shape this project has already filed twice.</para>
    /// </summary>
    [ObservableProperty] private bool _adviceReconciledOnly;

    /// <summary>F8 on the supplier Payment Advice: toggles the reconciled-only filter and re-projects.</summary>
    public void ToggleAdviceReconciledOnly()
    {
        if (Kind != ReportKind.SupplierPaymentAdvice) return;
        AdviceReconciledOnly = !AdviceReconciledOnly;
        Rows.Clear();
        BuildSupplierPaymentAdvice();
    }

    /// <summary>
    /// <b>Payment Advice</b> for suppliers (census row 8.7) — <c>help.tallysolutions.com/payment-advice/</c>: the
    /// payments made to suppliers, each showing whether the bank statement has matched (reconciled) it. Ctrl+P
    /// renders the letters through <c>PaymentAdvicePdf</c>.
    /// </summary>
    private void BuildSupplierPaymentAdvice()
    {
        var period = StatementPeriod;
        var advices = SupplierPaymentAdvice.Build(_company, period, reconciledOnly: AdviceReconciledOnly);
        CurrentSupplierAdvices = advices;
        Title = "Payment Advice";
        Subtitle = $"{CompanyName}  —  payments to suppliers {FormatDate(period.From)} to {FormatDate(period.To)}"
                   + (AdviceReconciledOnly ? "  —  reconciled only (F8)" : string.Empty);
        IsTwoColumn = false;

        foreach (var a in advices)
        {
            var mode = SupplierPaymentAdvice.PaymentModeText(a.PaymentMode);
            var parts = new List<string>();
            if (mode.Length > 0) parts.Add(mode);
            if (!string.IsNullOrWhiteSpace(a.InstrumentNumber)) parts.Add("No. " + a.InstrumentNumber);
            if (!string.IsNullOrWhiteSpace(a.BankName)) parts.Add(a.BankName);
            // The vendor's headline fact about each row is whether it is matched; say it in words, not a symbol.
            parts.Add(a.IsReconciled ? "reconciled" : "not reconciled");

            Rows.Add(new ReportRow
            {
                Particulars = $"{FormatDate(a.Date)}  Vch No. {a.FormattedNumber}  ·  {a.PartyName}",
                Secondary = string.Join("  ·  ", parts),
                Amount = IndianFormat.Amount(a.NetPaid),
                DrillVoucherId = a.VoucherId,
            });
        }

        if (advices.Count == 0)
            Rows.Add(new ReportRow
            {
                // An empty report must read as an answer, not as a breakage — and when a FILTER is what emptied
                // it, the empty state has to say so or the operator cannot tell "nothing paid" from "nothing
                // cleared yet".
                Particulars = AdviceReconciledOnly
                    ? "No reconciled payments to suppliers in this period. Press F8 to include the payments the "
                      + "bank statement has not cleared yet."
                    : "No payments to suppliers in this period.",
                IsHeader = true,
            });
        else
            Rows.Add(ReportRow.Total("Total Paid", advices.Aggregate(Money.Zero, (acc, a) => acc + a.NetPaid)));
    }

    // =============================================================== Payroll presentation reports (Phase 8 slice 8)

    // The four wide payroll reports share the dynamic PayrollColumns/PayrollRows matrix; the Payslip is a bespoke
    // single-employee detail. Every figure is a deterministic projection of the POSTED Payroll voucher for the wage
    // month (F1/F2) — so the reports reflect what was actually paid (they carry As-User-Defined-Value amounts and
    // omit a cancelled / never-posted run) and reconcile to the books to the paisa. Money is 2-decimal rupees (blank
    // cells in the body, always-rendered figures in the Grand-Total row); attendance columns are day counts.

    private const double PayrollLabelWidth = 200;
    private const double PayrollNumWidth = 112;
    private const double PayrollDayWidth = 96;

    private static PayrollMatrixColumnVm PayCol(string header, double width, bool numeric)
        => new() { Header = header, Width = width, IsNumeric = numeric };

    private static PayrollMatrixCellVm PayCell(string text, double width, bool numeric)
        => new() { Text = text, Width = width, IsNumeric = numeric };

    /// <summary>The [from,to] wage-month window the payroll reports project (the selected month, else the FY start).</summary>
    private (DateOnly From, DateOnly To) PayrollPeriod()
    {
        var m = SelectedPayrollMonth ?? PayrollMonths.FirstOrDefault();
        var from = m?.FirstDay ?? new DateOnly(_company.FinancialYearStart.Year, _company.FinancialYearStart.Month, 1);
        var to = m?.LastDay ?? from.AddMonths(1).AddDays(-1);
        return (from, to);
    }

    /// <summary>The full employee roster — the payroll reports project the <b>posted Payroll voucher</b> for the wage
    /// month and internally keep only employees who actually have posted payroll lines (a cancelled / never-posted
    /// member yields no row), so the roster is passed straight through with no recompute and no error-swallowing.</summary>
    private List<Guid> EligiblePayrollEmployees()
        => _company.Employees.Select(e => e.Id).ToList();

    /// <summary>Sets the payroll-report subtitle (company + wage month) and returns the period.</summary>
    private (DateOnly From, DateOnly To) BeginPayrollReport(string title)
    {
        var (from, to) = PayrollPeriod();
        Title = title;
        Subtitle = $"{CompanyName}  —  Wage month {from.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}";
        IsTwoColumn = false;
        IsPayrollEmpty = false;
        PayrollEmptyNote = string.Empty;
        return (from, to);
    }

    // ======================================================= W7-D2 payroll statutory forms (census 7.20 / 7.21)
    //
    // The five PF forms (3A, 5, 6A, 10, 12A) and the three ESI forms (3, 5, 6). EVERY figure below is read off
    // Apex.Ledger's PfStatutoryForms / EsiStatutoryForms projections, which in turn read off the SAME PfEcr /
    // EsiMonthlyContribution / PayrollComputationService the payroll voucher posts. Nothing here computes PF or
    // ESI. Columns are captioned as the forms caption themselves; the columns this book does not maintain print
    // BLANK with a footnote rather than being dropped or invented.

    private const double StatSerialWidth = 56;
    private const double StatNameWidth = 190;
    private const double StatCodeWidth = 130;
    private const double StatDateWidth = 110;
    private const double StatNumWidth = 118;

    /// <summary>
    /// The Form 12A particulars column. 🔴 Widened from 300 to fit its OWN longest label in full:
    /// <c>"Contribution Payable by the Employer — A/c No. 10 (Pension Fund)"</c> is 64 characters, which at the
    /// shipped monospace advance (6.8726px at the cell's 12.5pt) needs 440px of text plus the template's 16px
    /// padding = 456. At 300 the three "Contribution Payable by the Employer" rows all cut at or before their
    /// account number, so three different money rows read identically. Sized so nothing on the form truncates at
    /// all, which is a stronger fix than re-ordering the caption.
    /// </summary>
    private const double StatWideLabelWidth = 460;

    /// <summary>
    /// Form 6A page 2's five challan account-head columns. 🔴 These five captions are the ONLY thing telling
    /// A/c 1, 2, 10, 21 and 22 apart, and at <see cref="StatNumWidth"/> (118) an operator read "EPF Contributio"
    /// and nothing more — five different money columns, visually identical, on the page where 6A reconciles to
    /// the challans. The captions now LEAD with the account number (see BuildPfForm6A) and the column is wide
    /// enough that the differentiator is never the part that gets cut.
    /// </summary>
    private const double StatChallanHeadWidth = 190;

    // The PF Form 3A member identity band — one column per statutory identity field, each sized to the longest
    // value that field actually carries (a PF account number is the widest, at 26 characters). These are the
    // widths that replaced the single concatenated identity cell; see BuildPfForm3A.
    private const double IdentityNameWidth = 190;
    private const double IdentityAccountWidth = 230;
    private const double IdentityUanWidth = 120;
    private const double IdentityDobWidth = 116;
    private const double IdentitySexWidth = 60;
    private const double IdentityJoinedWidth = 130;
    private const double IdentityFatherWidth = 170;

    /// <summary>Whole-rupee display of a statutory-form integer figure (always rendered, even zero — a statutory
    /// column that is genuinely nil must read "0", not blank; blank on these forms means "not maintained").</summary>
    private static string RupeeCell(long value) => IndianFormat.RupeesAlways(value);

    /// <summary>A date as the statutory forms print it, or an em dash when the master does not carry one.</summary>
    private static string DateCell(DateOnly? value)
        => value is { } d ? d.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture) : "—";

    /// <summary>
    /// Runs a statutory-form projection that reaches the <see cref="PfEcr"/> / <see cref="EsiMonthlyContribution"/>
    /// engines, and turns the two failures those engines <b>throw</b> on into an empty form with an explanation.
    ///
    /// <para>🔴 This is not defensive decoration. <see cref="PfEcr.Build"/> throws
    /// <see cref="InvalidOperationException"/> outright when a PF-applicable member has no valid 12-digit UAN (it
    /// keys the ECR line on it) or has no effective salary structure for the month — both of which are ordinary
    /// states of a half-set-up payroll. <see cref="ReportsViewModel.Show"/> has no exception handler around its
    /// build switch, so without this the throw escapes the menu activation and takes the shell down. The shipped
    /// PF ECR page already catches exactly this pair (<c>PfEcrReportViewModel.cs:192</c>) and shows the message
    /// instead of dying; the statutory forms, which call the same engine, must behave the same way.</para>
    /// </summary>
    private void RunStatutoryForm(Action build)
    {
        try
        {
            build();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            // Leave whatever the projection managed to add — a half-filled grid under a message that names the
            // member is more useful than a blank one — but make the failure impossible to mistake for "no data".
            IsPayrollEmpty = true;
            PayrollEmptyNote = ex.Message;
        }
    }

    /// <summary>Adds a footnote line and lights the footnote panel.</summary>
    private void Footnote(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || PayrollFootnotes.Contains(text)) return;
        PayrollFootnotes.Add(text);
        HasPayrollFootnotes = true;
    }

    /// <summary>Builds a matrix row from (text, width, numeric) triples.</summary>
    private static PayrollMatrixRowVm StatRow(bool isTotal, params (string Text, double Width, bool Numeric)[] cells)
        => new()
        {
            IsTotal = isTotal,
            Cells = cells.Select(c => PayCell(c.Text, c.Width, c.Numeric)).ToList(),
        };

    /// <summary>
    /// Repopulates <see cref="StatutoryPeriods"/> for <paramref name="kind"/>: PF <b>currency periods</b>
    /// (1 Mar … 28/29 Feb) for Forms 3A / 6A, ESI <b>contribution periods</b> (Apr–Sep / Oct–Mar) for ESI Forms
    /// 5 / 6, and nothing at all for every other report. Both lists are built from
    /// <see cref="PayrollStatutoryPeriods"/> so the picker and the engine can never disagree about where a period
    /// starts; neither list offers an arbitrary date, because neither form is defined over one.
    /// </summary>
    private void RebuildStatutoryPeriods(ReportKind kind)
    {
        var wanted = kind is ReportKind.PfForm3A or ReportKind.PfForm6A
            ? StatutoryPeriodFamily.PfCurrency
            : kind is ReportKind.EsiForm5 or ReportKind.EsiForm6
                ? StatutoryPeriodFamily.EsiContribution
                : StatutoryPeriodFamily.None;

        if (wanted == _statutoryPeriodFamily) return;   // same family ⇒ keep the user's selection across forms
        _statutoryPeriodFamily = wanted;

        _rebuildingStatutoryPeriods = true;
        try
        {
            StatutoryPeriods.Clear();
            SelectedStatutoryPeriod = null;
            if (wanted == StatutoryPeriodFamily.None) return;

            var fyStart = new DateOnly(_company.FinancialYearStart.Year, _company.FinancialYearStart.Month, 1);
            if (wanted == StatutoryPeriodFamily.PfCurrency)
            {
                // The currency period containing the financial-year start, and the two before it.
                var start = PayrollStatutoryPeriods.CurrencyPeriodStart(fyStart);
                for (var i = 0; i < 3; i++)
                {
                    var s = start.AddYears(-i);
                    StatutoryPeriods.Add(new StatutoryPeriodOption
                    {
                        From = s,
                        To = PayrollStatutoryPeriods.CurrencyPeriodEnd(s),
                    });
                }
            }
            else
            {
                // The two contribution periods of the financial year, then the two before them — newest first.
                // Only real contribution periods are offered; the form is not defined over an arbitrary window.
                for (var i = 0; i < 4; i++)
                {
                    var probe = fyStart.AddMonths(6 * (1 - i));   // Oct of the FY, Apr of the FY, Oct prior, Apr prior
                    StatutoryPeriods.Add(new StatutoryPeriodOption
                    {
                        From = PayrollStatutoryPeriods.EsiContributionPeriodStart(probe),
                        To = PayrollStatutoryPeriods.EsiContributionPeriodEnd(probe),
                    });
                }
            }

            SelectedStatutoryPeriod = StatutoryPeriods.FirstOrDefault();
        }
        finally { _rebuildingStatutoryPeriods = false; }
    }

    private enum StatutoryPeriodFamily { None, PfCurrency, EsiContribution }

    private StatutoryPeriodFamily _statutoryPeriodFamily = StatutoryPeriodFamily.None;

    /// <summary>The statutory period the current form projects (the selection, else the first offered).</summary>
    private (DateOnly From, DateOnly To) StatutoryPeriod()
    {
        var p = SelectedStatutoryPeriod ?? StatutoryPeriods.FirstOrDefault();
        if (p is not null) return (p.From, p.To);
        var fyStart = new DateOnly(_company.FinancialYearStart.Year, _company.FinancialYearStart.Month, 1);
        var s = PayrollStatutoryPeriods.CurrencyPeriodStart(fyStart);
        return (s, PayrollStatutoryPeriods.CurrencyPeriodEnd(s));
    }

    /// <summary>Sets a statutory form's title + subtitle and returns its period; mirrors
    /// <see cref="BeginPayrollReport"/> for the multi-month forms.</summary>
    private (DateOnly From, DateOnly To) BeginStatutoryPeriodForm(string title, string periodCaption, string? code)
    {
        var (from, to) = StatutoryPeriod();
        Title = title;
        Subtitle = $"{CompanyName}  —  {periodCaption} {from.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)}"
                 + $" to {to.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)}"
                 + (string.IsNullOrWhiteSpace(code) ? string.Empty : $"  ·  Code {code}");
        IsTwoColumn = false;
        IsPayrollEmpty = false;
        PayrollEmptyNote = string.Empty;
        return (from, to);
    }

    /// <summary>Sets a monthly statutory form's title + subtitle and returns its wage month.</summary>
    private (DateOnly From, DateOnly To) BeginStatutoryMonthForm(string title, string? code)
    {
        var (from, to) = PayrollPeriod();
        Title = title;
        Subtitle = $"{CompanyName}  —  Month {from.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}"
                 + (string.IsNullOrWhiteSpace(code) ? string.Empty : $"  ·  Code {code}");
        IsTwoColumn = false;
        IsPayrollEmpty = false;
        PayrollEmptyNote = string.Empty;
        return (from, to);
    }

    // ------------------------------------------------------------------------------------------- PF Form 3A
    /// <summary>
    /// PF <b>Form 3A</b> — the per-member annual contribution card over the currency period. Each member gets an
    /// identity band, twelve month rows and a footing total, in sequence; the whole roster is on one scrolling
    /// grid rather than one card per screen.
    /// </summary>
    private void BuildPfForm3A()
    {
        var (from, _) = BeginStatutoryPeriodForm("PF Form 3A — Contribution Card",
            "Currency period", _company.PfConfig?.EstablishmentCode);
        var form = PfStatutoryForms.BuildForm3A(_company, from);

        foreach (var (header, width, numeric) in new (string, double, bool)[]
        {
            ("Month", StatNameWidth, false),
            ("Amount of Wages", StatNumWidth, true),
            ($"Worker's EPF @ {form.Members.FirstOrDefault()?.StatutoryRateOfContribution ?? PfStatutoryForms.StatutoryRate(_company)}", StatNumWidth, true),
            ("Higher Rate of Vol. Contribution", StatNumWidth, true),
            ("Employer's EPF Difference", StatNumWidth, true),
            ("Pension Fund Contribution", StatNumWidth, true),
            ("Refund of Advance", StatNumWidth, true),
            ("Non-Contributing Days", StatNumWidth, true),
        })
            PayrollColumns.Add(PayCol(header, width, numeric));

        foreach (var card in form.Members)
        {
            var m = card.Member;

            // 🔴 The identity block gets ONE CELL PER STATUTORY FIELD, captioned, not one concatenated string.
            // It used to be a single ~190-character run packed into the 190px Month column while the row's other
            // seven cells sat empty; the cell trims with CharacterEllipsis, so ~86% of the block — the A/c
            // number, the UAN, the date of birth, the sex and the fund-joining date — was silently cut, and every
            // figure on the twelve rows below was attributed to a member the reader could not identify. Widths
            // are sized to the longest real value each field carries (see IdentityBand*Width).
            PayrollRows.Add(StatRow(false,
                ("Name of Member", IdentityNameWidth, false),
                ("PF Account Number", IdentityAccountWidth, false),
                ("UAN", IdentityUanWidth, false),
                ("Date of Birth", IdentityDobWidth, false),
                ("Sex", IdentitySexWidth, false),
                ("Joined the Fund", IdentityJoinedWidth, false),
                ("Father's/Husband's", IdentityFatherWidth, false)));
            PayrollRows.Add(StatRow(true,
                (m.Name, IdentityNameWidth, false),
                (string.IsNullOrEmpty(m.AccountNumber) ? "—" : m.AccountNumber, IdentityAccountWidth, false),
                (string.IsNullOrEmpty(m.Uan) ? "—" : m.Uan, IdentityUanWidth, false),
                (DateCell(m.DateOfBirth), IdentityDobWidth, false),
                (string.IsNullOrEmpty(m.Sex) ? "—" : m.Sex, IdentitySexWidth, false),
                (DateCell(m.DateOfJoiningTheFund), IdentityJoinedWidth, false),
                ("____________", IdentityFatherWidth, false)));   // not maintained — ruled blank, see the footnote

            foreach (var row in card.Months)
                PayrollRows.Add(StatRow(false,
                    (row.Month.ToString("MMM yyyy", CultureInfo.InvariantCulture), StatNameWidth, false),
                    (RupeeCell(row.AmountOfWages), StatNumWidth, true),
                    (RupeeCell(row.WorkersEpf), StatNumWidth, true),
                    (string.Empty, StatNumWidth, true),                       // higher voluntary RATE — not maintained
                    (RupeeCell(row.EmployerEpfDifference), StatNumWidth, true),
                    (RupeeCell(row.PensionFundContribution), StatNumWidth, true),
                    // 🔴 Refund of Advance and Non-Contributing Days print BLANK, not "0". By this form's own
                    // convention a rendered "0" asserts the figure is genuinely nil, and neither of these can be:
                    // PfEcr hardcodes RefundOfAdvances to 0 with no parameter to supply it, and nothing in the
                    // product ever passes its optional ncpDaysByEmployee. A literal 0 here would be an unfounded
                    // statutory assertion, so the columns are ruled and blank with the footnote below.
                    (string.Empty, StatNumWidth, true),
                    (string.Empty, StatNumWidth, true)));

            PayrollRows.Add(StatRow(true,
                ("Total", StatNameWidth, false),
                (RupeeCell(card.TotalAmountOfWages), StatNumWidth, true),
                (RupeeCell(card.TotalWorkersEpf), StatNumWidth, true),
                (string.Empty, StatNumWidth, true),
                (RupeeCell(card.TotalEmployerEpfDifference), StatNumWidth, true),
                (RupeeCell(card.TotalPensionFundContribution), StatNumWidth, true),
                (string.Empty, StatNumWidth, true),      // Refund of Advance — not maintained, as above
                (string.Empty, StatNumWidth, true)));    // Non-Contributing Days — not maintained, as above
        }

        Footnote("Father's / Husband's Name and the Higher Rate of Voluntary Contribution: "
               + PfStatutoryForms.NotMaintainedNote);
        Footnote("Refund of Advance and Non-Contributing Service Days: " + PfStatutoryForms.NotMaintainedNote);
        MarkStatutoryFormEmpty(form.Members.Count == 0,
            "No member is enrolled in the Provident Fund — Form 3A has no contribution card to draw for this "
            + "currency period.");
    }

    // ------------------------------------------------------------------------------------------- PF Form 6A
    /// <summary>
    /// PF <b>Form 6A</b> — the consolidated annual statement. Page 1 (per member) is the main grid; page 2 (the
    /// twelve monthly challan remittances) is the SECOND section, with its own columns, because that is where 6A
    /// reconciles to the challans and its account heads are nothing like page 1's.
    /// </summary>
    private void BuildPfForm6A()
    {
        var (from, _) = BeginStatutoryPeriodForm("PF Form 6A — Annual Statement of Contribution",
            "Currency period", _company.PfConfig?.EstablishmentCode);
        var form = PfStatutoryForms.BuildForm6A(_company, from);

        foreach (var (header, width, numeric) in new (string, double, bool)[]
        {
            ("Sl. No.", StatSerialWidth, true),
            ("Account Number", StatCodeWidth, false),
            ("Name of Member", StatNameWidth, false),
            ("Wages, Retaining Allowance & DA", StatNumWidth, true),
            ($"Worker's Contribution @ {form.StatutoryRateOfContribution}", StatNumWidth, true),
            ("Employer's EPF Difference", StatNumWidth, true),
            ("Pension Fund Contribution", StatNumWidth, true),
            ("Refund of Advance", StatNumWidth, true),
            ("Rate of Higher Vol. Contribution", StatNumWidth, true),
        })
            PayrollColumns.Add(PayCol(header, width, numeric));

        foreach (var r in form.Members)
            PayrollRows.Add(StatRow(false,
                (r.SerialNumber.ToString(CultureInfo.InvariantCulture), StatSerialWidth, true),
                (string.IsNullOrEmpty(r.Member.AccountNumber) ? "—" : r.Member.AccountNumber, StatCodeWidth, false),
                (r.Member.Name, StatNameWidth, false),
                (RupeeCell(r.Wages), StatNumWidth, true),
                (RupeeCell(r.WorkersContribution), StatNumWidth, true),
                (RupeeCell(r.EmployerEpfDifference), StatNumWidth, true),
                (RupeeCell(r.PensionFundContribution), StatNumWidth, true),
                (string.Empty, StatNumWidth, true),                            // Refund of Advance — not maintained
                (string.Empty, StatNumWidth, true)));                          // higher voluntary RATE — not maintained

        PayrollRows.Add(StatRow(true,
            (string.Empty, StatSerialWidth, true), (string.Empty, StatCodeWidth, false),
            ("Grand Total", StatNameWidth, false),
            (RupeeCell(form.TotalWages), StatNumWidth, true),
            (RupeeCell(form.TotalWorkersContribution), StatNumWidth, true),
            (RupeeCell(form.TotalEmployerEpfDifference), StatNumWidth, true),
            (RupeeCell(form.TotalPensionFundContribution), StatNumWidth, true),
            (string.Empty, StatNumWidth, true),      // Refund of Advance — not maintained, see the footnote
            (string.Empty, StatNumWidth, true)));

        // ---- Page 2: the twelve monthly remittances (its OWN column band). ----
        PayrollSection2Title = "Page 2 — Monthly remittances (challan account heads)";
        foreach (var (header, width, numeric) in new (string, double, bool)[]
        {
            ("Sl. No.", StatSerialWidth, true),
            ("Month / Year", StatCodeWidth, false),
            // 🔴 The account number LEADS every caption. It is the only differentiator between these five heads,
            // and trailing it meant all five truncated to the same unreadable stem in their column.
            ("A/c No. 1 — EPF Contributions incl. Refund of Advances", StatChallanHeadWidth, true),
            ("A/c No. 10 — Pension Fund Contributions", StatChallanHeadWidth, true),
            ("A/c No. 21 — EDLI Contribution", StatChallanHeadWidth, true),
            ("A/c No. 2 — Adm. Charges", StatChallanHeadWidth, true),
            ("A/c No. 22 — EDLI Adm. Charges", StatChallanHeadWidth, true),
            ("Date of Remittance", StatDateWidth, false),
        })
            PayrollColumns2.Add(PayCol(header, width, numeric));

        foreach (var r in form.Remittances)
            PayrollRows2.Add(StatRow(false,
                (r.SerialNumber.ToString(CultureInfo.InvariantCulture), StatSerialWidth, true),
                (r.Month.ToString("MMM yyyy", CultureInfo.InvariantCulture), StatCodeWidth, false),
                // Each figure carries its HEADER's width, not StatNumWidth — a value cell narrower than its
                // header slides every later column left and the figures stop sitting under their own captions.
                (RupeeCell(r.EpfContributionsAccount1), StatChallanHeadWidth, true),
                (RupeeCell(r.PensionFundContributionsAccount10), StatChallanHeadWidth, true),
                (RupeeCell(r.EdliContributionAccount21), StatChallanHeadWidth, true),
                (RupeeCell(r.AdminChargesAccount2), StatChallanHeadWidth, true),
                (RupeeCell(r.EdliAdminChargesAccount22), StatChallanHeadWidth, true),
                (string.Empty, StatDateWidth, false)));                        // challan fact — see the footnote
        HasPayrollSection2 = PayrollRows2.Count > 0;

        Footnote("Rate of Higher Voluntary Contribution and Refund of Advance: "
               + PfStatutoryForms.NotMaintainedNote);
        Footnote(PfStatutoryForms.ChallanFactNote);
        MarkStatutoryFormEmpty(form.Members.Count == 0,
            "No member is enrolled in the Provident Fund — Form 6A has nothing to consolidate for this currency "
            + "period.");
    }

    // -------------------------------------------------------------------------------------------- PF Form 5
    /// <summary>PF <b>Form 5</b> — the monthly return of members newly joining the Fund.</summary>
    private void BuildPfForm5()
    {
        var (from, _) = BeginStatutoryMonthForm("PF Form 5 — Return of Employees Qualifying for Membership",
            _company.PfConfig?.EstablishmentCode);
        var form = PfStatutoryForms.BuildForm5(_company, from);

        foreach (var (header, width, numeric) in new (string, double, bool)[]
        {
            ("Sl. No.", StatSerialWidth, true),
            ("Account No.", StatCodeWidth, false),
            ("Name of Employee", StatNameWidth, false),
            ("Father's / Husband's Name", StatNameWidth, false),
            ("Date of Birth", StatDateWidth, false),
            ("Sex", StatSerialWidth, false),
            ("Date of Joining the Fund", StatDateWidth, false),
            ("Total Period of Previous Service", StatWideLabelWidth, false),
            ("Remarks", StatNameWidth, false),
        })
            PayrollColumns.Add(PayCol(header, width, numeric));

        foreach (var r in form.Rows)
            PayrollRows.Add(StatRow(false,
                (r.SerialNumber.ToString(CultureInfo.InvariantCulture), StatSerialWidth, true),
                (string.IsNullOrEmpty(r.Member.AccountNumber) ? "—" : r.Member.AccountNumber, StatCodeWidth, false),
                (r.Member.Name, StatNameWidth, false),
                (string.Empty, StatNameWidth, false),                           // not maintained
                (DateCell(r.Member.DateOfBirth), StatDateWidth, false),
                (string.IsNullOrEmpty(r.Member.Sex) ? "—" : r.Member.Sex, StatSerialWidth, false),
                (DateCell(r.Member.DateOfJoiningTheFund), StatDateWidth, false),
                (string.Empty, StatWideLabelWidth, false),                      // previous service — not maintained
                (string.Empty, StatNameWidth, false)));

        Footnote("Father's / Husband's Name and Total Period of Previous Service: " + PfStatutoryForms.NotMaintainedNote);
        MarkPayrollEmpty(form.Rows.Count == 0);
        if (form.Rows.Count == 0)
            PayrollEmptyNote = "No member joined the Fund in this month — a nil return, not a missing one.";
    }

    // ------------------------------------------------------------------------------------------- PF Form 10
    /// <summary>PF <b>Form 10</b> — the monthly return of members leaving service.</summary>
    private void BuildPfForm10()
    {
        // The form's own title names its month — "Return of the members leaving service during the month of …" —
        // so the month is resolved before the title is built rather than after.
        var month = PayrollPeriod().From;
        var (from, _) = BeginStatutoryMonthForm(
            "PF Form 10 — Return of Members Leaving Service during "
            + month.ToString("MMMM yyyy", CultureInfo.InvariantCulture),
            _company.PfConfig?.EstablishmentCode);
        var form = PfStatutoryForms.BuildForm10(_company, from);

        foreach (var (header, width, numeric) in new (string, double, bool)[]
        {
            ("Sl. No.", StatSerialWidth, true),
            ("Account No.", StatCodeWidth, false),
            ("Name of Member", StatNameWidth, false),
            ("Father's / Husband's Name", StatNameWidth, false),
            ("Date of Leaving Service", StatDateWidth, false),
            ("Reason for Leaving", StatWideLabelWidth, false),
            ("Remarks", StatNameWidth, false),
        })
            PayrollColumns.Add(PayCol(header, width, numeric));

        foreach (var r in form.Rows)
            PayrollRows.Add(StatRow(false,
                (r.SerialNumber.ToString(CultureInfo.InvariantCulture), StatSerialWidth, true),
                (string.IsNullOrEmpty(r.Member.AccountNumber) ? "—" : r.Member.AccountNumber, StatCodeWidth, false),
                (r.Member.Name, StatNameWidth, false),
                (string.Empty, StatNameWidth, false),                           // not maintained
                (DateCell(r.Member.DateOfLeavingService), StatDateWidth, false),
                (string.Empty, StatWideLabelWidth, false),                      // not maintained
                (string.Empty, StatNameWidth, false)));

        Footnote("Father's / Husband's Name and Reason for Leaving: " + PfStatutoryForms.NotMaintainedNote);
        MarkPayrollEmpty(form.Rows.Count == 0);
        if (form.Rows.Count == 0)
            PayrollEmptyNote = "No member left service in this month — a nil return, not a missing one.";
    }

    // ------------------------------------------------------------------------------------------ PF Form 12A
    /// <summary>
    /// PF <b>Form 12A</b> — the monthly statement of contribution. Due and Remitted are reported <b>side by
    /// side</b>: every Due figure comes from our posted books through the ECR projection, every Remitted figure is
    /// a fact about a bank challan and is therefore left blank. Defaulting Remitted to Due would print an
    /// assertion that the money was remitted.
    /// </summary>
    private void BuildPfForm12A()
    {
        var (from, _) = BeginStatutoryMonthForm("PF Form 12A — Statement of Contribution",
            _company.PfConfig?.EstablishmentCode);
        var form = PfStatutoryForms.BuildForm12A(_company, from);

        PayrollColumns.Add(PayCol("Particulars", StatWideLabelWidth, false));
        PayrollColumns.Add(PayCol("Amount Due (₹)", StatNumWidth, true));
        PayrollColumns.Add(PayCol("Amount Remitted (₹)", StatNumWidth, true));

        void Line(string label, string due, string remitted, bool total = false)
            => PayrollRows.Add(StatRow(total,
                (label, StatWideLabelWidth, false), (due, StatNumWidth, true), (remitted, StatNumWidth, true)));

        Line("Wages on which the Contributions are Payable",
            RupeeCell(form.WagesOnWhichContributionsArePayable), string.Empty);
        Line("Contribution Recovered from the Employees — A/c No. 1",
            RupeeCell(form.ContributionRecoveredFromEmployeesAccount1), string.Empty);
        Line("Contribution Payable by the Employer — A/c No. 1",
            RupeeCell(form.ContributionPayableByEmployerAccount1), string.Empty);
        Line("Contribution Payable by the Employer — A/c No. 10 (Pension Fund)",
            RupeeCell(form.ContributionPayableByEmployerAccount10), string.Empty);
        Line("Contribution Payable by the Employer — A/c No. 21 (EDLI)",
            RupeeCell(form.ContributionPayableByEmployerAccount21), string.Empty);
        Line("Administrative Charges — A/c No. 2",
            RupeeCell(form.AdministrativeChargesDueAccount2), string.Empty);
        Line("Administrative Charges — A/c No. 22 (EDLI)",
            RupeeCell(form.AdministrativeChargesDueAccount22), string.Empty);
        Line("Total",
            RupeeCell(form.ContributionRecoveredFromEmployeesAccount1
                    + form.ContributionPayableByEmployerAccount1
                    + form.ContributionPayableByEmployerAccount10
                    + form.ContributionPayableByEmployerAccount21
                    + form.AdministrativeChargesDueAccount2
                    + form.AdministrativeChargesDueAccount22),
            string.Empty, total: true);
        Line("Date of Remittance", "—", string.Empty);
        Line("Details of Subscribers (number contributing this month)",
            form.DetailsOfSubscribers.ToString(CultureInfo.InvariantCulture), string.Empty);
        Line("Currency Period from",
            form.CurrencyPeriodFrom.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture), string.Empty);
        Line("Group Code", string.Empty, string.Empty);

        Footnote(PfStatutoryForms.ChallanFactNote);
        Footnote("Group Code: " + PfStatutoryForms.NotMaintainedNote);
        MarkPayrollEmpty(false);
    }

    // ------------------------------------------------------------------------------------------- ESI Form 3
    /// <summary>ESI <b>Form 3</b> — the monthly return of declaration forms (Reg. 14).</summary>
    private void BuildEsiForm3()
    {
        var (from, _) = BeginStatutoryMonthForm("ESI Form 3 — Return of Declaration Forms",
            _company.EsiConfig?.EmployerCode);
        var form = EsiStatutoryForms.BuildForm3(_company, from);

        foreach (var (header, width, numeric) in new (string, double, bool)[]
        {
            ("Sl. No.", StatSerialWidth, true),
            ("Name of Employee", StatNameWidth, false),
            ("Distinguishing Number with Employer", StatCodeWidth, false),
            ("Father's or Husband's Name", StatNameWidth, false),
            ("Insurance No. allotted by the Corporation", StatWideLabelWidth, false),
        })
            PayrollColumns.Add(PayCol(header, width, numeric));

        foreach (var r in form.Rows)
            PayrollRows.Add(StatRow(false,
                (r.SerialNumber.ToString(CultureInfo.InvariantCulture), StatSerialWidth, true),
                (r.Member.Name, StatNameWidth, false),
                (string.IsNullOrEmpty(r.Member.DistinguishingNumber) ? "—" : r.Member.DistinguishingNumber, StatCodeWidth, false),
                (string.Empty, StatNameWidth, false),                           // not maintained
                (string.Empty, StatWideLabelWidth, false)));                    // entered at the branch office

        Footnote("Father's or Husband's Name: " + EsiStatutoryForms.NotMaintainedNote);
        Footnote(EsiStatutoryForms.BranchOfficeColumnNote);
        MarkPayrollEmpty(form.Rows.Count == 0);
        if (form.Rows.Count == 0)
            PayrollEmptyNote = "No insured person entered coverage in this month — a nil return, not a missing one.";
    }

    // ------------------------------------------------------------------------------------------- ESI Form 5
    /// <summary>
    /// ESI <b>Form 5</b> — the half-yearly return of contributions (Reg. 26). Column 7 is column 5 ÷ column 4, the
    /// formula the column's own caption states; it is NOT Form 6's divisor.
    /// </summary>
    private void BuildEsiForm5()
    {
        var (from, _) = BeginStatutoryPeriodForm("ESI Form 5 — Return of Contributions",
            "Contribution period", _company.EsiConfig?.EmployerCode);
        var form = EsiStatutoryForms.BuildForm5(_company, from);

        foreach (var (header, width, numeric) in new (string, double, bool)[]
        {
            ("Sl. No.", StatSerialWidth, true),
            ("Insurance No.", StatCodeWidth, false),
            ("Name of the Insured Person", StatNameWidth, false),
            ("No. of Days for which Wages Paid / Payable", StatNumWidth, true),
            ("Total Amount of Wages Paid / Payable", StatNumWidth, true),
            ("Employees' Contribution Deducted", StatNumWidth, true),
            ("Average Daily Wages (5 ÷ 4)", StatNumWidth, true),
            ("Still Working within the Insurable Wages Ceiling", StatCodeWidth, false),
            ("Name of the Dispensary of IP", StatNameWidth, false),
            ("Remarks", StatNameWidth, false),
        })
            PayrollColumns.Add(PayCol(header, width, numeric));

        foreach (var r in form.Rows)
            PayrollRows.Add(StatRow(false,
                (r.SerialNumber.ToString(CultureInfo.InvariantCulture), StatSerialWidth, true),
                (string.IsNullOrEmpty(r.Member.InsuranceNumber) ? "—" : r.Member.InsuranceNumber, StatCodeWidth, false),
                (r.Member.Name, StatNameWidth, false),
                (r.NoOfDaysWagesPaid.ToString(CultureInfo.InvariantCulture), StatNumWidth, true),
                (RupeeCell(r.TotalWages), StatNumWidth, true),
                (RupeeCell(r.EmployeesContributionDeducted), StatNumWidth, true),
                (IndianFormat.AmountAlways(r.AverageDailyWages), StatNumWidth, true),
                (r.StillWorkingWithinCeiling ? "Yes" : "No", StatCodeWidth, false),
                (string.Empty, StatNameWidth, false),                           // dispensary — not maintained
                (string.Empty, StatNameWidth, false)));

        PayrollRows.Add(StatRow(true,
            (string.Empty, StatSerialWidth, true), (string.Empty, StatCodeWidth, false),
            ("Grand Total", StatNameWidth, false),
            (form.TotalDays.ToString(CultureInfo.InvariantCulture), StatNumWidth, true),
            (RupeeCell(form.TotalWages), StatNumWidth, true),
            (RupeeCell(form.TotalEmployeesContribution), StatNumWidth, true),
            (string.Empty, StatNumWidth, true), (string.Empty, StatCodeWidth, false),
            (string.Empty, StatNameWidth, false), (string.Empty, StatNameWidth, false)));

        Footnote("Name of the Dispensary of IP: " + EsiStatutoryForms.NotMaintainedNote);
        Footnote("\"Still working\" is read from the member's date of leaving service; a member with no recorded "
               + "date of leaving is reported as still working.");
        MarkStatutoryFormEmpty(form.Rows.Count == 0,
            "No insured person is covered by ESI — Form 5 has no contributions to return for this contribution "
            + "period.");
    }

    // ------------------------------------------------------------------------------------------- ESI Form 6
    /// <summary>
    /// ESI <b>Form 6</b> — the register of employees (Reg. 32(1)), month-columned over the contribution period.
    /// Read <see cref="EsiStatutoryForms.AverageDailyWagesNote"/> before touching the daily-wage column.
    /// </summary>
    private void BuildEsiForm6()
    {
        var (from, _) = BeginStatutoryPeriodForm("ESI Form 6 — Register of Employees",
            "Contribution period", _company.EsiConfig?.EmployerCode);
        var form = EsiStatutoryForms.BuildForm6(_company, from);

        PayrollColumns.Add(PayCol("Sl. No.", StatSerialWidth, true));
        PayrollColumns.Add(PayCol("Insurance No.", StatCodeWidth, false));
        PayrollColumns.Add(PayCol("Name of the Insured Person", StatNameWidth, false));
        PayrollColumns.Add(PayCol("Occupation", StatCodeWidth, false));
        PayrollColumns.Add(PayCol("Rate of Wages in the First Wage Period", StatNumWidth, true));
        PayrollColumns.Add(PayCol("Deptt. and Shift, if any", StatCodeWidth, false));
        PayrollColumns.Add(PayCol("Date of Appointment", StatDateWidth, false));
        PayrollColumns.Add(PayCol("Date of Leaving Service", StatDateWidth, false));
        PayrollColumns.Add(PayCol("Father's or Husband's Name", StatNameWidth, false));
        foreach (var month in form.Months)
        {
            var label = month.From.ToString("MMM yyyy", CultureInfo.InvariantCulture);
            PayrollColumns.Add(PayCol($"{label} — Days", StatNumWidth, true));
            PayrollColumns.Add(PayCol($"{label} — Wages", StatNumWidth, true));
            PayrollColumns.Add(PayCol($"{label} — Employees' Share", StatNumWidth, true));
        }
        PayrollColumns.Add(PayCol("Total Days in Contribution Period", StatNumWidth, true));
        PayrollColumns.Add(PayCol("Total Wages in Contribution Period", StatNumWidth, true));
        PayrollColumns.Add(PayCol("Total Employees' Share in Contribution Period", StatNumWidth, true));
        PayrollColumns.Add(PayCol("Average Daily Wages", StatNumWidth, true));
        PayrollColumns.Add(PayCol("Remarks", StatNameWidth, false));

        foreach (var r in form.Rows)
        {
            var cells = new List<PayrollMatrixCellVm>
            {
                PayCell(r.SerialNumber.ToString(CultureInfo.InvariantCulture), StatSerialWidth, true),
                PayCell(string.IsNullOrEmpty(r.Member.InsuranceNumber) ? "—" : r.Member.InsuranceNumber, StatCodeWidth, false),
                PayCell(r.Member.Name, StatNameWidth, false),
                PayCell(string.IsNullOrEmpty(r.Member.Occupation) ? "—" : r.Member.Occupation, StatCodeWidth, false),
                PayCell(RupeeCell(r.RateOfWagesInFirstWagePeriod), StatNumWidth, true),
                PayCell(string.IsNullOrEmpty(r.Member.DepartmentOrShift) ? "—" : r.Member.DepartmentOrShift, StatCodeWidth, false),
                PayCell(DateCell(r.Member.DateOfAppointment), StatDateWidth, false),
                PayCell(DateCell(r.Member.DateOfLeavingService), StatDateWidth, false),
                PayCell(string.Empty, StatNameWidth, false),                    // not maintained
            };
            foreach (var m in r.Months)
            {
                cells.Add(PayCell(m.NoOfDaysWagesPaid.ToString(CultureInfo.InvariantCulture), StatNumWidth, true));
                cells.Add(PayCell(RupeeCell(m.TotalWages), StatNumWidth, true));
                cells.Add(PayCell(RupeeCell(m.EmployeesShareOfContribution), StatNumWidth, true));
            }
            cells.Add(PayCell(r.TotalDaysInContributionPeriod.ToString(CultureInfo.InvariantCulture), StatNumWidth, true));
            cells.Add(PayCell(RupeeCell(r.TotalWagesInContributionPeriod), StatNumWidth, true));
            cells.Add(PayCell(RupeeCell(r.TotalEmployeesShareInContributionPeriod), StatNumWidth, true));
            cells.Add(PayCell(IndianFormat.AmountAlways(r.AverageDailyWages), StatNumWidth, true));
            cells.Add(PayCell(string.Empty, StatNameWidth, false));
            PayrollRows.Add(new PayrollMatrixRowVm { Cells = cells });
        }

        Footnote("Father's or Husband's Name: " + EsiStatutoryForms.NotMaintainedNote);
        Footnote(EsiStatutoryForms.AverageDailyWagesNote);
        Footnote("\"Rate of Wages in the First Wage Period\" is the member's ESI wages in the first month of the "
               + "contribution period in which they were paid; this book carries no separate wage-rate field.");
        MarkStatutoryFormEmpty(form.Rows.Count == 0,
            "No insured person is covered by ESI — the Form 6 register has no employee to record for this "
            + "contribution period.");
    }

    // --------------------------------------------------------------- Pay Sheet (employees × pay heads matrix)
    private void BuildPaySheet()
    {
        var (from, to) = BeginPayrollReport("Pay Sheet");
        var ids = EligiblePayrollEmployees();
        var sheet = Report.BuildPaySheet(_company, ids, from, to);

        PayrollColumns.Add(PayCol("Employee", PayrollLabelWidth, false));
        foreach (var col in sheet.Columns) PayrollColumns.Add(PayCol(col.Name, PayrollNumWidth, true));
        PayrollColumns.Add(PayCol("Gross", PayrollNumWidth, true));
        PayrollColumns.Add(PayCol("Deductions", PayrollNumWidth, true));
        PayrollColumns.Add(PayCol("Net Pay", PayrollNumWidth, true));

        foreach (var r in sheet.Rows)
        {
            var cells = new List<PayrollMatrixCellVm> { PayCell(r.EmployeeName, PayrollLabelWidth, false) };
            foreach (var v in r.Values) cells.Add(PayCell(IndianFormat.Amount(v), PayrollNumWidth, true));
            cells.Add(PayCell(IndianFormat.Amount(r.GrossEarnings), PayrollNumWidth, true));
            cells.Add(PayCell(IndianFormat.Amount(r.TotalDeductions), PayrollNumWidth, true));
            cells.Add(PayCell(IndianFormat.Amount(r.NetPayable), PayrollNumWidth, true));
            PayrollRows.Add(new PayrollMatrixRowVm { Cells = cells });
        }

        var totals = new List<PayrollMatrixCellVm> { PayCell("Grand Total", PayrollLabelWidth, false) };
        foreach (var t in sheet.ColumnTotals) totals.Add(PayCell(IndianFormat.AmountAlways(t), PayrollNumWidth, true));
        totals.Add(PayCell(IndianFormat.AmountAlways(sheet.TotalGrossEarnings), PayrollNumWidth, true));
        totals.Add(PayCell(IndianFormat.AmountAlways(sheet.TotalDeductions), PayrollNumWidth, true));
        totals.Add(PayCell(IndianFormat.AmountAlways(sheet.TotalNetPayable), PayrollNumWidth, true));
        PayrollRows.Add(new PayrollMatrixRowVm { Cells = totals, IsTotal = true });

        MarkPayrollEmpty(sheet.Rows.Count == 0);
    }

    // --------------------------------------------------------------- Payroll Register / Statement (columnar)
    private void BuildPayrollRegister()
    {
        var (from, to) = BeginPayrollReport("Payroll Register");
        var ids = EligiblePayrollEmployees();
        var reg = Report.BuildPayrollRegister(_company, ids, from, to);

        foreach (var (header, numeric) in new[]
        {
            ("Employee", false), ("Gross", true), ("Prof. Tax", true), ("Employee PF", true),
            ("Employee ESI", true), ("Income Tax", true), ("Other Ded.", true),
            ("Total Ded.", true), ("Net Pay", true), ("Employer Contrib.", true),
        })
            PayrollColumns.Add(PayCol(header, header == "Employee" ? PayrollLabelWidth : PayrollNumWidth, numeric));

        foreach (var r in reg.Rows)
            PayrollRows.Add(new PayrollMatrixRowVm
            {
                Cells = new List<PayrollMatrixCellVm>
                {
                    PayCell(r.EmployeeName, PayrollLabelWidth, false),
                    PayCell(IndianFormat.Amount(r.GrossEarnings), PayrollNumWidth, true),
                    PayCell(IndianFormat.Amount(r.ProfessionalTax), PayrollNumWidth, true),
                    PayCell(IndianFormat.Amount(r.EmployeePf), PayrollNumWidth, true),
                    PayCell(IndianFormat.Amount(r.EmployeeEsi), PayrollNumWidth, true),
                    PayCell(IndianFormat.Amount(r.IncomeTax), PayrollNumWidth, true),
                    PayCell(IndianFormat.Amount(r.OtherDeductions), PayrollNumWidth, true),
                    PayCell(IndianFormat.Amount(r.TotalDeductions), PayrollNumWidth, true),
                    PayCell(IndianFormat.Amount(r.NetPayable), PayrollNumWidth, true),
                    PayCell(IndianFormat.Amount(r.EmployerContributions), PayrollNumWidth, true),
                },
            });

        PayrollRows.Add(new PayrollMatrixRowVm
        {
            IsTotal = true,
            Cells = new List<PayrollMatrixCellVm>
            {
                PayCell("Grand Total", PayrollLabelWidth, false),
                PayCell(IndianFormat.AmountAlways(reg.TotalGrossEarnings), PayrollNumWidth, true),
                PayCell(IndianFormat.AmountAlways(reg.TotalProfessionalTax), PayrollNumWidth, true),
                PayCell(IndianFormat.AmountAlways(reg.TotalEmployeePf), PayrollNumWidth, true),
                PayCell(IndianFormat.AmountAlways(reg.TotalEmployeeEsi), PayrollNumWidth, true),
                PayCell(IndianFormat.AmountAlways(reg.TotalIncomeTax), PayrollNumWidth, true),
                PayCell(IndianFormat.AmountAlways(reg.TotalOtherDeductions), PayrollNumWidth, true),
                PayCell(IndianFormat.AmountAlways(reg.TotalDeductions), PayrollNumWidth, true),
                PayCell(IndianFormat.AmountAlways(reg.TotalNetPayable), PayrollNumWidth, true),
                PayCell(IndianFormat.AmountAlways(reg.TotalEmployerContributions), PayrollNumWidth, true),
            },
        });

        MarkPayrollEmpty(reg.Rows.Count == 0);
    }

    // --------------------------------------------------------------- Attendance / Production Register (matrix)
    private void BuildAttendanceRegister()
    {
        var (from, to) = BeginPayrollReport("Attendance Register");
        var ids = _company.Employees.Select(e => e.Id).ToList();
        var reg = Report.BuildAttendanceRegister(_company, ids, from, to);

        PayrollColumns.Add(PayCol("Employee", PayrollLabelWidth, false));
        foreach (var t in reg.Types) PayrollColumns.Add(PayCol(t.Name, PayrollDayWidth, true));
        PayrollColumns.Add(PayCol("Days Paid", PayrollDayWidth, true));
        PayrollColumns.Add(PayCol("LOP", PayrollDayWidth, true));

        foreach (var r in reg.Rows)
        {
            var cells = new List<PayrollMatrixCellVm> { PayCell(r.EmployeeName, PayrollLabelWidth, false) };
            foreach (var v in r.Values) cells.Add(PayCell(Days(v), PayrollDayWidth, true));
            cells.Add(PayCell(Days(r.DaysPaid), PayrollDayWidth, true));
            cells.Add(PayCell(Days(r.DaysLop), PayrollDayWidth, true));
            PayrollRows.Add(new PayrollMatrixRowVm { Cells = cells });
        }

        var totals = new List<PayrollMatrixCellVm> { PayCell("Total", PayrollLabelWidth, false) };
        foreach (var t in reg.TypeTotals) totals.Add(PayCell(DaysAlways(t), PayrollDayWidth, true));
        totals.Add(PayCell(DaysAlways(reg.Rows.Sum(r => r.DaysPaid)), PayrollDayWidth, true));
        totals.Add(PayCell(DaysAlways(reg.Rows.Sum(r => r.DaysLop)), PayrollDayWidth, true));
        PayrollRows.Add(new PayrollMatrixRowVm { Cells = totals, IsTotal = true });

        MarkPayrollEmpty(reg.Rows.Count == 0);
    }

    // --------------------------------------------------------------- Payment / Bank Advice
    private void BuildPaymentAdvice()
    {
        var (from, to) = BeginPayrollReport("Payment Advice");
        var ids = EligiblePayrollEmployees();
        var advice = Report.BuildPaymentAdvice(_company, ids, from, to);

        PayrollColumns.Add(PayCol("Employee", PayrollLabelWidth, false));
        PayrollColumns.Add(PayCol("Bank", 160, false));
        PayrollColumns.Add(PayCol("A/c Number", 140, false));
        PayrollColumns.Add(PayCol("IFSC", 120, false));
        PayrollColumns.Add(PayCol("Net Pay", PayrollNumWidth, true));

        foreach (var r in advice.Rows)
            PayrollRows.Add(new PayrollMatrixRowVm
            {
                Cells = new List<PayrollMatrixCellVm>
                {
                    PayCell(r.EmployeeName, PayrollLabelWidth, false),
                    PayCell(r.BankName ?? "—", 160, false),
                    PayCell(r.BankAccountNumber ?? "—", 140, false),
                    PayCell(r.BankIfsc ?? "—", 120, false),
                    PayCell(IndianFormat.Amount(r.NetPayable), PayrollNumWidth, true),
                },
            });

        PayrollRows.Add(new PayrollMatrixRowVm
        {
            IsTotal = true,
            Cells = new List<PayrollMatrixCellVm>
            {
                PayCell("Total", PayrollLabelWidth, false),
                PayCell(string.Empty, 160, false),
                PayCell(string.Empty, 140, false),
                PayCell(string.Empty, 120, false),
                PayCell(IndianFormat.AmountAlways(advice.TotalNetPayable), PayrollNumWidth, true),
            },
        });

        MarkPayrollEmpty(advice.Rows.Count == 0);
    }

    // ================================================== W-J1: census rows 7.22 – 7.26 (user ruling 19)
    //
    // Five REPORTS over payroll data this product already computes. Not one of them computes a new figure, and
    // not one of them touches storage. Each is grounded in the vendor page named on its ReportKind.

    private const double BreakupNameWidth = 240;
    private const double BreakupNumWidth = 130;

    /// <summary>The Income Tax Computation's value column. 🔴 Sized for its longest VALUE, not its longest
    /// figure: the snapshot rows carry the regime label <c>"New regime (u/s 115BAC)"</c> (23 characters), which
    /// at <see cref="BreakupNumWidth"/> was cut to "New regime (u/s" — leaving a report whose two regimes, the
    /// one thing that changes which deductions apply, read almost identically.</summary>
    private const double IncomeTaxValueWidth = 240;

    /// <summary>The Income Tax Computation's particulars column, sized for
    /// <c>"Less: Standard Deduction u/s 16(ia)"</c> with room to spare.</summary>
    private const double IncomeTaxLabelWidth = 380;

    // The shipped grid is monospace, so a column fits its heading exactly when
    // (characters × advance) ≤ (width − padding). These two numbers are the measured metrics of the shipped face
    // and are the same pair PayrollStatutoryFormLegibilityTests asserts against; they live here so a column whose
    // heading is DATA-DRIVEN can size itself rather than hoping a hand-picked constant is still big enough.
    private const double ColumnHeaderAdvance = 6.5977;   // TextBlock.colHdr, FontSize 12
    private const double ColumnHeaderPadding = 16;       // colHdr Padding="8,4"

    /// <summary>A column width guaranteed to show <paramref name="header"/> in full, never narrower than
    /// <paramref name="minimum"/>. Used where the heading embeds a master's own text (a payroll unit symbol), so
    /// no hand-picked constant can be known to be wide enough for every company's data.</summary>
    private static double PayColWidthFor(string header, double minimum)
        => Math.Max(minimum, header.Length * ColumnHeaderAdvance + ColumnHeaderPadding);

    /// <summary>A signed, debit-positive balance as the breakup reports print it: the magnitude followed by
    /// <c>Dr</c> or <c>Cr</c>, blank at exactly zero. A bare negative number on a balance column is ambiguous —
    /// the reader cannot tell a credit balance from a data-entry sign — so the side is spelled out.
    /// <para>Delegates to <see cref="IndianFormat.Signed(decimal, DrCr)"/>, which is where this codebase's
    /// blank-at-zero + side-suffix convention already lives (and which is careful not to leave a dangling
    /// "Dr" behind a blank cell). Re-implementing it here would be a second place for that convention to
    /// drift.</para></summary>
    private static string Signed(decimal v)
        => IndianFormat.Signed(Math.Abs(v), v >= 0m ? DrCr.Debit : DrCr.Credit);

    // --------------------------------------------------------------- 7.22 Attendance Sheet
    // 🔴 NOT the Attendance Register (7.15). That one is the wide per-type MATRIX; this is the fixed four-figure
    // SUMMARY the vendor's page names. Both ship, and neither answers for the other.
    private void BuildAttendanceSheet()
    {
        var (from, to) = BeginPayrollReport("Attendance Sheet");
        var ids = _company.Employees.Select(e => e.Id).ToList();
        // The vendor's F12 "Remove zero-valued transactions" (…/payroll-reports/attendance-sheet-payroll/) is this
        // book's existing F12 "hide zero balances" — the same operator intent through the same key, rather than a
        // second configuration switch nobody would find. An engine flag with no keystroke behind it would be a
        // parameter, not a feature.
        var sheet = Report.BuildAttendanceSheet(_company, ids, from, to, _options.HideZeroBalances);

        var producedHeader = sheet.ProductionUnits.Count == 1
            ? $"Units Produced ({sheet.ProductionUnits[0]})"
            : "Units Produced";
        var overtimeHeader = sheet.OvertimeUnits.Count == 1
            ? $"Overtime ({sheet.OvertimeUnits[0]})"
            : "Overtime";

        // 🔴 The two production headings embed a payroll-unit SYMBOL the operator chose, so their width cannot be
        // a hand-picked constant: "Units Produced (Nos)" already overflows PayrollNumWidth, and a company using
        // "Pieces" would overflow anything guessed here. They size themselves to their own text.
        var producedWidth = PayColWidthFor(producedHeader, PayrollNumWidth);
        var overtimeWidth = PayColWidthFor(overtimeHeader, PayrollNumWidth);

        PayrollColumns.Add(PayCol("Employee", PayrollLabelWidth, false));
        PayrollColumns.Add(PayCol("Emp. No.", PayrollDayWidth, false));
        PayrollColumns.Add(PayCol("Days Present", PayrollDayWidth, true));
        PayrollColumns.Add(PayCol("Days Absent", PayrollDayWidth, true));
        PayrollColumns.Add(PayCol(producedHeader, producedWidth, true));
        PayrollColumns.Add(PayCol(overtimeHeader, overtimeWidth, true));

        foreach (var r in sheet.Rows)
            PayrollRows.Add(new PayrollMatrixRowVm
            {
                Cells = new List<PayrollMatrixCellVm>
                {
                    PayCell(r.EmployeeName, PayrollLabelWidth, false),
                    PayCell(Or(r.EmployeeNumber), PayrollDayWidth, false),
                    PayCell(Days(r.DaysPresent), PayrollDayWidth, true),
                    PayCell(Days(r.DaysAbsent), PayrollDayWidth, true),
                    PayCell(Days(r.UnitsProduced), producedWidth, true),
                    PayCell(Days(r.OvertimeWorked), overtimeWidth, true),
                },
            });

        PayrollRows.Add(new PayrollMatrixRowVm
        {
            IsTotal = true,
            Cells = new List<PayrollMatrixCellVm>
            {
                PayCell("Total", PayrollLabelWidth, false),
                PayCell(string.Empty, PayrollDayWidth, false),
                PayCell(DaysAlways(sheet.TotalDaysPresent), PayrollDayWidth, true),
                PayCell(DaysAlways(sheet.TotalDaysAbsent), PayrollDayWidth, true),
                PayCell(DaysAlways(sheet.TotalUnitsProduced), producedWidth, true),
                PayCell(DaysAlways(sheet.TotalOvertimeWorked), overtimeWidth, true),
            },
        });

        Footnote("Overtime is the production recorded against an attendance/production type that an overtime pay "
               + "head is calculated on. This book carries no overtime flag on the type itself, so nothing is "
               + "inferred from a type's name.");
        if (sheet.ProductionUnits.Count > 1)
            Footnote("Units Produced spans more than one payroll unit (" + string.Join(", ", sheet.ProductionUnits)
                   + "); the figures are summed as recorded and nothing is converted between units.");
        if (sheet.OvertimeUnits.Count > 1)
            Footnote("Overtime spans more than one payroll unit (" + string.Join(", ", sheet.OvertimeUnits)
                   + "); the figures are summed as recorded and nothing is converted between units.");
        if (sheet.UncountedTypeNames.Count > 0)
            Footnote("These user-defined attendance types were recorded in the period and are NOT part of any "
                   + "column above: " + string.Join(", ", sheet.UncountedTypeNames)
                   + ". The Attendance Register (Reports > Payroll Reports > Attendance Register) shows them.");

        MarkStatutoryFormEmpty(sheet.Rows.Count == 0,
            "No employee is on the roster, so there is no attendance to summarise.");
    }

    // --------------------------------------------------------------- 7.23 Pay Head Employee Breakup
    private void BuildPayHeadEmployeeBreakup()
    {
        var (from, to) = BeginPayrollReport("Pay Head Employee Breakup");
        if (SelectedPayrollEmployee is not { } chosen)
        {
            MarkStatutoryFormEmpty(true, "No employee master exists, so there is no breakup to show.");
            return;
        }

        var breakup = Report.BuildPayHeadEmployeeBreakup(_company, chosen.EmployeeId, from, to);
        Subtitle = $"{CompanyName}  —  {breakup.ScopeName}  —  "
                 + $"Wage month {from.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}";
        RenderBreakup(breakup, "Pay Head");

        MarkStatutoryFormEmpty(breakup.IsEmpty,
            $"Nothing has been posted for {breakup.ScopeName} on or before the end of this wage month.");
    }

    // --------------------------------------------------------------- 7.24 Employee Pay Head Breakup
    // 🔴 The TRANSPOSE of 7.23, not a second name for it — one pay head across every employee. Shared engine so
    // the two can never disagree; separate report + separate picker so neither silently answers for the other.
    private void BuildEmployeePayHeadBreakup()
    {
        var (from, to) = BeginPayrollReport("Employee Pay Head Breakup");
        if (SelectedPayrollPayHead is not { } chosen)
        {
            MarkStatutoryFormEmpty(true, "No pay head master exists, so there is no breakup to show.");
            return;
        }

        var breakup = Report.BuildEmployeePayHeadBreakup(_company, chosen.PayHeadId, from, to);
        Subtitle = $"{CompanyName}  —  {breakup.ScopeName}  —  "
                 + $"Wage month {from.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}";
        RenderBreakup(breakup, "Employee");

        MarkStatutoryFormEmpty(breakup.IsEmpty,
            $"Nothing has been posted to {breakup.ScopeName} on or before the end of this wage month.");
    }

    /// <summary>Renders a <see cref="PayHeadBreakup"/> into the shared payroll matrix: a group band, its lines,
    /// a group subtotal, then the grand total. Both 7.23 and 7.24 go through here, which is what keeps the two
    /// transpositions visually and arithmetically identical.</summary>
    private void RenderBreakup(PayHeadBreakup breakup, string nameHeader)
    {
        foreach (var (header, width, numeric) in new (string, double, bool)[]
        {
            (nameHeader, BreakupNameWidth, false),
            ("Opening Balance", BreakupNumWidth, true),
            ("Debit", BreakupNumWidth, true),
            ("Credit", BreakupNumWidth, true),
            ("Closing Balance", BreakupNumWidth, true),
        })
            PayrollColumns.Add(PayCol(header, width, numeric));

        foreach (var group in breakup.Groups)
        {
            // The group heading row. The professional-hierarchy rule: lines nest UNDER a named parent band, never
            // a flat dump of every pay head in the company.
            PayrollRows.Add(StatRow(false,
                (group.GroupName, BreakupNameWidth, false),
                (string.Empty, BreakupNumWidth, true),
                (string.Empty, BreakupNumWidth, true),
                (string.Empty, BreakupNumWidth, true),
                (string.Empty, BreakupNumWidth, true)));

            foreach (var line in group.Lines)
                PayrollRows.Add(StatRow(false,
                    ("    " + line.Name, BreakupNameWidth, false),
                    (Signed(line.Opening), BreakupNumWidth, true),
                    (IndianFormat.Amount(line.Debit), BreakupNumWidth, true),
                    (IndianFormat.Amount(line.Credit), BreakupNumWidth, true),
                    (Signed(line.Closing), BreakupNumWidth, true)));

            PayrollRows.Add(StatRow(true,
                ($"Total — {group.GroupName}", BreakupNameWidth, false),
                (Signed(group.Opening), BreakupNumWidth, true),
                (IndianFormat.AmountAlways(group.Debit), BreakupNumWidth, true),
                (IndianFormat.AmountAlways(group.Credit), BreakupNumWidth, true),
                (Signed(group.Closing), BreakupNumWidth, true)));
        }

        if (breakup.Groups.Count > 0)
            PayrollRows.Add(StatRow(true,
                ("Grand Total", BreakupNameWidth, false),
                (Signed(breakup.TotalOpening), BreakupNumWidth, true),
                (IndianFormat.AmountAlways(breakup.TotalDebit), BreakupNumWidth, true),
                (IndianFormat.AmountAlways(breakup.TotalCredit), BreakupNumWidth, true),
                (Signed(breakup.TotalClosing), BreakupNumWidth, true)));

        Footnote(PayHeadBreakup.ExcludedLegNote);
        Footnote("Opening Balance is the cumulative posting before this wage month; this book keeps no separate "
               + "opening-balance master for an employee-and-pay-head pair, so none is read from one.");
    }

    // --------------------------------------------------------------- 7.25 Payroll Statutory Summary
    private void BuildPayrollStatutorySummary()
    {
        var (from, to) = BeginPayrollReport("Payroll Statutory Summary");
        var summary = Report.BuildPayrollStatutorySummary(_company, from, to);

        foreach (var (header, width, numeric) in new (string, double, bool)[]
        {
            ("Pay Head Type", BreakupNameWidth, false),
            ("Payable", BreakupNumWidth, true),
            ("Paid", BreakupNumWidth, true),
            ("Balance", BreakupNumWidth, true),
        })
            PayrollColumns.Add(PayCol(header, width, numeric));

        foreach (var row in summary.Rows)
            PayrollRows.Add(StatRow(false,
                (row.Caption, BreakupNameWidth, false),
                (IndianFormat.Amount(row.Payable.Amount), BreakupNumWidth, true),
                (IndianFormat.Amount(row.Paid.Amount), BreakupNumWidth, true),
                (IndianFormat.Amount(row.Balance.Amount), BreakupNumWidth, true)));

        if (summary.Rows.Count > 0)
            PayrollRows.Add(StatRow(true,
                ("Total", BreakupNameWidth, false),
                (IndianFormat.AmountAlways(summary.TotalPayable.Amount), BreakupNumWidth, true),
                (IndianFormat.AmountAlways(summary.TotalPaid.Amount), BreakupNumWidth, true),
                (IndianFormat.AmountAlways(summary.TotalBalance.Amount), BreakupNumWidth, true)));

        // The vendor opens the "Statutory Pay Head Details" on Enter. This book carries no drill stack on the
        // payroll matrix, so the detail level is rendered as its own band UNDER the summary rather than being
        // dropped — a documented divergence in shape, not in content: every figure the drill would show is here.
        if (summary.Rows.Count > 0)
        {
            PayrollSection2Title = "Statutory Pay Head Details";
            foreach (var (header, width, numeric) in new (string, double, bool)[]
            {
                ("Pay Head Type", BreakupNameWidth, false),
                ("Pay Head", BreakupNameWidth, false),
                ("Ledger", BreakupNameWidth, false),
                ("Payable", BreakupNumWidth, true),
                ("Paid", BreakupNumWidth, true),
                ("Balance", BreakupNumWidth, true),
            })
                PayrollColumns2.Add(PayCol(header, width, numeric));

            foreach (var row in summary.Rows)
                foreach (var detail in row.Details)
                    PayrollRows2.Add(StatRow(false,
                        (row.Caption, BreakupNameWidth, false),
                        (detail.PayHeadName, BreakupNameWidth, false),
                        (Or(detail.LedgerName), BreakupNameWidth, false),
                        (IndianFormat.Amount(detail.Payable.Amount), BreakupNumWidth, true),
                        (IndianFormat.Amount(detail.Paid.Amount), BreakupNumWidth, true),
                        (IndianFormat.Amount(detail.Balance.Amount), BreakupNumWidth, true)));

            HasPayrollSection2 = PayrollRows2.Count > 0;
        }

        Footnote(PayrollStatutorySummary.PaidDerivationNote);
        // Empty since census row 7.18 closed the NPS divergence; Footnote() ignores an empty string, so nothing is
        // printed. It stays wired because the next unsupported statutory type belongs in that constant.
        Footnote(PayrollStatutorySummary.UnsupportedTypeNote);
        Footnote("This is the roll-up OVER the PF, ESI and Professional-Tax computations, not a replacement for "
               + "them; those reports live under Reports > Statutory Reports > Payroll.");

        MarkStatutoryFormEmpty(summary.IsEmpty,
            "No pay head is configured as a PF, ESI, Professional-Tax, Income-Tax or National-Pension-Scheme "
            + "statutory head, so there is nothing to summarise.");
    }

    // --------------------------------------------------------------- 7.26 Income Tax Computation
    // 🔴 REUSES the annual computation that backs Form 16 Part B (Form24Q.BuildAnnexureII → ComputeAnnual). A
    // second computation here would drift from the certificate the employee is handed.
    private void BuildIncomeTaxComputation()
    {
        var (from, to) = BeginPayrollReport("Income Tax Computation");
        if (SelectedPayrollEmployee is not { } chosen)
        {
            MarkStatutoryFormEmpty(true, "No employee master exists, so there is no computation to show.");
            return;
        }

        var fyStartYear = IncomeTaxComputationReport.FinancialYearStartYearFor(from);
        var report = Report.BuildIncomeTaxComputation(_company, chosen.EmployeeId, fyStartYear);

        PayrollColumns.Add(PayCol("Particulars", IncomeTaxLabelWidth, false));
        PayrollColumns.Add(PayCol("Amount", IncomeTaxValueWidth, true));

        if (report is null)
        {
            Subtitle = $"{CompanyName}  —  {chosen.Display}  —  Financial year "
                     + $"{fyStartYear}-{(fyStartYear + 1) % 100:00}";
            MarkStatutoryFormEmpty(true,
                $"{chosen.Display} has no taxable salary and no salary-TDS posted in financial year "
                + $"{fyStartYear}-{(fyStartYear + 1) % 100:00}, so there is no computation for this year.");
            return;
        }

        Subtitle = $"{CompanyName}  —  {report.EmployeeName}  —  Financial year {report.FinancialYearLabel}";

        // The vendor's "overall tax deduction snapshot": who this is for, under which regime, and where the
        // year's withholding stands. Carried as leading rows because this matrix has no header panel of its own.
        PayrollRows.Add(StatRow(false, ("PAN", IncomeTaxLabelWidth, false), (Or(report.Pan), IncomeTaxValueWidth, false)));
        PayrollRows.Add(StatRow(false, ("Tax Regime", IncomeTaxLabelWidth, false), (report.RegimeLabel, IncomeTaxValueWidth, false)));
        PayrollRows.Add(StatRow(false,
            ("Tax deducted so far", IncomeTaxLabelWidth, false),
            (IndianFormat.AmountAlways(report.TaxDeductedSoFar.Amount), IncomeTaxValueWidth, true)));
        PayrollRows.Add(StatRow(false,
            ("Balance tax payable", IncomeTaxLabelWidth, false),
            (IndianFormat.AmountAlways(report.BalanceTaxPayable.Amount), IncomeTaxValueWidth, true)));

        foreach (var line in report.Lines)
            PayrollRows.Add(StatRow(line.IsSubtotal,
                (line.Caption, IncomeTaxLabelWidth, false),
                (line.Amount is { } m ? IndianFormat.AmountAlways(m.Amount) : string.Empty, IncomeTaxValueWidth, true)));

        // The vendor drills into an italic component on Enter. This matrix carries no drill stack, so each
        // component's breakdown is rendered as its own band rather than being dropped.
        PayrollSection2Title = "Component details";
        PayrollColumns2.Add(PayCol("Component", 260, false));
        PayrollColumns2.Add(PayCol("Particulars", IncomeTaxLabelWidth, false));
        PayrollColumns2.Add(PayCol("Amount", IncomeTaxValueWidth, true));
        foreach (var detail in report.Details)
            foreach (var line in detail.Lines)
                PayrollRows2.Add(StatRow(line.IsSubtotal,
                    (detail.Caption, 260, false),
                    (line.Caption, IncomeTaxLabelWidth, false),
                    (line.Amount is { } m ? IndianFormat.AmountAlways(m.Amount) : string.Empty, IncomeTaxValueWidth, true)));
        HasPayrollSection2 = PayrollRows2.Count > 0;

        Footnote("Every figure is the same annual computation that backs Form 16 Part B and Form 24Q Annexure II; "
               + "this report computes no tax of its own.");
        // 🔴 T1-26: the rate basis is read off the report — which read it off the SAME resolution that priced the
        // rows — rather than printed from a compile-time constant. The constant this replaces named one financial
        // year and declared the tables undated; once the engine became dated that footnote was false on the face of
        // a tax computation, because an FY 2024-25 report priced correctly on FY 2024-25 rates still printed that
        // FY 2025-26 rates had been used.
        Footnote(report.RateBasisNote);
        // Printed only when this year's own rates are not notified in this build. The whole defect was that the
        // substitution used to be silent, so where it happens the report must say so on its face.
        if (report.ProvisionalRatesNote is { } provisional) Footnote(provisional);
    }

    // --------------------------------------------------------------- Payslip (single-employee detail + PDF)
    private void BuildPayslip()
    {
        var (from, to) = PayrollPeriod();
        Title = "Payslip";
        IsTwoColumn = false;
        _currentPayslip = null;
        IsPayslipEmpty = false;
        PayslipEmployee = PayslipMeta = PayslipMeta2 = string.Empty;
        PayslipGross = PayslipTotalDeductions = PayslipNet = PayslipNetWords = string.Empty;
        PayslipAttendance = PayslipYtd = string.Empty;
        PayslipPeriodText = $"For {FormatDate(from)} to {FormatDate(to)}";

        var emp = SelectedPayrollEmployee;
        if (emp is null)
        {
            IsPayslipEmpty = true;
            Subtitle = $"{CompanyName}  —  no employees to show a payslip for.";
            OnPropertyChanged(nameof(HasPayslipEmployerContributions));
            return;
        }

        // The payslip projects the POSTED Payroll voucher for the month; empty earnings/deductions ⇒ nothing was
        // posted for this member this wage month (a cancelled or never-run pay), so show a "not posted" note.
        var slip = Report.BuildPayslip(_company, emp.EmployeeId, from, to);
        if (slip.Earnings.Count == 0 && slip.Deductions.Count == 0 && slip.EmployerContributions.Count == 0)
        {
            IsPayslipEmpty = true;
            Subtitle = $"{CompanyName}  —  {emp.Display}  —  no payroll posted for this wage month.";
            OnPropertyChanged(nameof(HasPayslipEmployerContributions));
            return;
        }

        _currentPayslip = slip;
        Subtitle = $"{CompanyName}  —  {slip.EmployeeName}  —  {from.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}";
        PayslipEmployee = slip.EmployeeName;
        PayslipMeta = $"Emp No: {Or(slip.EmployeeNumber)}    Designation: {Or(slip.Designation)}    Department: {Or(slip.Department)}    DOJ: {(slip.DateOfJoining is { } d ? FormatDate(d) : "—")}";
        PayslipMeta2 = $"PAN: {Or(slip.Pan)}    UAN: {Or(slip.Uan)}    ESI No: {Or(slip.EsiNumber)}    Bank: {Or(slip.BankName)}    A/c: {Or(slip.BankAccountNumber)}    IFSC: {Or(slip.BankIfsc)}";

        foreach (var l in slip.Earnings)
            PayslipEarnings.Add(new PayslipLineVm { Name = l.Name, Amount = IndianFormat.AmountAlways(l.Amount) });
        foreach (var l in slip.Deductions)
            PayslipDeductions.Add(new PayslipLineVm { Name = l.Name, Amount = IndianFormat.AmountAlways(l.Amount) });
        foreach (var l in slip.EmployerContributions)
            PayslipEmployerContributions.Add(new PayslipLineVm { Name = l.Name, Amount = IndianFormat.AmountAlways(l.Amount) });

        PayslipGross = IndianFormat.AmountAlways(slip.GrossEarnings);
        PayslipTotalDeductions = IndianFormat.AmountAlways(slip.TotalDeductions);
        PayslipNet = IndianFormat.AmountAlways(slip.NetPayable);
        PayslipNetWords = IndianAmountInWords.Convert(slip.NetPayable.Amount);
        PayslipAttendance = $"Days Paid: {Days(slip.DaysPaid)}     Loss of Pay: {Days(slip.DaysLop)}";
        PayslipYtd = $"Year to date  —  Gross {IndianFormat.AmountAlways(slip.YtdGrossEarnings)}   ·   Deductions {IndianFormat.AmountAlways(slip.YtdTotalDeductions)}   ·   Net {IndianFormat.AmountAlways(slip.YtdNetPayable)}";
        OnPropertyChanged(nameof(HasPayslipEmployerContributions));
    }

    /// <summary>Sets the payroll-matrix empty state (drives the "nothing to show" note and hides the grid).</summary>
    private void MarkPayrollEmpty(bool empty)
    {
        IsPayrollEmpty = empty;
        PayrollEmptyNote = empty ? "No employees with salary for this wage month." : string.Empty;
    }

    /// <summary>
    /// Sets the empty state for a statutory form with its OWN reason, instead of the wage-month default.
    ///
    /// <para>🔴 The default note reads <i>"No employees with salary for this wage month."</i> On the four
    /// MULTI-MONTH forms — PF 3A and 6A (a twelve-month currency period) and ESI 5 and 6 (a six-month
    /// contribution period) — that is <b>the wrong window AND the wrong reason</b>: it names a wage month these
    /// forms are not drawn over, and it blames missing salary when the real cause is that the establishment has
    /// no member enrolled in the scheme at all. Forms 5, 10 and 3 already say what they mean; these four now do
    /// too.</para>
    /// </summary>
    private void MarkStatutoryFormEmpty(bool empty, string note)
    {
        MarkPayrollEmpty(empty);
        if (empty) PayrollEmptyNote = note;
    }

    // ======================================================= W-V2: the re-homed reports (11.9 / 11.10 / 11.11 /
    //                                                         7.13 / 7.14)
    //
    // NOT ONE FIGURE IN THIS REGION IS NEW. Every projection below already shipped and is already unit-tested in
    // Apex.Ledger — Outstandings, CostReports (all THREE builders), BudgetVarianceReport,
    // GratuityProvisionRegister and BonusRegister. What was missing was never the arithmetic; it was the
    // SURFACE. Each of these five reports lived on its own page Screen, and a page Screen leaves the shell's
    // report context null, which switches off Ctrl+P, Ctrl+E, F2/Alt+F2, F12, Alt+F12 and Alt+K at once. These
    // builders exist so the same numbers arrive on the surface where those gestures already work.
    //
    // 🔴 AND THE HONEST COUNT OF WHAT ARRIVES IS FOUR AND A HALF, NOT SIX. Six gestures were switched OFF by the
    // page Screen — that part is a measurement and it stands. What the re-home HANDS BACK is Ctrl+P print,
    // Ctrl+E export, F2/Alt+F2 period and Alt+K saved views in full, plus the PERIOD half of F12: the three F12
    // display knobs do not act on these kinds and are now correctly hidden (see SupportsHideZeroBalances and
    // its two siblings), and Alt+F12 says out loud that it cannot act rather than answering "Applied". Both of
    // those are the right behaviour and both make the count smaller, not larger. Any comment or census note
    // reading "six gestures arrive" is an overstatement and should be corrected to this sentence.
    // (Wave 17, mb: no longer so on the OUTSTANDINGS views. F12 has their own values there and Alt+F12 is the Range
    // Filter — IV-508, IV-512. The sentence above still holds for the other re-homed kinds.)
    //
    // Widths: the label column is deliberately wider than PayrollLabelWidth on the reports whose label is a
    // party/ledger/centre NAME rather than an employee name, because those are the names that actually run long.

    private const double WideNameWidth = 240;
    private const double WideRefWidth = 150;
    private const double WideDateWidth = 104;
    private const double WideMoneyWidth = 124;
    private const double WideDaysWidth = 92;

    /// <summary>
    /// The F11 → Accounting → <b>Enable Cost Centres</b> gate (census row 1.7), asked by all three cost
    /// reports. Marks the report degraded-and-empty and returns true when the company has the feature off.
    ///
    /// <para>🔴 <b>CALL IT AFTER THE COLUMNS ARE DECLARED, NEVER BEFORE.</b> The column band is what both egress
    /// projectors read their captions from, so returning early with no columns would export a header row of
    /// bare commas and print an empty header band — the exact blank-caption defect the re-home exists to avoid.
    /// A degraded report keeps its shape and loses its rows.</para>
    ///
    /// <para>Why the projection refuses on its own account when the menu row and the quick-button are already
    /// gated: because a saved view was a THIRD door and asked neither of them, which is how a company with cost
    /// centres switched off still rendered its cost allocations. The shell now gates that door too
    /// (<c>MainWindowViewModel.ReportKindIsPermitted</c>); this is the lock on the projection itself, so the
    /// fourth door — whatever it turns out to be — does not reopen the hole.</para>
    /// </summary>
    private bool CostCentresOff()
    {
        if (_company.EnableCostCentres) return false;
        MarkStatutoryFormEmpty(true,
            "Cost Centres are not enabled for this company (F11 → Accounting → Enable Cost Centres).");
        return true;
    }

    /// <summary>
    /// Adds a column to the matrix's first band, sized through <see cref="PayColWidthFor"/> so the column can
    /// never be narrower than its OWN caption.
    ///
    /// <para>🔴 <b>THE MINIMUMS ABOVE ARE NOT WIDTHS, THEY ARE FLOORS, AND FOUR OF THESE CAPTIONS OVERFLOW
    /// THEIRS.</b> At the shipped header metrics (<see cref="ColumnHeaderAdvance"/> 6.5977px at the colHdr's
    /// 12pt, plus 16px padding) <c>"Overdue Days"</c> needs 95px against a 92px floor, <c>"Completed Years"</c>
    /// 115 against 92, <c>"Date of Joining"</c> 115 against 104 and <c>"Actual Basic + DA"</c> 128 against 124.
    /// The matrix header band renders with <c>TextTrimming="CharacterEllipsis"</c>, so each of those would have
    /// shipped CLIPPED — and a clipped heading is worse than a missing one, because <c>"Completed Year…"</c> and
    /// <c>"Date of Joinin…"</c> still look deliberate. Hand-picked constants cannot be known to be wide enough;
    /// this helper measures instead.</para>
    /// </summary>
    private void WideCol(string header, double minimum, bool numeric)
        => PayrollColumns.Add(PayCol(header, PayColWidthFor(header, minimum), numeric));

    /// <summary>
    /// A cell for column <paramref name="index"/> of the first band, taking its width and its numeric alignment
    /// FROM that column rather than from a constant repeated at the call site.
    ///
    /// <para>🔴 This is an alignment INVARIANT, not a convenience. The matrix lays the header band and every
    /// body row out as horizontal <c>StackPanel</c>s of fixed-width cells, so a cell whose width differs from
    /// its column's by even a pixel shifts every column to its right — and because <see cref="WideCol"/> now
    /// measures each caption, the widths are no longer values a call site could correctly guess.</para>
    /// </summary>
    private PayrollMatrixCellVm WideCell(int index, string text)
        => PayCell(text, PayrollColumns[index].Width, PayrollColumns[index].IsNumeric);

    /// <summary>The second band's twin of <see cref="WideCol"/>.</summary>
    private void WideCol2(string header, double minimum, bool numeric)
        => PayrollColumns2.Add(PayCol(header, PayColWidthFor(header, minimum), numeric));

    /// <summary>The second band's twin of <see cref="WideCell"/>.</summary>
    private PayrollMatrixCellVm WideCell2(int index, string text)
        => PayCell(text, PayrollColumns2[index].Width, PayrollColumns2[index].IsNumeric);

    /// <summary>A whole matrix row from positional cell texts, each sized from its own column.</summary>
    private PayrollMatrixRowVm WideRow(bool isTotal, params string[] texts)
    {
        var cells = new List<PayrollMatrixCellVm>(texts.Length);
        for (int i = 0; i < texts.Length; i++) cells.Add(WideCell(i, texts[i]));
        return new PayrollMatrixRowVm { IsTotal = isTotal, Cells = cells };
    }

    /// <summary>The window the three cost reports and the outstandings ageing project over — books-begin (or the
    /// F2 period start) to the report's as-of date. Identical expression to the one the VAT reports use, so the
    /// re-homed reports honour Alt+F2 exactly as every other report on this surface does.</summary>
    private (DateOnly From, DateOnly To) WideMatrixPeriod() => (VatPeriodFrom, _asOf);

    // --------------------------------------------------------------- 11.9 Outstandings (Receivables / Payables)

    /// <summary>
    /// Census 11.9 — <b>Bills Outstanding</b>, one side of it. Per open bill: the party, the reference, the bill
    /// date, the due date, the original and still-pending amounts, the overdue days and the ageing bucket the
    /// bill falls in. The ageing SUMMARY (pending per bucket) follows in the matrix's second band rather than
    /// being folded into the same grid, because the two have different columns and stacking a bucket total under
    /// a bill's column headings is the "wrong figure under a right heading" defect this codebase already
    /// records having shipped once (see the PayrollColumns2 comment).
    ///
    /// <para>🟢 <b>THE AGEING BASIS IS NOW THE F6 CHOICE (wave 9, track fd — census 11.13, advancing 11.9 / T2-24).</b>
    /// Verified by content at help.tallysolutions.com/tally-prime/analysis-verification/outstandings-tally/
    /// (<i>"Select the appropriate Ageing Methods from Ageing by Bill Date or Ageing by Due Date and press
    /// Enter"</i>) and help.tallysolutions.com/manage-receivables-outstanding-tally/ (<i>"Press F6 (Ageing Method)
    /// to configure the report view as per ageing by bill dates or by due dates and set the ageing windows."</i>).
    /// F6 opens the two-row picker; the basis is handed to <c>Outstandings.Build</c>, which buckets on
    /// <c>Outstandings.BucketsFor(method)</c>. 🟢 <b>WAVE 10 (track gc, IV-305):</b> the vendor's "set the ageing
    /// windows" is built — after the basis, F6 opens the ageing criteria (From/To days), and the operator's periods
    /// are handed to the same <c>Outstandings.Build</c> call; the per-bill Ageing cell is labelled from the report's
    /// own <c>Windows</c>, so it cannot disagree with the summary band. Ctrl+B Type of Bills = Overdue Bills filters
    /// through the same engine call (IV-287).</para>
    ///
    /// <para>🔴 <b>A THIRD SENTENCE WAS DELETED FROM THIS COMMENT RATHER THAN SOFTENED.</b> It read
    /// <i>"in the absence of a due date, the bill date becomes the due date"</i>, in quotation marks, attributed
    /// to the page above — and the page does not contain it, in that or any equivalent wording. The URL resolves;
    /// the QUOTE was invented, which is the harder failure to catch and exactly as serious as a dead link. The
    /// two quotes that remain were read off the live page.</para>
    /// </summary>
    private void BuildOutstandingsReport(OutstandingsKind side)
    {
        var asOf = _asOf;
        var method = _ageingMethod;
        var typeOfBills = _typeOfBills;
        // Census 11.13 — Ctrl+B Type of Bills and F6 Ageing Method are both handed to the ONE engine; nothing in
        // this builder filters or re-buckets a bill.
        var report = Outstandings.Build(_company, asOf, scenario: null, ageingMethod: method, typeOfBills: typeOfBills,
            ageingPeriods: _ageingPeriods);
        var receivable = side == OutstandingsKind.Receivables;
        LoadBillLookups(BillWiseLedgers(receivable ? OutstandingKind.Receivable : OutstandingKind.Payable));
        // Wave 17 (mb): the Alt+F12 range and the F12 sorting. With no range the figures are the engine's own; with one,
        // the total and the buckets are taken over the bills listed, and the total says it is range filtered.
        var bills = Listed(receivable ? report.Receivables : report.Payables);
        var ageing = !_billRange.IsEmpty ? Outstandings.AgeingOf(bills, asOf, method, report.Windows)
            : receivable ? report.ReceivableAgeing : report.PayableAgeing;
        var total = new Money(bills.Sum(b => b.Pending.Amount));

        Title = receivable ? "Bills Receivable" : "Bills Payable";
        Subtitle = $"{CompanyName}  —  as at {FormatDate(asOf)}"
                 + (typeOfBills == TypeOfBills.OverdueBills ? "  —  Overdue Bills" : string.Empty)
                 + $"  —  {AgeingMethodLabel(method)}{BillRangeSuffix}";
        IsTwoColumn = false;

        var postDatedTotal = DrCrText(bills.Select(b =>
            _postDated.GetValueOrDefault(OutstandingsDisplay.KeyOf(b.LedgerId, b.Reference))));
        DeclareBillColumns(bills.Select(PostDatedText).Append(postDatedTotal), bills.Select(ForeignText));

        foreach (var b in bills)
        {
            var overdue = b.OverdueDays(asOf);
            // Wave 16 (lc): the row carries the bill's key, so Enter shows / hides its transaction details in place.
            PayrollRows.Add(KeyedAsBill(b, BillMatrixRow(false, column => column switch
            {
                BillColumn.Party => PartyName(b),
                BillColumn.Reference => Or(b.Reference),
                BillColumn.Date => FormatDate(b.Date),
                BillColumn.DueDate => FormatDate(b.DueDate),
                BillColumn.Original => IndianFormat.Amount(b.Original),
                BillColumn.Pending => IndianFormat.Amount(b.Pending),
                BillColumn.PostDated => PostDatedText(b),
                BillColumn.Foreign => ForeignText(b),
                // Blank rather than "0" on a bill that is not yet due: a literal zero in an "Overdue Days"
                // column reads as "due today and unpaid", which is a different fact from "not due yet".
                BillColumn.OverdueDays => overdue > 0 ? overdue.ToString(CultureInfo.InvariantCulture) : string.Empty,
                _ => Outstandings.BucketLabel(b, asOf, method, report.Windows),
            })));
        }

        // Census 11.13 (wave 9 review): under Type of Bills = Overdue Bills the total is the OVERDUE total, and the
        // row says so. The CSV carries no subtitle, so a bare "Total Receivable" there would read as the whole
        // receivable while it is only the overdue part. The label is the one Overdue Receivables / Payables uses.
        var totalLabel = RangedLabel(typeOfBills == TypeOfBills.OverdueBills
            ? (receivable ? "Total Overdue Receivables" : "Total Overdue Payables")
            : (receivable ? "Total Receivable" : "Total Payable"));
        PayrollRows.Add(BillMatrixRow(true, column => column switch
        {
            BillColumn.Party => totalLabel,
            BillColumn.Pending => IndianFormat.AmountAlways(total),
            BillColumn.PostDated => postDatedTotal,
            _ => string.Empty,
        }));

        // Second band — the ageing summary, with its OWN two columns.
        PayrollSection2Title = method == AgeingMethod.ByBillDate
            ? "Ageing Analysis (by bill date)"
            : "Ageing Analysis (by due date)";
        WideCol2("Ageing Bucket", WideNameWidth, false);
        WideCol2("Pending", WideMoneyWidth, true);
        foreach (var bucket in ageing)
            PayrollRows2.Add(new PayrollMatrixRowVm
            {
                Cells = new List<PayrollMatrixCellVm>
                {
                    WideCell2(0, bucket.Label),
                    WideCell2(1, IndianFormat.AmountAlways(bucket.Pending)),
                },
            });
        HasPayrollSection2 = PayrollRows2.Count > 0;

        MarkStatutoryFormEmpty(bills.Count == 0, !_billRange.IsEmpty ? NoBillsText : typeOfBills == TypeOfBills.OverdueBills
            ? (receivable ? "No overdue receivable bills as at this date." : "No overdue payable bills as at this date.")
            : (receivable ? "No pending receivables as at this date." : "No pending payables as at this date."));

        // The footnote says which basis the figures are on. It is not decoration: the reference product lets an
        // operator switch the basis on F6, so a reader arriving from it will reasonably assume a basis was
        // chosen. Saying which one is what stops a by-due-date bucket being read as a by-bill-date one.
        Footnote((method == AgeingMethod.ByBillDate
            ? "Ageing is measured from each bill's BILL date (F6: Ageing by Bill Date). The Overdue Days column is "
              + "still counted from the due date."
            : "Ageing is measured from each bill's DUE date (F6: Ageing by Due Date). A bill's due date is its own "
              + "credit period when one was entered on the reference, else the party ledger's default credit "
              + "period, else the bill date. Press F6 for Ageing by Bill Date.")
            // IV-305: say when the windows are the operator's, so a printed page is not read as the default set.
            + (_ageingPeriods is null ? string.Empty : " The ageing windows were set on F6 (ageing criteria)."));
        if (!_billRange.IsEmpty)
            Footnote("Only the bills in the Alt+F12 range are listed, totalled and aged. " + DescribeRange(_billRange) + ".");
        Footnote(OtherPostDatedNote(bills));
    }

    // --------------------------------------------------------------- 11.9 Ledger / Group Outstandings (wave 15, kd)

    /// <summary>The ageing heading row of the two scoped outstandings views: the basis in the vendor's words, and a
    /// note when the windows are the operator's F6 criteria — the CSV carries no subtitle, so the row says it.</summary>
    private ReportRow AgeingHeading(AgeingMethod method) => new()
    {
        Particulars = AgeingMethodLabel(method)
            + (_ageingPeriods is null ? string.Empty : "  (windows set on F6)"),
        IsHeader = true,
        IsTwoColumn = true,
    };

    /// <summary>
    /// The guard the two scoped outstandings views run under. The bill engine throws on a malformed book (a party
    /// ledger whose group is gone, refused ageing windows), and Show() has no handler of its own, so an exception
    /// escaping here would take the shell down; Receivables / Payables are guarded by <see cref="RunStatutoryForm"/>
    /// for the same reason. That guard's note lives in the payroll matrix panel, which a two-column report does not
    /// show, so the failure is written as a row of THIS report instead — never mistakable for "nothing outstanding".
    /// </summary>
    private void RunScopedOutstandings(Action build)
    {
        try
        {
            build();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Rows.Add(new ReportRow { Particulars = "This report could not be built: " + ex.Message, IsHeader = true });
        }
    }

    /// <summary>
    /// Census 11.9 — <b>Ledger Outstandings</b> of the scoped ledger (<see cref="PartyOutstandings.BuildLedger"/>).
    /// One row per open bill (bill date and reference; opening amount, due date, overdue days and the bill's ageing
    /// window beside it; the pending amount in the ledger's natural Debit / Credit column), an <b>On Account</b> row
    /// for the closing money no bill carries, the total — which IS the ledger's closing balance — and the ageing of
    /// the bills under the F6 basis and windows.
    ///
    /// <para>Vendor (TallyPrime, help.tallysolutions.com/tally-prime/analysis-verification/outstandings-tally/, by
    /// content 2026-12-03): the report <i>"displays the details of the Bill-wise and On Account transactions"</i>
    /// and lists Date, Ref No./On Account, Opening Amount, Pending Amount, Due On and Overdue by days. Those six facts
    /// are on every bill row; laying them out as one label plus a Dr/Cr money column, rather than six grid columns,
    /// is ours (IV-456).</para>
    /// </summary>
    private void BuildLedgerOutstandings()
    {
        IsTwoColumn = true;
        if (_company.FindLedger(_scopeMasterId) is null)
        {
            Title = "Ledger Outstandings";
            Subtitle = CompanyName;
            Rows.Add(new ReportRow { Particulars = "Choose a ledger to view its outstandings.", IsHeader = true });
            return;
        }

        var asOf = _asOf;
        var method = _ageingMethod;
        var lo = PartyOutstandings.BuildLedger(_company, _scopeMasterId, asOf, method, _ageingPeriods);
        var debitSide = lo.Kind == OutstandingKind.Receivable;
        // RULING 18: the heading carries a ledger name the user typed — print it verbatim.
        Title = $"Ledger Outstandings — {PartyName(lo.LedgerId, lo.LedgerName)}";
        TitleCarriesMasterName = true;
        Subtitle = $"{CompanyName}  —  as at {FormatDate(asOf)}  —  {AgeingMethodLabel(method)}{BillRangeSuffix}";
        LoadBillLookups(new[] { lo.LedgerId });

        var bills = Listed(OfType(lo.Bills));
        foreach (var b in bills) Rows.Add(TwoColumnBillRow(b, lo.Windows, nameParty: false));

        // Wave 17 (mb): a range (Alt+F12) or Overdue Bills (F12) lists part of the money, so the On Account row and the
        // ledger's closing do not belong to the view; its total is the listed bills' own and says so.
        if (ListsPartOfTheBills)
        {
            if (bills.Count == 0)
            {
                Rows.Add(new ReportRow { Particulars = NoBillsText, IsHeader = true });
                AddPostDatedNotes(bills);
                return;
            }
            var part = LedgerBalance.FromSigned(bills.Sum(b => b.SignedPending));
            Rows.Add(ReportRow.DrCrTotal(PartTotalLabel,
                part.Side == DrCr.Debit ? part.Amount : Money.Zero,
                part.Side == DrCr.Credit ? part.Amount : Money.Zero));
            AddPostDatedNotes(bills);
            AddTwoSidedAgeing(method, AgeingOfSide(bills, DrCr.Debit, method, lo.Windows),
                AgeingOfSide(bills, DrCr.Credit, method, lo.Windows));
            return;
        }

        if (lo.SignedOnAccount != 0m) Rows.Add(OnAccountRow(lo.LedgerId, lo.SignedOnAccount, party: null));

        if (lo.Bills.Count == 0 && lo.SignedOnAccount == 0m)
        {
            Rows.Add(new ReportRow { Particulars = "Nothing outstanding on this ledger as at this date.", IsHeader = true });
            AddPostDatedNotes(bills);
            return;
        }

        var total = lo.Total;
        Rows.Add(ReportRow.DrCrTotal("Total",
            total.Side == DrCr.Debit ? total.Amount : Money.Zero,
            total.Side == DrCr.Credit ? total.Amount : Money.Zero));
        AddPostDatedNotes(bills);

        Rows.Add(AgeingHeading(method));
        // The natural-side bills age in the ledger's own column; when any bill sits on the OPPOSITE side (a named
        // Advance, an over-settled bill) the other column carries their ageing, bucket for bucket (IV-454).
        var anyOpposite = lo.Bills.Any(b => b.OppositeSide);
        for (var i = 0; i < lo.Ageing.Count; i++)
        {
            var amount = IndianFormat.AmountAlways(lo.Ageing[i].Pending);
            var other = anyOpposite ? IndianFormat.AmountAlways(lo.OppositeAgeing[i].Pending) : string.Empty;
            Rows.Add(new ReportRow
            {
                Particulars = lo.Ageing[i].Label,
                Debit = debitSide ? amount : other,
                Credit = debitSide ? other : amount,
                IsTwoColumn = true,
                Indent = 18,
            });
        }
    }

    /// <summary>
    /// Census 11.9 — <b>Group Outstandings</b> of the scoped group (<see cref="PartyOutstandings.BuildGroup"/>): one
    /// row per ledger under it with its closing in the Debit (receivable) or Credit (payable) column — the vendor's
    /// own reading of the two columns — its open-bill count and overdue part; the total; and the ageing of every
    /// open bill under the group by the side its money sits on (receivable bills in Debit, payable bills and a
    /// debtor's advance in Credit — IV-454). Enter on a ledger opens its Ledger
    /// Outstandings.
    /// </summary>
    private void BuildGroupOutstandings()
    {
        IsTwoColumn = true;
        if (_company.FindGroup(_scopeMasterId) is null)
        {
            Title = "Group Outstandings";
            Subtitle = CompanyName;
            Rows.Add(new ReportRow { Particulars = "Choose a group to view its outstandings.", IsHeader = true });
            return;
        }

        var asOf = _asOf;
        var method = _ageingMethod;
        var go = PartyOutstandings.BuildGroup(_company, _scopeMasterId, asOf, method, _ageingPeriods);
        Title = $"Group Outstandings — {go.GroupName}";
        TitleCarriesMasterName = true;
        Subtitle = $"{CompanyName}  —  as at {FormatDate(asOf)}"
                 + (_groupBillWise ? "  —  Bill-wise" : string.Empty)
                 + (_groupBillWise && _typeOfBills == TypeOfBills.OverdueBills ? "  —  Overdue Bills" : string.Empty)
                 + $"  —  {AgeingMethodLabel(method)}{BillRangeSuffix}";
        LoadBillLookups(_company.Ledgers.Where(l => ClassificationRules.LedgerIsUnderGroup(l, go.GroupId, _company))
            .Select(l => l.Id));
        if (_groupBillWise)
        {
            BuildGroupBillWise(go);
            return;
        }

        // Wave 17 (mb): on this level the Alt+F12 range and the F12 sorting act on whole ledgers (name, closing).
        IEnumerable<GroupOutstandingsRow> kept = go.Rows;
        if (!_billRange.IsEmpty) kept = kept.Where(r => _billRange.KeepsLedgerRow(r, _company.FindLedger(r.LedgerId)));
        kept = _billConfig.Sorting switch
        {
            BillSorting.AlphabeticalIncreasing => kept.OrderBy(r => PartyName(r.LedgerId, r.LedgerName), StringComparer.OrdinalIgnoreCase),
            BillSorting.AlphabeticalDecreasing => kept.OrderByDescending(r => PartyName(r.LedgerId, r.LedgerName), StringComparer.OrdinalIgnoreCase),
            BillSorting.AmountIncreasing => kept.OrderBy(r => Math.Abs(r.SignedClosing)),
            BillSorting.AmountDecreasing => kept.OrderByDescending(r => Math.Abs(r.SignedClosing)),
            _ => kept,
        };
        var rows = kept.ToList();

        foreach (var r in rows)
        {
            var closing = r.Closing;
            var bills = r.OpenBillCount == 0
                ? "no pending bills"
                : (r.OpenBillCount == 1 ? "1 pending bill" : $"{r.OpenBillCount.ToString(CultureInfo.InvariantCulture)} pending bills")
                  + (r.OverduePending.Amount > 0m ? $", {IndianFormat.AmountAlways(r.OverduePending)} overdue" : string.Empty);
            // Every post-dated rupee of the ledger, On Account included: the row is the whole ledger.
            var postDated = DrCrText(_postDated.Where(e => e.Key.LedgerId == r.LedgerId).Select(e => e.Value));
            Rows.Add(new ReportRow
            {
                Particulars = PartyName(r.LedgerId, r.LedgerName),
                Secondary = postDated.Length == 0 ? bills : $"post-dated {postDated}, {bills}",
                Debit = closing.Side == DrCr.Debit ? IndianFormat.Amount(closing.Amount) : string.Empty,
                Credit = closing.Side == DrCr.Credit ? IndianFormat.Amount(closing.Amount) : string.Empty,
                IsTwoColumn = true,
                DrillLedgerId = r.LedgerId,
            });
        }

        if (rows.Count == 0)
        {
            Rows.Add(new ReportRow
            {
                Particulars = _billRange.IsEmpty
                    ? "Nothing outstanding under this group as at this date."
                    : "No ledgers match the range filter (Alt+F12).",
                IsHeader = true,
            });
            AddPostDatedElsewhere();
            return;
        }

        Rows.Add(ReportRow.DrCrTotal(RangedLabel("Total"),
            new Money(rows.Where(r => r.SignedClosing > 0m).Sum(r => r.SignedClosing)),
            new Money(-rows.Where(r => r.SignedClosing < 0m).Sum(r => r.SignedClosing))));

        var listedIds = rows.Select(r => r.LedgerId).ToHashSet();
        AddPostDatedElsewhere();

        // Debit = the bills whose money sits on the debit side, Credit = the credit side (a debtor's advance lands in
        // Credit, beside the creditors' bills) — IV-454. Under a range, the bills of the listed ledgers only.
        var bandBills = go.Bills.Where(b => listedIds.Contains(b.LedgerId)).ToList();
        AddTwoSidedAgeing(method, AgeingOfSide(bandBills, DrCr.Debit, method, go.Windows),
            AgeingOfSide(bandBills, DrCr.Credit, method, go.Windows));

        // Also on an empty list: the post-dated money is then ALL of it, and the report would otherwise hide it.
        void AddPostDatedElsewhere()
        {
            var listed = rows.Select(r => r.LedgerId).ToHashSet();
            var elsewhere = DrCrText(_postDated.Where(e => !listed.Contains(e.Key.LedgerId)).Select(e => e.Value));
            if (elsewhere.Length > 0)
                Rows.Add(new ReportRow { Particulars = "Post-dated, on ledgers not listed above: " + elsewhere, IsHeader = true, IsTwoColumn = true });
        }
    }

    // --------------------------------------------------------------- 11.10 Cost Centre reports (three)

    /// <summary>Census 11.10 — <b>Category Summary</b>: the total allocated per cost category.</summary>
    private void BuildCostCategorySummary()
    {
        var (from, to) = WideMatrixPeriod();
        var report = CostReports.BuildCategorySummary(_company, from, to);

        Title = "Category Summary";
        Subtitle = $"{CompanyName}  —  {FormatDate(from)} to {FormatDate(to)}";
        IsTwoColumn = false;

        WideCol("Cost Category", WideNameWidth, false);
        WideCol("Total", WideMoneyWidth, true);

        if (CostCentresOff()) return;

        foreach (var cat in report.Categories)
            PayrollRows.Add(WideRow(false, cat.CategoryName, IndianFormat.Amount(cat.Total)));

        AddAllocatedTotalRow(report.GrandTotal, report.CategoryTotalsOverlap, totalColumn: 1,
            "Cost categories are parallel axes — an amount classified under more than one category appears in "
          + "full under each of them, so the category totals above overlap. This figure is the cost counted "
          + "once per entry line, not the sum of the rows above.");

        MarkStatutoryFormEmpty(report.Categories.Count == 0, "No cost allocations in this period.");
    }

    /// <summary>Census 11.10 — <b>Cost Centre Break-up</b>: each centre's own or rolled-up total, grouped by
    /// category and indented by depth. A parent shows its roll-up (own + descendants); a leaf shows its own.</summary>
    private void BuildCostCentreBreakupReport()
    {
        var (from, to) = WideMatrixPeriod();
        var report = CostReports.BuildCostCentreBreakup(_company, from, to);

        Title = "Cost Centre Break-up";
        Subtitle = $"{CompanyName}  —  {FormatDate(from)} to {FormatDate(to)}";
        IsTwoColumn = false;

        WideCol("Cost Centre", WideNameWidth, false);
        WideCol("Cost Category", WideRefWidth, false);
        WideCol("Own", WideMoneyWidth, true);
        WideCol("Rolled Up", WideMoneyWidth, true);

        if (CostCentresOff()) return;

        foreach (var line in report.Centres)
        {
            // 🔴 The depth is carried by INDENTING THE TEXT, not by a ReportRow.Indent the matrix cannot render.
            // The matrix draws a plain TextBlock per cell, so a nesting level expressed as a pixel margin would
            // simply vanish here and every child centre would read as a primary one.
            var label = line.Depth == 0 ? line.CentreName : new string(' ', line.Depth * 4) + line.CentreName;
            var category = _company.FindCostCategory(line.CategoryId)?.Name ?? "—";
            PayrollRows.Add(WideRow(false, label, category,
                IndianFormat.Amount(line.OwnTotal),
                IndianFormat.Amount(line.RolledUpTotal)));
        }

        // totalColumn 2 = "Own", NOT 3 = "Rolled Up". GrandTotal is the cost counted once per entry line, which
        // is what the Own column sums to; printing it under Rolled Up would assert a roll-up it is not.
        AddAllocatedTotalRow(report.GrandTotal, report.CategoryTotalsOverlap, totalColumn: 2,
            "Cost categories are parallel axes — an amount classified under more than one category is carried "
          + "in full by one centre in each of them, so the centre totals above overlap. This figure is the cost "
          + "counted once per entry line, not the sum of the rows above.");

        MarkStatutoryFormEmpty(report.Centres.Count == 0, "No cost centres defined.");
    }

    /// <summary>
    /// Census 11.10 — <b>Ledger Break-up</b>: per cost centre, the allocation split by the ledger the line posts to.
    ///
    /// <para>🔴 <b>THIS METHOD IS THE FIRST PRODUCTION CALLER <c>CostReports.BuildLedgerBreakup</c> HAS EVER
    /// HAD.</b> The engine was written, documented and unit-tested, and then cited by name in seven source
    /// comments across this repository as the canonical example of careful, correct-looking, UNREACHABLE code
    /// counted as delivered. It was never broken. It had no door. This is the door.</para>
    /// </summary>
    private void BuildCostCentreLedgerBreakup()
    {
        var (from, to) = WideMatrixPeriod();
        var report = CostReports.BuildLedgerBreakup(_company, from, to);

        Title = "Ledger Break-up";
        Subtitle = $"{CompanyName}  —  {FormatDate(from)} to {FormatDate(to)}";
        IsTwoColumn = false;

        WideCol("Cost Centre", WideNameWidth, false);
        WideCol("Ledger", WideNameWidth, false);
        WideCol("Amount", WideMoneyWidth, true);

        if (CostCentresOff()) return;

        // The engine returns rows already ordered by centre (company order) then ledger, so the centre name is
        // printed once per run and blanked on its continuation rows — the same reading the vendor's own
        // break-up gives, and it is what makes a 200-row report scannable.
        Guid lastCentre = Guid.Empty;
        foreach (var r in report.Rows)
        {
            var showCentre = r.CentreId != lastCentre;
            lastCentre = r.CentreId;
            PayrollRows.Add(WideRow(false,
                showCentre ? r.CentreName : string.Empty,
                r.LedgerName,
                IndianFormat.Amount(r.Total)));
        }

        AddAllocatedTotalRow(report.GrandTotal, report.CategoryTotalsOverlap, totalColumn: 2,
            "Cost categories are parallel axes — a line classified under more than one category produces one "
          + "(centre, ledger) row per axis, each carrying the whole amount, so the rows above overlap. This "
          + "figure is the cost counted once per entry line, not the sum of the rows above.");

        MarkStatutoryFormEmpty(report.Rows.Count == 0, "No cost allocations in this period.");
    }

    /// <summary>
    /// Census 11.10 — <b>Cost Centre Monthly Summary</b>: for the picked centre, a row per month with that
    /// month's expense (Dr) and income (Cr) allocation in the two amount columns and the cumulative closing in
    /// the secondary cell. The census recorded this level as absent "because that primitive does not exist
    /// (T1-32)"; <see cref="CostCentreMonthlySummary"/> is that primitive and this is its door.
    ///
    /// <para><b>Vendor-attested</b> at
    /// <c>help.tallysolutions.com/tally-prime/financial-controlling/cost-centre-or-profit-centre-tally/</c>
    /// (by content, 2026-10-13): <i>"You can view the monthly breakup of income and expense details along with
    /// the closing balance for the selected Cost Centre."</i></para>
    ///
    /// <para>🔴 <b>THE MONTH ROWS CARRY NO DRILL TARGET, DELIBERATELY.</b> The vendor's next level is
    /// <i>"Select the required month and press Enter , to view the Cost Centre Vouchers report"</i> — and this
    /// product has no Cost Centre Vouchers report. Pointing Enter at the Day Book or at a ledger book instead
    /// would send the operator somewhere the vendor does not, and would be inventing. Row 11.10 stays PARTIAL on
    /// that clause; see the engine's own note.</para>
    ///
    /// <para>🔴 <b>The <see cref="CostCentresOff"/> refusal above is a MATRIX refusal and is NOT reusable here.</b>
    /// It calls <c>MarkStatutoryFormEmpty</c>, which drives the wide matrix's empty state — on the Dr/Cr grid it
    /// would set a flag nothing renders and the report would come out blank with no explanation. So the F11
    /// refusal is spelled out on this grid's own rows, carrying the same sentence the matrix reports show.</para>
    /// </summary>
    private void BuildCostCentreMonthlySummary()
    {
        var period = StatementPeriod;
        IsTwoColumn = true;

        var centreId = SelectedCostCentre?.CentreId ?? Guid.Empty;

        if (!_company.EnableCostCentres)
        {
            Title = "Cost Centre Monthly Summary";
            Subtitle = CompanyName;
            Rows.Add(new ReportRow
            {
                Particulars = "Cost Centres are not enabled for this company (F11 → Accounting → Enable Cost Centres).",
                IsHeader = true,
            });
            return;
        }

        if (_company.FindCostCentre(centreId) is null)
        {
            Title = "Cost Centre Monthly Summary";
            Subtitle = CompanyName;
            Rows.Add(new ReportRow
            {
                Particulars = _company.CostCentres.Count == 0
                    ? "No cost centres defined. Create one first (Create → Cost Centre)."
                    : "Choose a cost centre.",
                IsHeader = true,
            });
            return;
        }

        var ms = CostCentreMonthlySummary.Build(_company, centreId, period.From, period.To);
        // 🔴 RULING 18: the heading carries a COST CENTRE MASTER NAME the user typed — a branch, department,
        // project or employee name. Flag it so the PDF and all four tabular formats print it verbatim instead of
        // scrubbing a vendor token out of a real centre's name. Same seam as the Ledger / Group summaries.
        Title = $"Cost Centre Monthly Summary — {ms.CentreName}";
        TitleCarriesMasterName = true;
        Subtitle = $"{CompanyName}  —  for the period {FormatDate(period.From)} to {FormatDate(period.To)}";

        Rows.Add(new ReportRow
        {
            Particulars = "Opening Balance",
            Secondary = $"{IndianFormat.Amount(ms.OpeningAmount)} {SideLabel(ms.OpeningSide)}",
            IsHeader = true,
        });

        foreach (var r in ms.Rows)
            Rows.Add(new ReportRow
            {
                Particulars = r.Month.Label,
                Secondary = $"closing {IndianFormat.Amount(r.ClosingAmount)} {SideLabel(r.ClosingSide)}",
                Debit = IndianFormat.Amount(r.Debit),
                Credit = IndianFormat.Amount(r.Credit),
                IsTwoColumn = true,
            });

        Rows.Add(new ReportRow
        {
            Particulars = "Closing Balance",
            Secondary = $"{IndianFormat.AmountAlways(ms.ClosingAmount)} {SideLabel(ms.ClosingSide)}",
            IsTotal = true,
        });
    }

    /// <summary>
    /// The footing row the three cost reports share (spec §4.2 rule C-27). The relabel and the note are driven
    /// by whether the rows above ACTUALLY overlap, never by whether a line happens to name two categories —
    /// a legacy partition book carries ₹3,000.19 Branch + ₹2,000.18 Department on a ₹5,000.37 line, its rows
    /// add to the total exactly, and relabelling it would be an unexplained change to a figure that is simply
    /// a column sum. Carried over verbatim in intent from <c>CostReportsViewModel.AddAllocatedTotal</c>.
    ///
    /// <para>🔴 <paramml name="totalColumn"/> IS NOT A CONVENIENCE — IT IS WHICH HEADING THE FIGURE PRINTS
    /// UNDER, AND THE OBVIOUS DEFAULT IS WRONG ON ONE OF THE THREE REPORTS. The old page had a single Amount
    /// column so the question could not arise; the matrix reports have several. Footing "last column" would put
    /// the Cost Centre Break-up's grand total under <b>Rolled Up</b>, and the grand total is expressly NOT a
    /// roll-up — it is the cost counted once per entry line, which is what the <b>Own</b> column sums to
    /// (<c>CostCentreBreakupReport.GrandTotal</c> says so in as many words). A reader would have taken a
    /// correct number to mean something it does not. Each caller names its own column.</para>
    /// </summary>
    private void AddAllocatedTotalRow(Money total, bool rowsOverlap, int totalColumn, string note)
    {
        var columns = PayrollColumns.ToList();
        var cells = new List<PayrollMatrixCellVm>(columns.Count);
        for (int i = 0; i < columns.Count; i++)
        {
            var text = i == 0
                ? (rowsOverlap ? "Total Cost Allocated" : "Grand Total")
                : i == totalColumn ? IndianFormat.AmountAlways(total) : string.Empty;
            cells.Add(PayCell(text, columns[i].Width, columns[i].IsNumeric));
        }
        PayrollRows.Add(new PayrollMatrixRowVm { IsTotal = true, Cells = cells });
        if (rowsOverlap) Footnote(note);
    }

    // --------------------------------------------------------------- 11.11 Budget Variance

    /// <summary>
    /// Census 11.11 — <b>Budget Variance</b>: per budget line, Budget / Actual / Variance and the variance
    /// percentage, over each budget's own period.
    ///
    /// <para>🔴 <b>THIS IS A LABELLED DIVERGENCE, NOT A CLONE.</b> The vendor has no dedicated Budget Variance
    /// screen at all: budget comparison there is <b>F10 (Budget Variance)</b> taken ON Trial Balance, Group
    /// Summary or a Monthly Summary, which adds a budget column beside the actuals. Verified by content at
    /// help.tallysolutions.com/budgets-tally/ ("Create, Alter, and Delete Budgets in TallyPrime"), which states
    /// it in as many words: <i>"Press F10 (Budget Variance) &gt; select the budget from the List of Budgets"</i>.
    /// Moving our page onto ReportKind gives it the six report gestures it never had; it does NOT make the
    /// surface vendor-shaped, and row 11.11 must not be graded as though it did.</para>
    ///
    /// <para>🔴 <b>THIS COMMENT PREVIOUSLY SHIPPED A FABRICATED CITATION AND THE WRONG CHORD, AND THE WAVE WAS
    /// WITHHELD FOR IT.</b> It cited <c>.../accounting-masters/budgets-controls-tally/</c>, which returns
    /// <b>HTTP 404</b> — it does not exist and never attested anything — and it named the chord <i>Alt+B</i>,
    /// which is the Tally.ERP 9-era button superseded by F10 in TallyPrime (the same correction is recorded at
    /// the <see cref="ReportKind.BudgetVariance"/> declaration). Both are fixed above against a page that was
    /// opened and read. This is the identical R7 failure already stripped once from <c>SeedTdsTcsRates.cs</c>,
    /// and it is the most serious defect class on this project because it makes the product LOOK verified when
    /// it is not. A claim that cannot be grounded is DELETED, never softened and never re-pointed at a
    /// plausible-looking URL.</para>
    ///
    /// <para>Every budget is printed as its own section rather than one being chosen from a picker. The old page
    /// had a single-budget dropdown; a dropdown is a control the matrix surface has no slot for, and the choice
    /// here was between inventing one and printing the superset. The superset is what an operator can actually
    /// print and export in one gesture, and no information is lost by it.</para>
    /// </summary>
    private void BuildBudgetVarianceReport()
    {
        Title = "Budget Variance";
        Subtitle = $"{CompanyName}  —  {_company.Budgets.Count} budget(s)";
        IsTwoColumn = false;

        WideCol("Target", WideNameWidth, false);
        WideCol("Type", WideRefWidth, false);
        WideCol("Budget", WideMoneyWidth, true);
        WideCol("Actual", WideMoneyWidth, true);
        WideCol("Variance", WideMoneyWidth, true);
        WideCol("Variance %", WideDaysWidth, true);

        var any = false;
        foreach (var budget in _company.Budgets.OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase))
        {
            var report = BudgetVarianceReport.Build(_company, budget);
            any = true;

            // The budget's name and window as a spanning heading row. IsTotal bolds it, which is the only
            // emphasis the matrix template offers — it has no separate header-row treatment.
            PayrollRows.Add(WideRow(true,
                $"{report.BudgetName}  ({FormatDate(report.PeriodFrom)} to {FormatDate(report.PeriodTo)})",
                string.Empty, string.Empty, string.Empty, string.Empty, string.Empty));

            decimal totalBudget = 0m, totalActual = 0m;
            foreach (var line in report.Lines)
            {
                totalBudget += line.Budget.Amount;
                totalActual += line.Actual.Amount;
                PayrollRows.Add(WideRow(false,
                    $"    {line.TargetName} ({line.TargetKindLabel})",   // v67 (census 2.9)
                    BudgetMasterViewModel.TypeLabel(line.Type),
                    IndianFormat.AmountAlways(line.Budget),
                    IndianFormat.AmountAlways(line.Actual),
                    SignedVariance(line.Variance.Amount),
                    SignedVariancePercent(line.VariancePercent)));
            }

            if (report.Lines.Count == 0)
            {
                PayrollRows.Add(WideRow(false, "    This budget has no lines.",
                    string.Empty, string.Empty, string.Empty, string.Empty, string.Empty));
                continue;
            }

            var totalVar = totalActual - totalBudget;
            decimal? totalPct = totalBudget == 0m ? null : totalVar / totalBudget * 100m;
            PayrollRows.Add(WideRow(true, "    Total", string.Empty,
                IndianFormat.AmountAlways(totalBudget),
                IndianFormat.AmountAlways(totalActual),
                SignedVariance(totalVar),
                SignedVariancePercent(totalPct)));
        }

        MarkStatutoryFormEmpty(!any,
            "No budgets defined. Create one under Masters → Create → Budget, then return to this report.");
    }

    /// <summary>A signed variance figure ("+6,000.00" / "−1,000.00") so over/under reads at a glance. Carried
    /// over from <c>BudgetVarianceViewModel.SignedAmount</c> — a bare negative on a variance column does not
    /// say which side of the budget the target landed on.</summary>
    private static string SignedVariance(decimal value)
    {
        var magnitude = IndianFormat.AmountAlways(Math.Abs(value));
        return value > 0m ? $"+{magnitude}" : value < 0m ? $"−{magnitude}" : magnitude;
    }

    /// <summary>The signed variance percentage, or an em dash when the budget is zero (percentage undefined —
    /// printing "0.0%" there would assert the target hit its budget exactly).</summary>
    private static string SignedVariancePercent(decimal? pct)
    {
        if (pct is not { } p) return "—";
        var magnitude = Math.Abs(p).ToString("0.0", CultureInfo.InvariantCulture);
        return p > 0m ? $"+{magnitude}%" : p < 0m ? $"−{magnitude}%" : $"{magnitude}%";
    }

    // --------------------------------------------------------------- 7.13 Gratuity Provision register

    /// <summary>
    /// Census 7.13 — the <b>Gratuity Provision</b> register as at the report date (Payment of Gratuity Act 1972).
    /// Per employee: join date, completed years (with the ≥6-month round-up), vested flag, the Basic + DA wage
    /// base and the accrued provision; then the total liability, the prior POSTED provision balance and the
    /// delta still to post.
    ///
    /// <para>The as-on date is the report's own as-of (F2 / Alt+F2), replacing the page's bespoke financial-year
    /// + month-end dropdowns. That is not a reduction: the old pair could only express the twelve month-ends of
    /// three financial years, and F2 expresses any date including all of those.</para>
    ///
    /// <para>The prior balance and the delta ride in the second band, not as extra columns, because they are
    /// facts about the COMPANY as at the date, not about any employee — putting them in the employee grid would
    /// print a company-level figure under a per-member heading.</para>
    /// </summary>
    private void BuildGratuityProvisionRegister()
    {
        var asOn = _asOf;
        Title = "Gratuity Provision Register";
        IsTwoColumn = false;

        var cap = _company.GratuityConfig is { } cfg ? cfg.CapAmount.Amount : GratuityConfig.DefaultCapAmount;
        Subtitle = $"{CompanyName}  —  Provision as-on {FormatDate(asOn)}  ·  Cap ₹{IndianFormat.RupeesAlways(cap)}";

        WideCol("Employee", WideNameWidth, false);
        WideCol("Emp. No.", WideRefWidth, false);
        WideCol("Date of Joining", WideDateWidth, false);
        WideCol("Completed Years", WideDaysWidth, true);
        WideCol("Vested", WideDaysWidth, false);
        WideCol("Basic + DA", WideMoneyWidth, true);
        WideCol("Accrued Gratuity", WideMoneyWidth, true);

        // 🔴 BOTH HALVES OF THE ER-13 GATE, NOT ONE. This builder checked the enrolment only, so on a company
        // whose Payroll Statutory master switch had been turned off it still rendered every employee's wage
        // base and accrued liability — OnPayrollStatutoryEnabledChanged clears the flag and LEAVES
        // GratuityConfig in place, so that state is one F11 tick away on any company that ever enrolled. The
        // shell gates the doors (ReportKindIsPermitted); this is the projection refusing on its own account,
        // because a report builder that only degrades when its OPENER remembers to ask is a gate with a
        // sell-by date.
        if (_company is not { PayrollStatutoryEnabled: true })
        {
            MarkStatutoryFormEmpty(true,
                "Payroll Statutory is not enabled for this company (F11 → Payroll Statutory).");
            return;
        }
        if (_company.GratuityConfig is null)
        {
            MarkStatutoryFormEmpty(true,
                "Gratuity is not enabled for this company (F11 → Payroll Statutory → Gratuity).");
            return;
        }

        var employeeIds = _company.Employees.Select(e => e.Id).ToList();
        var register = GratuityProvisionRegister.Build(_company, employeeIds, asOn);

        foreach (var r in register.Rows)
            PayrollRows.Add(WideRow(false,
                r.EmployeeName,
                Or(r.EmployeeNumber),
                r.DateOfJoining is { } d ? FormatDate(d) : "—",
                r.CompletedYears.ToString(CultureInfo.InvariantCulture),
                r.Vested ? "Yes" : "No",
                IndianFormat.RupeesAlways(r.BasicPlusDa),
                IndianFormat.RupeesAlways(r.AccruedGratuity)));

        PayrollRows.Add(WideRow(true, "Total Liability",
            string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
            IndianFormat.RupeesAlways(register.TotalLiability)));

        // Prior provision INCLUSIVE of a voucher already dated on-or-before the as-on date
        // (PriorGratuityProvisionBalance is strictly-before, so pass as-on + 1 day). This is what makes the
        // displayed delta fall to ₹0 once this period-end's provision has been posted, so the register never
        // invites a duplicate post — the same argument the page it replaces made, and dropping the +1 day here
        // would silently re-open that hole.
        var prior = (long)Math.Round(
            new PayrollVoucherService(_company).PriorGratuityProvisionBalance(asOn.AddDays(1)).Amount,
            0, MidpointRounding.AwayFromZero);
        var delta = register.TotalLiability - prior;

        PayrollSection2Title = "Provision Movement";
        WideCol2("Particulars", WideNameWidth, false);
        WideCol2("Amount", WideMoneyWidth, true);
        AddGratuityMovementRow("Accrued liability as-on this date", register.TotalLiability);
        AddGratuityMovementRow("Less: provision already posted", prior);
        AddGratuityMovementRow("Delta still to post", delta);
        HasPayrollSection2 = true;

        MarkStatutoryFormEmpty(register.Rows.Count == 0,
            "No active employees to provision as-on this date.");
    }

    private void AddGratuityMovementRow(string label, long amount)
    {
        var magnitude = IndianFormat.RupeesAlways(Math.Abs(amount));
        PayrollRows2.Add(new PayrollMatrixRowVm
        {
            Cells = new List<PayrollMatrixCellVm>
            {
                WideCell2(0, label),
                WideCell2(1, amount < 0 ? "−" + magnitude : magnitude),
            },
        });
    }

    // --------------------------------------------------------------- 7.14 Statutory Bonus register

    /// <summary>
    /// Census 7.14 — the <b>Statutory Bonus</b> register for the accounting year containing the report date
    /// (Payment of Bonus Act 1965). Per employee: eligibility (≥ 30 days worked), the actual monthly Basic + DA,
    /// the §12-capped base, the applied 8.33%–20% rate and the annual bonus. A member drawing Basic + DA above
    /// ₹21,000 is excluded from the register entirely, per the Act — that is the engine's rule, not a filter
    /// applied here.
    ///
    /// <para>🔴 <b>A14 STILL OWES THIS ROW ONE COMPARISON AND THIS RE-HOME DOES NOT DISCHARGE IT.</b> The
    /// vendor's own payroll FAQ (help.tallysolutions.com/tally-prime/payroll/payroll-faq/) describes bonus as an
    /// accumulate-monthly-pay-at-year-end construction rather than as a first-class register, so WHAT OUR
    /// REGISTER IS may itself be partly ours. Row 7.14 must not be graded COMPLETE on the strength of this
    /// surface change.</para>
    /// </summary>
    private void BuildBonusRegister()
    {
        Title = "Statutory Bonus Register";
        IsTwoColumn = false;

        // The accounting year CONTAINING the report date, snapped to the company's own financial-year start
        // month — not simply _asOf.Year, which would put a 15-Feb-2027 as-of into the wrong year for an
        // April-start book (Feb 2027 belongs to the 2026-27 year, not 2027-28).
        var asOf = _asOf;
        var fyMonth = _company.FinancialYearStart.Month;
        var startYear = asOf.Month >= fyMonth ? asOf.Year : asOf.Year - 1;
        var fyStart = new DateOnly(startYear, fyMonth, 1);
        var fyEnd = fyStart.AddYears(1).AddDays(-1);

        var rate = _company.BonusConfig is { } cfg
            ? (cfg.RateBasisPoints / 100m).ToString("0.##", CultureInfo.InvariantCulture) + "%"
            : "—";
        Subtitle = $"{CompanyName}  —  Accounting year {FormatDate(fyStart)} to {FormatDate(fyEnd)}  ·  Rate {rate}";

        WideCol("Employee", WideNameWidth, false);
        WideCol("Emp. No.", WideRefWidth, false);
        WideCol("Eligible", WideDaysWidth, false);
        WideCol("Actual Basic + DA", WideMoneyWidth, true);
        WideCol("Capped Base", WideMoneyWidth, true);
        WideCol("Rate", WideDaysWidth, true);
        WideCol("Annual Bonus", WideMoneyWidth, true);

        // Both halves of the ER-13 gate — see the identical block in BuildGratuityProvisionRegister for why the
        // master switch is checked separately from the enrolment. Read-only here, so the saved-view door
        // exposed data rather than writing; that is a smaller defect, not a different one.
        if (_company is not { PayrollStatutoryEnabled: true })
        {
            MarkStatutoryFormEmpty(true,
                "Payroll Statutory is not enabled for this company (F11 → Payroll Statutory).");
            return;
        }
        if (_company.BonusConfig is null)
        {
            MarkStatutoryFormEmpty(true,
                "Statutory Bonus is not enabled for this company (F11 → Payroll Statutory → Bonus).");
            return;
        }

        var employeeIds = _company.Employees.Select(e => e.Id).ToList();
        var register = BonusRegister.Build(_company, employeeIds, fyStart);

        foreach (var r in register.Rows)
            PayrollRows.Add(WideRow(false,
                r.EmployeeName,
                Or(r.EmployeeNumber),
                r.Eligible ? "Yes" : "No",
                IndianFormat.RupeesAlways(r.ActualBasicDa),
                IndianFormat.RupeesAlways(r.CappedBase),
                r.RatePercent.ToString("0.##", CultureInfo.InvariantCulture) + "%",
                IndianFormat.RupeesAlways(r.AnnualBonus)));

        PayrollRows.Add(WideRow(true, "Total Bonus",
            string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
            IndianFormat.RupeesAlways(register.TotalBonus)));

        MarkStatutoryFormEmpty(register.Rows.Count == 0,
            "No bonus-eligible employees this year (within the ₹21,000 wage ceiling).");
    }

    // ======================================================= W-Y4: three further re-homes (census 11.11 + area 6)
    //
    // NOT ONE FIGURE IN THIS REGION IS NEW — the same sentence the W-V2 banner opens with, and for the same
    // reason. Apex.Ledger.Reports.InterestCalculation, ChallanReconciliation and TcsChallanReconciliation are all
    // pure, all already unit-tested, and all were already being projected correctly by a page. What the pages
    // lacked was a SURFACE: a page Screen leaves the shell's report context null, so Ctrl+P, Ctrl+E, F2/Alt+F2,
    // the F12 period, Alt+F12 and Alt+K are off on all three at once.
    //
    // 🔴 THE HONEST COUNT OF WHAT ARRIVES IS THE SAME FOUR AND A HALF THE W-V2 BANNER DERIVES, AND ONE THING
    // LEAVES. Arriving: Ctrl+P print, Ctrl+E export, F2/Alt+F2 period and Alt+K saved views in full, plus the
    // PERIOD half of F12; the three F12 display knobs are correctly hidden on these kinds (they are not in
    // SupportsHideZeroBalances or its two siblings, whose lists are the kinds whose BUILDERS read each knob) and
    // Alt+F12 says out loud that it cannot act. Leaving: the two challan reconciliations' own Up/Down ROW
    // HIGHLIGHT. The matrix surface has no row-selection model — the same limitation the W-V2 Outstandings
    // re-home records for its spacebar multi-select — and on these two the highlight was decoration with no verb
    // behind it (no drill, no Enter, nothing read SelectedRow), so it is a cosmetic loss and not a capability one.
    // It is written down here rather than left for a reviewer to find.

    // --------------------------------------------------------------- 11.11 Interest Calculation

    /// <summary>
    /// Census 11.11 — <b>Interest Calculation</b> over the report window: per interest-enabled ledger (and per
    /// open bill where the ledger carries a post-due block) the principal and its side, the rate, the day count
    /// and the accrued interest, then the total.
    ///
    /// <para>🔴 <b>THE DEFAULT WINDOW IS BYTE-IDENTICAL TO THE PAGE'S, WHICH IS WHY THIS RE-HOME CHANGES NO
    /// SHIPPED FIGURE.</b> <c>InterestReportViewModel</c> computed its own window as books-begin → "the last
    /// voucher date, or the financial-year end when there are no vouchers". That is the same expression as this
    /// class's <see cref="ComputeAsOf"/>, which is what <c>_defaultAsOf</c> holds — so an operator who opens this
    /// report and touches nothing sees exactly the figures the page showed. The difference is that F2 and Alt+F2
    /// now MOVE the window, where on the page no keystroke could.</para>
    /// </summary>
    private void BuildInterestCalculationReport()
    {
        var (from, to) = WideMatrixPeriod();
        // 🔴 THE PAGE'S OWN CLAMP, CARRIED OVER RATHER THAN DROPPED. InterestReportViewModel ended with
        // `if (to < from) to = from;`, and InterestCalculation.Build THROWS on an inverted window. A default
        // window can invert on a book whose only voucher predates BooksBeginFrom, so without this the re-homed
        // report would meet RunStatutoryForm's catch and render an exception message where the page rendered an
        // empty accrual. An explicit Alt+F2 window cannot invert — ReportConfigViewModel.Apply refuses From > To
        // before calling SetPeriod — so this guard only ever fires on the derived default, which is exactly the
        // case the page guarded.
        if (to < from) to = from;
        Title = "Interest Calculation";
        IsTwoColumn = false;
        Subtitle = $"{CompanyName}  —  {FormatDate(from)} to {FormatDate(to)}";

        // Captions transcribed from the page's own colHdr headers (MainWindow.axaml, the
        // InterestReportViewModel DataTemplate): Ledger | Ref | Principal | Rate | Days | Interest. Not invented,
        // and not reworded — an operator comparing a printed copy against the screen they remember must read the
        // same words.
        WideCol("Ledger", WideNameWidth, false);
        WideCol("Ref", WideRefWidth, false);
        WideCol("Principal", WideMoneyWidth, true);
        WideCol("Rate", WideDaysWidth, true);
        WideCol("Days", WideDaysWidth, true);
        WideCol("Interest", WideMoneyWidth, true);

        var report = Apex.Ledger.Reports.InterestCalculation.Build(_company, from, to);

        foreach (var line in report.Lines)
            PayrollRows.Add(WideRow(false,
                line.LedgerName,
                // The page rendered a bill-less row's Ref as the EMPTY STRING, not as an em dash, and that is
                // carried over rather than tidied: Or() would put "—" in a cell the screen leaves blank, and the
                // export and the print both read these cells verbatim.
                line.BillReference ?? string.Empty,
                $"{IndianFormat.Amount(line.Principal)} {(line.PrincipalIsDebit ? "Dr" : "Cr")}",
                $"{line.RatePercent:0.##}%",
                line.Days.ToString(CultureInfo.InvariantCulture),
                IndianFormat.Amount(line.Interest)));

        PayrollRows.Add(WideRow(true, "Total Interest",
            string.Empty, string.Empty, string.Empty, string.Empty,
            IndianFormat.AmountAlways(report.TotalInterest)));

        MarkStatutoryFormEmpty(report.Lines.Count == 0,
            "No interest-enabled ledgers with an accruing balance in this period.");
    }

    // --------------------------------------------------- the two challan reconciliations (area 6)

    /// <summary>
    /// 🔴 <b>THE RECONCILIATION WINDOW, AND WHY IT IS NOT SIMPLY <see cref="WideMatrixPeriod"/>.</b>
    ///
    /// <para>Both challan reconciliation PAGES windowed themselves on the company's financial year
    /// (<c>FinancialYearStart</c> → +1 year −1 day) and offered no way to change it. The report surface's ordinary
    /// window is books-begin → as-of, which for a multi-year book is a DIFFERENT window and would silently
    /// restate a statutory reconciliation the moment it was re-homed. A reconciliation read over several years at
    /// once is not what either form is read for.</para>
    ///
    /// <para>So: an EXPLICIT Alt+F2 period is honoured verbatim — the operator asked for that window and the
    /// engine takes any window — and otherwise the window is the financial year CONTAINING the as-of date,
    /// snapped to the company's own financial-year start month. Both knobs therefore act: F2 moves the as-of and
    /// the reconciliation follows it into that year, Alt+F2 sets the window outright. The same
    /// snap-to-the-year-containing-the-date construction <see cref="BuildBonusRegister"/> already uses, and for
    /// the same reason — <c>_asOf.Year</c> alone puts a February as-of into the wrong year for an April-start
    /// book.</para>
    ///
    /// <para>⚠️ <b>The one default that differs from the page, stated rather than buried.</b> On a book whose
    /// last voucher falls OUTSIDE <c>Company.FinancialYearStart</c>'s own year, the page always showed
    /// <c>FinancialYearStart</c>'s year and this report shows the year the as-of lands in. That is deliberate (a
    /// report that ignores its own as-of has a dead F2) and it is the only figure difference this re-home
    /// introduces on either kind.</para>
    /// </summary>
    private (DateOnly From, DateOnly To) ChallanReconciliationWindow()
    {
        if (_options.Period is { } explicitWindow) return (explicitWindow.From, explicitWindow.To);

        var asOf = _asOf;
        var fyMonth = _company.FinancialYearStart.Month;
        var startYear = asOf.Month >= fyMonth ? asOf.Year : asOf.Year - 1;
        var fyStart = new DateOnly(startYear, fyMonth, 1);
        return (fyStart, fyStart.AddYears(1).AddDays(-1));
    }

    /// <summary>
    /// 🔴 <b>THE ANNUAL-RETURN WINDOW, AND WHY IT IS NOT <see cref="ChallanReconciliationWindow"/> EVEN THOUGH
    /// IT LOOKS LIKE IT. IT ALWAYS RETURNS A WHOLE FINANCIAL YEAR, AND AN EXPLICIT Alt+F2 WINDOW IS SNAPPED TO
    /// ONE RATHER THAN HONOURED VERBATIM.</b>
    ///
    /// <para><b>This is a measurement, not a preference.</b> <c>Gstr9.Build(company, fyFrom, fyTo)</c> takes
    /// <c>fyTo</c> and <b>does not use it for the body of the return</b>: it folds over
    /// <c>PeriodWindows(company, fyFrom)</c>, which is unconditionally twelve months (or four quarters)
    /// forward from <c>fyFrom</c>. So handing it a four-day window returns a <b>twelve-month</b> figure. On the
    /// shared surface that would have printed a full year's taxable value and tax under a subtitle reading
    /// <i>"1 Apr 2024 to 4 Apr 2024"</i> — a wrong figure under a right heading, on a filed statutory return,
    /// which is the single worst shape this codebase tracks. <c>Gstr9c</c> is worse again: its BOOKS side
    /// (<c>ProfitAndLoss</c> over <c>[fyFrom, fyTo]</c>) <i>does</i> honour the partial window while its RETURN
    /// side is the full year, so a partial window manufactures a spurious unreconciled difference on a
    /// reconciliation statement whose entire purpose is that the difference means something.</para>
    ///
    /// <para><b>So the knob is a YEAR picker, and the vendor's own instruction is exactly that:</b>
    /// <i>"Press F2 (Period) and set it to the relevant financial year."</i>
    /// (<c>help.tallysolutions.com/tally-prime/gstr-9-9c/file-gstr-9-tally/</c> and
    /// <c>help.tallysolutions.com/file-gstr-9c-tally/</c>, both opened by content 2026-10-18.) F2 moves the
    /// as-of and the return follows it into that year; Alt+F2 names the year through any window that STARTS in
    /// it. The anchor is the window's <b>From</b>, not its To, because a window the operator opened on 1 April
    /// names the year beginning there however far past the year end it runs.</para>
    ///
    /// <para>⚠️ <b>The subtitle therefore states the window actually projected, never the one requested</b>, so
    /// an operator can always see which year they are reading. That is asserted by the re-home's own tests; it
    /// is the clause that makes snapping honest rather than silent.</para>
    /// </summary>
    private (DateOnly From, DateOnly To) GstAnnualReturnWindow()
    {
        var anchor = _options.Period?.From ?? _asOf;
        var fyMonth = _company.FinancialYearStart.Month;
        var startYear = anchor.Month >= fyMonth ? anchor.Year : anchor.Year - 1;
        var fyStart = new DateOnly(startYear, fyMonth, 1);
        return (fyStart, fyStart.AddYears(1).AddDays(-1));
    }

    /// <summary>
    /// The <b>TDS Challan Reconciliation</b> (census area 6) — per income-tax section: tax deducted, tax deposited
    /// by ITNS-281 challan, whether the two tie, and the remaining payable; then the grand total.
    ///
    /// <para>🔴 <b>THE CASH-BASIS CAVEAT TRAVELS WITH IT, AND IT HAD TO.</b> The page carried that sentence into
    /// its export as a trailing row, and its own doc comment records why: without it a compliant
    /// deducted-in-March / deposited-in-April entry reads as an outstanding default. On the matrix surface it goes
    /// through <see cref="Footnote"/>, which is NOT a screen-only sink —
    /// <c>ReportTabularProjector.ProjectPayrollMatrix</c> and <c>ReportPrintProjector.ProjectPayrollMatrix</c>
    /// both append <see cref="PayrollFootnotes"/> to the document they build, so the caveat is on screen, in the
    /// spreadsheet and on the printed page exactly as before. (The footnote PANEL is gated on
    /// <c>IsPayrollMatrix</c>, which is precisely why <c>Footnote</c> was a dead knob for the exception registers
    /// and is a live one here.)</para>
    /// </summary>
    private void BuildTdsChallanReconciliationReport()
    {
        var (from, to) = ChallanReconciliationWindow();
        Title = "Challan Reconciliation";
        IsTwoColumn = false;
        Subtitle = $"{CompanyName}  —  FY {FormatDate(from)} to {FormatDate(to)}";

        // Captions from the page's own colHdr row: Section | (spacer) | Deducted | Deposited | Remaining | Status.
        // The blank spacer column is deliberately NOT reproduced — it exists to hold the page's matched/unmatched
        // tick glyph, it has no caption and no data, and a column captioned nothing is the defect the column band
        // exists to remove.
        WideCol("Section", WideNameWidth, false);
        WideCol("Deducted", WideMoneyWidth, true);
        WideCol("Deposited", WideMoneyWidth, true);
        WideCol("Remaining", WideMoneyWidth, true);
        WideCol("Status", WideRefWidth, false);

        var recon = Apex.Ledger.Reports.ChallanReconciliation.Build(_company, from, to);

        foreach (var s in recon.Sections)
            PayrollRows.Add(WideRow(false,
                s.Section,
                IndianFormat.AmountAlways(s.Deducted),
                IndianFormat.AmountAlways(s.Deposited),
                IndianFormat.AmountAlways(s.Remaining),
                s.IsMatched ? "Matched" : s.IsUnderpaid ? "Short" : "Excess"));

        // "Grand Total" verbatim from the page's export snapshot, not the page GRID's shorter "Total": the grid
        // label sat in a row whose other cells were the totals, and the export — the copy that leaves the
        // building — said "Grand Total". The document is what this row becomes.
        PayrollRows.Add(WideRow(true, "Grand Total",
            IndianFormat.AmountAlways(recon.TotalDeducted),
            IndianFormat.AmountAlways(recon.TotalDeposited),
            IndianFormat.AmountAlways(recon.TotalRemaining),
            string.Empty));

        Footnote(ChallanReconciliationViewModel.CashBasisNote);

        MarkStatutoryFormEmpty(recon.Sections.Count == 0, "No TDS deducted or deposited yet.");
    }

    /// <summary>
    /// The <b>TCS Challan Reconciliation</b> (census area 6) — the collector's mirror of
    /// <see cref="BuildTdsChallanReconciliationReport"/>, keyed by §206C collection code. Written as a mirror on
    /// purpose, for the reason the page it replaces gives: the two are read side by side at the same quarter-end,
    /// so the layouts must not diverge. Same five columns in the same order, same three money columns, same
    /// trailing Grand Total and same cash-basis footnote — only the first caption and the money verbs differ,
    /// because §206C <i>collects</i> where Chapter XVII-B <i>deducts</i>.
    /// </summary>
    private void BuildTcsChallanReconciliationReport()
    {
        var (from, to) = ChallanReconciliationWindow();
        Title = "TCS Challan Reconciliation";
        IsTwoColumn = false;
        Subtitle = $"{CompanyName}  —  FY {FormatDate(from)} to {FormatDate(to)}";

        WideCol("Code", WideNameWidth, false);
        WideCol("Collected", WideMoneyWidth, true);
        WideCol("Deposited", WideMoneyWidth, true);
        WideCol("Remaining", WideMoneyWidth, true);
        WideCol("Status", WideRefWidth, false);

        var recon = Apex.Ledger.Reports.TcsChallanReconciliation.Build(_company, from, to);

        foreach (var s in recon.Codes)
            PayrollRows.Add(WideRow(false,
                s.CollectionCode,
                IndianFormat.AmountAlways(s.Collected),
                IndianFormat.AmountAlways(s.Deposited),
                IndianFormat.AmountAlways(s.Remaining),
                s.IsMatched ? "Matched" : s.IsUnderpaid ? "Short" : "Excess"));

        PayrollRows.Add(WideRow(true, "Grand Total",
            IndianFormat.AmountAlways(recon.TotalCollected),
            IndianFormat.AmountAlways(recon.TotalDeposited),
            IndianFormat.AmountAlways(recon.TotalRemaining),
            string.Empty));

        Footnote(TcsChallanReconciliationViewModel.CashBasisNote);

        MarkStatutoryFormEmpty(recon.Codes.Count == 0, "No TCS collected or deposited yet.");
    }

    // ------------------------------------------------- W-BJ: the two annual GST returns (census 6.12)
    //
    // 🔴 NOT ONE FIGURE BELOW IS NEW, AND THAT IS THE POINT. Both projections already shipped, are already
    // unit-tested in Apex.Ledger, and were already EXPORTABLE and PRINTABLE from their dedicated page Screens
    // through IMasterListExportSource / TopMasterExportSource. What a page Screen leaves null is the shell's
    // REPORT CONTEXT, and that switches off F2 as-of, Alt+F2 period, the F12 configuration panel, Alt+F12
    // sort/filter, Ctrl+H (Change View) > Saved Views and the report's own Enter-drill — all at once.
    //
    // ⚠️ SO THE HONEST COUNT OF WHAT ARRIVES IS SMALLER THAN THE CENSUS'S SIX, AND IT IS STATED HERE RATHER
    // THAN LEFT TO BE DISCOVERED: print and export did NOT arrive, because they were never off. What arrives
    // is F2 / Alt+F2 in full, Ctrl+H saved views, the PERIOD half of F12, and Alt+F12 saying out loud that it
    // cannot act. What LEAVES is each page's own financial-year ComboBox — replaced by F2/Alt+F2, which is the
    // control the vendor documents for these two reports (see the ReportKind members' own citations).
    //
    // The label/amount column pair, every statutory table number and the three-lines-per-reconciliation rule
    // are TRANSCRIBED from each page's own ToMasterListSnapshot, not reworded: an operator comparing a printed
    // copy against the screen they remember, or against the portal they are keying, must read the same words.

    /// <summary>
    /// Census 6.12 — <b>Form GSTR-9</b>, the annual return, on the shared report surface. Band 1 carries Parts
    /// II–VI as Particulars / Amount; band 2 carries Table 17, the outward HSN summary, with its own columns so
    /// an HSN quantity never lands under a money heading.
    ///
    /// <para>🔴 <b>Why Table 17 is a SECOND BAND and not more rows in the first.</b> Its rows are identified by
    /// HSN, description, UQC and quantity and carry two money figures; folding them into a two-column
    /// label/amount grid is exactly the "wrong figure under a right heading" defect this file already records
    /// having shipped once. The page's export folded them into the label because a
    /// <see cref="MasterListSnapshot"/> has one numeric column to foot against; the matrix does not have that
    /// constraint, so the identity gets real columns here.</para>
    /// </summary>
    private void BuildGstr9AnnualReturn()
    {
        var (from, to) = GstAnnualReturnWindow();
        Title = "Form GSTR-9 — Annual Return";
        IsTwoColumn = false;

        WideCol("Particulars", WideNameWidth, false);
        WideCol("Amount", WideMoneyWidth, true);

        // 🔴 census 6.23 — NAMED. This call shipped unscoped, and on a multi-registration book
        // GstReportSupport.EnsureRegistrationScoped REFUSED it, so RunStatutoryForm replaced the whole annual
        // return with the refusal text: a hard stop, never a wrong figure. See GstScopedRegistrationId for why
        // the primary is the scope and why a single-registration book is byte-identical.
        var ret = Apex.Ledger.Reports.Gstr9.Build(_company, from, to, GstScopedRegistrationId);

        Subtitle = $"{CompanyName}  —  FY {FormatDate(from)} to {FormatDate(to)}  ·  "
                 + (string.IsNullOrWhiteSpace(ret.Gstin) ? "GSTIN —" : $"GSTIN {ret.Gstin}");

        // The narrowed scope is disclosed on the face of the report, never inferred from the subtitle's GSTIN.
        if (GstRegistrationScopeNote is { } scopeNote) Footnote(scopeNote);

        if (!ret.Applicable)
        {
            MarkStatutoryFormEmpty(true, "Not applicable — GSTR-9 is filed only by a Regular GST taxpayer.");
            return;
        }

        void Line(string particulars, Money amount, bool total = false)
            => PayrollRows.Add(WideRow(total, particulars, IndianFormat.AmountAlways(amount)));

        // Part II Table 4 — outward + inward RCM on which tax IS payable.
        Line("4  Taxable value (outward, tax payable)", ret.Table4TaxableValue);
        Line("4  Outward tax — CGST", ret.Table4Cgst);
        Line("4  Outward tax — SGST/UTGST", ret.Table4Sgst);
        Line("4  Outward tax — IGST", ret.Table4Igst);
        Line("4  Outward tax — Cess", ret.Table4Cess);
        Line("4  Inward reverse charge — CGST", ret.Table4RcmCgst);
        Line("4  Inward reverse charge — SGST/UTGST", ret.Table4RcmSgst);
        Line("4  Inward reverse charge — IGST", ret.Table4RcmIgst);
        Line("4  Inward reverse charge — Cess", ret.Table4RcmCess);
        // Wave 18 nd (T2-212): the parts of Table 4 a party typed SEZ or deemed export names (already in the figures above).
        // Wave 19 pd (T2-230 (4)): drawn in the form's own order, 4D, 4E, then 4F.
        if (ret.Table4DSezValue.Amount != 0m || ret.Table4DSezIgst.Amount != 0m)
        {
            Line("4D  of which supplies to SEZ on payment of tax — taxable value", ret.Table4DSezValue);
            Line("4D  of which supplies to SEZ on payment of tax — IGST", ret.Table4DSezIgst);
        }
        if (ret.Table4EDeemedExportValue.Amount != 0m)
        {
            Line("4E  of which deemed exports — taxable value", ret.Table4EDeemedExportValue);
            Line("4E  of which deemed exports — tax",
                new Money(ret.Table4EDeemedExportCgst.Amount + ret.Table4EDeemedExportSgst.Amount + ret.Table4EDeemedExportIgst.Amount));
        }
        // Wave 18 nd (T2-211): Table 4F, shown when the year has an unadjusted advance (Gstr9ReportViewModel mirrors it).
        if (ret.Table4FAdvanceValue.Amount != 0m || ret.Table4FTotalTax.Amount != 0m)
        {
            Line("4F  Advances, invoice not issued — taxable value", ret.Table4FAdvanceValue);
            Line("4F  Advances, invoice not issued — CGST", ret.Table4FCgst);
            Line("4F  Advances, invoice not issued — SGST/UTGST", ret.Table4FSgst);
            Line("4F  Advances, invoice not issued — IGST", ret.Table4FIgst);
        }
        Line("4  Total tax payable", ret.Table4TotalTax, total: true);

        // Part II Table 5 — outward on which tax is NOT payable.
        Line("5  Exempt / nil-rated / non-GST outward", ret.Table5ExemptNilNonGst);
        // Wave 18 nd (T2-211): Tables 5C / 5H / 5I, shown when the year has an outward reverse-charge supply.
        if (ret.Table5CRcmOutwardValue.Amount != 0m || ret.Table5HCreditNotes.Amount != 0m || ret.Table5IDebitNotes.Amount != 0m)
        {
            Line("5C  Supplies on which the recipient pays reverse charge", ret.Table5CRcmOutwardValue);
            Line("5H  Credit notes on those supplies (−)", ret.Table5HCreditNotes);
            Line("5I  Debit notes on those supplies (+)", ret.Table5IDebitNotes);
        }
        if (ret.Table5BSezValue.Amount != 0m)
            Line("5B  of which supplies to SEZ without payment of tax", ret.Table5BSezValue);
        Line("5  Total turnover", ret.Table5NTurnover, total: true);

        // Part III Table 6 — ITC availed.
        Line("6  ITC availed — CGST", ret.Table6Cgst);
        Line("6  ITC availed — SGST/UTGST", ret.Table6Sgst);
        Line("6  ITC availed — IGST", ret.Table6Igst);
        Line("6  ITC availed — Cess", ret.Table6Cess);
        Line("6  ITC reclaimed", ret.Table6HReclaimed);
        if (ret.Table6EImportOfGoodsIgst.Amount != 0m)
            Line("6E  of which import of goods — IGST", ret.Table6EImportOfGoodsIgst);
        Line("6  Total ITC availed", ret.Table6ItcAvailed, total: true);

        // Part III Table 7 — ITC reversed, by rule.
        Line("7  ITC reversed — rule 37", ret.Table7Rule37);
        // Wave 19 pd (T2-212 (4)): Table 7B, shown when the year holds an ISD credit note (Gstr9ReportViewModel mirrors it).
        if (ret.Table7Rule39.Amount != 0m)
            Line("7B  ITC reversed — rule 39 (ISD credit notes)", ret.Table7Rule39);
        Line("7  ITC reversed — rule 42", ret.Table7Rule42);
        Line("7  ITC reversed — rule 43", ret.Table7Rule43);
        Line("7  ITC reversed — section 17(5)", ret.Table7Section17_5);
        Line("7  ITC reversed — other", ret.Table7Other);
        Line("7  ITC reversed — Cess", ret.Table7Cess);
        Line("7  Total ITC reversed", ret.Table7ItcReversed, total: true);

        // Part III Table 8 — ITC reconciliation.
        Line("8A  ITC as per GSTR-2A / 2B", ret.Table8A);
        Line("8A  ITC as per GSTR-2A / 2B — Cess", ret.Table8ACess);
        Line("8B  ITC availed per this return", ret.Table8B);
        Line("8D  Difference", ret.Table8D);
        Line("Net ITC", ret.NetItc, total: true);

        // Part IV Table 9 — tax paid.
        Line("9  Tax payable", ret.Table9Payable);
        Line("9  Paid through ITC", ret.Table9PaidThroughItc);
        Line("9  Paid in cash", ret.Table9PaidInCash);

        // Part VI Table 17 — the outward HSN summary, in its own band with its own columns.
        // Census 6.12 — Table 18 (inward HSN) shares this band, below Table 17 and its own total, because the two
        // tables carry identical columns on the form; one band keeps them in one spreadsheet block and one print.
        PayrollSection2Title = "Part VI Tables 17 and 18 — Outward and Inward HSN Summary";
        WideCol2("HSN / SAC", WideRefWidth, false);
        WideCol2("Description", WideNameWidth, false);
        WideCol2("UQC", WideDaysWidth, false);
        WideCol2("Quantity", WideDaysWidth, true);
        WideCol2("Taxable Value", WideMoneyWidth, true);
        WideCol2("Total Tax", WideMoneyWidth, true);

        foreach (var h in ret.Table17Hsn)
            PayrollRows2.Add(new PayrollMatrixRowVm
            {
                Cells = new List<PayrollMatrixCellVm>
                {
                    WideCell2(0, h.HsnSac),
                    WideCell2(1, h.Description),
                    WideCell2(2, h.Uqc ?? string.Empty),
                    WideCell2(3, h.Quantity.ToString("0.###", CultureInfo.InvariantCulture)),
                    WideCell2(4, IndianFormat.AmountAlways(h.TaxableValue)),
                    WideCell2(5, IndianFormat.AmountAlways(h.TotalTax)),
                },
            });

        PayrollRows2.Add(new PayrollMatrixRowVm
        {
            IsTotal = true,
            Cells = new List<PayrollMatrixCellVm>
            {
                WideCell2(0, "17  Total"),
                WideCell2(1, string.Empty),
                WideCell2(2, string.Empty),
                WideCell2(3, string.Empty),
                WideCell2(4, IndianFormat.AmountAlways(ret.Table17TaxableValue)),
                WideCell2(5, IndianFormat.AmountAlways(ret.Table17TotalTax)),
            },
        });

        // Part VI Table 18 — the INWARD HSN summary, signed (a purchase return nets its row down).
        // 🔴 W8 review F3: the table is introduced by its own sub-heading row and each row's HSN / SAC cell holds the
        // bare code, exactly as Table 17's rows do. Before, every Table 18 row wrote "18  <HSN>" INTO the HSN cell,
        // so the exported "HSN / SAC" column held a value that is not an HSN for half its rows.
        const string Table18Heading = "18  HSN-wise summary of inward supplies";
        PayrollRows2.Add(new PayrollMatrixRowVm
        {
            Cells = new List<PayrollMatrixCellVm>
            {
                WideCell2(0, Table18Heading),
                WideCell2(1, string.Empty),
                WideCell2(2, string.Empty),
                WideCell2(3, string.Empty),
                WideCell2(4, string.Empty),
                WideCell2(5, string.Empty),
            },
        });
        foreach (var h in ret.Table18InwardHsn)
            PayrollRows2.Add(new PayrollMatrixRowVm
            {
                Cells = new List<PayrollMatrixCellVm>
                {
                    WideCell2(0, h.HsnSac),
                    WideCell2(1, h.Description),
                    WideCell2(2, h.Uqc ?? string.Empty),
                    WideCell2(3, h.Quantity.ToString("0.###", CultureInfo.InvariantCulture)),
                    WideCell2(4, IndianFormat.AmountAlways(h.TaxableValue)),
                    WideCell2(5, IndianFormat.AmountAlways(h.TotalTax)),
                },
            });

        PayrollRows2.Add(new PayrollMatrixRowVm
        {
            IsTotal = true,
            Cells = new List<PayrollMatrixCellVm>
            {
                WideCell2(0, "18  Total"),
                WideCell2(1, string.Empty),
                WideCell2(2, string.Empty),
                WideCell2(3, string.Empty),
                WideCell2(4, IndianFormat.AmountAlways(ret.Table18TaxableValue)),
                WideCell2(5, IndianFormat.AmountAlways(ret.Table18TotalTax)),
            },
        });
        HasPayrollSection2 = PayrollRows2.Count > 0;

        MarkStatutoryFormEmpty(PayrollRows.Count == 0,
            "No annual-return figures for this financial year.");
    }

    /// <summary>
    /// Census 6.12 — <b>Form GSTR-9C</b>, the reconciliation statement, on the shared report surface. One band:
    /// each of the three reconciliations as its THREE lines — the books figure, the return figure and the
    /// difference between them.
    ///
    /// <para>🔴 <b>The difference is never carried alone, and the page's own export comment says why:</b> ₹0
    /// unreconciled is a clean tie, and it is also exactly what you get when both sides failed to build. A
    /// reviewer must be able to see which, and that is only possible with the two figures the gap is between.
    /// The same rule therefore governs the screen, the spreadsheet and the printed page, because all three read
    /// this one column band.</para>
    /// </summary>
    private void BuildGstr9cReconciliation()
    {
        var (from, to) = GstAnnualReturnWindow();
        Title = "Form GSTR-9C — Reconciliation Statement";
        IsTwoColumn = false;

        WideCol("Particulars", WideNameWidth, false);
        WideCol("Amount", WideMoneyWidth, true);

        // 🔴 census 6.23 — NAMED, for the reason BuildGstr9AnnualReturn gives. GSTR-9C folds through GSTR-9,
        // so it carried the same refusal.
        var stmt = Apex.Ledger.Reports.Gstr9c.Build(_company, from, to, GstScopedRegistrationId);

        Subtitle = $"{CompanyName}  —  FY {FormatDate(from)} to {FormatDate(to)}  ·  "
                 + (string.IsNullOrWhiteSpace(stmt.Gstin) ? "GSTIN —" : $"GSTIN {stmt.Gstin}");

        // The narrowed scope is disclosed on the face of the report, never inferred from the subtitle's GSTIN.
        if (GstRegistrationScopeNote is { } scopeNote) Footnote(scopeNote);

        if (!stmt.Applicable)
        {
            MarkStatutoryFormEmpty(true,
                "Not applicable — GSTR-9C reconciles a Regular taxpayer's GSTR-9 to the audited books.");
            return;
        }

        void Line(string particulars, Money amount, bool total = false)
            => PayrollRows.Add(WideRow(total, particulars, IndianFormat.AmountAlways(amount)));

        // Part A Table 5 — gross-turnover reconciliation.
        Line("5  Turnover as per books", stmt.Table5ABooksTurnover);
        // Wave 18 nd (T2-211): the two advance adjustments of Table 5, shown when the books hold an advance.
        if (stmt.Table5CUnadjustedAdvancesEnd.Amount != 0m || stmt.Table5IUnadjustedAdvancesBeginning.Amount != 0m)
        {
            Line("5C  Unadjusted advances at the end of the year (+)", stmt.Table5CUnadjustedAdvancesEnd);
            Line("5I  Unadjusted advances at the beginning of the year (−)", stmt.Table5IUnadjustedAdvancesBeginning);
            Line("5P  Turnover after adjustments", stmt.Table5PAdjustedTurnover);
        }
        Line("5  Turnover as per returns", stmt.Table5QReturnTurnover);
        Line("5  Unreconciled turnover", stmt.Table5RUnreconciledTurnover, total: true);

        // Part III Tables 9-11 — tax reconciliation.
        Line("9-11  Tax as per returns", stmt.Table9TaxPerReturn);
        Line("9-11  Tax as per books", stmt.Table9TaxPerBooks);
        Line("9-11  Unreconciled tax", stmt.Table11UnreconciledTax, total: true);

        // Part B Table 12 — net-ITC reconciliation.
        Line("12  ITC as per books", stmt.Table12ABooksItc);
        Line("12  ITC as per returns", stmt.Table12EReturnItc);
        Line("12  Unreconciled ITC", stmt.Table12FUnreconciledItc, total: true);

        Footnote("The unreconciled differences are COMPUTED and shown, never forced to zero. A zero difference "
               + "is a clean tie; the two figures it is the gap between are carried beside it so a reviewer can "
               + "tell a tie from a pair of failed builds.");

        MarkStatutoryFormEmpty(PayrollRows.Count == 0,
            "No reconciliation figures for this financial year.");
    }

    /// <summary>
    /// <b>Credit Notes against Purchases</b> (census 6.12, T2-179 / T2-166 purchase limb; IV-439). One row per LEGACY
    /// §34 credit note linked to a purchase original, over the SAME financial-year window GSTR-9C uses
    /// (<see cref="GstAnnualReturnWindow"/>), so the Total row's 5R effect is the share of the filed 9C Table 5R these
    /// notes account for. The screen (T2-164) and the import (IV-438) can no longer create such a note; the books are
    /// kept as posted and this report is how the operator finds what to re-key as a Debit Note.
    /// </summary>
    private void BuildCreditNotesAgainstPurchases()
    {
        var (from, to) = GstAnnualReturnWindow();
        Title = "Credit Notes against Purchases";
        IsTwoColumn = false;
        Subtitle = $"{CompanyName}  —  FY {FormatDate(from)} to {FormatDate(to)}";

        WideCol("Date", 92, false);
        WideCol("Note No.", 80, false);
        WideCol("Party", WideNameWidth, false);
        WideCol("Original Invoice", 220, false);
        WideCol("Returns Read It As", 150, false);
        WideCol("3.1(a) Taxable", WideMoneyWidth, true);
        WideCol("3.1(a) Tax", WideMoneyWidth, true);
        WideCol("3.1(c) Exempt", WideMoneyWidth, true);
        WideCol("Books Turnover", WideMoneyWidth, true);
        WideCol("9C 5R Effect", WideMoneyWidth, true);

        if (GstRegistrationScopeNote is { } scopeNote) Footnote(scopeNote);

        var rows = Apex.Ledger.Reports.CreditNotesAgainstPurchases.Build(_company, from, to, GstScopedRegistrationId);
        // Wave 16 (lc, T2-197): each row carries its note's id, so Up / Down then Enter opens the note — the finder's
        // remedy (cancel it, re-enter it as a Debit Note) starts from the note itself.
        foreach (var r in rows)
            PayrollRows.Add(new PayrollMatrixRowVm
            {
                Cells = WideRow(false,
                    FormatDate(r.Date), r.NoteNumber, r.Party, r.Original,
                    r.FiledAsOutwardNote ? "Our outward note" : "Supplier's document",
                    IndianFormat.AmountAlways(r.Outward31aTaxable), IndianFormat.AmountAlways(r.Outward31aTax),
                    IndianFormat.AmountAlways(r.Exempt31c), IndianFormat.AmountAlways(r.BooksTurnover),
                    IndianFormat.AmountAlways(r.Gstr9c5REffect)).Cells,
                DrillVoucherId = r.NoteVoucherId,
            });

        if (rows.Count > 0)
        {
            Money Sum(Func<Apex.Ledger.Reports.CreditNoteAgainstPurchaseRow, Money> f)
                => new(rows.Sum(r => f(r).Amount));
            PayrollRows.Add(WideRow(true, "Total", "", "", "", "",
                IndianFormat.AmountAlways(Sum(r => r.Outward31aTaxable)), IndianFormat.AmountAlways(Sum(r => r.Outward31aTax)),
                IndianFormat.AmountAlways(Sum(r => r.Exempt31c)), IndianFormat.AmountAlways(Sum(r => r.BooksTurnover)),
                IndianFormat.AmountAlways(Sum(r => r.Gstr9c5REffect))));
            Footnote("A credit note is our note to a customer; a supplier's credit note against a purchase is recorded "
                   + "on a Debit Note. These notes were posted before that rule and are kept as posted. To correct "
                   + "one, cancel it and enter it as a Debit Note against the purchase.");
        }

        MarkStatutoryFormEmpty(rows.Count == 0,
            "No credit note in this financial year is linked to a purchase.");
    }

    /// <summary>
    /// <b>Branch Vouchers Taxed as Inter-State</b> (T2-227; wave 19, track pb; IV-591). One row per voucher recorded under a
    /// branch registration that an earlier build taxed with IGST by the FIRST registration's State
    /// (<c>Apex.Ledger.Reports.BranchIgstExceptions</c>). The whole book, every registration: the vouchers are old by
    /// definition and the remedy does not depend on the period. Up / Down then Enter opens the voucher.
    /// </summary>
    private void BuildBranchIgstExceptions()
    {
        Title = "Branch Vouchers Taxed as Inter-State";
        IsTwoColumn = false;
        Subtitle = $"{CompanyName}  —  all vouchers in the book";

        WideCol("Date", 92, false);
        WideCol("Voucher Type", 120, false);
        WideCol("Vch No.", 80, false);
        WideCol("Party", WideNameWidth, false);
        WideCol("Party State", 90, false);
        WideCol("Recorded Under", 260, false);
        WideCol("IGST Posted", WideMoneyWidth, true);

        var rows = Apex.Ledger.Reports.BranchIgstExceptions.Build(_company, DateOnly.MinValue, DateOnly.MaxValue);
        foreach (var r in rows)
            PayrollRows.Add(new PayrollMatrixRowVm
            {
                Cells = WideRow(false,
                    FormatDate(r.Date), r.VoucherType, r.Number, r.Party, r.PartyState, r.Registration,
                    IndianFormat.AmountAlways(r.Igst)).Cells,
                DrillVoucherId = r.VoucherId,
            });

        if (rows.Count > 0)
        {
            PayrollRows.Add(WideRow(true, "Total", "", "", "", "", "",
                IndianFormat.AmountAlways(new Money(rows.Sum(r => r.Igst.Amount)))));
            Footnote("Each voucher is recorded under a branch registration in the same State as its party, but an earlier "
                   + "build taxed it with IGST by comparing the party with the company's first registration. It is kept "
                   + "as posted: GSTR-1 files it with no place of supply, and it cannot be altered. To correct one, raise a "
                   + "credit note against it and a fresh invoice under the same registration.");
        }

        MarkStatutoryFormEmpty(rows.Count == 0,
            "No voucher recorded under a branch registration was taxed by the first registration's State.");
    }

    /// <summary>
    /// 🔴 <b>W-BJ2 — ONE BUILDER FOR EVERY FINANCIAL-YEAR-SCOPED ADVANCED-GST PAGE RE-HOMED ONTO THIS SURFACE.</b>
    /// Declares the matrix band from the page's own <see cref="MasterListSnapshot"/> columns and fills it from
    /// that snapshot's rows, so the re-homed report is <b>cell-for-cell the superseded page by construction</b>
    /// and none of its arithmetic is transcribed a second time. Transcribing is how a re-home loses a figure
    /// between the engine and the grid; this cannot, and a test compares the two projections row for row.
    ///
    /// <para>🔴 <b>THE PERIOD IS REAL, AND WHERE IT CANNOT BE THE REPORT SAYS SO.</b> The whole point of the
    /// re-home is that Alt+F2 re-scopes the projection, so the report period's financial year is pushed into the
    /// page's own <see cref="IFyScopedGstReportPage.SelectedYear"/> — which re-projects it. A page offers a
    /// BOUNDED list of years (its own ComboBox did too: the company FY and the two prior). When the chosen
    /// period falls outside that list the report is marked EMPTY and names the years on offer. It must never
    /// fall back to the page's default year, because that prints one year's tax under another year's heading —
    /// a parameter that silently does nothing is the inert-control defect this surface exists to remove, and a
    /// parameter that silently does something ELSE is worse.</para>
    ///
    /// <para>The subtitle always names the projected financial year, so the figures on screen, in the
    /// spreadsheet and on the printed page can always be attributed to a period.</para>
    /// </summary>
    private void BuildRehomedFyScopedGstPage(IFyScopedGstReportPage page)
    {
        var (from, to) = GstAnnualReturnWindow();
        IsTwoColumn = false;

        OfferTheDefaultAsOfYear(page);
        var wanted = page.FinancialYears.FirstOrDefault(o => o.StartYear == from.Year);
        if (wanted is not null) page.SelectedYear = wanted;   // re-projects the page over the chosen year

        var snapshot = page.ToMasterListSnapshot();
        Title = snapshot.Title;

        foreach (var column in snapshot.Columns)
            WideCol(column.Caption, column.IsNumeric ? WideMoneyWidth : WideNameWidth, column.IsNumeric);

        Subtitle = $"{CompanyName}  —  FY {FormatDate(from)} to {FormatDate(to)}";

        if (wanted is null)
        {
            var offered = string.Join(", ", page.FinancialYears.Select(o => o.Label));
            MarkStatutoryFormEmpty(true,
                $"This report is projected a financial year at a time, and FY {from.Year}-{(from.Year + 1) % 100:00} "
              + $"is not one it can project. Years available: {offered}. Press Alt+F2 and choose a date inside one "
              + "of them.");
            return;
        }

        foreach (var row in snapshot.Rows)
            PayrollRows.Add(WideRow(false, row.ToArray()));

        MarkStatutoryFormEmpty(PayrollRows.Count == 0,
            $"No figures for FY {FormatDate(from)} to {FormatDate(to)}.");
    }

    /// <summary>
    /// 🔴 <b>T2-151(1) — THE YEAR THE REPORT OPENS ON MUST BE A YEAR THE PAGE OFFERS.</b> Each re-homed page lists
    /// its company FY and the two prior (<c>[FYStart.Year−2 .. FYStart.Year]</c>), while this surface's DEFAULT
    /// window anchors on <see cref="ComputeAsOf"/> — the last voucher's date. On an aged book (FY start
    /// 01-04-2024, last voucher 09-09-2025) the default year, 2025-26, was not on the list, so ITC Set-Off,
    /// QRMP / IFF and Electronic Ledgers all opened EMPTY by default where the pages they superseded opened with
    /// figures.
    ///
    /// <para><b>This WIDENS what is offered; it is not a fallback.</b> The financial year containing the default
    /// as-of is added to the page's own list (in its descending order), and then the ordinary lookup runs. A
    /// period the operator chooses outside the widened list is still refused by name, exactly as before — the
    /// "never answer one year with another year's figures" rule is untouched.</para>
    /// </summary>
    private void OfferTheDefaultAsOfYear(IFyScopedGstReportPage page)
    {
        var fyMonth = _company.FinancialYearStart.Month;
        var asOfYear = _defaultAsOf.Month >= fyMonth ? _defaultAsOf.Year : _defaultAsOf.Year - 1;
        if (page.FinancialYears.Any(o => o.StartYear == asOfYear)) return;

        var at = 0;
        while (at < page.FinancialYears.Count && page.FinancialYears[at].StartYear > asOfYear) at++;
        page.FinancialYears.Insert(at, new GstAdvFyOption { StartYear = asOfYear });
    }

    private static string Or(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : s!;

    /// <summary>A day/hour attendance count, trailing zeros trimmed; blank at exactly zero (report convention).</summary>
    private static string Days(decimal v) => v == 0m ? string.Empty : v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>A day/hour attendance count always rendered (even zero) — for the attendance totals row.</summary>
    private static string DaysAlways(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    // --------------------------------------------------------------- helpers

    private static DateOnly ComputeAsOf(Company company)
    {
        DateOnly? last = null;
        foreach (var v in company.Vouchers)
            if (last is null || v.Date > last.Value)
                last = v.Date;

        // Default to the financial-year end when there are no vouchers.
        return last ?? company.FinancialYearStart.AddYears(1).AddDays(-1);
    }

    private static string FormatDate(DateOnly d) => ApexDate.Format(d);

    // =============================================================== W2-12 — the report families (11.6/11.7/11.8)

    /// <summary>
    /// An accounting register (census 11.6). Two levels, and which one is showing is decided by the shell,
    /// not by an in-place toggle: the TOP level is one row per calendar month of the window, and the DRILLED
    /// level (<see cref="_registerVoucherLevel"/>, opened as its own cascade column from a month row) is that
    /// month's voucher-wise listing. Building the top level as a flat voucher list — the "filtered Day Book"
    /// shortcut — is the exact mistake the verification pass caught this row on.
    /// </summary>
    private void BuildVoucherRegister(VoucherRegisterKind registerKind)
    {
        var period = StatementPeriod;
        IsTwoColumn = false;

        if (_registerVoucherLevel)
        {
            var months = MonthAxis.Months(period.From, period.To);
            var label = months.Count == 1 ? months[0].Label : $"{FormatDate(period.From)} to {FormatDate(period.To)}";
            Title = $"{VoucherRegister.TitleOf(registerKind)} — {label}";
            Subtitle = $"{CompanyName}  —  voucher-wise for {FormatDate(period.From)} to {FormatDate(period.To)}";

            var vouchers = VoucherRegister.Vouchers(_company, registerKind, period.From, period.To);
            var footed = 0m;
            foreach (var v in vouchers)
            {
                Rows.Add(new ReportRow
                {
                    Particulars = $"{FormatDate(v.Date)}  No. {v.FormattedNumber}",
                    Secondary = v.Particulars ?? string.Empty,
                    Amount = IndianFormat.Amount(v.Value),
                    // RQ-7: every voucher-level row drills into the voucher itself.
                    DrillVoucherId = v.VoucherId,
                });
                footed += v.Value.Amount;
            }

            if (vouchers.Count == 0)
                Rows.Add(new ReportRow { Particulars = "No vouchers of this kind in this period.", IsHeader = true });
            else
                Rows.Add(ReportRow.Total("Total", new Money(footed)));
            return;
        }

        var report = VoucherRegister.Build(_company, registerKind, period.From, period.To);
        Title = report.Title;
        Subtitle = $"{CompanyName}  —  for the period {FormatDate(period.From)} to {FormatDate(period.To)}";

        foreach (var m in report.Months)
            Rows.Add(new ReportRow
            {
                Particulars = m.Month.Label,
                Secondary = m.VoucherCount == 1 ? "1 voucher" : $"{m.VoucherCount} vouchers",
                Amount = IndianFormat.Amount(m.Value),
                // The month IS the drill key here — an empty month drills too, and correctly shows nothing,
                // which is more honest than an inert row that looks broken.
                DrillPeriod = new PeriodRange(m.Month.From, m.Month.To),
            });

        if (report.Months.Count == 0)
            Rows.Add(new ReportRow { Particulars = "No months in this period.", IsHeader = true });
        else
            Rows.Add(ReportRow.Total("Total", report.Total));
    }

    /// <summary>
    /// Group Summary (census 11.7): the sub-groups and directly-attached ledgers of the scoped group with
    /// their closing balances, on the Dr/Cr grid. Sub-group rows drill into their own summary; ledger rows
    /// drill into the <see cref="ReportKind.LedgerMonthlySummary"/>.
    /// </summary>
    private void BuildGroupSummary()
    {
        var period = StatementPeriod;
        IsTwoColumn = true;

        if (_company.FindGroup(_scopeMasterId) is null)
        {
            Title = "Group Summary";
            Subtitle = CompanyName;
            Rows.Add(new ReportRow { Particulars = "Choose a group to summarise.", IsHeader = true });
            return;
        }

        var gs = GroupSummary.Build(_company, _scopeMasterId, period.From, period.To);
        // 🔴 RULING 18: the heading carries a GROUP MASTER NAME the user typed — flag it so the PDF and all four
        // tabular formats print it verbatim instead of scrubbing the vendor token out of a real group's name.
        Title = $"Group Summary — {gs.GroupName}";
        TitleCarriesMasterName = true;
        Subtitle = $"{CompanyName}  —  closing as at {FormatDate(period.To)} "
            + $"(movement {FormatDate(period.From)} to {FormatDate(period.To)})";

        foreach (var r in gs.Rows)
        {
            var closing = r.ClosingSide == DrCr.Debit
                ? (Debit: r.ClosingAmount, Credit: Money.Zero)
                : (Debit: Money.Zero, Credit: r.ClosingAmount);

            Rows.Add(new ReportRow
            {
                Particulars = r.Name,
                Secondary = r.IsGroup ? "Group" : "Ledger",
                Debit = IndianFormat.Amount(closing.Debit),
                Credit = IndianFormat.Amount(closing.Credit),
                IsTwoColumn = true,
                DrillGroupId = r.GroupId,
                DrillLedgerId = r.LedgerId,
            });
        }

        if (gs.Rows.Count == 0)
            Rows.Add(new ReportRow { Particulars = "This group holds no sub-groups and no ledgers.", IsHeader = true });
        else
            Rows.Add(ReportRow.DrCrTotal(
                "Total",
                gs.ClosingSide == DrCr.Debit ? gs.ClosingAmount : Money.Zero,
                gs.ClosingSide == DrCr.Credit ? gs.ClosingAmount : Money.Zero));
    }

    /// <summary>
    /// Group Vouchers (census 11.7): every voucher carrying at least one ledger under the scoped group, with
    /// that voucher's movement <b>on the group's own ledgers</b> in the Dr/Cr columns, so the footer
    /// reconciles to the Group Summary's movement. Each row drills into its voucher.
    /// </summary>
    private void BuildGroupVouchers()
    {
        var period = StatementPeriod;
        IsTwoColumn = true;

        if (_company.FindGroup(_scopeMasterId) is null)
        {
            Title = "Group Vouchers";
            Subtitle = CompanyName;
            Rows.Add(new ReportRow { Particulars = "Choose a group to list vouchers for.", IsHeader = true });
            return;
        }

        var gv = GroupVouchers.Build(_company, _scopeMasterId, period.From, period.To);
        // 🔴 RULING 18: heading carries a GROUP MASTER NAME — see TitleCarriesMasterName.
        Title = $"Group Vouchers — {gv.GroupName}";
        TitleCarriesMasterName = true;
        Subtitle = $"{CompanyName}  —  for the period {FormatDate(period.From)} to {FormatDate(period.To)}";

        foreach (var r in gv.Rows)
            Rows.Add(new ReportRow
            {
                Particulars = $"{FormatDate(r.Date)}  {r.VoucherTypeName} No. {r.FormattedNumber}",
                Secondary = r.Particulars ?? string.Empty,
                Debit = IndianFormat.Amount(r.Debit),
                Credit = IndianFormat.Amount(r.Credit),
                IsTwoColumn = true,
                DrillVoucherId = r.VoucherId,
            });

        if (gv.Rows.Count == 0)
            Rows.Add(new ReportRow { Particulars = "No vouchers touch this group in this period.", IsHeader = true });
        else
            Rows.Add(ReportRow.DrCrTotal("Total", gv.TotalDebit, gv.TotalCredit));
    }

    /// <summary>
    /// The Ledger Monthly Summary (census T1-32) — the level the Account Books family never had. One row per
    /// month with that month's Dr/Cr movement in the two amount columns and the running closing in the
    /// secondary cell; each month row drills into that month's ledger vouchers.
    /// </summary>
    private void BuildLedgerMonthlySummary()
    {
        var period = StatementPeriod;
        IsTwoColumn = true;

        if (_company.FindLedger(_scopeMasterId) is null)
        {
            Title = "Ledger Monthly Summary";
            Subtitle = CompanyName;
            Rows.Add(new ReportRow { Particulars = "Choose a ledger.", IsHeader = true });
            return;
        }

        var ms = LedgerMonthlySummary.Build(_company, _scopeMasterId, period.From, period.To);
        // 🔴 RULING 18: heading carries a LEDGER MASTER NAME — the customer/supplier/bank this statement is ABOUT.
        // This is the exact case the seam exists for; see TitleCarriesMasterName.
        Title = $"Ledger Monthly Summary — {ms.LedgerName}";
        TitleCarriesMasterName = true;
        Subtitle = $"{CompanyName}  —  for the period {FormatDate(period.From)} to {FormatDate(period.To)}";

        Rows.Add(new ReportRow
        {
            Particulars = "Opening Balance",
            Secondary = $"{IndianFormat.Amount(ms.OpeningAmount)} {SideLabel(ms.OpeningSide)}",
            IsHeader = true,
        });

        foreach (var r in ms.Rows)
            Rows.Add(new ReportRow
            {
                Particulars = r.Month.Label,
                Secondary = $"closing {IndianFormat.Amount(r.ClosingAmount)} {SideLabel(r.ClosingSide)}",
                Debit = IndianFormat.Amount(r.Debit),
                Credit = IndianFormat.Amount(r.Credit),
                IsTwoColumn = true,
                DrillPeriod = new PeriodRange(r.Month.From, r.Month.To),
            });

        Rows.Add(new ReportRow
        {
            Particulars = "Closing Balance",
            Secondary = $"{IndianFormat.AmountAlways(ms.ClosingAmount)} {SideLabel(ms.ClosingSide)}",
            IsTotal = true,
        });
    }

    /// <summary>
    /// Statistics (census 11.8): the two documented sections — <b>Types of Vouchers</b> (every voucher type
    /// with the number entered in the window, and how many of those were cancelled) and <b>Types of
    /// Accounts</b> (the master counts). The counts render in the single Amount cell as plain integers, not
    /// as money — a count is not a rupee figure and must not be formatted like one.
    /// </summary>
    private void BuildStatistics()
    {
        var period = StatementPeriod;
        var stats = Statistics.Build(_company, period.From, period.To);
        Title = "Statistics";
        Subtitle = $"{CompanyName}  —  for the period {FormatDate(period.From)} to {FormatDate(period.To)}";
        IsTwoColumn = false;

        Rows.Add(new ReportRow { Particulars = "Types of Vouchers", IsHeader = true });
        foreach (var t in stats.VoucherTypes)
            Rows.Add(new ReportRow
            {
                Particulars = t.Name,
                Secondary = t.CancelledCount == 0
                    ? string.Empty
                    : $"{t.CancelledCount} cancelled",
                Amount = t.Count.ToString(CultureInfo.InvariantCulture),
            });
        Rows.Add(new ReportRow
        {
            Particulars = "Total Vouchers",
            Secondary = stats.TotalCancelledVouchers == 0
                ? string.Empty
                : $"{stats.TotalCancelledVouchers} cancelled",
            Amount = stats.TotalVouchers.ToString(CultureInfo.InvariantCulture),
            IsTotal = true,
        });

        Rows.Add(new ReportRow { Particulars = "Types of Accounts", IsHeader = true });
        foreach (var m in stats.Masters)
            Rows.Add(new ReportRow
            {
                Particulars = m.Name,
                Amount = m.Count.ToString(CultureInfo.InvariantCulture),
            });
    }

    /// <summary>"Dr" / "Cr" for a balance side.</summary>
    private static string SideLabel(DrCr side) => side == DrCr.Debit ? "Dr" : "Cr";
}

/// <summary>
/// One entry in a report's scenario picker: either the actual books (<see cref="Scenario"/> is null,
/// shown as "Actual (no scenario)") or a defined <see cref="Domain.Scenario"/>. The <see cref="Display"/>
/// is what the combo shows.
/// </summary>
public sealed class ScenarioOption
{
    /// <summary>The wrapped scenario, or null for the real (actual-books) option.</summary>
    public Scenario? Scenario { get; }

    /// <summary>The combo label ("Actual (no scenario)" or the scenario name).</summary>
    public string Display { get; }

    public ScenarioOption(Scenario? scenario)
    {
        Scenario = scenario;
        Display = scenario is null ? "Actual (no scenario)" : scenario.Name;
    }

    /// <summary>The shared "actual books" option (a null scenario).</summary>
    public static ScenarioOption Actual { get; } = new((Scenario?)null);
}

/// <summary>
/// One metric of a comparative column's total: the metric's short caption ("Dr", "Open", "Sources", or the empty
/// string on a kind whose total is a single unnamed figure) and that metric's already-formatted figure.
///
/// <para>🔴 <b>THE PAIR IS THE UNIT BECAUSE THE PRINTED PAGE NEEDS THE FIGURE IN A COLUMN OF ITS OWN WIDTH.</b>
/// See <c>ReportsViewModel.ColumnTotalLines</c> for the measured defect that forced it: a joined reconciliation
/// sentence inside a right-aligned column sets that column's print floor, and fourteen such floors do not fit on
/// any sheet.</para>
/// </summary>
/// <param name="Metric">The metric's short caption, or the empty string when the total is a single unnamed figure.</param>
/// <param name="Figure">The metric's formatted figure.</param>
public readonly record struct ComparativeColumnTotal(string Metric, string Figure)
{
    /// <summary>The metric and its figure as one phrase — <c>"Dr 1,37,000.00"</c>, or just the figure when the
    /// metric is unnamed.</summary>
    public string Phrase => Metric.Length == 0 ? Figure : $"{Metric} {Figure}";
}

/// <summary>
/// One header of a comparative (RQ-4) report grid: the column's display <see cref="Label"/> (its period and/or
/// scenario) plus the column's total, held as one <see cref="ComparativeColumnTotal"/> per metric and joined into
/// the single bold <see cref="TotalText"/> line the grid header shows. Presentation-only.
/// </summary>
public sealed class ComparativeColumnVM
{
    public string Label { get; }

    /// <summary>The column's total, one entry per metric (TB: Dr then Cr; Cash Flow: open, net, close; …).</summary>
    public System.Collections.Generic.IReadOnlyList<ComparativeColumnTotal> TotalLines { get; }

    /// <summary>
    /// The bold total line under the column header — the metrics joined with <c>" · "</c>.
    ///
    /// <para>🔴 <b>COMPOSED FROM <see cref="TotalLines"/> RATHER THAN STORED BESIDE THEM</b>, so the screen's line
    /// and the printed rows cannot drift apart. Two independently-built renderings of one total is how a grid and
    /// a printed page come to disagree about a figure.</para>
    /// </summary>
    public string TotalText { get; }

    public ComparativeColumnVM(string label, System.Collections.Generic.IReadOnlyList<ComparativeColumnTotal> totalLines)
    {
        Label = label;
        TotalLines = totalLines ?? System.Array.Empty<ComparativeColumnTotal>();
        TotalText = string.Join(" · ", System.Linq.Enumerable.Select(TotalLines, t => t.Phrase));
    }
}

/// <summary>
/// One row of a comparative (RQ-4) report grid: the line's display <see cref="Label"/> (ledger / group / item),
/// its optional <see cref="GroupName"/>, and one pre-formatted value <see cref="Cells"/> string per column
/// (aligned to the grid's columns; a blank string marks a column where the key is absent). Presentation-only.
/// </summary>
public sealed class ComparativeRowVM : HighlightableRow
{
    public string Label { get; }
    public string? GroupName { get; }

    /// <summary>The formatted value cells, left→right, aligned to <see cref="ReportsViewModel.ComparativeColumns"/>.</summary>
    public System.Collections.Generic.IReadOnlyList<string> Cells { get; }

    public ComparativeRowVM(string label, string? groupName, System.Collections.Generic.IReadOnlyList<string> cells)
    {
        Label = label;
        GroupName = groupName;
        Cells = cells;
    }
}

/// <summary>A selectable wage month on a payroll report (its first-of-month date + "MMM yyyy" label). Every payroll
/// report (Payslip / Pay Sheet / Payroll Register / Attendance / Payment Advice) is built one wage month at a time.</summary>
public sealed class PayrollMonthOption
{
    public DateOnly FirstDay { get; init; }
    public DateOnly LastDay => FirstDay.AddMonths(1).AddDays(-1);
    public string Label => FirstDay.ToString("MMM yyyy", CultureInfo.InvariantCulture);
    public override string ToString() => Label;
}

/// <summary>
/// A selectable <b>statutory period</b> on the four multi-month payroll statutory forms (W7-D2): a PF currency
/// period (1 Mar … 28/29 Feb, for Forms 3A / 6A) or an ESI contribution period (Apr–Sep / Oct–Mar, for ESI Forms
/// 5 / 6). Carries its own window, so the report never has to re-derive one from a loose date.
/// </summary>
public sealed class StatutoryPeriodOption
{
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }

    /// <summary>The period as the forms head it — "01-Mar-2025 to 28-Feb-2026".</summary>
    public string Label =>
        $"{From.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)} to {To.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture)}";

    public override string ToString() => Label;
}

/// <summary>A selectable employee on the Payslip screen (its id + display label "Name (Number)").</summary>
public sealed class PayrollEmployeeOption
{
    public Guid EmployeeId { get; init; }
    public string Display { get; init; } = string.Empty;
    public override string ToString() => Display;
}

/// <summary>
/// One entry of the Employee Pay Head Breakup's pay-head scope (census 7.24) — the vendor's "List of Pay Heads"
/// (<c>help.tallysolutions.com/tally-prime/payroll-reports/payroll-employee-pay-head-breakup-tally/</c>).
/// </summary>
public sealed class PayrollPayHeadOption
{
    public Guid PayHeadId { get; init; }
    public string Display { get; init; } = string.Empty;
    public override string ToString() => Display;
}

/// <summary>
/// One entry of the Cheque Printing report's bank scope — the vendor's "List of Banks"
/// (<c>help.tallysolutions.com/print-cheques/</c>, "Cheque Printing Report").
/// <see cref="LedgerId"/> is <see cref="Guid.Empty"/> on the <see cref="AllBanks"/> entry, which means no filter.
/// </summary>
public sealed class ChequeBankOption
{
    public Guid LedgerId { get; init; }
    public string Display { get; init; } = string.Empty;
    public override string ToString() => Display;

    /// <summary>The unfiltered head of the list. A NEW instance per call would break <c>SelectedItem</c>
    /// identity in the ComboBox, so it is a single shared instance.</summary>
    public static readonly ChequeBankOption AllBanks = new() { Display = "All Banks" };
}

/// <summary>
/// One entry of the census-11.10 cost-centre scope picker — the centre's id and its display name, qualified by
/// its cost category because two categories may legitimately hold a centre of the same name and an unqualified
/// list would offer the operator two identical rows.
///
/// <para>There is no "All Centres" head entry, unlike <see cref="ChequeBankOption.AllBanks"/>: the vendor's
/// sentence is "the monthly breakup … for the <b>selected</b> Cost Centre", and a company-wide roll-up would
/// double-count any line classified under more than one cost category. See <c>InitCostCentrePicker</c>.</para>
/// </summary>
public sealed class CostCentreOption
{
    public Guid CentreId { get; init; }
    public string Display { get; init; } = string.Empty;
    public override string ToString() => Display;
}

/// <summary>One column of the shared payroll matrix (Pay Sheet / Payroll Register / Attendance / Payment Advice):
/// its <see cref="Header"/>, fixed pixel <see cref="Width"/> and whether it is a right-aligned numeric column.
/// Header and body cells carry the same widths so they line up as the grid scrolls horizontally.</summary>
public sealed class PayrollMatrixColumnVm
{
    public string Header { get; init; } = string.Empty;
    public double Width { get; init; }
    public bool IsNumeric { get; init; }
    public bool IsText => !IsNumeric;
}

/// <summary>One cell of a payroll matrix row — its formatted <see cref="Text"/>, its column <see cref="Width"/> and
/// numeric/text alignment (mirrors the owning <see cref="PayrollMatrixColumnVm"/>).</summary>
public sealed class PayrollMatrixCellVm
{
    public string Text { get; init; } = string.Empty;
    public double Width { get; init; }
    public bool IsNumeric { get; init; }
    public bool IsText => !IsNumeric;
}

/// <summary>One row of a payroll matrix — the per-column <see cref="Cells"/> and whether it is the bold footing
/// Grand-Total row.</summary>
public sealed class PayrollMatrixRowVm : HighlightableRow
{
    public IReadOnlyList<PayrollMatrixCellVm> Cells { get; init; } = Array.Empty<PayrollMatrixCellVm>();
    public bool IsTotal { get; init; }

    /// <summary>Census 11.9 / 11.13 (wave 16, track lc) — on a Bills Receivable / Payable bill row, the bill's party
    /// ledger; with <see cref="BillReference"/> it is the key Enter shows / hides the transaction details by.</summary>
    public Guid BillLedgerId { get; init; }

    /// <summary>The bill reference paired with <see cref="BillLedgerId"/>.</summary>
    public string BillReference { get; init; } = string.Empty;

    /// <summary>True on a transaction-detail row shown under an expanded bill.</summary>
    public bool IsBillTransaction { get; init; }

    /// <summary>The voucher Enter acts on from this row: the voucher behind a transaction-detail row (opened in
    /// alteration), or the voucher a finder row stands for. <see cref="Guid.Empty"/> on every other row.</summary>
    public Guid DrillVoucherId { get; init; }
}

/// <summary>One printed line of the Payslip detail — a head <see cref="Name"/> and its always-rendered
/// <see cref="Amount"/> (an earning, a deduction, or an employer contribution).</summary>
public sealed class PayslipLineVm : HighlightableRow
{
    public string Name { get; init; } = string.Empty;
    public string Amount { get; init; } = string.Empty;
}
