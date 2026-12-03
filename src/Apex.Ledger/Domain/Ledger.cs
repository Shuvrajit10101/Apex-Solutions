namespace Apex.Ledger.Domain;

/// <summary>
/// A transactional account — the thing a voucher line actually posts to
/// (catalog §3; plan.md §4.1). Opening balance is stored as a magnitude plus a
/// side (<see cref="OpeningIsDebit"/>), mirroring the fixtures'
/// <c>{openingBalance, openingSide}</c> shape and the "Opening Balance … Dr/Cr" convention.
/// </summary>
public sealed class Ledger
{
    /// <summary>Stable surrogate key.</summary>
    public Guid Id { get; }

    /// <summary>Unique within a company; a rename does not change identity.</summary>
    public string Name { get; set; }

    /// <summary>The group this ledger is <c>Under</c>; required.</summary>
    public Guid GroupId { get; set; }

    /// <summary>Opening magnitude, always ≥ 0. The side lives in <see cref="OpeningIsDebit"/>.</summary>
    public Money OpeningBalance { get; set; }

    /// <summary><c>true</c> = opening Dr, <c>false</c> = opening Cr.</summary>
    public bool OpeningIsDebit { get; set; }

    /// <summary>Optional short name.</summary>
    public string? Alias { get; set; }

    /// <summary>True for the 2 predefined ledgers (Cash, Profit &amp; Loss A/c) — cannot be deleted.</summary>
    public bool IsPredefined { get; }

    /// <summary>
    /// "Maintain balances bill-by-bill" (catalog §5). When true, party lines posting to this ledger
    /// carry bill-wise allocations and the ledger's open bills are tracked for Outstandings/ageing.
    /// </summary>
    public bool MaintainBillByBill { get; set; }

    /// <summary>
    /// Default credit period in days (catalog §5). When a New-Ref allocation omits an explicit due
    /// date and its own credit-period days, the due date derives from the voucher date + this value.
    /// </summary>
    public int? DefaultCreditPeriodDays { get; set; }

    /// <summary>
    /// <b>Census 10.1 — "Credit Limit"</b> on a ledger under Sundry Debtors / Sundry Creditors. <c>null</c> = <b>no
    /// limit</b>, which is what every ledger was before v54.
    ///
    /// <para>🔴 <b><c>null</c> and <see cref="Money.Zero"/> are DIFFERENT and must never be conflated.</b> A limit of
    /// zero is a real, blocking value — "this party may take nothing on credit" — so it cannot double as "unset".
    /// That is why <c>credit_limit_paisa</c> is the one v54 column with no DEFAULT. Any code that writes
    /// <c>?? Money.Zero</c> here has silently frozen every party in the book.</para>
    ///
    /// <para>The breach rule lives in <see cref="Services.CreditLimitRules"/> and is enforced at save by
    /// <see cref="Services.VoucherValidator"/> on ENTRY paths only.</para>
    /// </summary>
    public Money? CreditLimit { get; set; }

    /// <summary>
    /// <b>Census 10.1 — "Check For Credit Dates During Voucher Entry".</b> When on, entry warns (it does NOT block)
    /// that the party has bills past their credit period. Off on every pre-v54 ledger.
    ///
    /// <para>🔴 This is a <b>warning</b>, and <see cref="CreditLimit"/> is a <b>block</b>. The two severities are
    /// the vendor's, not ours, and swapping them is the wrong-money failure this row exists to avoid: blocking on
    /// days would refuse legitimate invoices, warning on the amount would let bad ones through.</para>
    /// </summary>
    public bool CheckCreditDaysOnEntry { get; set; }

    /// <summary>
    /// <b>Census 10.1 — "Override credit limit using post-dated transactions".</b> The vendor's named escape from a
    /// breach: with this on, the party's post-dated vouchers are excluded from the exposure the limit is measured
    /// against. Off on every pre-v54 ledger.
    /// </summary>
    public bool OverrideCreditLimitWithPostDated { get; set; }

    /// <summary>
    /// "Cost centres applicable = Yes/No" (catalog §6). <c>null</c> ⇒ <b>auto</b>: the effective value
    /// follows the ledger's nature (true for Income/Expense-nature ledgers, false otherwise). Set a
    /// non-null value to <b>override</b> that default explicitly. Resolve the effective flag with
    /// <see cref="Reports.ClassificationRules.CostCentresApplicableFor"/> (which needs the company to
    /// walk the group's nature).
    /// </summary>
    public bool? CostCentresApplicable { get; set; }

    /// <summary>
    /// "Set/alter cheque printing configuration = Yes" (catalog §8) — the minimal cheque-printing data
    /// model. When true, this bank ledger prints cheques using <see cref="ChequePrintingBankName"/> as
    /// the selected bank format. The physical print LAYOUT (positions on the cheque) is deferred to a
    /// later slice; this flag + bank-format name is the persisted configuration.
    /// </summary>
    public bool EnableChequePrinting { get; set; }

    /// <summary>
    /// The bank / cheque-format name used when <see cref="EnableChequePrinting"/> is on (catalog §8;
    /// e.g. "HDFC Bank", "SBI"). Optional; <c>null</c> when cheque printing is off or the format is
    /// unset. The concrete layout for a given format is a later-slice concern.
    /// </summary>
    public string? ChequePrintingBankName { get; set; }

    // ---- Banking documents (census rows 8.4-8.7). Post-construction properties, so the ctor and its every
    //      call site are untouched and an untouched bank ledger stays byte-identical (ER-13). ----
    //
    // ✅ THESE SEVEN PROPERTIES PERSIST AS OF SCHEMA v57, AND THE CHEQUE LEAF IS NOW REACHABLE.
    //
    //    ChequeAdjustTopTmm, ChequeAdjustLeftTmm, PrintCompanyNameOnCheque, BankAccountNumber, BankBranch and
    //    BankIfsc are six `ledgers` columns; ChequeLayout is its own `cheque_layouts` row, at most one per bank
    //    ledger. Both halves land in Schema.MigrateV56ToV57, with byte-identical CreateV1 twins and
    //    SchemaDowngrade.V57ToV56. The operator captures the dimensions on the bank ledger master
    //    (Masters > Ledgers, "Cheque Dimensions", Alt+L), which is the one screen the vendor captures them on
    //    (help.tallysolutions.com/cheque-payments-set-up/, "Specify Cheque Range and Format in Bank Ledger").
    //
    //    🔴 WHAT THIS CLOSED, SO IT IS NOT REOPENED BY ACCIDENT. Until v57 there was NO `cheque_layouts` table
    //    and no columns for the rest, so ChequeLayout was null on every loaded company, ChequePdf.Validate
    //    refused every render with "Cheque dimensions are not set for this bank", and roughly 625 lines of
    //    shipped, tested, deterministic cheque-rendering code (ChequeLayout, ChequePrintData, ChequePdf,
    //    ChequePrintProjector) could not be reached by any operator — the third dead feature filed on this
    //    project. Deleting the persistence would make it dead again.
    //
    //    STILL A DIVERGENCE, STATED RATHER THAN HIDDEN: the CANONICAL export/import (CanonicalModel /
    //    CanonicalXml) does not yet carry the layout or the bank identity trio, so a company exported to
    //    JSON/XML and re-imported comes back without its cheque dimensions. The SQLite store — which is what
    //    Save/Load and Backup/Restore use — carries all of it.

    /// <summary>
    /// The bank's <b>Cheque Dimensions</b> — where each element is inked on this bank's pre-printed leaf
    /// (catalog §8; row 8.4). <c>null</c> ⇒ never configured, and cheque printing refuses with a message rather
    /// than guessing a millimetre. See <see cref="ChequeLayout"/> for the vendor grounding and the units rule.
    ///
    /// <para><b>✅ Persisted since schema v57</b> as a <c>cheque_layouts</c> row keyed on this ledger — see the
    /// block above for what that closed. Captured on the bank ledger master's <b>Cheque Dimensions</b> block.</para>
    /// </summary>
    public ChequeLayout? ChequeLayout { get; set; }

    /// <summary>
    /// The per-print vertical nudge, tenths of a millimetre —
    /// <c>help.tallysolutions.com/docs/te9rel53/Banking/Cheque_Printing.htm</c>, "Adjust Distance From Top Edge
    /// (in mm)". Applied to every element at render time and, as that page states of the adjustment, it "does not
    /// affect the settings of cheque dimensions pre-configured for the selected cheque format" — so it is NEVER
    /// written back into <see cref="ChequeLayout"/>. Stored per bank only so the operator is not re-keying it on
    /// every print.
    /// </summary>
    public int ChequeAdjustTopTmm { get; set; }

    /// <summary>The per-print horizontal nudge, tenths of a millimetre ("Adjust Distance From Left Edge (in mm)").</summary>
    public int ChequeAdjustLeftTmm { get; set; }

    /// <summary>
    /// <c>help.tallysolutions.com/cheque-payments-set-up/</c>, "Disable Company Name in the Pre-printed Cheques" —
    /// off by default, because a bank's leaf is normally already printed with the drawer's name and printing it a
    /// second time is the defect the vendor's own toggle exists to avoid.
    /// </summary>
    public bool PrintCompanyNameOnCheque { get; set; }

    /// <summary>The bank account number, as printed on a deposit slip and a supplier payment advice
    /// (<c>help.tallysolutions.com/deposit-slips/</c>, "Cash Deposit Slip"). <c>null</c> ⇒ not captured.</summary>
    public string? BankAccountNumber { get; set; }

    /// <summary>The bank branch name printed on the deposit slip. <c>null</c> ⇒ not captured.</summary>
    public string? BankBranch { get; set; }

    /// <summary>The bank's IFSC, printed in the payment advice's bank-transfer block
    /// (<c>help.tallysolutions.com/payment-advice/</c>). <c>null</c> ⇒ not captured.</summary>
    public string? BankIfsc { get; set; }

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────
    // v59 — STATE VAT (census 15.1 / 15.2). Two independent blocks that happen to live on the same master, and
    // conflating them is the trap: the PARTY block below records facts about SOMEONE ELSE (their TIN, their
    // dealer type), while VatApplicable / VatTaxRateBasisPoints describe THIS sales/purchase ledger's own tax
    // treatment. A party ledger normally carries the first and not the second, and vice versa.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Vendor field <i>"VAT Applicable"</i> on the Ledger Master
    /// (<c>help.tallysolutions.com/tally-prime/getting-started/configuring-vat-masters-tally/</c>) — census
    /// 15.2. Marks a <b>sales / purchase</b> ledger as carrying a VAT treatment. Off on every pre-v59 ledger.
    ///
    /// <para>🔴 <b>Ticking this does not by itself put VAT on a line.</b> The goods decide: State VAT survives
    /// GST only for <see cref="NonGstGoodsClass"/>, and an item-invoice line takes its rate from the ITEM. This
    /// flag exists for the accounts-only case the vendor documents separately
    /// (<c>…/india-vat-configuring-accounts-only-company-tally/</c>), where there is no stock item to ask.</para>
    /// </summary>
    public bool VatApplicable { get; set; }

    /// <summary>
    /// Vendor field <i>"Tax Rate"</i> on the Ledger Master's VAT Details (census 15.2), in <b>basis points</b>
    /// (integer — never a REAL; see <c>Paisa.cs</c>). <c>null</c> ⇒ no rate captured, which is what every
    /// pre-v59 ledger has.
    ///
    /// <para>⚠️ <b>Census row 15.2's title is WRONG about this and the row needs re-titling.</b> The title
    /// names a list of named classifications — <c>Input VAT @ 4%</c> / <c>Output VAT @ 4%</c>. The vendor's
    /// current screens do not ship that list: they carry a <b>Tax Rate</b> (and a <b>Tax Type</b>) on the
    /// ledger and stock-item masters. What ships here is the vendor's field, not the row title's.</para>
    ///
    /// <para>🔴 <b>The companion "Tax Type" field is deliberately NOT shipped.</b> Its LABEL is attested on the
    /// same vendor page, but no vendor page reached for this slice publishes the VALUES it can take. Shipping a
    /// picker whose options this project invented would put fabricated tax classifications into a statutory
    /// master. The Input-versus-Output distinction the VAT Computation report needs is derived from the
    /// VOUCHER (a purchase gives credit, a sale creates liability), which is exactly how the vendor's own
    /// report is sectioned — so nothing is lost by the omission.</para>
    /// </summary>
    public int? VatTaxRateBasisPoints { get; set; }

    /// <summary>
    /// Vendor field <i>"TIN/Sales Tax No."</i> on a <b>party</b> ledger's VAT Details
    /// (<c>help.tallysolutions.com/tally-prime/vat-masters/india-vat-party-ledger-tally/</c>) — the other
    /// side's VAT TIN. <c>null</c> ⇒ not captured. Shown on the two CST Declaration Forms reports so the
    /// operator can tie a pending form to the dealer who owes it.
    /// </summary>
    public string? PartyVatTin { get; set; }

    /// <summary>
    /// Vendor field <i>"CST No."</i> on a party ledger's VAT Details (same page) — the other side's inter-State
    /// sales tax registration number. <c>null</c> ⇒ not captured.
    /// </summary>
    public string? PartyCstNumber { get; set; }

    /// <summary>
    /// Vendor field <i>"Type of Dealer"</i> on a party ledger's VAT Details (same page). <c>null</c> ⇒ not
    /// captured, which is what every pre-v59 ledger is. See <see cref="VatDealerType"/> for why only Regular
    /// and Composite ship.
    /// </summary>
    public VatDealerType? PartyVatDealerType { get; set; }

    /// <summary>
    /// "Activate Interest Calculation = Yes" (catalog §7) — the optional interest-parameter block. <c>null</c>
    /// (or a block with <see cref="InterestParameters.Enabled"/> false) means no interest accrues, so existing
    /// ledgers default off. When set and enabled, the interest projection accrues interest on this ledger's
    /// outstanding balance per the block's Rate / Per / On / Applicability / Style / Rounding settings.
    /// </summary>
    public InterestParameters? Interest { get; set; }

    /// <summary>
    /// "Currency of ledger" (catalog §2/§20 Multi-currency). <c>null</c> ⇒ the company <b>base currency</b>
    /// (₹/INR) — the default for every existing ledger. When set to a foreign <see cref="Currency"/>, this
    /// ledger holds its balances in that currency; its open forex balance can be revalued at period-end to
    /// book unrealized forex gain/loss.
    /// </summary>
    public Guid? CurrencyId { get; set; }

    /// <summary>
    /// Optional GST details on a <b>party</b> ledger (Sundry Debtor/Creditor) — Registration Type, GSTIN/UIN
    /// and State (catalog §12; phase4 RQ-7). Drives place of supply and B2B/B2C. <c>null</c> ⇒ no GST party
    /// details (treated as B2C for GST). The default for every existing ledger.
    /// </summary>
    public PartyGstDetails? PartyGst { get; set; }

    /// <summary>
    /// Optional GST details on a <b>sales/purchase</b> ledger — HSN/SAC, taxability, rate (catalog §12; phase4
    /// RQ-9). Lets a service or accounting-only supply resolve a GST rate (DP-10). <c>null</c> ⇒ none.
    /// </summary>
    public StockItemGstDetails? SalesPurchaseGst { get; set; }

    /// <summary>
    /// Marks this ledger as a GST <b>tax ledger</b> (Output/Input CGST/SGST/IGST) under Duties &amp; Taxes
    /// (catalog §12; phase4 RQ-4). Auto-set by <c>GstService.EnableGst</c>. <c>null</c> ⇒ ordinary ledger.
    /// </summary>
    public LedgerGstClassification? GstClassification { get; set; }

    /// <summary>
    /// "<b>Method of Appropriation in Purchase invoice</b>" (Book pp.133–141; catalog §11; Phase 6 slice 3
    /// RQ-16..RQ-20). A <b>non-null</b> value MARKS this ledger as an <b>additional-cost ledger</b> — an ordinary
    /// Direct-Expenses ledger (Freight/Packing/…) whose amount, when used on a Purchase whose voucher type has
    /// <see cref="VoucherType.TrackAdditionalCosts"/>, is apportioned across the item lines to raise their landed
    /// stock rate. <c>null</c> (the default for every existing ledger) ⇒ a plain P&amp;L ledger that never touches
    /// any stock rate (RQ-19). The expense still hits P&amp;L either way; a non-null method ADDS the inventory
    /// valuation-adjustment side.
    /// </summary>
    public MethodOfAppropriation? MethodOfAppropriation { get; set; }

    /// <summary>
    /// Optional <b>default Price Level</b> on a <b>party</b> ledger (Sundry Debtor) — Book pp.34–35; Phase 6
    /// slice 5; requirement RQ-30. When a Sales voucher selects this party, its Price Level header field is
    /// initialised from this level (still overridable per voucher). <c>null</c> (the default for every existing
    /// ledger) ⇒ no default level; only meaningful while <see cref="Company.EnableMultiplePriceLevels"/> is on.
    /// Nullable FK to a <see cref="PriceLevel"/>.
    /// </summary>
    public Guid? DefaultPriceLevelId { get; set; }

    // ---- Phase 7 slice 1: TDS/TCS applicability flags (plain post-construction properties; all default off/null so
    //      every existing ledger is byte-identical, ER-13). No computation lives here — the TDS/TCS compute engine
    //      (Phase 7 slices 2/5) reads these to decide whether to withhold/collect and at what rate. ----

    /// <summary>"Is TDS Applicable" on an expense/purchase ledger (Phase 7 slice 1). When on, a payment/journal to
    /// this ledger carves TDS out of the party leg at compute time. Default false.</summary>
    public bool TdsApplicable { get; set; }

    /// <summary>The default <see cref="NatureOfPayment"/> (TDS section) for this ledger; <c>null</c> ⇒ none set.</summary>
    public Guid? TdsNatureOfPaymentId { get; set; }

    /// <summary>The party's deductee legal status (selects §194C-style conditional rates at compute); <c>null</c> ⇒ unset.</summary>
    public DeducteeType? DeducteeType { get; set; }

    /// <summary>The party's PAN (validated per <see cref="Pan"/> when set); drives §206AA/§206CC no-PAN rates.
    /// <c>null</c> ⇒ no PAN recorded. Shared by the TDS (deductee) and TCS (collectee) paths.</summary>
    public string? PartyPan { get; set; }

    /// <summary>"Deduct TDS in the same voucher" (Phase 7 slice 1). When on, the deduction posts within the
    /// expense/payment voucher rather than a separate journal. Default false.</summary>
    public bool DeductTdsInSameVoucher { get; set; }

    /// <summary>T2-188 (wave 15, track kb, schema v73) — the party is a <b>transporter</b> that has furnished the
    /// no-deduction declaration (owns ten or fewer goods carriages; Income-tax Act, 1961 §194C(6) / Income-tax Act,
    /// 2025 §393(4) Table Sl. No. 8(a)). Takes effect only under a Nature of Payment whose F12 <i>Allow transporter
    /// category</i> is on (<see cref="NatureOfPayment.AllowTransporterCategory"/>) and only while the party has a
    /// valid PAN; such a transaction deducts nothing and is reported in Form 26Q under <i>Exempt in lieu of PAN</i>.
    /// 🔴 OURS (IV-443): the vendor page names the nature option, not how a party is marked. Default false.</summary>
    public bool IsTransporter { get; set; }

    /// <summary>"Is TCS Applicable" on a sales ledger (Phase 7 slice 1). When on, TCS is collected on top at compute
    /// time. Default false.</summary>
    public bool TcsApplicable { get; set; }

    /// <summary>The default <see cref="NatureOfGoods"/> (§206C) for this ledger; <c>null</c> ⇒ none set.</summary>
    public Guid? TcsNatureOfGoodsId { get; set; }

    /// <summary>The party's collectee legal status; <c>null</c> ⇒ unset.</summary>
    public CollecteeType? CollecteeType { get; set; }

    /// <summary>
    /// Marks this ledger as the auto-created <b>TDS Payable</b> / <b>TCS Payable</b> liability ledger under
    /// Duties &amp; Taxes (Phase 7 slice 1). Auto-set by <c>TdsTcsService.EnableTds/EnableTcs</c>. <c>null</c> ⇒
    /// ordinary ledger. Mirrors <see cref="GstClassification"/>.
    /// </summary>
    public TdsTcsLedgerKind? TdsTcsClassification { get; set; }

    // ---- Phase 10.5 slice 7 (WI-4): party Mailing Details. A plain post-construction property (like
    //      TdsApplicable above), so the 20-arg ctor and its every call site are untouched. Default null ⇒ every
    //      existing ledger is byte-identical in the DB and in a canonical export (ER-13). ----

    /// <summary>
    /// The optional <b>Mailing Details</b> block on a <b>party</b> (Sundry Debtor/Creditor) ledger — Mailing Name,
    /// Address, Country and PIN code (WI-4; catalog §3 "Party mailing block"). <c>null</c> (the default for every
    /// existing ledger) ⇒ no mailing details, and invoice printing emits a blank recipient address exactly as it
    /// did before v45. The party's <b>State/UT is NOT here</b> — see <see cref="MailingStateCode"/>.
    /// </summary>
    public PartyMailingDetails? Mailing { get; set; }

    /// <summary>
    /// The party's <b>State/UT GST code</b> as shown in the Mailing Details block — <b>the single source of truth
    /// for the party's State</b>. This is a pure delegating accessor over <see cref="PartyGstDetails.StateCode"/>
    /// on <see cref="PartyGst"/>: reading returns that value, writing stores into that value (materialising a
    /// <see cref="PartyGstDetails"/> block on first non-null write, since a party that has a State necessarily has
    /// GST party details worth persisting).
    ///
    /// <para><b>Why it lives here and not on <see cref="PartyMailingDetails"/>.</b> The party State drives GST
    /// place of supply (CGST+SGST vs IGST). A second, independently-stored mailing State could contradict it and
    /// silently produce the wrong tax head. Routing the mailing screen's State field through this property means
    /// there is exactly ONE stored value, so the mailing State and the place-of-supply State <b>cannot</b>
    /// diverge — a structural guarantee, not a synchronisation rule someone must remember to run.</para>
    /// </summary>
    public string? MailingStateCode
    {
        get => PartyGst?.StateCode;
        set
        {
            var normalised = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (normalised is null)
            {
                // Clearing the State never fabricates a block; it only clears an existing one.
                if (PartyGst is not null) PartyGst.StateCode = null;
                return;
            }

            PartyGst ??= new PartyGstDetails();
            PartyGst.StateCode = normalised;
        }
    }

    public Ledger(
        Guid id,
        string name,
        Guid groupId,
        Money openingBalance,
        bool openingIsDebit,
        string? alias = null,
        bool isPredefined = false,
        bool maintainBillByBill = false,
        int? defaultCreditPeriodDays = null,
        bool? costCentresApplicable = null,
        bool enableChequePrinting = false,
        string? chequePrintingBankName = null,
        InterestParameters? interest = null,
        Guid? currencyId = null,
        PartyGstDetails? partyGst = null,
        StockItemGstDetails? salesPurchaseGst = null,
        LedgerGstClassification? gstClassification = null,
        MethodOfAppropriation? methodOfAppropriation = null,
        Guid? defaultPriceLevelId = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Ledger name is required.", nameof(name));
        if (openingBalance.Amount < 0m)
            throw new ArgumentException("Opening balance magnitude must be ≥ 0.", nameof(openingBalance));

        if (defaultCreditPeriodDays is < 0)
            throw new ArgumentException("Default credit period days must be ≥ 0.", nameof(defaultCreditPeriodDays));

        Id = id;
        Name = name;
        GroupId = groupId;
        OpeningBalance = openingBalance;
        OpeningIsDebit = openingIsDebit;
        Alias = alias;
        IsPredefined = isPredefined;
        MaintainBillByBill = maintainBillByBill;
        DefaultCreditPeriodDays = defaultCreditPeriodDays;
        CostCentresApplicable = costCentresApplicable;
        EnableChequePrinting = enableChequePrinting;
        ChequePrintingBankName = string.IsNullOrWhiteSpace(chequePrintingBankName) ? null : chequePrintingBankName.Trim();
        Interest = interest;
        CurrencyId = currencyId;
        PartyGst = partyGst;
        SalesPurchaseGst = salesPurchaseGst;
        GstClassification = gstClassification;
        MethodOfAppropriation = methodOfAppropriation;
        DefaultPriceLevelId = defaultPriceLevelId;
    }

    /// <summary>True iff this ledger holds balances in a foreign (non-base) currency.</summary>
    public bool IsForeignCurrency => CurrencyId is not null;

    /// <summary>True iff this ledger is an <b>additional-cost ledger</b> — it carries a non-null
    /// <see cref="MethodOfAppropriation"/> so its amount is apportioned onto item landed rates (RQ-16..RQ-20).</summary>
    public bool IsAdditionalCostLedger => MethodOfAppropriation is not null;

    /// <summary>True iff this ledger has an interest block that is activated.</summary>
    public bool InterestEnabled => Interest is { Enabled: true };

    /// <summary>Signed opening: positive when debit, negative when credit (Dr = +, Cr = −).</summary>
    public decimal SignedOpening => OpeningIsDebit ? OpeningBalance.Amount : -OpeningBalance.Amount;
}
