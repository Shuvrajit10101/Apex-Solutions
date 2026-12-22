namespace Apex.Persistence.Sqlite;

/// <summary>
/// The relational schema for a single-company Apex ledger database (design §2 / accounting-core §4).
/// One <c>.db</c> file per company. Money is stored as <b>INTEGER paisa</b> (amount × 100) so the
/// double-entry math stays exact to the paisa (NFR-3) — never REAL/float. Dates are stored as ISO-8601
/// <c>yyyy-MM-dd</c> TEXT (a <see cref="System.DateOnly"/>). GUID surrogate keys are stored as TEXT
/// ("D" format). A <c>schema_version</c> table carries the versioned-migration marker; v1 is the
/// Phase-1 accounting core, <b>v2</b> adds bill-wise accounting (catalog §5): two bill-by-bill
/// columns on <c>ledgers</c> and a <c>bill_allocations</c> child table hung off <c>entry_lines</c>.
/// <b>v3</b> adds cost categories and cost centres (catalog §6): <c>cost_categories</c> and
/// <c>cost_centres</c> master tables, a <c>cost_allocations</c> child table hung off
/// <c>entry_lines</c>, and a nullable <c>cost_applicable</c> column on <c>ledgers</c> (NULL = auto).
/// <b>v4</b> adds budgets (catalog §7): a <c>budgets</c> master table and a <c>budget_lines</c> child
/// table (each line targets a group OR a ledger, with a type and an amount in paisa).
/// <b>v5</b> adds banking (catalog §8): a <c>bank_allocations</c> child table hung off
/// <c>entry_lines</c> (one row per bank line — transaction type, instrument no./date, and the nullable
/// cleared <c>bank_date</c>), plus two cheque-printing columns on <c>ledgers</c>.
/// <b>v6</b> adds scenarios (catalog §7): a <c>scenarios</c> master table and a
/// <c>scenario_voucher_types</c> child table (one row per included/excluded voucher type), plus a nullable
/// <c>applicable_upto</c> column on <c>vouchers</c> for Reversing Journals.
/// <b>v7</b> adds interest calculation (catalog §7): a nullable interest-parameter block on <c>ledgers</c>
/// (<c>interest_enabled</c> and the Rate / Per / On / Applicability / Calculate-From / Style / Rounding
/// columns) — all NULL/0 for a ledger with no interest, so existing ledgers stay off.
/// <b>v8</b> adds multi-currency (catalog §2/§20; plan.md §10 C-1): a <c>currencies</c> master table (the
/// base ₹/INR plus any foreign currencies), an <c>exchange_rates</c> table (dated base-per-foreign quotes,
/// rates stored as INTEGER micros = rate × 1,000,000), a nullable <c>currency_id</c> column on
/// <c>ledgers</c> (NULL = base), and three nullable forex columns on <c>entry_lines</c>
/// (<c>forex_currency_id</c>, <c>forex_amount_micro</c> = forex × 1,000,000, <c>forex_rate_micro</c> =
/// rate × 1,000,000) — all NULL for a base-currency line, so the ledger engine is unchanged for base.
/// <b>v9</b> adds inventory masters (catalog §9; plan.md §5 Phase 3): six new master tables —
/// <c>stock_groups</c>, <c>stock_categories</c>, <c>units</c>, <c>godowns</c>, <c>stock_items</c> and
/// <c>stock_opening_balances</c> — created by <see cref="MigrateV8ToV9"/> (pure CREATE TABLE/INDEX, no
/// ALTER, so existing v8 data is untouched). Inventory money is INTEGER paisa (rate, value); quantity is an
/// INTEGER scaled by <see cref="QuantityScale"/> (× 1,000,000 = "micros") so 0–4 decimal quantities
/// round-trip exactly with no float. All inventory tables start empty on a migrated database.
/// <b>v10</b> adds inventory &amp; order vouchers (catalog §10; plan.md §5 Phase 3): two effect-flag columns on
/// <c>voucher_types</c> (<c>affects_accounts</c>, <c>affects_stock</c>) and four child tables —
/// <c>inventory_vouchers</c> (a stock/order voucher header), <c>inventory_allocations</c> (its stock-movement
/// lines, with a <c>role</c> distinguishing a Stock-Journal source from its destination), <c>order_lines</c>
/// (PO/SO ordered items) and <c>physical_stock_lines</c> (Physical-Stock counted quantities). Added by
/// <see cref="MigrateV9ToV10"/> (two ALTER + four CREATE TABLE/INDEX; existing v9 data untouched). Quantities
/// are INTEGER micros, rates INTEGER paisa.
/// <b>v11</b> adds the per-item standard-cost rate (catalog §9; plan.md §5 Phase 3, slice 3.3a): a single
/// nullable <c>standard_cost_paisa</c> column on <c>stock_items</c> (the rate the Standard-Cost valuation
/// method values closing stock at), added by <see cref="MigrateV10ToV11"/> (one <c>ALTER TABLE … ADD
/// COLUMN</c>; existing v10 rows keep NULL = no standard rate). Run inside a transaction that bumps
/// <c>schema_version</c> to 11; a fresh DB is stamped straight to v11 via <see cref="CreateV1"/>.
///
/// <b>v12</b> adds Item-Invoice-mode stock lines (catalog §10; plan.md §5 Phase 3, slice 3.3b): one child
/// table <c>voucher_inventory_lines</c> hung off the accounting <c>vouchers</c> table (a Purchase/Sales
/// voucher run in item-invoice mode carries item lines that move stock in the same voucher). Added by
/// <see cref="MigrateV11ToV12"/> (one pure CREATE TABLE/INDEX — no ALTER, no row rewrites — so an existing v11
/// database keeps all its data and simply gains an empty table). Run inside a transaction that bumps
/// <c>schema_version</c> to 12; a fresh DB is stamped straight to v12 via <see cref="CreateV1"/>.
///
/// <b>v13–v29</b> continue the same additive pattern (each documented on its own <c>MigrateVNToVN+1</c>
/// constant): core GST (v13), saved report views (v14), SMTP profile (v15), batch masters (v16), Bill of
/// Materials (v17) and the Manufacturing-Journal flags (v18), additional cost of purchase (v19), zero-valued
/// &amp; separate actual-vs-billed quantity (v20), price levels/lists (v21), reorder levels (v22), POS (v23),
/// job work (v24), and the Phase-7 TDS/TCS masters, per-line compute and deposit/challan tables (v25-v29).
/// <b>v30–v32</b> add Phase-8 Payroll: the payroll masters — employee / group / category, payroll units and
/// attendance types — plus the F11 payroll toggles (v30); pay heads and dated salary structures (v31); and
/// attendance entries + the Payroll-voucher per-line payroll detail together with the pay head's
/// employer-expense ledger link (v32); and the Provident-Fund config (establishment PF config on companies,
/// per-employee PF details, and the pay-head PF statutory role + PF-wage flag) (v33); and the Employees'-State-
/// Insurance config (establishment ESI config on companies, per-employee ESI applicability, and the pay-head ESI
/// statutory role + ESI-wage flag + overtime marker) (v34); the Professional-Tax config (establishment PT
/// state/registration/wage-basis columns on companies, the pay-head PT statutory role, and the seeded per-state
/// <c>pt_slab_bands</c> table) (v35); §192 salary-TDS (the <c>salary_tds_enabled</c> company flag and the
/// <c>employee_tax_declarations</c> table of Chapter VI-A / HRA / other-income figures) (v36); and the establishment
/// Gratuity-provision + statutory-Bonus config columns on companies (v37). <b>v38–v40</b> add Phase-9 advanced GST:
/// the GST 2.0 dated rate-history + Compensation-Cess seam (v38), the reverse-charge (RCM) core + §34-CDN/advances
/// seam (v39), and the composition-scheme config columns (composition sub-type + opt-in date) on companies (v40).
/// <b>v41</b> adds the Phase-9 slice-4a e-invoice core: the <c>einvoice_records</c> table (per-voucher IRP artefacts)
/// and the e-invoice / B2C-QR / connector-mode config columns on companies, plus the protected-at-rest NIC-credential
/// ciphertext blob columns (<c>nic_*_enc</c>, ER-16 — written only by the credential store, never exported). <b>v42</b>
/// adds the Phase-9 slice-5 e-Way Bill core: the <c>eway_bills</c> table (per-voucher EWB Part-A/B + validity + status)
/// and the <c>eway_state_thresholds</c> per-state override table, plus five non-secret e-Way config columns on companies
/// — the live NIC path REUSES the shared <c>gst_connector_mode</c> + <c>nic_*_enc</c> columns (no new secret surface).
/// <b>v43</b> adds the Phase-9 slice-6 GSTR-2A/2B inbound core: four new tables (<c>gstr2b_snapshots</c>,
/// <c>gstr2b_lines</c>, <c>ims_status</c>, <c>gstr2b_recon</c>) + their indexes, two §17(5) ITC-eligibility columns each
/// on <c>stock_items</c> and <c>ledgers</c>, and the two GSTR-2B reconciliation-tolerance columns on companies
/// (<c>recon_value_tolerance_paisa</c> + <c>recon_date_window_days</c>, both DEFAULT 0 = exact-match).
/// <b>v45</b> adds the Phase-10.5 WI-4 party <b>Mailing Details</b> block: four nullable TEXT columns on
/// <c>ledgers</c> (<c>mailing_name</c>, <c>mailing_address</c>, <c>mailing_country</c>, <c>mailing_pincode</c>).
/// There is deliberately <b>no</b> <c>mailing_state</c> column — the party's State/UT is already
/// <c>party_gst_state</c>, which drives GST place of supply, and a second stored State could contradict it and
/// silently mis-compute tax; the mailing screen's State field reads/writes that one column via
/// <c>Ledger.MailingStateCode</c>.
/// <b>v46</b> adds the Phase-10.5 WI-10 Gap-2 <b>item-invoice line unit</b>: one nullable TEXT column on
/// <c>voucher_inventory_lines</c> (<c>unit_id</c> → <c>units(id)</c>), so an invoice line can be entered in a
/// compound unit ("2 Dozen @ ₹10" ⇒ ₹20 billed, 24 Nos moved). NULL ⇒ the item's base unit, i.e. every pre-v46
/// line, so a company with no unit-carrying line serialises byte-identically to a v45 company (ER-13).
/// <b>v47</b> adds the Phase-10.7 voucher-numbering S3 <b>per-type numbering config</b>: three additive columns on
/// <c>voucher_types</c> (<c>prevent_duplicate</c>, <c>number_width</c>, <c>prefill_with_zero</c>) plus two date-keyed
/// affix child tables (<c>voucher_type_prefix</c>, <c>voucher_type_suffix</c>) and their indexes.
/// <b>v48</b> adds the voucher-numbering S5 <b>counterparty captured field</b>: two nullable columns on
/// <c>vouchers</c> (<c>reference_no</c>, <c>reference_date</c>) holding the other party's document number/date —
/// "Supplier Invoice No." on a Purchase, "Reference No." on a Sales — a distinct field from the CDN-only
/// <c>original_invoice_number</c>.
/// <b>v49</b> adds the <b>accounting-invoice flag</b>: one <c>is_accounting_invoice INTEGER NOT NULL DEFAULT 0</c>
/// column on <c>vouchers</c> recording that a Sales voucher was posted from the Accounting Invoice (service-invoice)
/// entry mode, so the printed document type is a PERSISTED FACT rather than an inference from the posted GST legs —
/// a zero-rated or wholly-exempt service invoice posts no tax leg yet is still a Rule-46 tax invoice. Existing v48
/// rows read 0 = "not an accounting invoice" and print exactly as before.
/// <b>v50</b> adds the <b>negative-stock warning toggle</b>: one
/// <c>warn_on_negative_stock INTEGER NOT NULL <b>DEFAULT 1</b></c> column on <c>companies</c>.
/// ⚠️ <b>The ONLY company flag in this schema that defaults TRUE.</b> Every other one defaults 0, so "column absent"
/// and "flag off" coincide and a missed read path is harmless; here they do not coincide, and a read path that treats
/// an absent value as <c>false</c> silently switches warnings OFF on every upgraded book.
/// <b>v51</b> adds the <b>GST five-level hierarchy masters</b>: a four-column <c>MasterGstDetails</c> block on
/// <c>groups</c> and on <c>stock_groups</c>, the same block (prefixed <c>gst_default_</c>) on <c>companies</c>, and the
/// two independent source-order options <c>gst_source_of_hsn_sac</c> / <c>gst_source_of_rate</c>.
/// ⚠️ <b>The only bump so far where a fresh database and a migrated one deliberately hold DIFFERENT values</b>: fresh =
/// <c>0</c> (LedgerFirst, the reference application's shipped order), upgraded = <c>1</c> (StockItemFirst, what this
/// application has always resolved). The difference is carried by an explicit <c>UPDATE</c> in
/// <see cref="MigrateV50ToV51"/>, never by the column default — see that constant.
/// <b>v52</b> adds the <b>voucher edit log</b>: one new table <c>voucher_edit_log</c> and its <c>company_id</c>
/// index. The first bump whose subject is EVIDENCE rather than figures - it records that a posted voucher was
/// cancelled, deleted or altered, together with the pre-change voucher. Purely additive: no column is added to any
/// existing table, so there is no DEFAULT anywhere in it and no existing row is rewritten.
/// <b>v53</b> adds the <b>two Voucher Type user flags</b>: <c>print_after_saving</c> and
/// <c>provide_narration_for_each_ledger</c> on <c>voucher_types</c>, both <c>INTEGER NOT NULL DEFAULT 0</c>. Purely
/// additive, no back-fill: an existing type reads both OFF, which is exactly what a v52 type was. It is the storage
/// half of the slice that gave the Voucher Type master a screen at all (census 2.4/5.11) — before it, not one of
/// <c>VoucherType</c>'s ~20 properties could be edited by an operator.
/// <b>v54</b> adds <b>Credit Limits</b> on a party ledger: <c>credit_limit_paisa</c> (NULLable, no default — 0 is a
/// real, blocking limit and must not double as "unset"), <c>check_credit_days_on_entry</c> and
/// <c>override_credit_limit_post_dated</c> on <c>ledgers</c>. Purely additive, no back-fill: an existing ledger reads
/// no limit and both flags off, which is exactly what a v53 ledger was. Census 10.1.
/// <b>v55</b> is the <b>first bump in this schema that adds NO DDL AT ALL</b>. It is a pure DATA REPAIR: it clears
/// the unsourced ₹300 <b>February over-charge</b> off the seeded <b>Karnataka</b> Professional-Tax top band in books
/// that already carry it, so an existing Karnataka employee stops being deducted ₹2,500 a year against a statutory
/// ₹2,400. Because it adds nothing, <see cref="CreateV1"/> needs no counterpart line — a fresh database seeds the
/// corrected table already (the code fix landed separately) — and the migration-equivalence test passes trivially.
/// ⚠️ <b>It rewrites USER-EDITABLE rows, so it is fingerprint-gated</b>: only a Karnataka slab table that still
/// matches the shipped seed EXACTLY is touched. See <see cref="MigrateV54ToV55"/>.
/// 📌 <b>Why the back-fill is v55 and not v54, recorded so the history is not re-litigated.</b> User ruling 16
/// (2026-09-06) assigned v54 to this back-fill, but PR #62 (Credit Limits) had ALREADY taken and landed v54 on
/// <c>origin/main</c> before the ruling was made. A version number is first-come by construction — two migrations
/// cannot share one — so the back-fill was renumbered to v55 on merge. Nothing about the back-fill itself changed.
/// 🔴 The ladder order is load-bearing: a v53 book runs <b>53 → 54 (credit limits) → 55 (Karnataka back-fill)</b>,
/// in that order, and both effects must be present at the end. <c>KarnatakaPtBackfillSchemaTests</c> proves it.
/// 🔴 v56 adds <b>Security Control</b> (census 16.2): three additive tables (<c>security_levels</c>,
/// <c>security_level_rules</c>, <c>company_users</c>) and three additive <c>companies</c> columns. Purely
/// additive, no row rewritten, and every default is 0/NULL so "column absent" and "feature off" coincide — the
/// opposite of v50's <c>DEFAULT 1</c>. 🔴 <c>company_users.password_hash</c> holds a ONE-WAY PBKDF2-HMAC-SHA256
/// verifier and nothing else; see <see cref="MigrateV55ToV56"/>.
/// 🔴 v58 adds <b>Inventory costing &amp; tracking</b> (census 9.6 Job Costing · 9.7 Item Cost Tracking ·
/// 9.8 Tracking Numbers · 9.9 Stock Journal Voucher Class): three <c>companies</c> feature flags, one
/// <c>godowns</c> cost-centre link, two tracking columns on each of the two stock-line tables, and one
/// additive <c>voucher_type_classes</c> table. Purely additive; every default is 0/NULL, so "column absent"
/// and "feature off" coincide. See <see cref="MigrateV57ToV58"/>.
/// 🔴 v59 adds <b>State VAT &amp; Central Sales Tax</b> (census 15.1 · 15.2 · 15.5 · 15.6) for the narrow set of
/// goods GST never absorbed: seven <c>companies</c> columns, five <c>ledgers</c> columns, two
/// <c>stock_items</c> columns and four <c>vouchers</c> columns. Purely additive; every default is 0/NULL. See
/// <see cref="MigrateV58ToV59"/>.
/// 🔴 <b>THE CURRENT VERSION IS THE CONSTANT <see cref="CurrentVersion"/> AND NOTHING ELSE — READ IT, NEVER THIS
/// SENTENCE.</b> This line used to restate the digit (<i>"<c>CurrentVersion</c> = 59"</i>) and was left behind by
/// every migration after v59, so it read 59 while the constant read 64; it misled two agents before being
/// corrected on 2026-09-23. The restated digit is therefore <b>deleted rather than updated</b> — a second copy of
/// a number that already has one authoritative home is a defect whatever value it currently holds. A fresh DB is
/// always stamped to <see cref="CurrentVersion"/> via <see cref="CreateV1"/>, which therefore mirrors the
/// cumulative result of every migration below.
/// </summary>
public static class Schema
{
    /// <summary>The current schema version this adapter reads and writes — <b>it is the value of this constant and
    /// nothing else</b>.
    ///
    /// <para>🔴 <b>THE LADDER BELOW IS A HISTORICAL RECORD AND IT STOPS AT v59. DO NOT READ ITS HEAD AS "THE
    /// CURRENT VERSION".</b> This sentence used to open <i>"<b>v59</b> is the latest bump"</i> and went on saying
    /// it through five further bumps, so it claimed v59 while the constant read 64 — the same defect as the one
    /// corrected in this type's own doc comment above, one summary lower and therefore more misleading, because it
    /// sits directly on the constant. Both were corrected on 2026-09-23/24 by <b>deleting the restated digit
    /// rather than updating it</b>: a second copy of a number that already has one authoritative home is a defect
    /// whatever value it currently holds, and this file has now been wrong about itself twice in the same way.</para>
    ///
    /// <para><b>The five bumps missing from the ladder</b>, named by their migration constants so a reader can go
    /// and read them rather than trust a summary: <see cref="MigrateV59ToV60"/>, <see cref="MigrateV60ToV61"/>,
    /// <see cref="MigrateV61ToV62"/>, <see cref="MigrateV62ToV63"/> and <see cref="MigrateV63ToV64"/>. They are
    /// deliberately <b>not</b> summarised here — an unverified summary of a migration is worse than a pointer to
    /// it, and writing five from memory is how the stale claim above got written in the first place.</para>
    ///
    /// <para>▼ <i>The ladder as it stood, kept because each entry was accurate when written:</i></para>
    /// v59 was a bump
    /// (<b>State VAT &amp; Central Sales Tax for the goods GST never absorbed</b>, census 15.1 State VAT / 15.2
    /// Tax Rate on the masters / 15.5 VAT Computation / 15.6 CST declaration forms: seven <c>companies</c>
    /// columns carrying the vendor's Company VAT Details screen, five <c>ledgers</c> columns (the sales/purchase
    /// VAT block plus the party's TIN / CST No. / Type of Dealer), two <c>stock_items</c> columns — the
    /// <c>non_gst_goods_class</c> GATE and the item VAT rate — and four <c>vouchers</c> columns holding the CST
    /// declaration form, its series, its number and its date. 🔴 <b><c>stock_items.non_gst_goods_class</c> is the
    /// load-bearing column of the whole version.</b> VAT and CST are alive ONLY for alcoholic liquor for human
    /// consumption (Constitution Art. 366(12A); CGST Act s.9(1)) and the five petroleum products (CGST Act
    /// s.9(2)); a VAT rate offered on ordinary GST goods invites an operator to compute an abolished tax, so
    /// applicability is a property of the GOODS and not a free tick. Purely additive and it back-fills NOTHING —
    /// every default is 0/NULL, which is the literal truth about every pre-v59 book: no company had VAT on, no
    /// ledger a VAT rate, no item a goods class, no voucher a declaration form. See
    /// <see cref="MigrateV58ToV59"/>).
    /// v58 was the previous bump
    /// (<b>Inventory costing &amp; tracking</b>, census 9.6 Job Costing / 9.7 Item Cost Tracking / 9.8 Tracking
    /// Numbers / 9.9 Stock Journal Voucher Class: the three <c>companies</c> feature flags
    /// <c>use_tracking_numbers</c> / <c>enable_cost_tracking</c> / <c>enable_job_costing</c>, the
    /// <c>godowns.job_cost_centre_id</c> link that makes a godown a job/project, the <c>tracking_number</c> +
    /// <c>cost_tracking_number</c> pair on BOTH <c>inventory_allocations</c> and <c>voucher_inventory_lines</c>
    /// — the two tables that between them carry every stock line in the product — and the additive
    /// <c>voucher_type_classes</c> table behind the Stock Journal transfer class. Purely additive and it
    /// back-fills NOTHING. See <see cref="MigrateV57ToV58"/>).
    /// v57 was the previous bump
    /// (<b>Banking documents</b>, census 8.4 / 8.5 / 8.6: the three tables <c>cheque_books</c> /
    /// <c>cheque_status_overrides</c> / <c>cheque_layouts</c>, plus six <c>ledgers</c> columns —
    /// <c>bank_account_number</c>, <c>bank_branch</c>, <c>bank_ifsc</c>, <c>cheque_adjust_top_tmm</c>,
    /// <c>cheque_adjust_left_tmm</c> and <c>print_company_name_on_cheque</c>. 🔴 <b>This version exists to make a
    /// shipped-but-DEAD feature reachable:</b> <c>Ledger.ChequeLayout</c> had ZERO writers in <c>src/</c> because
    /// nothing persisted it, so <c>ChequePdf.Validate</c> refused on every loaded book and the cheque LEAF could
    /// never print. 🔴 <b>Every geometry column is TENTHS OF A MILLIMETRE as INTEGER, never REAL</b> — the same
    /// rule <c>Paisa</c> exists for; a floating-point millimetre renders two different byte streams on two
    /// machines and breaks every PDF determinism assertion in this repository. Purely additive and it back-fills
    /// NOTHING: three empty tables plus six columns whose defaults (NULL / 0) are the literal truth about every
    /// pre-v57 ledger. See <see cref="MigrateV56ToV57"/>).
    /// v56 was the previous bump
    /// (<b>Security Control</b>, census 16.2: the three tables <c>security_levels</c> / <c>security_level_rules</c>
    /// / <c>company_users</c>, plus <c>use_user_access_control</c>, <c>password_min_length</c> and
    /// <c>password_expiry_days</c> on <c>companies</c>. Purely additive and it back-fills NOTHING — every default
    /// is <c>0</c> or NULL, which is the literal truth about every pre-v56 company: none had access control, none
    /// had a user, none had a policy. 🔴 <c>company_users.password_hash</c> stores a ONE-WAY
    /// PBKDF2-HMAC-SHA256 verifier — never a password, never anything reversible.
    /// See <see cref="MigrateV55ToV56"/>).
    /// v55 was the previous bump
    /// (the <b>Karnataka Professional-Tax February back-fill</b> — the first version here that adds NO DDL and
    /// exists only to correct WRONG MONEY already sitting in existing books. It clears the unsourced ₹300 February
    /// over-charge off the seeded Karnataka PT top band, and it is FINGERPRINT-GATED because those rows are
    /// user-editable: a slab table an operator has altered is left exactly as the operator left it.
    /// See <see cref="MigrateV54ToV55"/>). ⚠️ It is v55 rather than the v54 user ruling 16 named, because PR #62
    /// had already taken and landed v54 before that ruling; see the class summary for the full note.
    /// v54 was the latest bump
    /// (<b>Credit Limits</b> on a party ledger: <c>credit_limit_paisa</c>, <c>check_credit_days_on_entry</c> and
    /// <c>override_credit_limit_post_dated</c> on <c>ledgers</c>. ATTESTED fields of the vendor's Credit Limits
    /// screen (census 10.1). Purely additive with no back-fill — an existing ledger reads no limit and both flags
    /// off, which is what a v53 ledger was. ⚠️ The limit column is NULLable with NO default on purpose: a limit of
    /// <b>zero</b> is a real, blocking value, so it cannot double as "unset". See <see cref="MigrateV53ToV54"/>).
    /// v53 was the latest bump
    /// (the <b>two Voucher Type user flags</b>: <c>print_after_saving</c> and
    /// <c>provide_narration_for_each_ledger</c> on <c>voucher_types</c>, both <c>INTEGER NOT NULL DEFAULT 0</c>.
    /// Both are ATTESTED fields of the vendor's Voucher Type screen; this is the storage half of the slice that
    /// gave that screen an implementation (census 2.4/5.11). Purely additive with no back-fill — an existing type
    /// reads both OFF, which is what a v52 type was. See <see cref="MigrateV52ToV53"/>).
    /// v52 was the latest bump
    /// (the <b>voucher edit log</b>: one new table <c>voucher_edit_log</c> + its <c>company_id</c> index, recording
    /// every Cancel / Delete / Alter / memorandum-conversion applied to a posted voucher, with the pre-change
    /// voucher serialised into <c>before_snapshot</c>. Purely additive - no column is added to any existing table,
    /// so no existing row is rewritten and no DEFAULT can back-fill a figure. See <see cref="MigrateV51ToV52"/>).
    /// v51 was the latest bump
    /// (the <b>GST five-level hierarchy masters</b>: a four-column <c>MasterGstDetails</c> block on <c>groups</c> and
    /// on <c>stock_groups</c>, the same block prefixed <c>gst_default_</c> on <c>companies</c>, and the two
    /// independent source-order options <c>gst_source_of_hsn_sac</c> / <c>gst_source_of_rate</c>. ⚠️ <b>The only bump
    /// where a fresh database and a migrated one deliberately hold DIFFERENT values</b> — fresh = LedgerFirst (the
    /// column default), upgraded = StockItemFirst (an explicit <c>UPDATE</c>, so no existing book's figures move).
    /// See <see cref="MigrateV50ToV51"/>). v50 was
    /// (the <b>negative-stock warning toggle</b>: one <c>warn_on_negative_stock INTEGER NOT NULL <b>DEFAULT 1</b></c>
    /// column on <c>companies</c>. ⚠️ <b>The ONLY company flag in this schema that defaults TRUE.</b> Every other one
    /// defaults 0, so "column absent" and "flag off" coincide and a missed read path is harmless; here they do not
    /// coincide, and a read path that treats an absent value as <c>false</c> silently switches warnings OFF on every
    /// upgraded book. See <see cref="MigrateV49ToV50"/>). v49 was
    /// (the <b>accounting-invoice flag</b>: one <c>INTEGER NOT NULL DEFAULT 0</c> column on <c>vouchers</c>
    /// (<c>is_accounting_invoice</c>) recording that a Sales voucher was posted from the Accounting Invoice
    /// (service-invoice) entry mode, so the printed document type is a PERSISTED FACT rather than an inference from
    /// the posted GST legs — a zero-rated or wholly-exempt service invoice posts no tax leg yet is still a Rule-46
    /// tax invoice. Existing v48 rows read 0 = "not an accounting invoice" and print exactly as before). v48 was
    /// voucher-numbering S5 — the <b>counterparty captured field</b>: two nullable columns on <c>vouchers</c>
    /// (<c>reference_no</c>, <c>reference_date</c>) holding the other party's document number/date — "Supplier
    /// Invoice No." on a Purchase, "Reference No." on a Sales — a distinct field from the CDN-only
    /// <c>original_invoice_number</c>). v47 was voucher-numbering S3 — the per-type numbering config: three additive
    /// columns on <c>voucher_types</c>
    /// (<c>prevent_duplicate</c>, <c>number_width</c>, <c>prefill_with_zero</c>) plus two date-keyed affix child
    /// tables (<c>voucher_type_prefix</c>, <c>voucher_type_suffix</c>) and their indexes). v46 was Phase 10.5
    /// WI-10 Gap 2 — the item-invoice line unit: one nullable <c>unit_id</c> column on
    /// <c>voucher_inventory_lines</c>. v45 was Phase 10.5
    /// slice 7 — WI-4 party Mailing Details: four nullable TEXT columns on <c>ledgers</c>. v44 was the Phase 9
    /// slice 7a — Rule-88A set-off + electronic ledgers + PMT-06/DRC-03: the <c>gst_setoff_lines</c> +
    /// <c>itc_reversals</c> + <c>gst_challans</c> + <c>gst_drc03</c> tables + their indexes, and the adjustment
    /// columns on <c>entry_lines</c>/<c>voucher_types</c>; v43 = Phase 9 slice 6 GSTR-2A/2B inbound core with the
    /// <c>gstr2b_*</c>/<c>ims_status</c> tables + §17(5) columns). The full v1→v44 history is
    /// documented on each <c>MigrateVNToVN+1</c> constant below and summarised on the class; a fresh database is stamped
    /// straight to this version via <see cref="CreateV1"/>, while an older database is migrated up to it one version at a
    /// time. Keep this in lock-step with <see cref="CreateV1"/>: any table/column/index added to a migration must also
    /// appear in <see cref="CreateV1"/> (the migration-equivalence test enforces this).</summary>
    public const int CurrentVersion = 76;

    /// <summary>The scale forex amounts and rates are stored at (× 1,000,000 = "micros"), as INTEGER.</summary>
    public const long ForexScale = 1_000_000L;

    /// <summary>The scale stock quantities are stored at (× 1,000,000 = "micros"), as INTEGER — covers a
    /// unit's 0–4 decimals exactly with headroom, so quantities round-trip losslessly (no binary float).</summary>
    public const long QuantityScale = 1_000_000L;

    /// <summary>
    /// The full create DDL for a brand-new database at <see cref="CurrentVersion"/>. Executed inside a
    /// transaction when a database is first created (or opened empty); a fresh DB is stamped straight to
    /// the current version, so this DDL already includes every column/table added by later migrations.
    /// Foreign keys wire the aggregate together; <c>PRAGMA foreign_keys</c> is enabled per connection.
    /// </summary>
    public const string CreateV1 = """
        CREATE TABLE schema_version (
            version     INTEGER NOT NULL
        );

        CREATE TABLE companies (
            id                       TEXT    NOT NULL PRIMARY KEY,
            name                     TEXT    NOT NULL,
            mailing_name             TEXT    NOT NULL,
            address                  TEXT        NULL,
            country                  TEXT    NOT NULL,
            state                    TEXT        NULL,
            pin                      TEXT        NULL,
            financial_year_start     TEXT    NOT NULL,
            books_begin_from         TEXT    NOT NULL,
            base_currency_symbol     TEXT    NOT NULL,
            base_currency_name       TEXT    NOT NULL,
            decimal_places           INTEGER NOT NULL,
            decimal_unit_name        TEXT    NOT NULL,
            primary_cost_category    TEXT    NOT NULL,
            main_location            TEXT    NOT NULL,
            -- The reserved Profit & Loss head (NOT one of the 28 groups); persisted as its own group row
            -- and pointed at here so the P&L A/c ledger's group resolves on reload.
            profit_and_loss_head_id  TEXT        NULL REFERENCES groups(id),
            -- v13 core GST (catalog §12): company GST config; gst_enabled = 0 for every existing company.
            gst_enabled          INTEGER NOT NULL DEFAULT 0,   -- 0/1
            gstin                TEXT        NULL,             -- 15-char GSTIN, NULL when unset
            gst_home_state       TEXT        NULL,             -- 2-digit GST state code
            gst_reg_type         INTEGER     NULL,             -- GstRegistrationType enum ordinal
            gst_applicable_from  TEXT        NULL,             -- ISO yyyy-MM-dd, or NULL
            gst_periodicity      INTEGER     NULL,             -- GstReturnPeriodicity enum ordinal
            -- v40 (Phase 9 slice 3): composition-scheme config. Both NULL unless gst_reg_type = Composition, so an
            -- existing (Regular/off) company is byte-identical (ER-13). CMP-08 / GSTR-4 are recomputed projections.
            composition_sub_type    INTEGER     NULL,          -- CompositionSubType enum ordinal; NULL unless reg_type=Composition
            composition_opt_in_date TEXT        NULL,          -- ISO yyyy-MM-dd (CMP-02 opt-in), or NULL
            -- v41 (Phase 9 slice 4a): e-invoice config (non-secret). All default off/NULL/threshold, so an e-invoicing-off
            -- company is byte-identical (ER-13). einvoice_aato_threshold_paisa = ₹5 cr (5,000,000,000 paisa, DP-11).
            einvoicing_enabled              INTEGER NOT NULL DEFAULT 0,           -- 0/1 (F11 e-invoicing gate)
            einvoice_applicable_from        TEXT        NULL,                     -- ISO yyyy-MM-dd, or NULL
            einvoice_aato_threshold_paisa   INTEGER NOT NULL DEFAULT 5000000000,  -- ₹5 cr in paisa (configurable, DP-11)
            einvoice_applicability_override INTEGER NOT NULL DEFAULT 0,           -- 0/1 (sticky manual override)
            einvoice_exemption_classes      INTEGER NOT NULL DEFAULT 0,           -- EInvoiceExemptionClass [Flags] ordinal
            einvoice_reporting_age_applies  INTEGER NOT NULL DEFAULT 0,           -- 0/1 (30-day age limit; AATO >= ₹10 cr)
            -- v41 connector mode (non-secret): GstConnectorMode ordinal (OfflineJson=0, CustomerNicDirect=1, Gsp=2).
            gst_connector_mode              INTEGER NOT NULL DEFAULT 0,           -- OfflineJson=0
            -- v41 B2C dynamic QR config (non-secret; the projection lands in S4b). b2c_qr_aato_threshold_paisa = ₹500 cr.
            b2c_dynamic_qr_enabled          INTEGER NOT NULL DEFAULT 0,           -- 0/1
            b2c_qr_aato_threshold_paisa     INTEGER NOT NULL DEFAULT 500000000000,-- ₹500 cr in paisa (configurable, DP-28)
            b2c_qr_upi_id                   TEXT        NULL,                     -- payee UPI VPA, or NULL
            b2c_qr_payee_name               TEXT        NULL,                     -- payee name, or NULL
            -- v41 NIC live-path creds — PROTECTED-AT-REST ciphertext BLOBs (ER-16). NEVER plaintext, NEVER a GSP/vendor
            -- cred, NEVER the portal password/DSC, NEVER exported and NEVER read into GstConfig. Written exclusively by
            -- the INicCredentialStore impl; the pure company INSERT/SELECT leaves them out (they default NULL).
            nic_client_id_enc               BLOB        NULL,
            nic_client_secret_enc           BLOB        NULL,
            nic_api_username_enc            BLOB        NULL,
            nic_api_password_enc            BLOB        NULL,
            -- v42 (Phase 9 slice 5): e-Way Bill config (non-secret). All default off/NULL/₹50,000/Rule138Default/1, so an
            -- e-Way-off company is byte-identical (ER-13). The live NIC path REUSES gst_connector_mode + nic_*_enc above
            -- (no new secret column). eway_threshold_paisa = ₹50,000 (5,000,000 paisa, Rule 138 default; STRICT >).
            eway_bill_enabled               INTEGER NOT NULL DEFAULT 0,           -- 0/1 (F11 e-Way gate)
            eway_applicable_from            TEXT        NULL,                     -- ISO yyyy-MM-dd, or NULL
            eway_threshold_paisa            INTEGER NOT NULL DEFAULT 5000000,     -- ₹50,000 in paisa (configurable)
            eway_consignment_basis          INTEGER NOT NULL DEFAULT 0,           -- EWayConsignmentBasis ordinal (Rule138Default=0)
            eway_intrastate_applicable      INTEGER NOT NULL DEFAULT 1,           -- 0/1 (some states exempt intra-state)
            -- v43 (Phase 9 slice 6): the GSTR-2B reconciliation tolerance (a MATCHING parameter only, never a posted
            -- figure — ER-14). Both default 0 ⇒ exact-match reconciliation ⇒ a company that never touches 2B is
            -- byte-identical (ER-13). Persisted so a saved tolerance survives reload (finding #5).
            recon_value_tolerance_paisa     INTEGER NOT NULL DEFAULT 0,           -- paisa slack on taxable/tax (0 = exact)
            recon_date_window_days          INTEGER NOT NULL DEFAULT 0,           -- ± day window on doc-date (0 = same-day)
            -- v20 (Phase 6 slice 4; RQ-22; DP-7): F11 "Use separate Actual & Billed Quantity columns" — a pure
            -- persisted toggle (cannot be inferred). 0/1, default 0 so an existing company is byte-identical (ER-13).
            use_separate_actual_billed_qty INTEGER NOT NULL DEFAULT 0,  -- 0/1
            -- v21 (Phase 6 slice 5; RQ-26): F11 "Enable multiple Price Levels" — a pure persisted toggle (cannot be
            -- inferred). 0/1, default 0 so an existing company is byte-identical (ER-13).
            enable_multiple_price_levels INTEGER NOT NULL DEFAULT 0,    -- 0/1
            -- v24 (Phase 6 slice 8; RQ-45): F11 "Enable Job Order Processing" — a pure persisted toggle (cannot be
            -- inferred). 0/1, default 0 so an existing company is byte-identical (ER-13).
            enable_job_order_processing INTEGER NOT NULL DEFAULT 0,     -- 0/1
            -- v25 (Phase 7 slice 1): TDS/TCS deductor/collector config (F11 Enable TDS/TCS). All default 0/NULL for
            -- every existing company, so a non-TDS/TCS company is byte-identical (ER-13). The deductor identity
            -- (TAN/type/responsible person/surcharge/cess/periodicity) is SHARED by TDS and TCS (one TAN files both
            -- 26Q and 27EQ) and stored once here.
            tds_enabled                    INTEGER NOT NULL DEFAULT 0,  -- 0/1
            tcs_enabled                    INTEGER NOT NULL DEFAULT 0,  -- 0/1
            tan                            TEXT        NULL,            -- 10-char TAN, NULL when unset
            deductor_type                  INTEGER     NULL,            -- DeductorType enum ordinal
            responsible_person_name        TEXT        NULL,
            responsible_person_pan         TEXT        NULL,            -- 10-char PAN, NULL when unset
            responsible_person_designation TEXT        NULL,
            responsible_person_address     TEXT        NULL,
            surcharge_applicable           INTEGER NOT NULL DEFAULT 0,  -- 0/1
            cess_applicable                INTEGER NOT NULL DEFAULT 0,  -- 0/1
            tds_periodicity                INTEGER     NULL,            -- TdsTcsPeriodicity enum ordinal
            tds_applicable_from            TEXT        NULL,            -- ISO yyyy-MM-dd, or NULL
            tcs_applicable_from            TEXT        NULL,            -- ISO yyyy-MM-dd, or NULL
            -- v30 (Phase 8 slice 1): Payroll F11 toggles. Both default 0 for every existing company, so a company
            -- that never enables Payroll is byte-identical and carries no payroll masters (ER-13).
            payroll_enabled                INTEGER NOT NULL DEFAULT 0,  -- 0/1 (F11 "Maintain Payroll")
            payroll_statutory_enabled      INTEGER NOT NULL DEFAULT 0,  -- 0/1 (F11 "Enable Payroll Statutory")
            -- v33 (Phase 8 slice 4): establishment Provident-Fund config. pf_config_enabled = 0 for every existing
            -- company, so a company not enrolled for PF is byte-identical (ER-13); the other columns carry defaults.
            pf_config_enabled              INTEGER NOT NULL DEFAULT 0,  -- 0/1 (PF establishment enrolled)
            pf_epf_rate_bp                 INTEGER NOT NULL DEFAULT 1200, -- EPF rate basis points (1200=12% / 1000=10%)
            pf_establishment_code          TEXT        NULL,            -- EPFO establishment/PF code, or NULL
            pf_cap_at_ceiling              INTEGER NOT NULL DEFAULT 1,   -- 0/1 (default cap EPF wages at ceiling)
            -- v34 (Phase 8 slice 5): establishment Employees'-State-Insurance config. esi_config_enabled = 0 for every
            -- existing company, so a company not enrolled for ESI is byte-identical (ER-13); the other columns carry
            -- defaults. The employer_code is the 17-digit ESIC establishment code (NOT the per-employee 10-digit IP).
            esi_config_enabled             INTEGER NOT NULL DEFAULT 0,  -- 0/1 (ESI establishment enrolled)
            esi_ee_rate_bp                 INTEGER NOT NULL DEFAULT 75,  -- employee ESI rate basis points (75=0.75%)
            esi_er_rate_bp                 INTEGER NOT NULL DEFAULT 325, -- employer ESI rate basis points (325=3.25%)
            esi_employer_code              TEXT        NULL,            -- 17-digit ESIC establishment employer code, or NULL
            -- v35 (Phase 8 slice 6): establishment Professional-Tax config. pt_config_enabled = 0 for every existing
            -- company, so a company not enrolled for PT is byte-identical (ER-13). pt_state = active PT state (2-digit
            -- GST state code, or NULL = "None"); pt_wage_basis = PtWageBasis ordinal (0 = gross earnings). The editable
            -- per-state slab bands live in the pt_slab_bands table below.
            pt_config_enabled              INTEGER NOT NULL DEFAULT 0,  -- 0/1 (PT establishment enrolled)
            pt_state                       TEXT        NULL,            -- active PT state (2-digit GST state code), or NULL = None
            pt_registration_number         TEXT        NULL,            -- PT enrolment/registration number, or NULL
            pt_wage_basis                  INTEGER NOT NULL DEFAULT 0,  -- PtWageBasis enum ordinal (0 = GrossEarnings)
            -- v36 (Phase 8 slice 7): establishment §192 salary-TDS toggle. salary_tds_enabled = 0 for every existing
            -- company, so a company that never deducts salary-TDS is byte-identical (ER-13). The deductor/TAN facts
            -- reuse the Phase-7 tds columns above; only this toggle is new. Per-employee Form-12BB declarations live in
            -- the employee_tax_declarations table below.
            salary_tds_enabled             INTEGER NOT NULL DEFAULT 0,  -- 0/1 (§192 salary-TDS enabled)
            -- v37 (Phase 8 slice 9): establishment Gratuity + statutory-Bonus config. Both *_enabled default 0 for
            -- every existing company, so a company that provisions neither is byte-identical (ER-13); the other
            -- columns carry statutory defaults. Money is integer paisa (NFR-3): gratuity cap ₹20,00,000 = 200000000
            -- paisa; bonus calc ceiling ₹7,000 = 700000 paisa. gratuity_wage_basis = GratuityWageBasis ordinal
            -- (0 = Basic+DA); gratuity_population = GratuityProvisionPopulation ordinal (0 = all active).
            gratuity_config_enabled        INTEGER NOT NULL DEFAULT 0,  -- 0/1 (Gratuity provisioning enrolled)
            gratuity_cap_paisa             INTEGER NOT NULL DEFAULT 200000000, -- §4(3) cap, paisa (₹20,00,000)
            gratuity_wage_basis            INTEGER NOT NULL DEFAULT 0,  -- GratuityWageBasis ordinal (0 = Basic+DA)
            gratuity_population            INTEGER NOT NULL DEFAULT 0,  -- GratuityProvisionPopulation ordinal (0 = all active)
            bonus_config_enabled           INTEGER NOT NULL DEFAULT 0,  -- 0/1 (statutory Bonus enrolled)
            bonus_rate_bp                  INTEGER NOT NULL DEFAULT 833, -- bonus rate basis points (833 = 8.33%), clamped [833,2000]
            bonus_calc_ceiling_paisa       INTEGER NOT NULL DEFAULT 700000, -- §12 calc ceiling, paisa (₹7,000)
            bonus_minimum_wage_paisa       INTEGER NOT NULL DEFAULT 0,  -- state minimum wage, paisa (0 = fall back to ₹7,000)
            bonus_prorate                  INTEGER NOT NULL DEFAULT 1,  -- 0/1 (prorate mid-year joiner by months worked)
            -- v50 (plan.md NS-4): "Warn on Negative Stock Balance" — a pure persisted, ADVISORY toggle. Negative
            -- stock is never blocked (NS-3); this decides only whether the operator is warned about it.
            -- ⚠️ DEFAULT 1 — the ONLY company flag here that defaults TRUE. "Column absent" and "flag off" are
            -- therefore NOT the same thing, unlike every 0-defaulted flag above: MigrateV49ToV50 must also use
            -- DEFAULT 1 (it does), or every upgraded book comes up with warnings silently switched off.
            warn_on_negative_stock         INTEGER NOT NULL DEFAULT 1,  -- 0/1 (advisory only; default ON)
            -- v51 (plan.md WF-1 / register IV-1): the five-level GST master hierarchy. Two INDEPENDENT source-order
            -- options + the COMPANY-level default GST block, which is the last level of both orders.
            -- ⚠️ R7, corrected by the owed review (lens 3 finding 5): "the reference application ships them
            -- separately" is a [web], A14-UNVERIFIED claim — ZERO corpus hits for "Source of HSN/SAC", "Source of
            -- GST Rate" or a GST-rate hierarchy across the ten PDFs. See GstDetailSource's remarks for the full
            -- sourcing. Two schema columns rest on it.
            -- ⚠️ DEFAULT 0 = LedgerFirst is the FRESH-company value and MUST stay 0 on both sides of the migration
            -- (the equivalence test compares the DEFAULT literal). Existing books are moved to StockItemFirst by an
            -- explicit UPDATE inside MigrateV50ToV51 — NOT by this default. See that constant for why.
            gst_source_of_hsn_sac          INTEGER NOT NULL DEFAULT 0,  -- GstDetailSource ordinal (0 = LedgerFirst)
            gst_source_of_rate             INTEGER NOT NULL DEFAULT 0,  -- GstDetailSource ordinal (0 = LedgerFirst)
            gst_default_hsn_sac            TEXT        NULL,            -- company default HSN/SAC (4/6/8 digits)
            gst_default_taxability         INTEGER     NULL,            -- GstTaxability ordinal (NULL = no block)
            gst_default_rate_bp            INTEGER     NULL,            -- company default rate in basis points
            gst_default_supply_type        INTEGER     NULL,            -- GstSupplyType ordinal (Goods/Services)
            -- v56 (census 16.2): Security Control. The company gate is the vendor's F12 "Use User Access Control";
            -- the two policy columns are the Alt+K > Password Policy settings. ALL THREE default OFF, so "column
            -- absent" and "feature off" coincide — the opposite of warn_on_negative_stock above, and deliberately
            -- so: a pre-v56 company had no access control, no users and no policy, and that is what these say.
            -- password_expiry_days is NULLable with NO default because 0 days is not "never expires".
            use_user_access_control        INTEGER NOT NULL DEFAULT 0,  -- 0/1 (F12 "Use User Access Control")
            password_min_length            INTEGER NOT NULL DEFAULT 0,  -- 0 = no minimum
            password_expiry_days           INTEGER     NULL,            -- NULL = never expires
            -- v58 (census 9.8 / 9.7 / 9.6): the three F11 feature gates for inventory tracking and costing.
            -- Declarations byte-identical to MigrateV57ToV58. All default 0 — every pre-v58 company had none of
            -- these features, so "column absent" and "feature off" coincide.
            use_tracking_numbers           INTEGER NOT NULL DEFAULT 0,  -- 0/1 F11 "Use tracking numbers (enables delivery and receipt notes)"
            enable_cost_tracking           INTEGER NOT NULL DEFAULT 0,  -- 0/1 F11 "Enable Cost Tracking"
            enable_job_costing             INTEGER NOT NULL DEFAULT 0,  -- 0/1 F11 "Enable Job Costing"
            -- v59 (census 15.1 State VAT · 15.6 CST): the vendor's Company VAT Details screen, reached from F11
            -- "Enable Value Added Tax (VAT)". Declarations byte-identical to MigrateV58ToV59. vat_enabled = 0 for
            -- every pre-v59 company, so a non-VAT company is byte-identical (ER-13).
            -- 🔴 vat_cst_rate_form_c_bp carries NO seeded rate. The 2% concessional Form-C rate could not be
            -- retrieved from an official source for this slice; see MigrateV58ToV59 for the full note.
            vat_enabled                    INTEGER NOT NULL DEFAULT 0,  -- 0/1 F11 "Enable Value Added Tax (VAT)"
            vat_tin                        TEXT        NULL,            -- vendor "TIN"; state-issued, format NOT validated
            vat_interstate_st_number       TEXT        NULL,            -- vendor "Interstate sales tax number"
            vat_applicable_from            TEXT        NULL,            -- ISO yyyy-MM-dd, vendor "VAT applicable from"
            vat_periodicity                INTEGER     NULL,            -- VatReturnPeriodicity ordinal (0 = Monthly)
            vat_dealer_type                INTEGER     NULL,            -- VatDealerType ordinal (0 = Regular, 1 = Composite)
            vat_cst_rate_form_c_bp         INTEGER     NULL,            -- vendor "CST Rate Against Form C", basis points
            -- v61 (census 6.23): the operator's override of the FIRST registration's vendor "Registration Name".
            -- NULL — every pre-v61 company — means the vendor's auto-generated "<State> Registration".
            -- Declaration byte-identical to MigrateV60ToV61.
            gst_primary_registration_name  TEXT        NULL,
            -- v67 (census 3.7): the TWO F12 (Configure) switches that GATE the two godown fields. 🔴 THESE ARE
            -- THE POINT OF THE ROW, not an extra: help.tallysolutions.com/inventory-storage-using-godowns-
            -- locations-tally/ (opened by content 2026-10-16) rules "What you see on the screen can vary based
            -- on your choices. Press F12 (Configure) to change the options.", and says of the first in terms:
            -- "setting this option to Yes to displays the Allow storage of materials option on the Godown
            -- Creation screen." Adding either godown field UNCONDITIONALLY would itself be a divergence.
            -- Both default 0 — a pre-v67 company had neither switch — so "column absent" and "switch off"
            -- coincide and the godown screen looks exactly as it did (ER-13). Declarations byte-identical to
            -- MigrateV66ToV67.
            config_allow_storage_of_materials INTEGER NOT NULL DEFAULT 0,  -- 0/1 F12 "Allow storage of materials"
            config_use_address_for_locations  INTEGER NOT NULL DEFAULT 0   -- 0/1 F12 "Use address for Locations"
        );

        -- ═══════════════════════════════════════════════════════════════════════════════════════════════════
        -- v56 (census 16.2) — SECURITY CONTROL. Three additive tables. 🔴 R13: company_users.password_hash is a
        -- ONE-WAY PBKDF2-HMAC-SHA256 verifier and there is NO reversible copy of a password anywhere in this
        -- schema. See Schema.MigrateV55ToV56 and Apex.Ledger.Security.PasswordHash for the full specification.
        -- ═══════════════════════════════════════════════════════════════════════════════════════════════════
        CREATE TABLE security_levels (
            id                       TEXT    NOT NULL PRIMARY KEY,
            company_id               TEXT    NOT NULL REFERENCES companies(id),
            name                     TEXT    NOT NULL,   -- "Owner", "Data Entry Operator", or an operator's own
            is_owner                 INTEGER NOT NULL DEFAULT 0,  -- 0/1; an owner level reaches everything
            use_basic_facilities_of  TEXT        NULL,   -- vendor caption "Use Basic Facilities of"; NULL = none
            days_allowed_back_dated  INTEGER NOT NULL DEFAULT 0,  -- "Days Allowed for Back Dated Vouchers"
            cut_off_date_back_dated  TEXT        NULL,   -- "Cut-off date for Backdated vouchers", ISO yyyy-MM-dd
            level_order              INTEGER NOT NULL DEFAULT 0   -- creation order, so the screen is deterministic
        );
        CREATE INDEX ix_security_levels_company ON security_levels(company_id);

        CREATE TABLE security_level_rules (
            id          TEXT    NOT NULL PRIMARY KEY,
            company_id  TEXT    NOT NULL REFERENCES companies(id),
            level_id    TEXT    NOT NULL REFERENCES security_levels(id),
            facility    TEXT    NOT NULL,   -- the report/master name the row grades (free text — see the domain)
            access_type INTEGER NOT NULL,   -- SecurityAccessType ordinal (0 FullAccess … 5 Preview)
            disallowed  INTEGER NOT NULL DEFAULT 0,  -- 0/1; 1 = a DISALLOW row. Deny beats allow.
            rule_order  INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_security_level_rules_company ON security_level_rules(company_id);

        CREATE TABLE company_users (
            id              TEXT    NOT NULL PRIMARY KEY,
            company_id      TEXT    NOT NULL REFERENCES companies(id),
            level_id        TEXT    NOT NULL REFERENCES security_levels(id),
            user_name       TEXT    NOT NULL,
            -- 🔴 ONE-WAY VERIFIER ONLY: "PBKDF2-SHA256$<iterations>$<salt-b64>$<hash-b64>". NULL = no password
            -- set (a real state). NEVER a password, never encrypted-and-recoverable, never a bare SHA. Do NOT
            -- copy SqliteNicCredentialStore's AES-under-a-hard-coded-pepper pattern here: that is reversible
            -- protection of a credential the app must replay, and it is categorically wrong for a login password.
            password_hash   TEXT        NULL,
            password_set_on TEXT        NULL,   -- ISO-8601 round-trip ("o") with offset; NULL when no password
            is_active       INTEGER NOT NULL DEFAULT 1,
            user_order      INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_company_users_company ON company_users(company_id);

        CREATE TABLE nature_of_payment (
            id                         TEXT    NOT NULL PRIMARY KEY,
            company_id                 TEXT    NOT NULL REFERENCES companies(id),
            section_code               TEXT    NOT NULL,   -- income-tax section (e.g. 194J(b))
            name                       TEXT    NOT NULL,
            rate_with_pan_bp           INTEGER NOT NULL,   -- basis points (1000 = 10%)
            rate_without_pan_bp        INTEGER NOT NULL,   -- §206AA no-PAN rate in basis points
            single_threshold_micro     INTEGER     NULL,   -- single-transaction threshold, rupees × 1,000,000
            cumulative_threshold_micro INTEGER     NULL,   -- cumulative-FY threshold, rupees × 1,000,000
            fvu_code                   TEXT    NOT NULL,   -- Form 26Q / FVU section code (e.g. 94J-B)
            effective_from             TEXT        NULL,   -- ISO yyyy-MM-dd, or NULL
            is_predefined              INTEGER NOT NULL DEFAULT 0,
            -- v71 (census 6.28 clause i): the numeric Nature of Remittance the operator enters on the master, or
            -- NULL. Declaration byte-identical to MigrateV70ToV71.
            nature_of_remittance       TEXT        NULL,
            -- v73 (T2-188): the F12 "Allow transporter category" option. Declaration byte-identical to MigrateV72ToV73.
            allow_transporter_category INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_nature_of_payment_company ON nature_of_payment(company_id);

        CREATE TABLE nature_of_goods (
            id                  TEXT    NOT NULL PRIMARY KEY,
            company_id          TEXT    NOT NULL REFERENCES companies(id),
            collection_code     TEXT    NOT NULL,   -- §206C Form-27EQ collection code (e.g. 6CE)
            name                TEXT    NOT NULL,
            rate_with_pan_bp    INTEGER NOT NULL,
            rate_without_pan_bp INTEGER NOT NULL,   -- §206CC no-PAN rate in basis points
            threshold_micro     INTEGER     NULL,   -- value threshold, rupees × 1,000,000
            base_includes_gst   INTEGER NOT NULL DEFAULT 1,  -- 0/1
            fvu_code            TEXT    NOT NULL,
            effective_from      TEXT        NULL,
            is_predefined       INTEGER NOT NULL DEFAULT 0,
            is_legacy           INTEGER NOT NULL DEFAULT 0,  -- 0/1 (206C(1H) year-gated)
            legacy_cutoff       TEXT        NULL             -- ISO yyyy-MM-dd cut-off, or NULL
        );
        CREATE INDEX ix_nature_of_goods_company ON nature_of_goods(company_id);

        -- v72 (census 6.28 clause ii / 6.36): the DATED rate lines of a Nature of Payment / Nature of Goods (TDS / TCS
        -- Details (History), Ctrl+I). The master row is the FIRST line; these are the later ones. Declarations
        -- byte-identical to MigrateV71ToV72. EMPTY for every pre-v72 nature, so nothing computes differently.
        CREATE TABLE nature_of_payment_rate_lines (
            company_id                 TEXT    NOT NULL REFERENCES companies(id),
            nature_id                  TEXT    NOT NULL,   -- bare nature_of_payment id (no FK, like ledgers and tds_lines)
            applicable_from            TEXT    NOT NULL,   -- ISO yyyy-MM-dd; the first date this line governs
            rate_with_pan_bp           INTEGER NOT NULL,   -- basis points (1000 = 10%)
            rate_without_pan_bp        INTEGER NOT NULL,   -- §206AA no-PAN rate in basis points
            single_threshold_micro     INTEGER     NULL,   -- single-transaction threshold, rupees × 1,000,000
            cumulative_threshold_micro INTEGER     NULL,   -- cumulative-FY threshold, rupees × 1,000,000
            PRIMARY KEY (nature_id, applicable_from)
        );
        CREATE INDEX ix_nature_of_payment_rate_lines_company ON nature_of_payment_rate_lines(company_id);
        CREATE TABLE nature_of_goods_rate_lines (
            company_id                 TEXT    NOT NULL REFERENCES companies(id),
            nature_id                  TEXT    NOT NULL,   -- bare nature_of_goods id (no FK, like ledgers and tcs_lines)
            applicable_from            TEXT    NOT NULL,   -- ISO yyyy-MM-dd; the first date this line governs
            rate_with_pan_bp           INTEGER NOT NULL,   -- basis points
            rate_without_pan_bp        INTEGER NOT NULL,   -- §206CC no-PAN rate in basis points
            threshold_micro            INTEGER     NULL,   -- value threshold, rupees × 1,000,000
            PRIMARY KEY (nature_id, applicable_from)
        );
        CREATE INDEX ix_nature_of_goods_rate_lines_company ON nature_of_goods_rate_lines(company_id);

        CREATE TABLE gst_rate_slabs (
            id            TEXT    NOT NULL PRIMARY KEY,
            company_id    TEXT    NOT NULL REFERENCES companies(id),
            rate_bp       INTEGER NOT NULL,   -- integrated GST rate in basis points (1800 = 18%)
            label         TEXT    NOT NULL,
            is_predefined INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_gst_rate_slabs_company ON gst_rate_slabs(company_id);

        -- v38 (Phase 9 slice 1): the dated GST 2.0 rate-history master. One row = one dated rate-applicability window,
        -- optionally HSN-keyed, so a voucher-dated rate can be resolved (28% before 22-Sep-2025, 40% after). Empty for
        -- a company that never enables advanced GST (ER-13). Both effective bounds are INCLUSIVE.
        CREATE TABLE gst_rate_history (
            id               TEXT    NOT NULL PRIMARY KEY,
            company_id       TEXT    NOT NULL REFERENCES companies(id),
            hsn_sac          TEXT        NULL,   -- specific HSN/SAC carve-out; NULL = generic slab
            rate_bp          INTEGER NOT NULL,   -- integrated rate in basis points (4000 = 40%)
            rate_class       INTEGER NOT NULL,   -- GstRateClass ordinal (Standard/Merit/Special/DeMerit/CarveOut/Legacy)
            effective_from   TEXT    NOT NULL,   -- ISO yyyy-MM-dd, inclusive
            effective_to     TEXT        NULL,   -- ISO yyyy-MM-dd, inclusive; NULL = open-ended
            valuation_basis  INTEGER NOT NULL DEFAULT 0,  -- GstValuationBasis ordinal (TransactionValue=0, RetailSalePrice=1)
            label            TEXT    NOT NULL,
            is_predefined    INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_gst_rate_history_company ON gst_rate_history(company_id);

        -- v38 (Phase 9 slice 1): the dated Compensation-Cess master (three FY2025-26 windows; three valuation modes).
        -- Empty for a company that bears no cess ⇒ zero cess + no Cess ledger (ER-2/ER-13). Bounds are INCLUSIVE.
        CREATE TABLE gst_cess_rates (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            hsn_sac                TEXT        NULL,   -- goods this cess applies to; NULL = generic
            valuation_mode         INTEGER NOT NULL,   -- CessValuationMode ordinal (AdValorem=0, Specific=1, RetailSalePriceFactor=2)
            cess_rate_bp           INTEGER NOT NULL DEFAULT 0,  -- ad-valorem % in bp (0 unless AdValorem)
            cess_per_unit_paisa    INTEGER NOT NULL DEFAULT 0,  -- specific per-unit amount, paisa (0 unless Specific)
            cess_rsp_factor_millis INTEGER NOT NULL DEFAULT 0,  -- RSP multiplier x1000 (0.32R -> 320; 0 unless RspFactor)
            effective_from         TEXT    NOT NULL,   -- ISO yyyy-MM-dd, inclusive
            effective_to           TEXT        NULL,   -- ISO yyyy-MM-dd, inclusive; NULL = open-ended
            label                  TEXT    NOT NULL,
            is_predefined          INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_gst_cess_rates_company ON gst_cess_rates(company_id);

        -- v39 (Phase 9 slice 2): the notified reverse-charge category master (dated, seeded via SeedAdvancedGst; empty
        -- when RCM unused, ER-13). One row = one dated §9(3)/§9(4) applicability window. Both bounds INCLUSIVE.
        CREATE TABLE rcm_categories (
            id                   TEXT    NOT NULL PRIMARY KEY,
            company_id           TEXT    NOT NULL REFERENCES companies(id),
            notification         TEXT    NOT NULL,   -- "13/2017-CT(R)" etc.
            stream               INTEGER NOT NULL,   -- RcmStream ordinal (Section9_3=0, Section9_4=1)
            supply_nature        TEXT    NOT NULL,   -- "GTA" | "Legal" | "Cement" | ...
            supply_type          INTEGER NOT NULL,   -- GstSupplyType ordinal (Goods=0, Services=1)
            hsn_sac              TEXT        NULL,    -- goods categories (cement 2523); NULL for services
            rate_bp              INTEGER NOT NULL,
            supplier_qualifier   INTEGER NOT NULL,   -- RcmParty ordinal
            recipient_qualifier  INTEGER NOT NULL,   -- RcmParty ordinal
            effective_from       TEXT    NOT NULL,   -- ISO yyyy-MM-dd, inclusive
            effective_to         TEXT        NULL,   -- ISO yyyy-MM-dd, inclusive; NULL = open
            label                TEXT    NOT NULL,
            is_predefined        INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_rcm_categories_company ON rcm_categories(company_id);

        -- v39 (Phase 9 slice 2): RCM self-invoice (Rule 47A) + payment voucher (Rule 52) generated documents
        -- (voucher-linked, own consecutive series). Empty when RCM unused (ER-13).
        CREATE TABLE rcm_documents (
            id                 TEXT    NOT NULL PRIMARY KEY,
            company_id         TEXT    NOT NULL REFERENCES companies(id),
            doc_kind           INTEGER NOT NULL,   -- RcmDocumentKind ordinal (SelfInvoice=0, PaymentVoucher=1)
            source_voucher_id  TEXT    NOT NULL REFERENCES vouchers(id),
            series_number      INTEGER NOT NULL,   -- consecutive per-company self-invoice/payment series
            doc_date           TEXT    NOT NULL,   -- ISO yyyy-MM-dd (self-invoice ≤ receipt+30d)
            supplier_ledger_id TEXT        NULL REFERENCES ledgers(id)
        );
        CREATE INDEX ix_rcm_documents_company ON rcm_documents(company_id);

        -- v39 (Phase 9 slice 2): §34 credit/debit-note link to the original invoice (+ 9B target, reason). The table
        -- lands in the S2a schema but stays EMPTY until the S2b CDN engine (ER-13 byte-identical when off).
        CREATE TABLE gst_cdn_links (
            id                          TEXT    NOT NULL PRIMARY KEY,
            company_id                  TEXT    NOT NULL REFERENCES companies(id),
            cdn_voucher_id              TEXT    NOT NULL REFERENCES vouchers(id),
            cdn_type                    INTEGER NOT NULL,   -- CdnType ordinal (Credit=0, Debit=1)
            original_invoice_voucher_id TEXT        NULL REFERENCES vouchers(id),
            original_invoice_number     TEXT        NULL,
            original_invoice_date       TEXT        NULL,   -- ISO yyyy-MM-dd (§34(2) FY basis)
            reason_code                 TEXT    NOT NULL,
            is_9b_target                INTEGER NOT NULL DEFAULT 1
        );
        CREATE INDEX ix_gst_cdn_links_company ON gst_cdn_links(company_id);

        -- v39 (Phase 9 slice 2): GST-on-advances (Rule 50/51) + 11A/11B adjustment. The table lands in the S2a schema
        -- but stays EMPTY until the S2b advance engine (ER-13 byte-identical when off).
        CREATE TABLE gst_advance_receipts (
            id                             TEXT    NOT NULL PRIMARY KEY,
            company_id                     TEXT    NOT NULL REFERENCES companies(id),
            receipt_voucher_id             TEXT    NOT NULL REFERENCES vouchers(id),
            is_service                     INTEGER NOT NULL DEFAULT 1,  -- 0 ⇒ goods (de-taxed)
            advance_amount_paisa           INTEGER NOT NULL,
            rate_bp                        INTEGER NOT NULL DEFAULT 0,
            inter_state                    INTEGER NOT NULL DEFAULT 0,
            pos_state_code                 TEXT        NULL,
            advance_tax_paisa              INTEGER NOT NULL DEFAULT 0,  -- 0 for goods
            adjusted_against_invoice_vid   TEXT        NULL REFERENCES vouchers(id),
            refund_voucher_id              TEXT        NULL REFERENCES vouchers(id)
        );
        CREATE INDEX ix_gst_advance_receipts_company ON gst_advance_receipts(company_id);

        -- v41 (Phase 9 slice 4a): per-voucher e-invoice IRP artefacts. The IRN / Ack / signed QR / signed INV-01 response
        -- are populated ONLY from the IRP response (never computed locally, ER-5) — NULL until Generated. Empty when
        -- e-invoicing is unused (ER-13). status = EInvoiceStatus ordinal (Pending=1).
        CREATE TABLE einvoice_records (
            id                    TEXT    NOT NULL PRIMARY KEY,
            company_id            TEXT    NOT NULL REFERENCES companies(id),
            source_voucher_id     TEXT    NOT NULL REFERENCES vouchers(id),
            document_number_upper TEXT    NOT NULL,
            status                INTEGER NOT NULL DEFAULT 1,   -- EInvoiceStatus ordinal (Pending=1)
            irn                   TEXT        NULL,             -- 64-char, FROM the IRP; NULL until Generated
            ack_no                TEXT        NULL,
            ack_date              TEXT        NULL,             -- ISO yyyy-MM-dd
            signed_qr             TEXT        NULL,             -- IRP-signed QR, stored verbatim
            signed_json           BLOB        NULL,             -- IRP-signed INV-01 response, stored verbatim
            cancelled_on          TEXT        NULL,
            cancel_reason_code    TEXT        NULL,
            error_code            TEXT        NULL,
            error_message         TEXT        NULL
        );
        CREATE INDEX ix_einvoice_records_company ON einvoice_records(company_id);

        -- v42 (Phase 9 slice 5): per-voucher e-Way Bill artefacts (Part A/B + validity + status). The 12-digit EWB number,
        -- generation timestamp and validity are populated ONLY from the portal response (never computed locally, ER-5) —
        -- NULL until Generated. Empty when e-Way is unused (ER-13). status = EWayStatus ordinal (Pending=1). The Ship-To
        -- GSTIN / closure columns exist now but only activate for a movement dated on/after 01-Aug-2026 (DP-12).
        CREATE TABLE eway_bills (
            id                      TEXT    NOT NULL PRIMARY KEY,
            company_id              TEXT    NOT NULL REFERENCES companies(id),
            source_voucher_id       TEXT    NOT NULL REFERENCES vouchers(id),
            document_number_upper   TEXT    NOT NULL,
            status                  INTEGER NOT NULL DEFAULT 1,   -- EWayStatus ordinal (Pending=1)
            supply_type             TEXT        NULL,
            sub_supply_type         TEXT        NULL,
            doc_type                TEXT        NULL,
            consignment_value_paisa INTEGER NOT NULL DEFAULT 0,
            transporter_id          TEXT        NULL,
            trans_mode              INTEGER     NULL,             -- EWayTransportMode NIC code (Road=1..Ship=4)
            vehicle_number          TEXT        NULL,
            distance_km             INTEGER NOT NULL DEFAULT 0,
            transport_doc_no        TEXT        NULL,
            ship_from_state_code    TEXT        NULL,
            ship_to_state_code      TEXT        NULL,
            is_odc                  INTEGER NOT NULL DEFAULT 0,   -- over-dimensional-cargo / multimodal-ship (20 km/day)
            ship_to_gstin           TEXT        NULL,             -- gated to 01-Aug-2026 (col exists now)
            closure_requested       INTEGER NOT NULL DEFAULT 0,
            closed_on               TEXT        NULL,
            ewb_number              TEXT        NULL,             -- 12-digit, FROM the portal; NULL until Generated
            generated_at            TEXT        NULL,             -- ISO round-trip (o), FROM the portal
            valid_upto              TEXT        NULL,             -- ISO round-trip (o), FROM the portal
            cancelled_on            TEXT        NULL,             -- ISO yyyy-MM-dd
            cancel_reason_code      TEXT        NULL,
            error_code              TEXT        NULL,
            error_message           TEXT        NULL
        );
        CREATE INDEX ix_eway_bills_company ON eway_bills(company_id);

        -- v42 (Phase 9 slice 5): per-state / per-transaction-type e-Way consignment-threshold overrides. Empty when a
        -- company keeps the flat ₹50,000 default (ER-13). Resolves on the place-of-supply state for intra-state movements.
        CREATE TABLE eway_state_thresholds (
            id               TEXT    NOT NULL PRIMARY KEY,
            company_id       TEXT    NOT NULL REFERENCES companies(id),
            state_code       TEXT    NOT NULL,   -- 2-digit GST state code
            txn_type         INTEGER NOT NULL DEFAULT 0,   -- EWayTransactionType ordinal (Regular=0)
            threshold_paisa  INTEGER NOT NULL
        );
        CREATE INDEX ix_eway_state_thresholds_company ON eway_state_thresholds(company_id);

        -- ═══════════════════════════════════════════════════════════════════════════════════════════════════
        -- v61 (census 6.23 Multiple GSTIN registrations · 6.25 GST Classification master). Two additive tables,
        -- one companies column and one vouchers column. Declarations byte-identical to MigrateV60ToV61.
        -- 🔴 BOTH TABLES ARE EMPTY IN EVERY PRE-v61 BOOK, and vouchers.gst_registration_id is NULL in every one
        -- of them, which is exactly what "this voucher belongs to the company's own registration" means. Nothing
        -- is back-filled anywhere. See Schema.MigrateV60ToV61 and Apex.Ledger.Domain.GstRegistration.
        -- ═══════════════════════════════════════════════════════════════════════════════════════════════════

        -- 6.23: the ADDITIONAL GST registrations (the second State onwards). The FIRST registration is NOT a row
        -- here — it stays in the companies table's own gstin / gst_home_state_code / … columns, where the whole
        -- GST engine already reads it. See GstRegistration for why moving it was refused.
        CREATE TABLE gst_registrations (
            id                         TEXT    NOT NULL PRIMARY KEY,
            company_id                 TEXT    NOT NULL REFERENCES companies(id),
            name                       TEXT    NOT NULL,   -- vendor "Registration Name", e.g. "Karnataka Registration"
            state_code                 TEXT    NOT NULL,   -- 2-digit GST State/UT code; unique per company
            gstin                      TEXT        NULL,   -- 15-char GSTIN/UIN
            registration_type          INTEGER NOT NULL DEFAULT 0,  -- GstRegistrationType ordinal (Regular = 0)
            applicable_from            TEXT        NULL,   -- ISO yyyy-MM-dd
            periodicity                INTEGER NOT NULL DEFAULT 0,  -- GstReturnPeriodicity ordinal (Monthly = 0)
            assessee_other_territory   INTEGER NOT NULL DEFAULT 0   -- 0/1 vendor "Assessee of Other Territory"
        );
        CREATE INDEX ix_gst_registrations_company ON gst_registrations(company_id);

        -- 6.25: the GST Classification master — a named reusable HSN/SAC + rate bundle. central/state tax are
        -- DERIVED halves of rate_bp and are deliberately NOT stored, so they cannot disagree with it.
        CREATE TABLE gst_classifications (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            name                   TEXT    NOT NULL,   -- unique per company (case-insensitively)
            hsn_sac                TEXT        NULL,   -- 4/6/8 digits
            description            TEXT        NULL,   -- vendor "Description"
            taxability             INTEGER NOT NULL DEFAULT 0,  -- GstTaxability ordinal (Taxable = 0)
            rate_bp                INTEGER     NULL,   -- INTEGRATED tax rate in basis points; NULL = none declared
            supply_type            INTEGER NOT NULL DEFAULT 0,  -- GstSupplyType ordinal (Goods = 0)
            nature_of_transaction  TEXT        NULL,   -- vendor "Nature of Transaction"; CAPTURED AND INERT
            cess_valuation_mode    INTEGER NOT NULL DEFAULT 0,  -- CessValuationMode ordinal
            cess_rate_bp           INTEGER NOT NULL DEFAULT 0,  -- ad-valorem cess, basis points
            cess_per_unit_paisa    INTEGER NOT NULL DEFAULT 0   -- vendor "Cess Rate per Unit", paisa
        );
        CREATE INDEX ix_gst_classifications_company ON gst_classifications(company_id);

        -- ═══════════════════════════════════════════════════════════════════════════════════════════════════
        -- v62 (census 2.6) — VOUCHER CLASS: the general machinery. Two additive CHILD tables of the
        -- voucher_type_classes row that v58 (census 9.9) already created; NO column is added to any existing
        -- table. Declarations byte-identical to MigrateV61ToV62.
        -- 🔴 BOTH TABLES ARE EMPTY IN EVERY PRE-v62 BOOK and nothing is back-filled: a Stock Journal transfer
        -- class — the only class v58 could express — allocates nothing and adds no ledger, so empty is the
        -- literal truth about every class that already exists.
        -- 🔴 THESE ROWS POST MONEY WITHOUT PROMPTING THE OPERATOR. See Apex.Ledger.Services.VoucherClassPosting
        -- for the exact-split and running-total rules, and VoucherClassService for what is refused at save.
        -- ═══════════════════════════════════════════════════════════════════════════════════════════════════

        -- 2.6: the vendor's "Default Accounting Allocations for all items in Invoice" — the LEDGER PRE-MAP.
        -- percent_bp is BASIS POINTS (10000 = 100%), never a decimal percentage: a third of an invoice is 33.33%
        -- and two machines storing that as binary floating point disagree in the last place, which moves a posted
        -- paisa. Same convention as vat_cst_rate_form_c_bp.
        CREATE TABLE voucher_class_ledger_allocations (
            id               TEXT    NOT NULL PRIMARY KEY,
            voucher_class_id TEXT    NOT NULL REFERENCES voucher_type_classes(id),
            ledger_id        TEXT    NOT NULL REFERENCES ledgers(id),
            percent_bp       INTEGER NOT NULL DEFAULT 0,  -- vendor "percentage" of allocation, basis points
            allocation_order INTEGER NOT NULL DEFAULT 0   -- operator's declared order; the split's remainder
                                                          -- lands on the LAST row, so this is load-bearing
        );
        CREATE INDEX ix_voucher_class_ledger_allocations_class
            ON voucher_class_ledger_allocations(voucher_class_id);

        -- 2.6: the vendor's "Additional Accounting Entries" — freight, a per-unit duty, the invoice round-off.
        -- 🔴 NO APPORTIONMENT COLUMN, ON PURPOSE. Whether one of these amounts loads onto the item lines' stock
        -- rate is ledgers.method_of_appropriation, which this product already has; a second class-level switch
        -- would be a second source of truth for the same question. See VoucherClassAdditionalEntry.
        CREATE TABLE voucher_class_additional_entries (
            id                   TEXT    NOT NULL PRIMARY KEY,
            voucher_class_id     TEXT    NOT NULL REFERENCES voucher_type_classes(id),
            ledger_id            TEXT    NOT NULL REFERENCES ledgers(id),
            calculation_type     INTEGER NOT NULL DEFAULT 0,  -- VoucherClassCalculationType ordinal (0 = N/A)
            value_basis_paisa    INTEGER NOT NULL DEFAULT 0,  -- vendor "Value Basis"; per BASE UNIT for qty type
            rounding_method      INTEGER NOT NULL DEFAULT 0,  -- VoucherClassRoundingMethod ordinal (0 = N/A)
            rounding_limit_paisa INTEGER NOT NULL DEFAULT 0,  -- vendor "Rounding Limit"; 0 when method is N/A
            remove_if_zero       INTEGER NOT NULL DEFAULT 0,  -- 0/1 vendor "Remove if Zero"
            entry_order          INTEGER NOT NULL DEFAULT 0   -- declared order; the rounding entry posts LAST
                                                              -- regardless, on the running total
        );
        CREATE INDEX ix_voucher_class_additional_entries_class
            ON voucher_class_additional_entries(voucher_class_id);

        -- v43 (Phase 9 slice 6): the immutable dated GSTR-2B/2A statement (imported external portal data — NOT the app's
        -- postings). One row = one dated statement + its source-file hash. Empty when 2B is never imported (ER-13).
        CREATE TABLE gstr2b_snapshots (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            statement_type         INTEGER NOT NULL DEFAULT 0,   -- GstStatementType (Gstr2b=0, Gstr2a=1)
            return_period          TEXT    NOT NULL,             -- "yyyy-MM"
            recipient_gstin        TEXT    NOT NULL,
            generated_on           TEXT        NULL,             -- ISO yyyy-MM-dd (portal gendt)
            source_file_hash       TEXT    NOT NULL,             -- SHA-256 hex of imported JSON (dedupe + immutability audit)
            imported_at            TEXT    NOT NULL,             -- ISO round-trip (o)
            summary_igst_paisa     INTEGER NOT NULL DEFAULT 0,
            summary_cgst_paisa     INTEGER NOT NULL DEFAULT 0,
            summary_sgst_paisa     INTEGER NOT NULL DEFAULT 0,
            summary_cess_paisa     INTEGER NOT NULL DEFAULT 0,
            -- v66 (census 6.23; gap register T2-121(ii) / T2-125): WHICH company registration this statement was
            -- imported FOR. NULL means exactly "the company's own first registration", so every pre-v66 snapshot
            -- already attributes to the registration the import path hard-coded, and MigrateV65ToV66 contains no
            -- UPDATE gstr2b_snapshots at all (ER-13). Deliberately an id and NOT a second GSTIN column: matching
            -- by recipient_gstin is the T2-121(iii) fall-through, and an id keeps saying which return this
            -- statement belongs to after the GSTIN is edited. Declarations byte-identical to MigrateV65ToV66.
            gst_registration_id    TEXT        NULL REFERENCES gst_registrations(id)
        );
        CREATE INDEX ix_gstr2b_snapshots_company ON gstr2b_snapshots(company_id);

        -- v43 (Phase 9 slice 6): one imported inward-supply record (child of a snapshot). Carries cess + the 2B
        -- ITC-Available bifurcation + the supplier-RCM flag; statement_type on the parent discriminates 2A vs 2B.
        CREATE TABLE gstr2b_lines (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            snapshot_id            TEXT    NOT NULL REFERENCES gstr2b_snapshots(id),
            supplier_gstin         TEXT    NOT NULL,
            supplier_trade_name    TEXT        NULL,
            doc_type               INTEGER NOT NULL,             -- Gstr2bDocType ordinal
            doc_number             TEXT    NOT NULL,
            doc_number_norm        TEXT        NULL,             -- normalised match key (NULL = no recoverable ref)
            doc_date               TEXT    NOT NULL,             -- ISO yyyy-MM-dd
            pos_state_code         TEXT        NULL,
            taxable_value_paisa    INTEGER NOT NULL DEFAULT 0,
            igst_paisa             INTEGER NOT NULL DEFAULT 0,
            cgst_paisa             INTEGER NOT NULL DEFAULT 0,
            sgst_paisa             INTEGER NOT NULL DEFAULT 0,
            cess_paisa             INTEGER NOT NULL DEFAULT 0,
            itc_available          INTEGER NOT NULL DEFAULT 1,   -- portal 2B ITC-Available Y/N bifurcation
            itc_unavailable_reason TEXT        NULL,
            reverse_charge         INTEGER NOT NULL DEFAULT 0    -- supplier-flagged RCM (bypasses IMS)
        );
        CREATE INDEX ix_gstr2b_lines_company ON gstr2b_lines(company_id);
        CREATE INDEX ix_gstr2b_lines_snapshot ON gstr2b_lines(snapshot_id);

        -- v43 (Phase 9 slice 6): per-line IMS Accept/Reject/Pending mirror (the table lands now; the IMS engine is S6b,
        -- so it stays EMPTY until then). action = ImsStatus ordinal (NoAction=0 ⇒ deemed-accept). Empty ⇒ ER-13.
        CREATE TABLE ims_status (
            id                      TEXT    NOT NULL PRIMARY KEY,
            company_id              TEXT    NOT NULL REFERENCES companies(id),
            line_id                 TEXT    NOT NULL REFERENCES gstr2b_lines(id),
            action                  INTEGER NOT NULL DEFAULT 0,  -- ImsStatus ordinal (NoAction=0)
            remarks                 TEXT        NULL,
            declared_reversal_paisa INTEGER     NULL,            -- Oct-2025 partial CN reversal declaration
            no_reversal_declared    INTEGER NOT NULL DEFAULT 0,
            acted_on                TEXT        NULL             -- ISO yyyy-MM-dd
        );
        CREATE INDEX ix_ims_status_company ON ims_status(company_id);
        CREATE INDEX ix_ims_status_line ON ims_status(line_id);

        -- v43 (Phase 9 slice 6): per-2B-line reconciliation result (audit snapshot + manual pin). ADVISORY only —
        -- matched_voucher_id is a READ-ONLY pointer to an existing purchase, never a mutation (ER-14). InBooksOnly is
        -- NOT persisted here (no 2B line to key on, §6.4). bucket = ReconBucket ordinal. Empty until a reconcile ⇒ ER-13.
        CREATE TABLE gstr2b_recon (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            line_id                TEXT    NOT NULL REFERENCES gstr2b_lines(id),
            bucket                 INTEGER NOT NULL,             -- ReconBucket (Matched=0, PartialMismatch=1, InPortalOnly=2)
            matched_voucher_id     TEXT        NULL REFERENCES vouchers(id),
            taxable_variance_paisa INTEGER NOT NULL DEFAULT 0,
            tax_variance_paisa     INTEGER NOT NULL DEFAULT 0,
            match_pinned           INTEGER NOT NULL DEFAULT 0,   -- user manually pinned this match (overrides auto-matcher)
            reconciled_at          TEXT        NULL              -- ISO round-trip (o)
        );
        CREATE INDEX ix_gstr2b_recon_company ON gstr2b_recon(company_id);
        CREATE INDEX ix_gstr2b_recon_line ON gstr2b_recon(line_id);

        -- v44 (Phase 9 slice 7): the Table-6.1 Rule-88A set-off allocation rows (audit behind the electronic-credit-
        -- ledger utilisation). The CHECK constraints enforce the CGST↔SGST cross-utilisation wall (ER-7) + the cess
        -- ring-fence (ER-2) at the DB layer — a cross-head or cess↔non-cess allocation is impossible to persist. Empty
        -- until a period is set off (ER-13). (Head ordinals: Central=0, State=1, Integrated=2, Cess=3.)
        CREATE TABLE gst_setoff_lines (
            id             TEXT    NOT NULL PRIMARY KEY,
            company_id     TEXT    NOT NULL REFERENCES companies(id),
            voucher_id     TEXT    NOT NULL REFERENCES vouchers(id),   -- the posted set-off Journal
            period         TEXT    NOT NULL,                           -- "yyyy-MM"
            credit_head    INTEGER NOT NULL,                           -- GstTaxHead of the credit pool used (Cash ⇒ = liability_head)
            liability_head INTEGER NOT NULL,                           -- GstTaxHead of the liability discharged
            is_cash        INTEGER NOT NULL DEFAULT 0,                 -- 1 ⇒ paid from the cash ledger
            amount_paisa   INTEGER NOT NULL,
            CHECK (NOT (credit_head = 0 AND liability_head = 1)),      -- no CGST(0)→SGST(1)
            CHECK (NOT (credit_head = 1 AND liability_head = 0)),      -- no SGST(1)→CGST(0)
            CHECK ((credit_head = 3) = (liability_head = 3))           -- Cess(3) only vs Cess (ER-2)
        );
        CREATE INDEX ix_gst_setoff_lines_company ON gst_setoff_lines(company_id);
        CREATE INDEX ix_gst_setoff_lines_voucher ON gst_setoff_lines(voucher_id);

        -- v44 (Phase 9 slice 7): the posted ITC-reversal audit rows (Rule 37/37A/42/43/§17(5) + reclaims). The reversal
        -- ENGINE is S7b, so this table lands now but stays EMPTY until then. The UNIQUE key is the idempotency guard —
        -- a re-posted reversal for the same (rule, period, source) is a DB error, not silent drift (§5.3). Empty ⇒ ER-13.
        CREATE TABLE itc_reversals (
            id                  TEXT    NOT NULL PRIMARY KEY,
            company_id          TEXT    NOT NULL REFERENCES companies(id),
            rule                INTEGER NOT NULL,                       -- ItcReversalRule ordinal (Rule37=0, …)
            period              TEXT    NOT NULL,                       -- "yyyy-MM" (or FY for the annual true-up)
            cgst_paisa          INTEGER NOT NULL DEFAULT 0,
            sgst_paisa          INTEGER NOT NULL DEFAULT 0,
            igst_paisa          INTEGER NOT NULL DEFAULT 0,
            cess_paisa          INTEGER NOT NULL DEFAULT 0,
            d1_basis_paisa      INTEGER     NULL,                       -- Rule 42/43 apportionment basis (audit)
            d2_basis_paisa      INTEGER     NULL,
            source_voucher_id   TEXT        NULL REFERENCES vouchers(id),     -- the purchase whose ITC is reversed
            source_line_id      TEXT        NULL REFERENCES gstr2b_lines(id), -- the 2B line (IMS-accepted CN / Rule 37A)
            reversal_voucher_id TEXT    NOT NULL REFERENCES vouchers(id),     -- the posted stat-adjustment Journal
            reclaim_of_id       TEXT        NULL REFERENCES itc_reversals(id),-- a reclaim row → its reversal (Rule 37/37A)
            drc03_id            TEXT        NULL REFERENCES gst_drc03(id),     -- off-return landing instrument
            table4b_bucket      INTEGER NOT NULL DEFAULT 0,             -- Table4bBucket ordinal (4B1=0, 4B2=1, 4D1=2)
            created_at          TEXT    NOT NULL
        );
        CREATE UNIQUE INDEX ux_itc_reversals_key ON itc_reversals(company_id, rule, period, source_voucher_id, source_line_id);
        CREATE INDEX ix_itc_reversals_company ON itc_reversals(company_id);

        -- v44 (Phase 9 slice 7): PMT-06 GST deposit challans (money paid into the electronic cash ledger). CPIN generated
        -- on creation; the cash ledger is credited only on CIN. major_head × minor_head is the 2-D cash matrix cell.
        -- Empty until the company deposits GST (ER-13). amount_paisa is integer paisa.
        CREATE TABLE gst_challans (
            id            TEXT    NOT NULL PRIMARY KEY,
            company_id    TEXT    NOT NULL REFERENCES companies(id),
            cpin          TEXT        NULL,                             -- 14-digit Common Portal Identification Number
            cin           TEXT        NULL,                             -- Challan Identification Number (on bank credit)
            brn           TEXT        NULL,                             -- Bank Reference Number
            deposit_date  TEXT    NOT NULL,                             -- ISO yyyy-MM-dd
            major_head    INTEGER NOT NULL,                             -- GstTaxHead (IGST/CGST/SGST/Cess)
            minor_head    INTEGER NOT NULL,                             -- GstMinorHead (Tax=0, Interest, Penalty, Fee, Other)
            amount_paisa  INTEGER NOT NULL,
            voucher_id    TEXT    NOT NULL REFERENCES vouchers(id),     -- the deposit voucher (Dr Cash Ledger / Cr Bank)
            interest_flag INTEGER NOT NULL DEFAULT 0                    -- §50 flag-only (DP-34)
        );
        CREATE INDEX ix_gst_challans_company ON gst_challans(company_id);

        -- v44 (Phase 9 slice 7): DRC-03 voluntary / self-ascertained payments (Rule 142(2)/(3)). One row per DRC-03,
        -- with per-head tax + flag-only §50 interest (never auto-computed). Empty until one is raised (ER-13).
        CREATE TABLE gst_drc03 (
            id                TEXT    NOT NULL PRIMARY KEY,
            company_id        TEXT    NOT NULL REFERENCES companies(id),
            drc03_ref         TEXT        NULL,
            cause             TEXT    NOT NULL,
            period            TEXT    NOT NULL,
            cgst_paisa        INTEGER NOT NULL DEFAULT 0,
            sgst_paisa        INTEGER NOT NULL DEFAULT 0,
            igst_paisa        INTEGER NOT NULL DEFAULT 0,
            cess_paisa        INTEGER NOT NULL DEFAULT 0,
            interest_paisa    INTEGER NOT NULL DEFAULT 0,               -- flag/field-only (DP-34), not auto-computed
            drc03a_demand_ref TEXT        NULL,                         -- DRC-03A confirmed-demand link (Notn 12/2024-CT)
            voucher_id        TEXT        NULL REFERENCES vouchers(id),
            created_at        TEXT    NOT NULL
        );
        CREATE INDEX ix_gst_drc03_company ON gst_drc03(company_id);

        -- v35 (Phase 8 slice 6): the editable per-state Professional-Tax slab bands (only present when the
        -- establishment is enrolled for PT). Each row is one band of a state+gender slab table; bands sharing a
        -- (slab_id) form one PtSlab. No rows for a company not enrolled for PT (ER-13).
        CREATE TABLE pt_slab_bands (
            id                   TEXT    NOT NULL PRIMARY KEY,
            company_id           TEXT    NOT NULL REFERENCES companies(id),
            slab_id              TEXT    NOT NULL,   -- the PtSlab (state+gender table) this band belongs to
            state_code           TEXT    NOT NULL,   -- 2-digit GST state code of the slab table
            gender_scope         INTEGER NOT NULL,   -- PtGenderScope ordinal (0 = Any)
            band_order           INTEGER NOT NULL,   -- band order within its slab table (low to high)
            from_wage_paisa      INTEGER NOT NULL,   -- inclusive lower bound, paisa
            to_wage_paisa        INTEGER     NULL,   -- inclusive upper bound, paisa; NULL = open-ended top (∞)
            monthly_amount_paisa INTEGER NOT NULL,   -- flat PT amount, paisa
            -- per-band month overrides (e.g. the ₹300 February over-charge): compact "month:paisa" pairs joined by
            -- ';' ("2:30000" = ₹300 in February), '' = none.
            month_overrides      TEXT    NOT NULL DEFAULT ''
        );
        CREATE INDEX ix_pt_slab_bands_company ON pt_slab_bands(company_id);

        -- v36 (Phase 8 slice 7): per-employee §192 income-tax declaration (Form 12BB) — the investment / exemption /
        -- prior-income figures the §192 engine estimates the salary TDS from. One row per declaring employee; empty
        -- for a company with no declarations (ER-13). All money in integer paisa (NFR-3).
        CREATE TABLE employee_tax_declarations (
            employee_id                   TEXT    NOT NULL PRIMARY KEY,
            company_id                    TEXT    NOT NULL REFERENCES companies(id),
            section_80c_paisa             INTEGER NOT NULL DEFAULT 0,  -- §80C (capped ₹1.5L at compute)
            section_80d_paisa             INTEGER NOT NULL DEFAULT 0,  -- §80D medical insurance
            section_80ccd1b_paisa         INTEGER NOT NULL DEFAULT 0,  -- §80CCD(1B) additional NPS (capped ₹50k)
            section_80ccd2_employer_paisa INTEGER NOT NULL DEFAULT 0,  -- §80CCD(2) employer NPS (allowed both regimes)
            hra_exempt_paisa              INTEGER NOT NULL DEFAULT 0,  -- §10(13A) HRA exemption (old regime)
            home_loan_interest_paisa      INTEGER NOT NULL DEFAULT 0,  -- §24(b) self-occupied interest (capped ₹2L)
            other_income_paisa            INTEGER NOT NULL DEFAULT 0,  -- declared other income
            prev_employer_salary_paisa    INTEGER NOT NULL DEFAULT 0,  -- previous-employer salary this FY (Form 12B)
            prev_employer_tds_paisa       INTEGER NOT NULL DEFAULT 0   -- previous-employer TDS this FY
        );
        CREATE INDEX ix_employee_tax_declarations_company ON employee_tax_declarations(company_id);

        -- v64 (defect T1-26 / the 4% cess ruling): the establishment's OWN dated Health & Education Cess rate.
        -- Declarations byte-identical to MigrateV63ToV64. EMPTY for every company that has not edited the rate, and
        -- empty means "charge the statutory rate for the year" — which is why no existing book changes behaviour on
        -- upgrade (ER-13). See that constant for the full reasoning.
        CREATE TABLE income_tax_cess_rates (
            id                TEXT    NOT NULL PRIMARY KEY,
            company_id        TEXT    NOT NULL REFERENCES companies(id),
            effective_from    TEXT    NOT NULL,   -- ISO yyyy-MM-dd; the first date this rate applies to
            rate_basis_points INTEGER NOT NULL    -- 10000 = 100%, so the statutory 4% is 400
        );
        CREATE INDEX ix_income_tax_cess_rates_company ON income_tax_cess_rates(company_id);

        CREATE TABLE groups (
            id            TEXT    NOT NULL PRIMARY KEY,
            company_id    TEXT    NOT NULL REFERENCES companies(id),
            name          TEXT    NOT NULL,
            nature        INTEGER NOT NULL,   -- GroupNature enum ordinal
            parent_id     TEXT        NULL REFERENCES groups(id),
            alias         TEXT        NULL,
            is_predefined INTEGER NOT NULL,   -- 0/1
            -- Is this the reserved P&L head (kept out of Company.Groups on reload)?
            is_pl_head    INTEGER NOT NULL DEFAULT 0,
            -- v51 (plan.md WF-1 / register IV-1): the accounting group's MasterGstDetails block — the "Group" level of
            -- the five-level GST hierarchy. gst_taxability NULL = no GST block (the same marker the item and the
            -- sales/purchase-ledger blocks use). Every pre-v51 group reads all four NULL.
            gst_hsn_sac      TEXT        NULL,   -- HSN/SAC (4/6/8 digits)
            gst_taxability   INTEGER     NULL,   -- GstTaxability enum ordinal (NULL = no GST block)
            gst_rate_bp      INTEGER     NULL,   -- integrated GST rate in basis points
            gst_supply_type  INTEGER     NULL,   -- GstSupplyType enum ordinal (Goods/Services)
            -- v60 (census 2.2): the vendor's five Group behavioural fields. Declarations byte-identical to
            -- MigrateV59ToV60. All four flags DEFAULT 0 and the method NULL (= "Not Applicable"), which is the
            -- literal truth about every pre-v60 group (ER-13) — nothing is back-filled, the four seeded trading
            -- heads included. See MigrateV59ToV60 for why back-filling them would have been a silent data change.
            behaves_like_sub_ledger     INTEGER NOT NULL DEFAULT 0,  -- 0/1 "Group behaves like a sub-ledger"
            nett_balances_for_reporting INTEGER NOT NULL DEFAULT 0,  -- 0/1 "Nett Debit/Credit Balances for Reporting"
            used_for_calculation        INTEGER NOT NULL DEFAULT 0,  -- 0/1 "Used for calculation (taxes, discounts)"
            affects_gross_profits       INTEGER NOT NULL DEFAULT 0,  -- 0/1 "Does it affect Gross Profits"
            purchase_allocation_method  INTEGER     NULL             -- MethodOfAppropriation ordinal; NULL = Not Applicable
        );

        CREATE TABLE ledgers (
            id                   TEXT    NOT NULL PRIMARY KEY,
            company_id           TEXT    NOT NULL REFERENCES companies(id),
            name                 TEXT    NOT NULL,
            group_id             TEXT    NOT NULL REFERENCES groups(id),
            opening_balance_paisa INTEGER NOT NULL,  -- magnitude ≥ 0, in paisa
            opening_is_debit     INTEGER NOT NULL,   -- 0/1
            alias                TEXT        NULL,
            is_predefined        INTEGER NOT NULL,
            -- v2 bill-wise (catalog §5):
            maintain_bill_by_bill    INTEGER NOT NULL DEFAULT 0,   -- 0/1
            default_credit_period    INTEGER     NULL,             -- days, NULL = none
            -- v3 cost centres (catalog §6): NULL = auto (by nature), 0/1 = explicit override
            cost_applicable          INTEGER     NULL,
            -- v5 banking (catalog §8): cheque-printing configuration (physical layout deferred)
            enable_cheque_printing   INTEGER NOT NULL DEFAULT 0,   -- 0/1
            cheque_bank_name         TEXT        NULL,
            -- v7 interest calculation (catalog §7): nullable interest-parameter block. When
            -- interest_enabled IS NULL the ledger has no interest block at all (default off).
            interest_enabled         INTEGER     NULL,             -- NULL = no block, 0/1 = Activate flag
            interest_rate_millis     INTEGER     NULL,             -- rate% × 1000 (exact to 3 dp)
            interest_per             INTEGER     NULL,             -- InterestPer enum ordinal
            interest_on_balance      INTEGER     NULL,             -- InterestOnBalance enum ordinal
            interest_applicability   INTEGER     NULL,             -- InterestApplicability enum ordinal
            interest_calc_from       TEXT        NULL,             -- ISO yyyy-MM-dd, or NULL
            interest_style           INTEGER     NULL,             -- InterestStyle enum ordinal
            interest_round_method    INTEGER     NULL,             -- InterestRoundingMethod enum ordinal
            interest_round_decimals  INTEGER     NULL,             -- decimal places for rounding
            -- v8 multi-currency (catalog §2/§20): the ledger's currency, NULL = base ₹/INR
            currency_id              TEXT        NULL REFERENCES currencies(id),
            -- v13 core GST (catalog §12): party GST details (Sundry Debtor/Creditor), all NULL for a
            -- non-party ledger; sales/purchase-ledger GST; and the tax-ledger classification for the
            -- auto-created Output/Input CGST/SGST/IGST ledgers.
            party_gst_reg_type   INTEGER     NULL,             -- GstRegistrationType enum ordinal (party)
            party_gstin          TEXT        NULL,             -- party GSTIN, NULL when B2C/unset
            party_gst_state      TEXT        NULL,             -- party 2-digit GST state code
            sp_gst_hsn           TEXT        NULL,             -- sales/purchase ledger HSN/SAC
            sp_gst_taxability    INTEGER     NULL,             -- GstTaxability enum ordinal (NULL = no S/P GST block)
            sp_gst_rate_bp       INTEGER     NULL,             -- sales/purchase ledger rate in basis points
            sp_gst_supply_type   INTEGER     NULL,             -- GstSupplyType enum ordinal
            gst_tax_head         INTEGER     NULL,             -- GstTaxHead enum ordinal (tax ledger only)
            gst_tax_direction    INTEGER     NULL,             -- GstTaxDirection enum ordinal (tax ledger only)
            -- v19 (Phase 6 slice 3; RQ-16..RQ-20): "Method of Appropriation in Purchase invoice" — a NON-NULL value
            -- marks this Direct-Expenses ledger as an additional-cost ledger (0 = ByQuantity, 1 = ByValue). NULL
            -- (the default) = a plain P&L ledger that never touches a stock rate (RQ-19).
            method_of_appropriation INTEGER  NULL,             -- MethodOfAppropriation enum ordinal, or NULL
            -- v21 (Phase 6 slice 5; RQ-30): a party ledger's default Price Level. Nullable FK; NULL (the default for
            -- every existing ledger) = no default level. Only meaningful while enable_multiple_price_levels is on.
            default_price_level_id  TEXT     NULL REFERENCES price_levels(id),
            -- v25 (Phase 7 slice 1): TDS/TCS ledger applicability flags + party PAN + the auto-created payable
            -- classification. All default 0/NULL so every existing ledger is byte-identical (ER-13). The nature ids
            -- are bare ids (resolved against nature_of_payment / nature_of_goods; no FK, like reorder target_id).
            tds_applicable         INTEGER NOT NULL DEFAULT 0,   -- 0/1 ("Is TDS Applicable")
            tds_nature_id          TEXT        NULL,             -- default Nature-of-Payment id, or NULL
            deductee_type          INTEGER     NULL,             -- DeducteeType enum ordinal, or NULL
            party_pan              TEXT        NULL,             -- 10-char PAN, or NULL
            deduct_in_same_voucher INTEGER NOT NULL DEFAULT 0,   -- 0/1 ("Deduct TDS in same voucher")
            tcs_applicable         INTEGER NOT NULL DEFAULT 0,   -- 0/1 ("Is TCS Applicable")
            tcs_nature_id          TEXT        NULL,             -- default Nature-of-Goods id, or NULL
            collectee_type         INTEGER     NULL,             -- CollecteeType enum ordinal, or NULL
            tds_tcs_class_kind     INTEGER     NULL,             -- TdsTcsLedgerKind ordinal (payable ledger tag), or NULL
            -- v38 (Phase 9 slice 1): sales/purchase-ledger GST 2.0 RSP valuation + Compensation-Cess (same
            -- StockItemGstDetails hydration as the item block). All DEFAULT 0/NULL so an existing ledger is
            -- byte-identical to a v37 ledger (ER-13).
            sp_gst_valuation_basis    INTEGER NOT NULL DEFAULT 0,  -- GstValuationBasis ordinal (TransactionValue=0)
            sp_cess_applicable        INTEGER NOT NULL DEFAULT 0,  -- 0/1 gate: line bears cess
            sp_cess_valuation_mode    INTEGER     NULL,            -- CessValuationMode ordinal, or NULL = inherit
            sp_cess_rate_bp           INTEGER     NULL,            -- ad-valorem override in bp
            sp_cess_per_unit_paisa    INTEGER     NULL,            -- specific per-unit override, paisa
            sp_cess_rsp_factor_millis INTEGER     NULL,            -- RSP-factor override x1000
            sp_rsp_paisa              INTEGER     NULL,            -- declared Retail Sale Price per unit, paisa
            -- v39 (Phase 9 slice 2): reverse-charge (RCM) flags on the sales/purchase-ledger GST block + party RCM
            -- qualifiers + the RCM Output-ledger classification discriminator. All DEFAULT 0/NULL so an existing ledger is
            -- byte-identical to a v38 ledger (ER-13).
            sp_reverse_charge_applicable INTEGER NOT NULL DEFAULT 0,  -- 0/1 "Is reverse charge applicable" (S/P ledger)
            sp_gta_forward_charge        INTEGER NOT NULL DEFAULT 0,  -- 0/1 GTA Annexure-V forward-charge opt-out
            sp_rcm_category_id           TEXT        NULL,            -- linked RcmCategory id (bare id, no FK)
            party_is_promoter            INTEGER NOT NULL DEFAULT 0,  -- 0/1 §9(4) promoter recipient
            party_is_body_corporate      INTEGER NOT NULL DEFAULT 0,  -- 0/1 body-corporate qualifier
            gst_class_reverse_charge     INTEGER NOT NULL DEFAULT 0,  -- 0/1 the RCM Output tax-ledger discriminator
            -- v43 (Phase 9 slice 6): §17(5) ITC-eligibility on the sales/purchase-ledger GST block. DEFAULT 0/0
            -- (Eligible/None) ⇒ byte-identical to a v42 ledger (ER-13). Used by the S6b ITC-gate; the columns land now.
            itc_eligibility              INTEGER NOT NULL DEFAULT 0,  -- ItcEligibility ordinal (Eligible=0)
            blocked_credit_category      INTEGER NOT NULL DEFAULT 0,  -- BlockedCreditCategory ordinal (None=0)
            -- v45 (Phase 10.5 slice 7; WI-4): the party Mailing Details block on a Sundry Debtor/Creditor ledger.
            -- All nullable TEXT with no default ⇒ an existing ledger is byte-identical to a v44 ledger (ER-13).
            -- NOTE: there is deliberately NO mailing_state column. The party's State/UT is party_gst_state above,
            -- which drives GST place of supply (CGST+SGST vs IGST); a second stored State could contradict it and
            -- silently produce the wrong tax head, so the mailing screen's State field reads/writes that one
            -- column through Ledger.MailingStateCode. Do not add mailing_state.
            mailing_name                 TEXT        NULL,            -- "Mailing Name" (blank ⇒ print the ledger Name)
            mailing_address              TEXT        NULL,            -- free text, newline-separated lines
            mailing_country              TEXT        NULL,
            mailing_pincode              TEXT        NULL,            -- 6-digit Indian PIN, or NULL
            -- v54 (W-F2; census 10.1): Credit Limits on a Sundry Debtor / Sundry Creditor ledger. Declarations
            -- byte-identical to MigrateV53ToV54 — see that constant for why the limit is NULLable with NO default
            -- and why there is deliberately no second credit-period column here.
            credit_limit_paisa               INTEGER     NULL,            -- NULL = no limit; 0 IS a real, blocking limit
            check_credit_days_on_entry       INTEGER NOT NULL DEFAULT 0,  -- 0/1 "Check for credit days during voucher entry"
            override_credit_limit_post_dated INTEGER NOT NULL DEFAULT 0,  -- 0/1 "Override credit limit using post-dated transactions"
            -- v57 (census 8.4/8.5/8.6) banking documents. Declarations byte-identical to MigrateV56ToV57.
            -- Bank identity, printed on the deposit slip and the supplier payment advice
            -- (help.tallysolutions.com/deposit-slips/, "Cash Deposit Slip"). NULL for every non-bank ledger and
            -- for every bank ledger created before v57.
            bank_account_number      TEXT        NULL,
            bank_branch              TEXT        NULL,
            bank_ifsc                TEXT        NULL,
            -- The per-print calibration nudge, in TENTHS OF A MILLIMETRE (never REAL - see Paisa.cs for why).
            -- help.tallysolutions.com/docs/te9rel53/Banking/Cheque_Printing.htm, "Adjust Distance From Top Edge
            -- (in mm)". Applied to every element at render time; NEVER written back into cheque_layouts, because
            -- that page states the adjustment "does not affect the settings of cheque dimensions pre-configured
            -- for the selected cheque format".
            cheque_adjust_top_tmm    INTEGER NOT NULL DEFAULT 0,
            cheque_adjust_left_tmm   INTEGER NOT NULL DEFAULT 0,
            -- help.tallysolutions.com/cheque-payments-set-up/, "Disable Company Name in the Pre-printed Cheques".
            print_company_name_on_cheque INTEGER NOT NULL DEFAULT 0,  -- 0/1
            -- v59 (census 15.2 State VAT masters). Declarations byte-identical to MigrateV58ToV59. TWO
            -- INDEPENDENT BLOCKS that share a table: vat_applicable + vat_tax_rate_bp describe THIS
            -- sales/purchase ledger's own VAT treatment, while party_vat_tin / party_cst_number /
            -- party_vat_dealer_type record facts about the OTHER side on a Sundry Debtor/Creditor ledger.
            -- All NULL/0 on every pre-v59 ledger (ER-13).
            -- 🔴 There is deliberately NO "tax type" column: the vendor's field LABEL is attested but no
            -- vendor page publishes its option list, and the Input/Output split the VAT Computation report
            -- needs is derived from the voucher. See Ledger.VatTaxRateBasisPoints.
            vat_applicable           INTEGER NOT NULL DEFAULT 0,  -- 0/1 vendor "VAT Applicable"
            vat_tax_rate_bp          INTEGER     NULL,            -- vendor "Tax Rate", basis points
            party_vat_tin            TEXT        NULL,            -- vendor "TIN/Sales Tax No." on a party ledger
            party_cst_number         TEXT        NULL,            -- vendor "CST No." on a party ledger
            party_vat_dealer_type    INTEGER     NULL,            -- VatDealerType ordinal, vendor "Type of Dealer"
            -- v73 (T2-188): the party is a declared transporter (s194C(6)). Declaration byte-identical to MigrateV72ToV73.
            is_transporter           INTEGER NOT NULL DEFAULT 0,
            -- v75 (T2-212): the party's GST party type (GstPartyType ordinal: 0 not applicable, 1 SEZ, 2 deemed export).
            -- Declaration byte-identical to MigrateV74ToV75.
            party_gst_party_type     INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE currencies (
            id               TEXT    NOT NULL PRIMARY KEY,
            company_id       TEXT    NOT NULL REFERENCES companies(id),
            symbol           TEXT    NOT NULL,   -- display symbol (₹, $, €)
            formal_name      TEXT    NOT NULL,   -- ISO-style code (INR, USD, EUR)
            decimal_places   INTEGER NOT NULL,   -- minor-unit places
            is_base          INTEGER NOT NULL,   -- 1 for the single base currency (₹/INR)
            -- v67 (census 2.11): the five remaining ATTESTED currency FORMATTING options. Captions verbatim from
            -- help.tallysolutions.com/create-alter-or-delete-currencies/ ("Create, Alter, or Delete Currencies"),
            -- opened by content 2026-10-16. The page lists SIX formatting options; the sixth, "Number of decimal
            -- places", is the decimal_places column above and is NOT added again. Declarations byte-identical to
            -- MigrateV66ToV67.
            --   "Set the option Show amounts in millions to Yes or No , as needed."
            show_amounts_in_millions        INTEGER NOT NULL DEFAULT 0,  -- 0/1 (0 = lakh/crore grouping, as before)
            --   "Suffix symbol to amount : Yes , to ensure that the symbol appears after the amount."
            suffix_symbol_to_amount         INTEGER NOT NULL DEFAULT 0,  -- 0/1 (0 = prefix, as before)
            --   "Add space between amount and symbol : Yes ."
            space_between_amount_and_symbol INTEGER NOT NULL DEFAULT 0,  -- 0/1 (0 = no space, as before)
            --   "Enter the Word representing amount after decimal . For example, Cent."
            --   NULL = this build's existing hard-coded minor-unit word, so nothing is back-filled (ER-13).
            decimal_word                    TEXT        NULL,
            --   "Enter the No. of decimal places for amounts in words ." … "This number should be equal to or
            --   lesser than the number specified in Number of decimal places field."
            --   NULL = fall back to decimal_places, which is exactly what amount-in-words did before v67.
            decimal_places_for_words        INTEGER     NULL
        );

        CREATE TABLE exchange_rates (
            id                 TEXT    NOT NULL PRIMARY KEY,
            company_id         TEXT    NOT NULL REFERENCES companies(id),
            currency_id        TEXT    NOT NULL REFERENCES currencies(id),
            rate_date          TEXT    NOT NULL,   -- ISO yyyy-MM-dd (effective date)
            standard_rate_micro INTEGER NOT NULL,  -- base per 1 foreign × 1,000,000 (> 0)
            selling_rate_micro  INTEGER    NULL,   -- NULL = fall back to standard
            buying_rate_micro   INTEGER    NULL    -- NULL = fall back to standard
        );

        CREATE TABLE voucher_types (
            id               TEXT    NOT NULL PRIMARY KEY,
            company_id       TEXT    NOT NULL REFERENCES companies(id),
            name             TEXT    NOT NULL,
            base_type        INTEGER NOT NULL,   -- VoucherBaseType enum ordinal
            default_shortcut TEXT        NULL,
            numbering        INTEGER NOT NULL,   -- NumberingMethod enum ordinal
            abbreviation     TEXT        NULL,
            is_active        INTEGER NOT NULL,
            is_predefined    INTEGER NOT NULL,
            -- v10 effect flags (catalog §10): whether posting this type touches accounts / moves stock
            affects_accounts INTEGER NOT NULL DEFAULT 0,   -- 0/1
            affects_stock    INTEGER NOT NULL DEFAULT 0,   -- 0/1
            -- v18 (RQ-11): "Use as Manufacturing Journal" — a user-created Stock-Journal type flagged as a
            -- Manufacturing Journal. 0/1, default 0 so every existing Stock Journal is byte-identical (ER-13).
            use_as_manufacturing_journal INTEGER NOT NULL DEFAULT 0,   -- 0/1
            -- v19 (Phase 6 slice 3; RQ-16..RQ-20): "Track Additional Costs for Purchases" — a Purchase voucher-type
            -- flag enabling the additional-cost apportionment path. 0/1, default 0 so an existing type is unchanged (ER-13).
            track_additional_costs INTEGER NOT NULL DEFAULT 0,        -- 0/1
            -- v20 (Phase 6 slice 4; RQ-21): "Allow zero-valued transactions" — a Sales/Purchase voucher-type flag
            -- permitting ₹0 free-goods item lines. 0/1, default 0 so an existing type is byte-identical (ER-13).
            allow_zero_valued INTEGER NOT NULL DEFAULT 0,             -- 0/1
            -- v23 (Phase 6 slice 7; RQ-38): "Use for POS invoicing" — a Sales voucher-type flag marking a POS
            -- (retail-till) invoice. 0/1, default 0 so an existing type is byte-identical (ER-13). The retail-till
            -- config lives in pos_voucher_type_config; the tender-ledger class map in pos_tender_ledger_defaults.
            use_for_pos INTEGER NOT NULL DEFAULT 0,                   -- 0/1
            -- v24 (Phase 6 slice 8; RQ-45/RQ-48): "Use for Job Work" (Material In/Out) + "Allow Consumption"
            -- (Material In). Both 0/1, default 0 so an existing type is byte-identical (ER-13); driven on by the F11
            -- "Enable Job Order Processing" toggle.
            use_for_job_work  INTEGER NOT NULL DEFAULT 0,            -- 0/1
            allow_consumption INTEGER NOT NULL DEFAULT 0,            -- 0/1
            -- v27 (Phase 7 slice 3; catalog §13): "Use for Statutory Payment (Stat Payment)" — a Payment voucher-type
            -- flag marking the Ctrl+F stat-payment deposit (Dr TDS Payable / Cr Bank). 0/1, default 0 so an existing
            -- Payment type is byte-identical (ER-13). Reuses the Payment base type — no new VoucherBaseType.
            is_stat_payment   INTEGER NOT NULL DEFAULT 0,            -- 0/1
            -- v39 (Phase 9 slice 2): "Use for RCM Payment Voucher (Rule 52)" — a Payment voucher-type flag marking a
            -- reverse-charge supplier payment. 0/1, default 0 so an existing Payment type is byte-identical (ER-13).
            is_rcm_payment_voucher INTEGER NOT NULL DEFAULT 0,      -- 0/1
            -- v44 (Phase 9 slice 7): "Use for GST Statutory Adjustment (Alt+J)" — a Journal voucher-type flag marking a
            -- Rule-88A set-off / ITC-reversal stat-adjustment. 0/1, default 0 so an existing Journal type is byte-identical (ER-13).
            is_gst_stat_adjustment INTEGER NOT NULL DEFAULT 0,      -- 0/1
            -- v47 (voucher-numbering S3; numbering-design-v2 §6; catalog §4): per-type numbering config. "Prevent
            -- Duplicates" rejects a colliding rendered number; "Width of numerical part" left-pads the numeric core
            -- (0 = no pad); "Prefill with zero" chooses '0' vs ' ' as the pad char. Default 0 so an existing type is
            -- byte-identical (ER-13). The date-keyed Prefix/Suffix rows live in voucher_type_prefix / _suffix below.
            prevent_duplicate  INTEGER NOT NULL DEFAULT 0,          -- 0/1
            number_width       INTEGER NOT NULL DEFAULT 0,          -- 0 = no left-pad
            prefill_with_zero  INTEGER NOT NULL DEFAULT 0,          -- 0/1
            -- v53 (W2-03; census 5.11): the two ATTESTED Voucher Type user flags, settable from the Voucher Type
            -- master. "Print voucher after saving" hands straight to the print preview on Accept; "Provide
            -- narration for each ledger in voucher" is the per-ledger narration mode (0 = the single common
            -- narration, which is what every pre-v53 type was). Both default 0 so an existing type is
            -- byte-identical (ER-13) and the migration back-fills nothing.
            print_after_saving                INTEGER NOT NULL DEFAULT 0,   -- 0/1
            provide_narration_for_each_ledger INTEGER NOT NULL DEFAULT 0,   -- 0/1
            -- v66 (census 5.5): the vendor's per-type "Numbering behaviour on the insertion/deletion" switch, read
            -- from the Retain end. 0 = Renumber Vouchers (the VENDOR'S OWN DEFAULT, and the only behaviour this
            -- build had before v66), 1 = Retain Original Voucher No. Default 0 so an existing type plans exactly
            -- the insertion it planned before and the migration back-fills nothing (ER-13). Offered by the vendor
            -- under Automatic / Multi-user Auto only; inert under Manual and None (VoucherType.RetainOriginalVoucherNo).
            -- Declarations byte-identical to MigrateV65ToV66.
            retain_original_voucher_no        INTEGER NOT NULL DEFAULT 0,   -- 0/1
            -- v67 (census 2.4): the eleven remaining ATTESTED Voucher Type fields. Captions verbatim from
            -- help.tallysolutions.com/voucher-types-tally/ ("How to Create, Configure & Manage Voucher Types in
            -- TallyPrime"), opened by content 2026-10-16. Every one of these was a ZERO-HIT search over src/
            -- before v67. All five flags default 0 and all six text fields default NULL, which is exactly what
            -- this build did before v67, so the migration back-fills nothing (ER-13).
            --   "Use effective dates for vouchers"
            use_effective_dates               INTEGER NOT NULL DEFAULT 0,   -- 0/1
            --   "Make this voucher type as 'Optional' by default"
            optional_by_default               INTEGER NOT NULL DEFAULT 0,   -- 0/1
            --   "Enable default accounting allocations"
            default_accounting_allocations    INTEGER NOT NULL DEFAULT 0,   -- 0/1
            -- The vendor's "Invoice Sharing" block. NOTHING IS SENT by either flag — this product's WhatsApp and
            -- payment-link surfaces are offline document/link builders (see WhatsAppShareViewModel) — so these
            -- record the per-type ELECTION only.
            --   "WhatsApp voucher after saving"
            whatsapp_after_saving             INTEGER NOT NULL DEFAULT 0,   -- 0/1
            --   "Generate Payment link/QR code after saving voucher"
            generate_payment_link_after_saving INTEGER NOT NULL DEFAULT 0,  -- 0/1
            -- The vendor's "Printing Configuration" block. NULL = "no per-type default", which is what every
            -- pre-v67 type had, so the print path falls back exactly where it fell back before.
            --   "Default template to print"
            default_print_template            TEXT        NULL,
            --   "Default title to print"
            default_print_title               TEXT        NULL,
            --   "Default bank" — the bank ledger printed on this type's documents.
            default_bank_ledger_id            TEXT        NULL REFERENCES ledgers(id),
            --   "Default jurisdiction"
            default_jurisdiction              TEXT        NULL,
            --   "Set/alter declaration"
            print_declaration                 TEXT        NULL,
            --   "Set/Alter Terms and Conditions"
            print_terms_and_conditions        TEXT        NULL
        );

        -- v58 (census 9.9): the named VOUCHER CLASSES on a voucher type. This slice ships exactly ONE class
        -- capability, the Stock Journal transfer class, so the table carries the type link, the "Name of Class"
        -- and the one attested flag. Declarations byte-identical to MigrateV57ToV58. See MigrateV57ToV58 for
        -- why this is deliberately NOT the general Voucher Class machinery census row 2.6 asks for.
        CREATE TABLE voucher_type_classes (
            id                                  TEXT    NOT NULL PRIMARY KEY,
            voucher_type_id                     TEXT    NOT NULL REFERENCES voucher_types(id),
            name                                TEXT    NOT NULL,
            use_class_for_inter_godown_transfers INTEGER NOT NULL DEFAULT 0   -- 0/1
        );
        CREATE UNIQUE INDEX ux_voucher_type_classes_type_name ON voucher_type_classes(voucher_type_id, name);

        -- v47 (voucher-numbering S3; numbering-design-v2 §1.2/§6): the date-effective Prefix / Suffix rows for a
        -- voucher type's numbering. Each is an unbounded list of {applicable_from, particulars} keyed by the type
        -- (following the pos_tender_ledger_defaults child-table precedent). particulars is the ENTIRE affix text,
        -- separators included (e.g. "25-26/", "/A") and may be empty. A type with no affix rows serialises
        -- byte-identically (ER-13).
        CREATE TABLE voucher_type_prefix (
            id              TEXT NOT NULL PRIMARY KEY,
            voucher_type_id TEXT NOT NULL REFERENCES voucher_types(id),
            applicable_from TEXT NOT NULL,      -- ISO yyyy-MM-dd
            particulars     TEXT NOT NULL       -- separators included; may be ""
        );

        CREATE TABLE voucher_type_suffix (
            id              TEXT NOT NULL PRIMARY KEY,
            voucher_type_id TEXT NOT NULL REFERENCES voucher_types(id),
            applicable_from TEXT NOT NULL,
            particulars     TEXT NOT NULL
        );

        CREATE TABLE vouchers (
            id          TEXT    NOT NULL PRIMARY KEY,
            company_id  TEXT    NOT NULL REFERENCES companies(id),
            type_id     TEXT    NOT NULL REFERENCES voucher_types(id),
            number      INTEGER NOT NULL,
            date        TEXT    NOT NULL,
            narration   TEXT        NULL,
            party_id    TEXT        NULL REFERENCES ledgers(id),
            cancelled   INTEGER NOT NULL,
            optional    INTEGER NOT NULL,
            post_dated  INTEGER NOT NULL,
            -- v6 (catalog §7): Reversing-Journal "Applicable upto" date; NULL for every other voucher
            applicable_upto TEXT    NULL,
            -- v48 (numbering S5): the counterparty document number/date — "Supplier Invoice No." (Purchase) /
            -- "Reference No." (Sales); free text, NEVER auto-numbered; NULL for every voucher without one
            reference_no   TEXT    NULL,
            reference_date TEXT    NULL,      -- ISO yyyy-MM-dd
            -- v49: posted from the Accounting Invoice (service-invoice) entry mode. 0 for every other voucher —
            -- hand-keyed As-Voucher sales, item invoices, plain vouchers — so they print exactly as before.
            is_accounting_invoice INTEGER NOT NULL DEFAULT 0,
            -- v59 (census 15.6 Central Sales Tax): the CST declaration form covering an inter-State transaction
            -- in the goods GST never absorbed, and — once the physical form changes hands — its series, number
            -- and date. Declarations byte-identical to MigrateV58ToV59. All four NULL on every pre-v59 voucher
            -- and on every ordinary voucher (ER-13); a NULL cst_form_number is exactly what "pending" means on
            -- the Forms Receivable / Forms Issuable reports.
            cst_form_type       INTEGER     NULL,   -- CstDeclarationForm ordinal (FormC=0 … FormJ=6)
            cst_form_series_no  TEXT        NULL,   -- vendor "Form Series Number"
            cst_form_number     TEXT        NULL,   -- vendor "Form Number"; NULL = form not yet received/issued
            cst_form_date       TEXT        NULL,   -- ISO yyyy-MM-dd, vendor "Form Date"
            -- v61 (census 6.23): the GST registration this voucher was recorded UNDER — the vendor's F3
            -- (Company/Tax Registration) selection. Declaration byte-identical to MigrateV60ToV61.
            -- 🔴 NULL ⇒ the company's OWN (first) registration, which is what every pre-v61 voucher reads and
            -- why no book needed a back-fill. A non-NULL value names a row in gst_registrations.
            gst_registration_id TEXT        NULL REFERENCES gst_registrations(id),
            -- v75 (T2-212): a purchase recording an import of goods (GSTR-9 Table 6E). 0 on every other voucher.
            -- Declaration byte-identical to MigrateV74ToV75.
            import_of_goods     INTEGER NOT NULL DEFAULT 0,
            -- v76 (T2-212 (5)): the GST Annual Computation mark set by hand (GstAnnualOverride: 0 none, 1 accepted as
            -- valid, 2 ignored with conflicts). Declaration byte-identical to MigrateV75ToV76.
            gst_annual_override INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE entry_lines (
            id           INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            voucher_id   TEXT    NOT NULL REFERENCES vouchers(id),
            line_order   INTEGER NOT NULL,   -- preserves the entry order within the voucher
            ledger_id    TEXT    NOT NULL REFERENCES ledgers(id),
            amount_paisa INTEGER NOT NULL,   -- magnitude > 0, in paisa (base value = forex × rate)
            side         INTEGER NOT NULL,   -- DrCr enum ordinal (Debit=0, Credit=1)
            -- v8 multi-currency (catalog §2/§20): forex detail, all NULL for a base-currency line
            forex_currency_id  TEXT    NULL REFERENCES currencies(id),
            forex_amount_micro INTEGER NULL,   -- forex magnitude × 1,000,000 (exact, no float)
            forex_rate_micro   INTEGER NULL,   -- rate (base per foreign) × 1,000,000 (exact, no float)
            -- v13 core GST (catalog §12): tax-line detail, all NULL for a non-tax line
            gst_tax_head          INTEGER NULL,   -- GstTaxHead enum ordinal (Central/State/Integrated)
            gst_rate_bp           INTEGER NULL,   -- applied head rate in basis points (900 = 9% CGST half)
            gst_taxable_value_paisa INTEGER NULL, -- the taxable value the tax was computed on, in paisa
            -- v39 (Phase 9 slice 2): reverse-charge (RCM) tag on the tax line. Default 0/NULL ⇒ a forward-charge line is
            -- byte-identical to a v38 line (ER-13).
            gst_is_reverse_charge INTEGER NOT NULL DEFAULT 0, -- 0/1 RCM tax line
            gst_rcm_scheme        INTEGER     NULL,            -- RcmItcScheme ordinal (ImportOfServices=0, OtherRcm=1) or NULL
            -- v44 (Phase 9 slice 7): the set-off / cash-payment / reversal adjustment tag on the tax line. NULL ⇒ a
            -- forward outward/ITC line, byte-identical to a v43 line (ER-13).
            gst_adjustment_kind   INTEGER     NULL,            -- GstAdjustmentKind ordinal (SetOff=0, …) or NULL
            -- v68 (census 5.11): the per-ledger narration the voucher type's "Provide narration for each ledger in
            -- voucher" flag lets the operator key under each line. NULL = no line narration = every pre-v68 line.
            -- Declaration byte-identical to MigrateV67ToV68.
            narration             TEXT        NULL
        );

        -- v26 TDS withholding detail (catalog §13; Phase 7 slice 2): one row per TDS-assessed line — the TDS
        -- Payable credit line when withheld, or the party leg when below threshold (tds_amount_micro = 0). Empty
        -- for a company that never withholds TDS (ER-13). Money is stored as rupees × 1,000,000 ("micros").
        CREATE TABLE tds_lines (
            id                     INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            entry_line_id          INTEGER NOT NULL REFERENCES entry_lines(id),
            nature_id              TEXT    NOT NULL,   -- NatureOfPayment id (§194x section master)
            section_code           TEXT    NOT NULL,  -- denormalised section code (e.g. 194J(b))
            assessable_value_micro INTEGER NOT NULL,  -- GST-exclusive assessable base, rupees × 1,000,000
            rate_bp                INTEGER NOT NULL,  -- applied rate in basis points (1000 = 10%)
            tds_amount_micro       INTEGER NOT NULL,  -- TDS withheld (nearest rupee), rupees × 1,000,000; 0 below threshold
            deductee_ledger_id     TEXT    NOT NULL,  -- the party ledger id
            pan_applied            INTEGER NOT NULL,  -- 0/1: was the with-PAN rate applied
            -- v73 (T2-188): 0/1, reported under Exempt in lieu of PAN. Declaration byte-identical to MigrateV72ToV73.
            exempt_in_lieu_of_pan  INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_tds_lines_entry_line ON tds_lines(entry_line_id);

        -- v28 TCS collection detail (catalog §13; Phase 7 slice 5): one row per TCS-assessed sale line — the TCS
        -- Payable credit line when collected, or the party leg when below threshold (tcs_amount_micro = 0). TCS is
        -- ADDITIVE (collected on top, the mirror of GST), unlike the tds_lines carve-out. Empty for a company that
        -- never collects TCS (ER-13). Money is stored as rupees × 1,000,000 ("micros").
        CREATE TABLE tcs_lines (
            id                     INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            entry_line_id          INTEGER NOT NULL REFERENCES entry_lines(id),
            nature_id              TEXT    NOT NULL,   -- NatureOfGoods id (§206C nature master)
            collection_code        TEXT    NOT NULL,  -- denormalised Form-27EQ collection code (e.g. 6CE)
            assessable_value_micro INTEGER NOT NULL,  -- assessable base (GST-inclusive per the nature flag), rupees × 1,000,000
            rate_bp                INTEGER NOT NULL,  -- applied rate in basis points (100 = 1%)
            tcs_amount_micro       INTEGER NOT NULL,  -- TCS collected (nearest rupee), rupees × 1,000,000; 0 below threshold
            collectee_ledger_id    TEXT    NOT NULL,  -- the buyer party ledger id
            pan_applied            INTEGER NOT NULL   -- 0/1: was the with-PAN rate applied
        );
        CREATE INDEX ix_tcs_lines_entry_line ON tcs_lines(entry_line_id);

        -- v27 TDS deposit challans (catalog §13; Phase 7 slice 3): one row per ITNS-281 challan (a TDS payment into
        -- the bank). Empty for a company that never deposits TDS (ER-13). amount_micro is rupees × 1,000,000.
        CREATE TABLE tds_challans (
            id            TEXT    NOT NULL PRIMARY KEY,
            company_id    TEXT    NOT NULL REFERENCES companies(id),
            challan_no    TEXT    NOT NULL,   -- challan serial / CIN tender number
            bsr_code      TEXT    NOT NULL,   -- 7-digit BSR code of the collecting branch
            deposit_date  TEXT    NOT NULL,   -- ISO yyyy-MM-dd
            amount_micro  INTEGER NOT NULL,   -- amount deposited, rupees × 1,000,000
            section       TEXT    NOT NULL,   -- income-tax section / major head (e.g. 194J(b))
            minor_head    TEXT    NOT NULL    -- ITNS-281 minor head (200 = payable by taxpayer, 400 = regular assessment)
        );
        CREATE INDEX ix_tds_challans_company ON tds_challans(company_id);

        -- v27 challan ↔ stat-payment-voucher links (Phase 7 slice 3): a many-to-many seam pairing a challan to the
        -- Payment voucher that booked its deposit. Empty when no TDS deposit exists (ER-13).
        CREATE TABLE challan_voucher_links (
            id          INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            challan_id  TEXT    NOT NULL REFERENCES tds_challans(id),
            voucher_id  TEXT    NOT NULL REFERENCES vouchers(id)
        );
        CREATE INDEX ix_challan_voucher_links_challan ON challan_voucher_links(challan_id);

        -- v29 TCS deposit challans (catalog §13; Phase 7 slice 6): one row per ITNS-281 challan (a TCS payment into
        -- the bank). The exact sibling of tds_challans, but keyed on the §206C collection code. Empty for a company
        -- that never deposits TCS (ER-13). amount_micro is rupees × 1,000,000.
        CREATE TABLE tcs_challans (
            id              TEXT    NOT NULL PRIMARY KEY,
            company_id      TEXT    NOT NULL REFERENCES companies(id),
            challan_no      TEXT    NOT NULL,   -- challan serial / CIN tender number
            bsr_code        TEXT    NOT NULL,   -- 7-digit BSR code of the collecting branch
            deposit_date    TEXT    NOT NULL,   -- ISO yyyy-MM-dd
            amount_micro    INTEGER NOT NULL,   -- amount deposited, rupees × 1,000,000
            collection_code TEXT    NOT NULL,   -- §206C Form-27EQ collection code (e.g. 6CE)
            minor_head      TEXT    NOT NULL    -- ITNS-281 minor head (200 = payable by taxpayer, 400 = regular assessment)
        );
        CREATE INDEX ix_tcs_challans_company ON tcs_challans(company_id);

        -- v29 TCS challan ↔ stat-payment-voucher links (Phase 7 slice 6): a many-to-many seam pairing a TCS challan
        -- to the Payment voucher that booked its deposit. A TCS-specific sibling of challan_voucher_links (its
        -- challan_id FK targets tcs_challans). Empty when no TCS deposit exists (ER-13).
        CREATE TABLE tcs_challan_voucher_links (
            id          INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            challan_id  TEXT    NOT NULL REFERENCES tcs_challans(id),
            voucher_id  TEXT    NOT NULL REFERENCES vouchers(id)
        );
        CREATE INDEX ix_tcs_challan_voucher_links_challan ON tcs_challan_voucher_links(challan_id);

        CREATE TABLE bill_allocations (
            id             INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            entry_line_id  INTEGER NOT NULL REFERENCES entry_lines(id),
            alloc_order    INTEGER NOT NULL,   -- preserves order within the line
            ref_type       INTEGER NOT NULL,   -- BillRefType enum ordinal
            name           TEXT    NOT NULL,   -- bill reference id ('' for On-Account)
            amount_paisa   INTEGER NOT NULL,   -- magnitude > 0, in paisa
            due_date       TEXT        NULL,   -- ISO yyyy-MM-dd, or NULL when derived
            credit_days    INTEGER     NULL    -- credit period days, or NULL
        );

        CREATE TABLE cost_categories (
            id                      TEXT    NOT NULL PRIMARY KEY,
            company_id              TEXT    NOT NULL REFERENCES companies(id),
            name                    TEXT    NOT NULL,
            allocate_revenue        INTEGER NOT NULL,   -- 0/1
            allocate_non_revenue    INTEGER NOT NULL,   -- 0/1
            is_predefined           INTEGER NOT NULL,   -- 0/1 (the seeded Primary Cost Category)
            -- v67 (census 2.7): the vendor-attested Cost CATEGORY alias — "Name & alias: As in other masters,
            -- you can specify multiple aliases", help.tallysolutions.com/cost-centre-or-profit-centre-tally/,
            -- opened by content 2026-10-16, in the Cost Category section. cost_centres.alias above has existed
            -- since v3; the asymmetry is what row 2.7 was DEMOTED for on 2026-10-04. NULL = no alias, which is
            -- every pre-v67 category, so the migration back-fills nothing (ER-13). Declaration byte-identical
            -- to MigrateV66ToV67. ⚠️ ONE alias column, not "multiple aliases" — that is a documented divergence
            -- shared with cost_centres, ledgers and every other master in this product.
            alias                   TEXT        NULL
        );

        CREATE TABLE cost_centres (
            id            TEXT    NOT NULL PRIMARY KEY,
            company_id    TEXT    NOT NULL REFERENCES companies(id),
            name          TEXT    NOT NULL,
            category_id   TEXT    NOT NULL REFERENCES cost_categories(id),
            parent_id     TEXT        NULL REFERENCES cost_centres(id),   -- NULL = primary centre
            alias         TEXT        NULL
        );

        CREATE TABLE cost_allocations (
            id             INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            entry_line_id  INTEGER NOT NULL REFERENCES entry_lines(id),
            alloc_order    INTEGER NOT NULL,   -- preserves order within the line
            category_id    TEXT    NOT NULL REFERENCES cost_categories(id),
            centre_id      TEXT    NOT NULL REFERENCES cost_centres(id),
            amount_paisa   INTEGER NOT NULL    -- magnitude > 0, in paisa
        );

        CREATE TABLE budgets (
            id            TEXT    NOT NULL PRIMARY KEY,
            company_id    TEXT    NOT NULL REFERENCES companies(id),
            name          TEXT    NOT NULL,
            under_id      TEXT        NULL REFERENCES budgets(id),   -- v70 (census 2.9): the parent BUDGET; NULL = Primary
            period_from   TEXT    NOT NULL,   -- ISO yyyy-MM-dd
            period_to     TEXT    NOT NULL    -- ISO yyyy-MM-dd, ≥ period_from
        );

        CREATE TABLE budget_lines (
            id            INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            budget_id     TEXT    NOT NULL REFERENCES budgets(id),
            line_order    INTEGER NOT NULL,   -- preserves order within the budget
            group_id      TEXT        NULL REFERENCES groups(id),   -- exactly one of group_id / ledger_id / cost_centre_id set
            ledger_id     TEXT        NULL REFERENCES ledgers(id),
            budget_type   INTEGER NOT NULL,   -- BudgetType enum ordinal (0 = OnClosingBalance, 1 = OnNettTransactions)
            amount_paisa  INTEGER NOT NULL,   -- magnitude ≥ 0, in paisa
            -- v67 (census 2.9): the THIRD budget target the vendor documents and this build had no column for.
            -- help.tallysolutions.com/budgets-tally/ ("Create, Alter, and Delete Budgets in TallyPrime"), opened
            -- by content 2026-10-16: the budget screen offers "Set Groups to Yes", "Set Ledgers to Yes" and
            -- "Set Cost Centres to Yes", and "In the Cost Centre Budget screen, select the required Cost Centre,
            -- Expenses, Income and Closing Balance." NULL on every pre-v67 line — each of those is a group or a
            -- ledger target — so the migration back-fills nothing (ER-13). Declaration byte-identical to
            -- MigrateV66ToV67.
            cost_centre_id TEXT       NULL REFERENCES cost_centres(id)
        );

        CREATE TABLE bank_allocations (
            id                INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            entry_line_id     INTEGER NOT NULL REFERENCES entry_lines(id),   -- one row per bank line
            transaction_type  INTEGER NOT NULL,   -- BankTransactionType enum ordinal
            instrument_number TEXT    NOT NULL,   -- cheque/DD/UTR reference ('' if none)
            instrument_date   TEXT        NULL,   -- ISO yyyy-MM-dd, or NULL
            bank_date         TEXT        NULL    -- cleared date (BRS), or NULL when unreconciled
        );

        CREATE TABLE scenarios (
            id               TEXT    NOT NULL PRIMARY KEY,
            company_id       TEXT    NOT NULL REFERENCES companies(id),
            name             TEXT    NOT NULL,
            include_actuals  INTEGER NOT NULL   -- 0/1
        );

        CREATE TABLE scenario_voucher_types (
            id               INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            scenario_id      TEXT    NOT NULL REFERENCES scenarios(id),
            voucher_type_id  TEXT    NOT NULL REFERENCES voucher_types(id),
            is_included      INTEGER NOT NULL   -- 1 = included, 0 = excluded
        );

        CREATE TABLE stock_groups (
            id             TEXT    NOT NULL PRIMARY KEY,
            company_id     TEXT    NOT NULL REFERENCES companies(id),
            name           TEXT    NOT NULL,
            parent_id      TEXT        NULL REFERENCES stock_groups(id),   -- NULL = under implicit Primary
            alias          TEXT        NULL,
            add_quantities INTEGER NOT NULL DEFAULT 1,                     -- "Should quantities be added?" 0/1
            -- v51 (plan.md WF-1 / register IV-1): the stock group's "Set/Alter GST details" block — the level whose
            -- absence caused D8's hard block on a customer who set the rate once on a Stock Group. Same four
            -- columns, same NULL-taxability marker, as `groups`.
            -- ⚠️ This DDL used to call the stock group "level 2 of the five-level GST hierarchy". It is not: the 2
            -- was the ordinal of "Defining at Stock Group Level" in the corpus's list of five METHODS, which the
            -- corpus frames as "any one method of the following" and is not a resolution order. Under the shipped
            -- default (GstDetailSource.LedgerFirst) the stock group is FOURTH. Corrected by the owed review, lens 3
            -- finding 3 — a resolver author who took the number from here would walk the hierarchy wrong.
            -- ⚠️ NULL gst_taxability is the ONE-column marker for a four-column block, and NO CHECK enforces the
            -- invariant (lens 1 finding 5): a row with a real HSN/rate but a NULL taxability reads back as "no
            -- block" and silently loses both. Nothing in src/ can produce that row; anything writing these columns
            -- outside SqliteCompanyStore.BindMasterGst must write all four.
            gst_hsn_sac      TEXT        NULL,   -- HSN/SAC (4/6/8 digits)
            gst_taxability   INTEGER     NULL,   -- GstTaxability enum ordinal (NULL = no GST block)
            gst_rate_bp      INTEGER     NULL,   -- integrated GST rate in basis points
            gst_supply_type  INTEGER     NULL    -- GstSupplyType enum ordinal (Goods/Services)
        );

        CREATE TABLE stock_categories (
            id             TEXT    NOT NULL PRIMARY KEY,
            company_id     TEXT    NOT NULL REFERENCES companies(id),
            name           TEXT    NOT NULL,
            parent_id      TEXT        NULL REFERENCES stock_categories(id),
            alias          TEXT        NULL
        );

        CREATE TABLE units (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            symbol                 TEXT    NOT NULL,
            formal_name            TEXT    NOT NULL,
            is_compound            INTEGER NOT NULL,          -- 0 = simple, 1 = compound
            uqc                    TEXT        NULL,          -- GST Unit Quantity Code (simple units)
            decimal_places         INTEGER NOT NULL DEFAULT 0,-- 0–4 for simple units, 0 for compound
            first_unit_id          TEXT        NULL REFERENCES units(id),   -- compound: base/first unit
            tail_unit_id           TEXT        NULL REFERENCES units(id),   -- compound: tail unit
            conversion_numerator   INTEGER     NULL,          -- compound: tail-per-first factor numerator (> 0)
            conversion_denominator INTEGER     NULL           -- compound: factor denominator (> 0, default 1)
        );

        CREATE TABLE godowns (
            id               TEXT    NOT NULL PRIMARY KEY,
            company_id       TEXT    NOT NULL REFERENCES companies(id),
            name             TEXT    NOT NULL,
            parent_id        TEXT        NULL REFERENCES godowns(id),
            alias            TEXT        NULL,
            third_party      INTEGER NOT NULL DEFAULT 0,   -- "our stock with a third party" (job-work) 0/1
            is_main_location INTEGER NOT NULL DEFAULT 0,   -- the single seeded "Main Location" 0/1
            -- v58 (census 9.6 Job Costing): the godown master's "Set job/project for job costing" — the cost
            -- centre this location IS, as a job/project. NULL = an ordinary godown, which is every pre-v58 row.
            -- Declaration byte-identical to MigrateV57ToV58. Job Costing reuses the EXISTING cost-centre
            -- machinery rather than adding a parallel cost dimension; see MigrateV57ToV58.
            job_cost_centre_id TEXT       NULL REFERENCES cost_centres(id),
            -- v67 (census 3.7): the two remaining vendor fields on the Godown Creation screen. BOTH ARE
            -- F12-GATED IN THE VENDOR and their company-level switches are companies.config_allow_storage_of_
            -- materials / companies.config_use_address_for_locations — see MigrateV66ToV67 for why adding either
            -- field UNCONDITIONALLY would itself be a divergence. Captions and gating verbatim from
            -- help.tallysolutions.com/inventory-storage-using-godowns-locations-tally/, opened by content
            -- 2026-10-16. Declarations byte-identical to MigrateV66ToV67.
            --   "Allow storage of materials" — "By default, each godown can store materials." DEFAULT 1 is
            --   therefore the VENDOR'S OWN default and the only behaviour this build had, so every pre-v67
            --   godown still stores materials and the migration back-fills nothing (ER-13).
            allow_storage_of_materials INTEGER NOT NULL DEFAULT 1,  -- 0/1
            --   "Use address for Locations" — the location's address. NULL = no address, which is every
            --   pre-v67 godown.
            address            TEXT       NULL
        );

        CREATE TABLE stock_items (
            id                  TEXT    NOT NULL PRIMARY KEY,
            company_id          TEXT    NOT NULL REFERENCES companies(id),
            name                TEXT    NOT NULL,
            stock_group_id      TEXT    NOT NULL REFERENCES stock_groups(id),
            category_id         TEXT        NULL REFERENCES stock_categories(id),
            base_unit_id        TEXT    NOT NULL REFERENCES units(id),
            alias               TEXT        NULL,
            valuation_method    INTEGER NOT NULL DEFAULT 0,   -- StockValuationMethod ordinal (0 = AverageCost)
            hsn_sac_code        TEXT        NULL,             -- Phase-3 HSN/SAC placeholder (now backed by the GST block)
            is_taxable          INTEGER NOT NULL DEFAULT 0,   -- Phase-3 taxability placeholder 0/1
            reorder_level_micro INTEGER     NULL,             -- simple reorder level, qty × 1,000,000
            min_order_qty_micro INTEGER     NULL,             -- minimum order qty, qty × 1,000,000
            standard_cost_paisa INTEGER     NULL,             -- Standard-Cost valuation rate in paisa (NULL = unset)
            -- v13 core GST (catalog §12): the active item GST block; gst_taxability NULL = no GST block
            gst_hsn_sac         TEXT        NULL,             -- HSN/SAC (4/6/8 digits)
            gst_taxability      INTEGER     NULL,             -- GstTaxability enum ordinal (NULL = no GST block)
            gst_rate_bp         INTEGER     NULL,             -- integrated GST rate in basis points
            gst_supply_type     INTEGER     NULL,             -- GstSupplyType enum ordinal (Goods/Services)
            -- v16 (RQ-2): the three independent batch switches. 0/1, default 0 so an existing item is unchanged
            -- (ER-13). Use-Expiry may be on without Track-Mfg; all three are model flags read/written verbatim.
            maintain_in_batches      INTEGER NOT NULL DEFAULT 0,   -- "Maintain in Batches" 0/1
            track_manufacturing_date INTEGER NOT NULL DEFAULT 0,   -- "Track date of Manufacturing" 0/1
            use_expiry_dates         INTEGER NOT NULL DEFAULT 0,   -- "Use Expiry dates" 0/1
            -- v18 (RQ-10): "Set Components (BOM)" — the item is a manufactured finished good with ≥1 BOM. 0/1,
            -- default 0 so an existing item is unchanged (ER-13); a plain model flag read/written verbatim.
            set_components           INTEGER NOT NULL DEFAULT 0,   -- 0/1
            -- v25 (Phase 7 slice 1): the item's default Nature-of-Goods (§206C TCS category). NULL (the default for
            -- every existing item) = no TCS nature; byte-identical (ER-13). Bare id (no FK, resolved at compute).
            tcs_nature_id            TEXT        NULL,
            -- v38 (Phase 9 slice 1): GST 2.0 RSP valuation + Compensation-Cess per item. All DEFAULT 0/NULL so an item
            -- with no advanced-GST data is byte-identical to a v37 item (ER-13).
            gst_valuation_basis      INTEGER NOT NULL DEFAULT 0,  -- GstValuationBasis ordinal (TransactionValue=0)
            cess_applicable          INTEGER NOT NULL DEFAULT 0,  -- 0/1 gate: item bears cess
            cess_valuation_mode      INTEGER     NULL,            -- CessValuationMode ordinal, or NULL = inherit
            cess_rate_bp             INTEGER     NULL,            -- ad-valorem override in bp
            cess_per_unit_paisa      INTEGER     NULL,            -- specific per-unit override, paisa
            cess_rsp_factor_millis   INTEGER     NULL,            -- RSP-factor override x1000
            rsp_paisa                INTEGER     NULL,            -- declared Retail Sale Price per unit, paisa
            -- v39 (Phase 9 slice 2): reverse-charge (RCM) flags on the shared item/S-P GST block. All DEFAULT 0/NULL so an
            -- item with no RCM data is byte-identical to a v38 item (ER-13).
            reverse_charge_applicable INTEGER NOT NULL DEFAULT 0, -- 0/1 "Is reverse charge applicable"
            gta_forward_charge        INTEGER NOT NULL DEFAULT 0, -- 0/1 GTA Annexure-V forward-charge opt-out
            rcm_category_id           TEXT        NULL,           -- linked RcmCategory id (bare id, no FK)
            -- v43 (Phase 9 slice 6): §17(5) ITC-eligibility on the shared item/S-P GST block. DEFAULT 0/0 (Eligible/None)
            -- ⇒ byte-identical to a v42 item (ER-13). Used by the S6b ITC-gate; the columns land now.
            itc_eligibility           INTEGER NOT NULL DEFAULT 0, -- ItcEligibility ordinal (Eligible=0)
            blocked_credit_category   INTEGER NOT NULL DEFAULT 0, -- BlockedCreditCategory ordinal (None=0)
            -- v59 (census 15.1/15.2/15.6): the pre-GST levy gate and the item VAT rate. Declarations
            -- byte-identical to MigrateV58ToV59. Both DEFAULT 0 / NULL, so every pre-v59 item is ordinary GST
            -- goods with no VAT rate — which is the literal truth about it (ER-13).
            -- 🔴 non_gst_goods_class IS THE GATE, not a preference. VAT and CST survive GST only for alcoholic
            -- liquor for human consumption (Constitution Art. 366(12A); CGST Act s.9(1)) and the five petroleum
            -- products (CGST Act s.9(2)). 0 = None = ordinary GST goods, for which VatService REFUSES a rate.
            non_gst_goods_class       INTEGER NOT NULL DEFAULT 0, -- NonGstGoodsClass ordinal (0 = None)
            vat_tax_rate_bp           INTEGER     NULL,           -- vendor "Tax rate" on the item VAT block, basis points
            -- v60 (census 3.6): the item's optional ALTERNATE UNIT and its conversion. Declarations byte-identical
            -- to MigrateV59ToV60. Both NULL on every pre-v60 item, which is the literal truth about it (ER-13).
            -- 🔴 NO QUANTITY IS EVER STORED IN THE ALTERNATE UNIT — every stock table keeps its single base-unit
            -- column and the alternate expression is DERIVED on display by AlternateUnitConversion. See that class.
            alternate_unit_id             TEXT    NULL REFERENCES units(id),
            alternate_conversion_micro    INTEGER NULL,           -- BASE units per ONE alternate unit, × 1,000,000
            -- v65 (census 3.4, user ruling 26): the MARKET VALUATION dimension, plus the marker that lets an
            -- upgraded book warn the RIGHT operator. Declarations byte-identical to MigrateV64ToV65.
            -- market_valuation_method DEFAULT 0 = AtZeroPrice = auto-fill nothing, which is exactly what every
            -- pre-v65 book did (the dimension did not exist), so no sales line anywhere changes (ER-13).
            market_valuation_method   INTEGER NOT NULL DEFAULT 0, -- MarketValuationMethod ordinal (0 = AtZeroPrice)
            standard_price_paisa      INTEGER     NULL,           -- Standard-PRICE selling rate, paisa (NULL = unset)
            -- NULL on every item the v65 remediation did not touch. Holds the StockValuationMethod ordinal the
            -- item was moved AWAY from, so the on-open warning can name affected books and stay silent on the rest.
            valuation_remediated_from INTEGER     NULL
        );

        CREATE TABLE stock_opening_balances (
            id                 TEXT    NOT NULL PRIMARY KEY,
            company_id         TEXT    NOT NULL REFERENCES companies(id),
            stock_item_id      TEXT    NOT NULL REFERENCES stock_items(id),
            godown_id          TEXT    NOT NULL REFERENCES godowns(id),
            batch_label        TEXT        NULL,             -- batch/lot label (DP-10), NULL for non-batch
            quantity_micro     INTEGER NOT NULL,             -- opening qty × 1,000,000
            rate_paisa         INTEGER NOT NULL,             -- per-unit rate in paisa
            -- value (qty × rate) is NOT stored: it is derived on read from quantity × rate to the paisa,
            -- so a single source of truth avoids drift (the old write-only value_paisa column was removed).
            mfg_date           TEXT        NULL,             -- forward-compat (Phase 6), no behaviour yet
            expiry_date        TEXT        NULL,             -- forward-compat (Phase 6), no behaviour yet
            -- v16 (RQ-1): optional first-class batch this opening layer belongs to; NULL for non-batch items.
            batch_id           TEXT        NULL REFERENCES batch_masters(id)
        );

        CREATE TABLE inventory_vouchers (
            id          TEXT    NOT NULL PRIMARY KEY,
            company_id  TEXT    NOT NULL REFERENCES companies(id),
            type_id     TEXT    NOT NULL REFERENCES voucher_types(id),
            number      INTEGER NOT NULL,
            date        TEXT    NOT NULL,                     -- ISO yyyy-MM-dd
            narration   TEXT        NULL,
            party_id    TEXT        NULL REFERENCES ledgers(id),
            cancelled   INTEGER NOT NULL DEFAULT 0,           -- 0/1
            post_dated  INTEGER NOT NULL DEFAULT 0,           -- 0/1
            -- v69 (census 5.7): Ctrl+L on a stock/order voucher. 0 = live = every pre-v69 voucher.
            -- Declaration byte-identical to MigrateV68ToV69.
            optional              INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE inventory_allocations (
            id                INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            inventory_voucher_id TEXT NOT NULL REFERENCES inventory_vouchers(id),
            line_order        INTEGER NOT NULL,               -- preserves order within the voucher
            role              INTEGER NOT NULL,               -- 0 = movement/source, 1 = Stock-Journal destination
            stock_item_id     TEXT    NOT NULL REFERENCES stock_items(id),
            godown_id         TEXT    NOT NULL REFERENCES godowns(id),
            unit_id           TEXT        NULL REFERENCES units(id),   -- line's unit; NULL = item base unit
            quantity_micro    INTEGER NOT NULL,               -- qty × 1,000,000 (> 0) — the Actual (stock) quantity
            direction         INTEGER NOT NULL,               -- StockDirection ordinal (Inward=0, Outward=1)
            rate_paisa        INTEGER     NULL,               -- optional per-unit rate in paisa
            batch_label       TEXT        NULL,
            -- v16 (RQ-1/RQ-3): optional first-class batch this movement allocates to; NULL for non-batch lines.
            batch_id          TEXT        NULL REFERENCES batch_masters(id),
            -- v20 (Phase 6 slice 4; RQ-22; DP-7): the Actual/Billed split, symmetric with voucher_inventory_lines.
            -- NULL ⇒ "not split": actual defaults to quantity_micro, billed defaults to actual. In practice these stay
            -- NULL on the pure-stock table (A/B is Sales/Purchase-only, on voucher_inventory_lines); kept for symmetry.
            actual_qty_micro  INTEGER     NULL,               -- Actual qty × 1,000,000, or NULL = quantity_micro
            billed_qty_micro  INTEGER     NULL,               -- Billed qty × 1,000,000, or NULL = actual
            -- v58 (census 9.8 / 9.7): the two operator-entered tracking data. tracking_number is the Tracking No.
            -- that links a Receipt Note to its Purchase and a Delivery Note to its Sales; cost_tracking_number is
            -- the Item Cost Tracking number. Both NULL on every pre-v58 line (ER-13). Declarations byte-identical
            -- to MigrateV57ToV58.
            tracking_number      TEXT     NULL,
            cost_tracking_number TEXT     NULL
        );
        CREATE INDEX ix_inventory_allocations_tracking ON inventory_allocations(tracking_number);
        CREATE INDEX ix_inventory_allocations_cost_track ON inventory_allocations(cost_tracking_number);

        CREATE TABLE order_lines (
            id                INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            inventory_voucher_id TEXT NOT NULL REFERENCES inventory_vouchers(id),
            line_order        INTEGER NOT NULL,
            stock_item_id     TEXT    NOT NULL REFERENCES stock_items(id),
            godown_id         TEXT    NOT NULL REFERENCES godowns(id),
            quantity_micro    INTEGER NOT NULL,               -- qty × 1,000,000 (> 0)
            rate_paisa        INTEGER     NULL                -- optional per-unit rate in paisa
        );

        CREATE TABLE physical_stock_lines (
            id                INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            inventory_voucher_id TEXT NOT NULL REFERENCES inventory_vouchers(id),
            line_order        INTEGER NOT NULL,
            stock_item_id     TEXT    NOT NULL REFERENCES stock_items(id),
            godown_id         TEXT    NOT NULL REFERENCES godowns(id),
            counted_qty_micro INTEGER NOT NULL,               -- counted qty × 1,000,000 (≥ 0)
            batch_label       TEXT        NULL,
            -- v16 (RQ-1): optional first-class batch this physical count applies to; NULL for non-batch lines.
            batch_id          TEXT        NULL REFERENCES batch_masters(id)
        );

        -- v12 (catalog §10; slice 3.3b): Item-Invoice stock lines on a Purchase/Sales accounting voucher.
        CREATE TABLE voucher_inventory_lines (
            id                INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            voucher_id        TEXT    NOT NULL REFERENCES vouchers(id),   -- the accounting voucher it hangs off
            line_order        INTEGER NOT NULL,               -- preserves order within the voucher
            stock_item_id     TEXT    NOT NULL REFERENCES stock_items(id),
            godown_id         TEXT    NOT NULL REFERENCES godowns(id),
            quantity_micro    INTEGER NOT NULL,               -- qty × 1,000,000 (> 0) — the Actual (stock) quantity
            direction         INTEGER NOT NULL,               -- StockDirection ordinal (Inward=0, Outward=1)
            rate_paisa        INTEGER NOT NULL,               -- per-unit rate in paisa (0 for a zero-valued free line)
            batch_label       TEXT        NULL,
            -- v16 (RQ-1/RQ-3): optional first-class batch this item-invoice line allocates to; NULL for non-batch.
            batch_id          TEXT        NULL REFERENCES batch_masters(id),
            -- v20 (Phase 6 slice 4; RQ-22/RQ-23; DP-7): the Actual/Billed split. quantity_micro REMAINS the Actual
            -- (stock) quantity — every existing reader is unchanged. actual_qty_micro mirrors it (written only when
            -- the split is active, else NULL) and billed_qty_micro carries Billed only when it differs from Actual
            -- (else NULL). NULL ⇒ Billed ≡ Actual, so a feature-off line round-trips byte-identically (ER-13).
            actual_qty_micro  INTEGER     NULL,               -- Actual qty × 1,000,000, or NULL = quantity_micro
            billed_qty_micro  INTEGER     NULL,               -- Billed qty × 1,000,000, or NULL = actual
            -- v46 (WI-10 Gap 2): the unit BOTH quantities and the rate are stated in. NULL ⇒ the item's own base
            -- unit, which is every pre-v46 line, so an unchanged line round-trips byte-identically (ER-13). The
            -- rate is per THIS unit — "2 Doz @ ₹10" stores qty 2 / rate 1000 / unit Doz and is worth ₹20.
            unit_id           TEXT        NULL REFERENCES units(id),
            -- v58 (census 9.8 / 9.7): the SAME two tracking data as inventory_allocations, on the item-invoice
            -- side. This symmetry is the whole mechanism of 9.8: the Receipt Note's line (inventory_allocations)
            -- and the Purchase invoice's line (here) carry the SAME tracking_number, and that shared string is
            -- what reconciles goods-in against the bill. Both NULL on every pre-v58 line (ER-13).
            tracking_number      TEXT     NULL,
            cost_tracking_number TEXT     NULL,
            -- v74 (T2-11): the list rate and discount the operator keyed behind a discounted rate_paisa. Both NULL on
            -- an undiscounted line and on every pre-v74 line. Declarations byte-identical to MigrateV73ToV74.
            list_rate_paisa         INTEGER NULL,
            discount_percent_millis INTEGER NULL
        );
        CREATE INDEX ix_voucher_inventory_lines_tracking ON voucher_inventory_lines(tracking_number);
        CREATE INDEX ix_voucher_inventory_lines_cost_track ON voucher_inventory_lines(cost_tracking_number);

        -- v19 (Phase 6 slice 3; RQ-20): additional-cost lines on a Stock-Journal TRANSFER inventory voucher. Each
        -- row apportions an additional-cost ledger amount across the voucher's destination allocations (raising
        -- their landed inward rate by the ledger's method_of_appropriation). Backs ONLY the transfer case — a
        -- Purchase item-invoice needs no row (its additional cost is an ordinary entry_lines Dr to the ledger).
        CREATE TABLE additional_cost_lines (
            id                   INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            inventory_voucher_id TEXT    NOT NULL REFERENCES inventory_vouchers(id),
            line_order           INTEGER NOT NULL,
            ledger_id            TEXT    NOT NULL REFERENCES ledgers(id),
            amount_paisa         INTEGER NOT NULL
        );

        -- v16 (RQ-1/RQ-4/RQ-6; DP-8): the BATCH master — one first-class row per (stock item, batch number),
        -- REPLACING today's bare batch_label text. batch_no is unique WITHIN an item (the ux index below), NOT
        -- globally (Cluster 1 subtlety d), so two different items may reuse the same batch number. mfg_date and
        -- expiry_date are optional (RQ-2): expiry_date is the resolved absolute date; expiry_period holds the raw
        -- "12 Months"-style text when the user enters a period (RQ-4) that the engine resolves to expiry_date
        -- (mfg + period). The optional per-batch inward cost layer (inward_qty_micro / inward_rate_paisa, RQ-6,
        -- DP-8) records the batch's own inward quantity and rate so per-batch cost may differ from the item's
        -- overall average; godown_id is the layer's location (batch on-hand is per item/godown/batch, RQ-5).
        -- Money = INTEGER paisa; qty = INTEGER micros (× 1,000,000). All cost-layer columns are NULL until an
        -- inward populates them; a batch may exist as a pure label with no cost layer yet.
        CREATE TABLE batch_masters (
            id                TEXT    NOT NULL PRIMARY KEY,
            company_id        TEXT    NOT NULL REFERENCES companies(id),
            stock_item_id     TEXT    NOT NULL REFERENCES stock_items(id),
            batch_no          TEXT    NOT NULL,               -- unique within the item (see ux index), not global
            mfg_date          TEXT        NULL,               -- ISO yyyy-MM-dd, or NULL (RQ-2 Track date of Mfg)
            expiry_date       TEXT        NULL,               -- resolved absolute ISO yyyy-MM-dd, or NULL (RQ-4)
            expiry_period     TEXT        NULL,               -- raw period text ("12 Months") when entered as a period (RQ-4)
            godown_id         TEXT        NULL REFERENCES godowns(id),   -- inward layer location (RQ-5), NULL if unknown
            inward_qty_micro  INTEGER     NULL,               -- per-batch inward qty × 1,000,000 (RQ-6/DP-8), NULL = no layer
            inward_rate_paisa INTEGER     NULL                -- per-batch inward rate in paisa (RQ-6/DP-8), NULL = no layer
        );

        -- v17 (RQ-9; ER-1): the Bill of Materials HEADER — one first-class row per named BOM on a finished-good
        -- stock item. A single item may own MULTIPLE BOMs (RQ-9: "multiple per item"), each distinguished by name;
        -- unit_of_manufacture_micro is the BLOCK size (e.g. 1 or 10 units) the component quantities are expressed
        -- per, stored as INTEGER micros (× 1,000,000) so a fractional block round-trips exactly (no float, ER-3).
        CREATE TABLE bill_of_materials (
            id                          TEXT    NOT NULL PRIMARY KEY,
            company_id                  TEXT    NOT NULL REFERENCES companies(id),
            stock_item_id               TEXT    NOT NULL REFERENCES stock_items(id),   -- the finished good this BOM makes
            name                        TEXT    NOT NULL,               -- BOM name, unique within the item (see ux index)
            unit_of_manufacture_micro   INTEGER NOT NULL                -- block size × 1,000,000 (> 0), qty basis for the lines
        );

        -- v17 (RQ-9; DP-3): the BOM component/output LINES. line_type distinguishes an input Component from a
        -- carved-out By-Product / Co-Product / Scrap output (enum ordinal: Component=0, ByProduct=1, CoProduct=2,
        -- Scrap=3). qty_micro is the PER-BLOCK quantity (× 1,000,000) the Manufacturing Journal auto-scales by the
        -- produced quantity. godown_id is the line's consumption/output location (RQ-9), NULL = resolve at posting.
        -- The carve-out VALUE basis (DP-3) for a By-Product/Co-Product/Scrap line is user-entered as either an
        -- absolute per-unit rate_paisa (INTEGER paisa) OR a percent of finished-good cost (percent_millis =
        -- percent × 1,000, exact to 3 dp); both NULL = default to standard cost (DP-3 default). rate_paisa also
        -- carries an additional-cost line's per-unit/blanket value when line_type = Component (additional cost).
        CREATE TABLE bom_lines (
            id                    INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            bom_id                TEXT    NOT NULL REFERENCES bill_of_materials(id),
            line_order            INTEGER NOT NULL,               -- preserves order within the BOM
            line_type             INTEGER NOT NULL,               -- BomLineType ordinal (Component=0, ByProduct=1, CoProduct=2, Scrap=3)
            component_stock_item_id TEXT  NOT NULL REFERENCES stock_items(id),
            godown_id             TEXT        NULL REFERENCES godowns(id),   -- consumption/output location, NULL = resolve at posting
            qty_micro             INTEGER NOT NULL,               -- per-block quantity × 1,000,000 (> 0)
            rate_paisa            INTEGER     NULL,               -- carve-out / additional-cost per-unit value in paisa (DP-3), NULL = default
            percent_millis        INTEGER     NULL                -- carve-out % of FG cost × 1,000 (DP-3), NULL = not a %-basis line
        );

        -- v21 (Phase 6 slice 5; RQ-26): the named Price Levels — a bare per-company master (Wholesale/Retail…),
        -- unique name within a company (see ux index). A level is nothing but an id + name; the party default
        -- (ledgers.default_price_level_id) and the dated price lists reference it.
        CREATE TABLE price_levels (
            id          TEXT NOT NULL PRIMARY KEY,
            company_id  TEXT NOT NULL REFERENCES companies(id),
            name        TEXT NOT NULL
        );

        -- v21 (Phase 6 slice 5; RQ-27): the Price List HEADER — one dated version per (level, item). A revision
        -- APPENDS a new row with a later applicable_from; older rows are retained (append-only history). The
        -- resolver picks the latest applicable_from <= voucher date (RQ-29). applicable_from is ISO yyyy-MM-dd TEXT
        -- (culture-invariant, ER-10).
        CREATE TABLE price_lists (
            id              TEXT NOT NULL PRIMARY KEY,
            company_id      TEXT NOT NULL REFERENCES companies(id),
            price_level_id  TEXT NOT NULL REFERENCES price_levels(id),
            stock_item_id   TEXT NOT NULL REFERENCES stock_items(id),
            applicable_from TEXT NOT NULL              -- ISO yyyy-MM-dd
        );

        -- v21 (Phase 6 slice 5; RQ-27/RQ-28): the Price List SLAB lines. Quantities are INTEGER micros
        -- (× 1,000,000, QuantityScale); to_qty_micro NULL = open-ended top slab. rate_paisa = INTEGER paisa (Money
        -- boundary, ER-2). discount_percent_millis = percent × 1,000 (INTEGER millis, exact to 3 dp — mirrors
        -- bom_lines.percent_millis / interest_rate_millis). Slabs are contiguous/ascending/non-overlapping
        -- (service-validated); From is inclusive (≥), To is exclusive (<) — the boundary lands in the higher slab.
        CREATE TABLE price_list_lines (
            id                      INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            price_list_id           TEXT    NOT NULL REFERENCES price_lists(id),
            line_order              INTEGER NOT NULL,        -- preserves slab order within the list
            from_qty_micro          INTEGER NOT NULL,        -- inclusive lower bound  (From ≥)
            to_qty_micro            INTEGER     NULL,        -- exclusive upper bound (To <); NULL = open-ended
            rate_paisa              INTEGER NOT NULL,        -- per-unit rate in paisa
            discount_percent_millis INTEGER NOT NULL DEFAULT 0 -- discount% × 1,000 (0 = none)
        );

        -- v22 (Phase 6 slice 6; RQ-32..RQ-35): Reorder Level definitions — per Stock Item / Group / Category
        -- (scope 0/1/2). At most one row per (scope, target_id) (see ux index). reorder_advanced / minqty_advanced
        -- are the independent Alt+S / Alt+V Simple(0)/Advanced(1) flags; the *_qty_micro fixed figures are qty ×
        -- 1,000,000 (NULL = unset). A single shared period (period_unit = ExpiryPeriodUnit ordinal 0..3 + count > 0)
        -- and criteria (0=Higher 1=Lower) govern BOTH Advanced figures (DD-1); all three are NULL when neither
        -- figure is Advanced. Quantity-only (no money) — all values are INTEGER micros (ER-3).
        CREATE TABLE reorder_definitions (
            id                   TEXT    NOT NULL PRIMARY KEY,
            company_id           TEXT    NOT NULL REFERENCES companies(id),
            scope                INTEGER NOT NULL,               -- 0=Item 1=Group 2=Category
            target_id            TEXT    NOT NULL,               -- StockItem / StockGroup / StockCategory id
            reorder_advanced     INTEGER NOT NULL DEFAULT 0,     -- Alt+S: 0=Simple 1=Advanced
            reorder_qty_micro    INTEGER     NULL,               -- fixed reorder level × 1,000,000 (NULL=unset)
            minqty_advanced      INTEGER NOT NULL DEFAULT 0,     -- Alt+V: 0=Simple 1=Advanced
            min_order_qty_micro  INTEGER     NULL,               -- fixed min order qty × 1,000,000 (NULL=unset)
            period_unit          INTEGER     NULL,               -- ExpiryPeriodUnit ordinal 0=Days..3=Years
            period_count         INTEGER     NULL,               -- rolling-window length (>0) when Advanced
            criteria             INTEGER     NULL                -- 0=Higher 1=Lower (when Advanced)
        );

        -- v23 (Phase 6 slice 7; RQ-38): the retail-till config for a POS-flagged Sales voucher type — ONE row per
        -- POS type (voucher_type_id is the PRIMARY KEY). Keeps the RQ-38 config strings off the lean voucher_types
        -- row: the pre-selected default godown / default party (NULL party = walk-in "(cash)"), whether to open the
        -- receipt preview after Accept, the receipt title, two thank-you messages, and the declaration line.
        CREATE TABLE pos_voucher_type_config (
            voucher_type_id   TEXT    NOT NULL PRIMARY KEY REFERENCES voucher_types(id),
            default_godown_id TEXT        NULL REFERENCES godowns(id),
            default_party_id  TEXT        NULL REFERENCES ledgers(id),   -- NULL = walk-in "(cash)"
            print_after_save  INTEGER NOT NULL DEFAULT 0,                -- 0/1
            default_title     TEXT        NULL,
            message_1         TEXT        NULL,
            message_2         TEXT        NULL,
            declaration       TEXT        NULL
        );

        -- v23 (Phase 6 slice 7; RQ-38/DP-4): the POS Voucher Class tender-ledger pre-map — up to 4 rows per POS
        -- type (one per tender kind), pre-filled at entry and overridable. Keyed by (voucher_type_id, tender_type).
        CREATE TABLE pos_tender_ledger_defaults (
            voucher_type_id  TEXT    NOT NULL REFERENCES voucher_types(id),
            tender_type      INTEGER NOT NULL,               -- PosTenderType ordinal (0 Gift,1 Card,2 Cheque,3 Cash)
            ledger_id        TEXT    NOT NULL REFERENCES ledgers(id),
            PRIMARY KEY (voucher_type_id, tender_type)
        );

        -- v23 (Phase 6 slice 7; RQ-39/RQ-40; DP-6): the per-POS-voucher tender rows — the metadata entry_lines
        -- cannot carry (tender kind, cash tendered/change, card/bank/cheque). Keyed by voucher_id. amount_paisa is
        -- the POSTED payable share (Cash = residual, NOT tendered); tendered/change are Cash-only (change is
        -- informational, never a ledger line). Money = INTEGER paisa (no float). No persisted POS session object.
        CREATE TABLE pos_tender_allocations (
            id             INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            voucher_id     TEXT    NOT NULL REFERENCES vouchers(id),
            tender_order   INTEGER NOT NULL,                 -- stable order (Gift,Card,Cheque,Cash)
            tender_type    INTEGER NOT NULL,                 -- PosTenderType ordinal
            ledger_id      TEXT    NOT NULL REFERENCES ledgers(id),
            amount_paisa   INTEGER NOT NULL,                 -- posted payable share (Cash = residual, not tendered)
            tendered_paisa INTEGER     NULL,                 -- Cash only: Cash Tendered
            change_paisa   INTEGER     NULL,                 -- Cash only: informational change = tendered − payable
            card_no        TEXT        NULL,                 -- Card only
            bank_name      TEXT        NULL,                 -- Cheque/DD only
            cheque_no      TEXT        NULL                  -- Cheque/DD only
        );

        -- v24 (Phase 6 slice 8; RQ-47): the Job Work Order HEADER — one first-class row per Job Work In/Out Order,
        -- 1:1 with its inventory_vouchers row (the voucher header carries date/party/number/narration; this row
        -- carries the job-work payload). `id` is the surrogate PK; it is populated with the SAME value as
        -- `inventory_voucher_id` so a material_order_links.job_work_order_id (FK → job_work_orders.id) equals the
        -- order voucher's id — matching the domain's order-link Guids. `direction` = JobWorkDirection ordinal
        -- (0 = In / we are the worker, 1 = Out / we are the principal).
        CREATE TABLE job_work_orders (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            inventory_voucher_id   TEXT    NOT NULL REFERENCES inventory_vouchers(id),
            direction              INTEGER NOT NULL,               -- JobWorkDirection ordinal (0 In, 1 Out)
            order_no               TEXT    NOT NULL,               -- the job order number (e.g. "DKP/789")
            duration_of_process    TEXT        NULL,               -- free text ("30 days")
            nature_of_processing   TEXT        NULL,               -- free text
            fg_stock_item_id       TEXT    NOT NULL REFERENCES stock_items(id),   -- finished good
            fg_qty_micro           INTEGER NOT NULL,               -- finished-good qty × 1,000,000 (> 0)
            fg_due_date            TEXT        NULL,               -- ISO yyyy-MM-dd
            fg_godown_id           TEXT        NULL REFERENCES godowns(id),
            fg_rate_paisa          INTEGER     NULL,               -- finished-good per-unit rate in paisa
            tracking_components    INTEGER NOT NULL DEFAULT 1,     -- 0/1
            fill_components_bom_id  TEXT       NULL REFERENCES bill_of_materials(id)  -- Slice 2 link; NULL = manual
        );

        -- v24 (Phase 6 slice 8; RQ-47): the tracked component LINES of a Job Work Order (child of job_work_orders).
        -- `track` = JobWorkComponentTrack ordinal (0 Pending to Receive, 1 Pending to Issue — the IN/OUT symmetry,
        -- RQ-50). Quantities INTEGER micros; rate INTEGER paisa.
        CREATE TABLE job_work_order_lines (
            id                      INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            job_work_order_id       TEXT    NOT NULL REFERENCES job_work_orders(id),
            line_order              INTEGER NOT NULL,
            component_stock_item_id TEXT    NOT NULL REFERENCES stock_items(id),
            track                   INTEGER NOT NULL,              -- JobWorkComponentTrack ordinal (0 Receive, 1 Issue)
            due_date                TEXT        NULL,              -- ISO yyyy-MM-dd
            godown_id               TEXT        NULL REFERENCES godowns(id),
            qty_micro               INTEGER NOT NULL,              -- component qty × 1,000,000 (> 0)
            rate_paisa              INTEGER     NULL               -- component per-unit rate in paisa
        );

        -- v24 (Phase 6 slice 8; RQ-48): links a Material In/Out voucher to the Job Work order(s) it fulfils (plural).
        CREATE TABLE material_order_links (
            id                   INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            material_voucher_id  TEXT    NOT NULL REFERENCES inventory_vouchers(id),
            job_work_order_id    TEXT    NOT NULL REFERENCES job_work_orders(id)
        );

        -- v14 (RQ-8 Save View): a named, config-only report view per company. `config_json` holds ONLY the
        -- report configuration tuple (kind/period/depth/sort/filter/comparative/F12) — never a computed figure;
        -- the report is always recomputed when the view is applied, so a saved view can never go stale (ER-9).
        CREATE TABLE saved_views (
            id           TEXT    NOT NULL PRIMARY KEY,
            company_id   TEXT    NOT NULL,                    -- the owning company id (per-company isolation key)
            name         TEXT    NOT NULL,                    -- unique within a company (case-insensitive)
            config_json  TEXT    NOT NULL                     -- the SavedReportView config tuple as JSON
        );

        -- v15 (RQ-27 SMTP profile; R13): a capture-only SMTP server profile, ONE row per company (company_id is
        -- the PRIMARY KEY, so a save upserts the single row). Records ONLY the connection identity — host, port,
        -- TLS flag and the sender identity. There is deliberately NO password/secret/credential column: a
        -- credential (if ever needed) lives in the OS secret store / environment, never in this DB. Nothing yet
        -- consumes this row to open a socket — live SMTP send is DEFERRED.
        CREATE TABLE smtp_profile (
            company_id   TEXT    NOT NULL PRIMARY KEY,        -- the owning company id (one profile per company)
            host         TEXT    NOT NULL,                    -- SMTP server host
            port         INTEGER NOT NULL,                    -- submission port (587/465/25…)
            use_tls      INTEGER NOT NULL,                    -- 0/1
            from_address TEXT    NOT NULL,                    -- envelope/from address
            from_name    TEXT        NULL                     -- optional display name
        );

        CREATE INDEX ix_groups_company        ON groups(company_id);
        CREATE INDEX ix_ledgers_company        ON ledgers(company_id);
        CREATE INDEX ix_voucher_types_company  ON voucher_types(company_id);
        -- v47 (voucher-numbering S3): lookup the date-keyed affix rows by their owning voucher type.
        CREATE INDEX ix_vt_prefix_type ON voucher_type_prefix(voucher_type_id);
        CREATE INDEX ix_vt_suffix_type ON voucher_type_suffix(voucher_type_id);
        CREATE INDEX ix_vouchers_company       ON vouchers(company_id);
        CREATE INDEX ix_entry_lines_voucher    ON entry_lines(voucher_id);
        CREATE INDEX ix_bill_allocations_line  ON bill_allocations(entry_line_id);
        CREATE INDEX ix_cost_categories_company ON cost_categories(company_id);
        CREATE INDEX ix_cost_centres_company    ON cost_centres(company_id);
        CREATE INDEX ix_cost_allocations_line   ON cost_allocations(entry_line_id);
        CREATE INDEX ix_budgets_company         ON budgets(company_id);
        CREATE INDEX ix_budget_lines_budget     ON budget_lines(budget_id);
        CREATE INDEX ix_bank_allocations_line   ON bank_allocations(entry_line_id);
        CREATE INDEX ix_scenarios_company        ON scenarios(company_id);
        CREATE INDEX ix_scenario_vtypes_scenario ON scenario_voucher_types(scenario_id);
        CREATE INDEX ix_currencies_company       ON currencies(company_id);
        CREATE INDEX ix_exchange_rates_company   ON exchange_rates(company_id);
        CREATE INDEX ix_exchange_rates_currency  ON exchange_rates(currency_id);
        CREATE INDEX ix_stock_groups_company     ON stock_groups(company_id);
        CREATE INDEX ix_stock_categories_company ON stock_categories(company_id);
        CREATE INDEX ix_units_company            ON units(company_id);
        CREATE INDEX ix_godowns_company          ON godowns(company_id);
        CREATE INDEX ix_stock_items_company      ON stock_items(company_id);
        CREATE INDEX ix_stock_openings_company   ON stock_opening_balances(company_id);
        CREATE INDEX ix_stock_openings_item      ON stock_opening_balances(stock_item_id);
        CREATE INDEX ix_inv_vouchers_company     ON inventory_vouchers(company_id);
        CREATE INDEX ix_inv_allocations_voucher  ON inventory_allocations(inventory_voucher_id);
        CREATE INDEX ix_order_lines_voucher      ON order_lines(inventory_voucher_id);
        CREATE INDEX ix_physical_lines_voucher   ON physical_stock_lines(inventory_voucher_id);
        CREATE INDEX ix_voucher_inv_lines_voucher ON voucher_inventory_lines(voucher_id);
        CREATE INDEX ix_additional_cost_lines_voucher ON additional_cost_lines(inventory_voucher_id);
        -- v16: batch masters — one lookup index by company + item, and the per-item-unique batch number key
        -- (batch numbers are unique WITHIN an item, not globally — RQ-1 / Cluster 1 subtlety d).
        CREATE INDEX ix_batch_masters_company        ON batch_masters(company_id);
        CREATE INDEX ix_batch_masters_item           ON batch_masters(stock_item_id);
        CREATE UNIQUE INDEX ux_batch_masters_item_no ON batch_masters(stock_item_id, batch_no);
        -- v17: Bill of Materials — lookup by company + finished-good item, child lines by BOM, and the per-item
        -- unique BOM-name key (a BOM name is unique WITHIN its finished good, RQ-9 "multiple per item").
        CREATE INDEX ix_bom_company            ON bill_of_materials(company_id);
        CREATE INDEX ix_bom_item               ON bill_of_materials(stock_item_id);
        CREATE UNIQUE INDEX ux_bom_item_name   ON bill_of_materials(stock_item_id, name COLLATE NOCASE);
        CREATE INDEX ix_bom_lines_bom          ON bom_lines(bom_id);
        -- v21: price levels — lookup by company + the per-company case-insensitive unique name; price lists —
        -- lookup by company + the (level, item) resolution key; slab lines by their list.
        CREATE INDEX ix_price_levels_company     ON price_levels(company_id);
        CREATE UNIQUE INDEX ux_price_levels_name ON price_levels(company_id, name COLLATE NOCASE);
        CREATE INDEX ix_price_lists_company      ON price_lists(company_id);
        CREATE INDEX ix_price_lists_level_item   ON price_lists(price_level_id, stock_item_id);
        CREATE INDEX ix_price_list_lines_list    ON price_list_lines(price_list_id);
        -- v22: reorder definitions — lookup by company + the per-(scope, target) unique key (at most one
        -- definition per item/group/category, RQ-32).
        CREATE INDEX ix_reorder_definitions_company      ON reorder_definitions(company_id);
        CREATE UNIQUE INDEX ux_reorder_definitions_scope ON reorder_definitions(scope, target_id);
        -- v23: POS tender allocations — lookup by owning voucher; the config + class-map tables are keyed by their
        -- PRIMARY KEY so they need no extra index.
        CREATE INDEX ix_pos_tender_allocations_voucher ON pos_tender_allocations(voucher_id);
        -- v24: Job Work orders — lookup by company + by the owning voucher (UNIQUE, 1:1) + by finished good; child
        -- lines by order; material→order links by material voucher and by order.
        CREATE INDEX ix_job_work_orders_company        ON job_work_orders(company_id);
        CREATE UNIQUE INDEX ux_job_work_orders_voucher ON job_work_orders(inventory_voucher_id);
        CREATE INDEX ix_job_work_orders_item           ON job_work_orders(fg_stock_item_id);
        CREATE INDEX ix_job_work_order_lines_order      ON job_work_order_lines(job_work_order_id);
        CREATE INDEX ix_material_order_links_voucher    ON material_order_links(material_voucher_id);
        CREATE INDEX ix_material_order_links_order      ON material_order_links(job_work_order_id);
        -- v14: one saved view per (company, name); the unique index enforces the case-insensitive upsert key.
        CREATE UNIQUE INDEX ux_saved_views_company_name ON saved_views(company_id, name COLLATE NOCASE);

        -- v30 (Phase 8 slice 1): Payroll masters. All FK companies(id); parents self-FK; empty when Payroll off (ER-13).
        CREATE TABLE employee_categories (
            id                   TEXT    NOT NULL PRIMARY KEY,
            company_id           TEXT    NOT NULL REFERENCES companies(id),
            name                 TEXT    NOT NULL,
            allocate_revenue     INTEGER NOT NULL DEFAULT 1,   -- mirror cost_categories (RQ-2)
            allocate_non_revenue INTEGER NOT NULL DEFAULT 0,
            is_predefined        INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_employee_categories_company ON employee_categories(company_id);

        CREATE TABLE employee_groups (
            id                    TEXT    NOT NULL PRIMARY KEY,
            company_id            TEXT    NOT NULL REFERENCES companies(id),
            name                  TEXT    NOT NULL,
            parent_id             TEXT        NULL REFERENCES employee_groups(id),
            alias                 TEXT        NULL,
            define_salary_details INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_employee_groups_company ON employee_groups(company_id);

        CREATE TABLE payroll_units (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            symbol                 TEXT    NOT NULL,
            formal_name            TEXT    NOT NULL,
            is_compound            INTEGER NOT NULL DEFAULT 0,
            decimal_places         INTEGER NOT NULL DEFAULT 0,
            first_unit_id          TEXT        NULL REFERENCES payroll_units(id),
            tail_unit_id           TEXT        NULL REFERENCES payroll_units(id),
            conversion_numerator   INTEGER     NULL,
            conversion_denominator INTEGER     NULL
        );
        CREATE INDEX ix_payroll_units_company ON payroll_units(company_id);

        CREATE TABLE attendance_types (
            id              TEXT    NOT NULL PRIMARY KEY,
            company_id      TEXT    NOT NULL REFERENCES companies(id),
            name            TEXT    NOT NULL,
            parent_id       TEXT        NULL REFERENCES attendance_types(id),
            kind            INTEGER NOT NULL,   -- AttendanceTypeKind enum ordinal
            payroll_unit_id TEXT        NULL REFERENCES payroll_units(id)
        );
        CREATE INDEX ix_attendance_types_company ON attendance_types(company_id);

        CREATE TABLE employees (
            id                   TEXT    NOT NULL PRIMARY KEY,
            company_id           TEXT    NOT NULL REFERENCES companies(id),
            name                 TEXT    NOT NULL,
            employee_group_id    TEXT    NOT NULL REFERENCES employee_groups(id),
            employee_category_id TEXT        NULL REFERENCES employee_categories(id),
            employee_number      TEXT        NULL,
            date_of_joining      TEXT        NULL,   -- ISO yyyy-MM-dd, or NULL
            date_of_leaving      TEXT        NULL,
            designation          TEXT        NULL,
            function             TEXT        NULL,
            location             TEXT        NULL,
            gender               TEXT        NULL,
            date_of_birth        TEXT        NULL,
            pan                  TEXT        NULL,   -- 10-char PAN, NULL when unset
            aadhaar              TEXT        NULL,
            uan                  TEXT        NULL,   -- 12-digit UAN, NULL when unset
            pf_account_number    TEXT        NULL,
            esi_number           TEXT        NULL,   -- 10-digit ESI IP number, NULL when unset
            bank_account_number  TEXT        NULL,
            bank_name            TEXT        NULL,
            bank_ifsc            TEXT        NULL,
            tax_regime           INTEGER NOT NULL DEFAULT 0,  -- TaxRegime enum ordinal (0 = New)
            -- v33 (Phase 8 slice 4): per-employee Provident-Fund details. All default off, so a pre-v33 employee is
            -- byte-identical (ER-13). UAN already lives in the uan column above.
            pf_applicable        INTEGER NOT NULL DEFAULT 0,  -- 0/1 (PF applies to this member)
            pf_higher_wages      INTEGER NOT NULL DEFAULT 0,  -- 0/1 (opted to contribute on wages above the ceiling)
            pf_join_date         TEXT        NULL,            -- ISO yyyy-MM-dd, or NULL
            -- v34 (Phase 8 slice 5): per-employee ESI applicability. Default off, so a pre-v34 employee is
            -- byte-identical (ER-13). The 10-digit IP number lives in the esi_number column above (corrected in v34
            -- from a wrongly-validated 17-digit value to the 10-digit IP number).
            esi_applicable       INTEGER NOT NULL DEFAULT 0,  -- 0/1 (ESI applies to this member)
            esi_person_with_disability INTEGER NOT NULL DEFAULT 0   -- 0/1 (higher ₹25,000 coverage ceiling applies)
        );
        CREATE INDEX ix_employees_company ON employees(company_id);

        -- v31 (Phase 8 slice 2): Pay Heads + dated Salary Structures. Empty when Payroll is unused (ER-13).
        CREATE TABLE pay_heads (
            id                        TEXT    NOT NULL PRIMARY KEY,
            company_id                TEXT    NOT NULL REFERENCES companies(id),
            name                      TEXT    NOT NULL,
            display_name              TEXT        NULL,
            pay_head_type             INTEGER NOT NULL,              -- PayHeadType ordinal
            calculation_type          INTEGER NOT NULL,              -- PayHeadCalculationType ordinal
            affects_net_salary        INTEGER NOT NULL DEFAULT 1,
            under_group_id            TEXT        NULL REFERENCES groups(id),
            ledger_id                 TEXT        NULL REFERENCES ledgers(id),
            income_tax_component      INTEGER NOT NULL DEFAULT 0,    -- IncomeTaxComponent ordinal
            use_for_gratuity          INTEGER NOT NULL DEFAULT 0,
            rounding_method           INTEGER NOT NULL DEFAULT 0,    -- PayHeadRoundingMethod ordinal
            rounding_limit_paisa      INTEGER NOT NULL DEFAULT 0,
            calculation_period        INTEGER NOT NULL DEFAULT 0,    -- PayHeadCalculationPeriod ordinal
            attendance_type_id        TEXT        NULL REFERENCES attendance_types(id),
            per_day_calculation_basis INTEGER     NULL,
            employer_expense_ledger_id TEXT       NULL REFERENCES ledgers(id), -- v32: employer-contribution Dr side
            -- v33 (Phase 8 slice 4): PF statutory role + PF-wage flag. Default 0 (None / not a PF-wage), so a pre-v33
            -- pay head is byte-identical (ER-13).
            pf_component              INTEGER NOT NULL DEFAULT 0,  -- PfStatutoryComponent ordinal (0 = None)
            part_of_pf_wages          INTEGER NOT NULL DEFAULT 0,  -- 0/1 (counts toward EPF/EPS/EDLI wages)
            -- v34 (Phase 8 slice 5): ESI statutory role + ESI-wage flag + overtime marker. Default 0 (None / not an
            -- ESI-wage / not overtime), so a pre-v34 pay head is byte-identical (ER-13).
            esi_component             INTEGER NOT NULL DEFAULT 0,  -- EsiStatutoryComponent ordinal (0 = None)
            part_of_esi_wages         INTEGER NOT NULL DEFAULT 0,  -- 0/1 (counts toward ESI wages; HRA included)
            is_overtime               INTEGER NOT NULL DEFAULT 0,  -- 0/1 (in ESI contribution base, out of coverage test)
            -- v35 (Phase 8 slice 6): PT statutory role. Default 0 (None), so a pre-v35 pay head is byte-identical (ER-13).
            pt_component              INTEGER NOT NULL DEFAULT 0   -- PtStatutoryComponent ordinal (0 = None)
        );
        CREATE INDEX ix_pay_heads_company ON pay_heads(company_id);

        CREATE TABLE pay_head_computation (
            id                    INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            pay_head_id           TEXT    NOT NULL REFERENCES pay_heads(id),
            component_pay_head_id TEXT    NOT NULL REFERENCES pay_heads(id),
            is_subtraction        INTEGER NOT NULL DEFAULT 0,
            ord                   INTEGER NOT NULL
        );
        CREATE INDEX ix_pay_head_computation_payhead ON pay_head_computation(pay_head_id);

        CREATE TABLE pay_head_computation_slabs (
            id                INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            pay_head_id       TEXT    NOT NULL REFERENCES pay_heads(id),
            from_amount_paisa INTEGER     NULL,
            to_amount_paisa   INTEGER     NULL,
            slab_type         INTEGER NOT NULL,                     -- PayHeadComputationSlabType ordinal
            rate_basis_points INTEGER NOT NULL DEFAULT 0,
            value_paisa       INTEGER NOT NULL DEFAULT 0,
            ord               INTEGER NOT NULL,
            -- v63 (census 7.19 Labour Welfare Fund): the vendor's Computation Information "Effective From" window.
            -- BOTH NULL on every pre-v63 slab, and on every slab a user never dates, which means "in force in every
            -- period" — bit-for-bit today's behaviour, so no existing payslip moves by a paisa (ER-13).
            -- Declarations byte-identical to MigrateV62ToV63. See that constant for why this row needed storage.
            effective_from    TEXT        NULL,                     -- ISO yyyy-MM-dd; NULL = no lower bound
            effective_to      TEXT        NULL                      -- ISO yyyy-MM-dd; NULL = no upper bound
        );
        CREATE INDEX ix_pay_head_computation_slabs_payhead ON pay_head_computation_slabs(pay_head_id);

        CREATE TABLE salary_structures (
            id             TEXT    NOT NULL PRIMARY KEY,
            company_id     TEXT    NOT NULL REFERENCES companies(id),
            scope          INTEGER NOT NULL,                        -- SalaryStructureScope ordinal
            scope_id       TEXT    NOT NULL,                        -- employee or employee_group id (polymorphic; no FK)
            effective_from TEXT    NOT NULL,                        -- ISO yyyy-MM-dd
            start_type     INTEGER NOT NULL DEFAULT 0               -- SalaryStructureStartType ordinal
        );
        CREATE INDEX ix_salary_structures_company ON salary_structures(company_id);

        CREATE TABLE salary_structure_lines (
            id                  INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            salary_structure_id TEXT    NOT NULL REFERENCES salary_structures(id),
            pay_head_id         TEXT    NOT NULL REFERENCES pay_heads(id),
            ord                 INTEGER NOT NULL,
            amount_paisa        INTEGER     NULL
        );
        CREATE INDEX ix_salary_structure_lines_structure ON salary_structure_lines(salary_structure_id);

        -- v32 (Phase 8 slice 3): recorded Attendance/Production values (a non-accounting Attendance voucher).
        -- Empty when Payroll is unused (ER-13). value_micro = units × 1,000,000 (exact fractional days/hours).
        CREATE TABLE attendance_entries (
            id                 TEXT    NOT NULL PRIMARY KEY,
            company_id         TEXT    NOT NULL REFERENCES companies(id),
            employee_id        TEXT    NOT NULL REFERENCES employees(id),
            attendance_type_id TEXT    NOT NULL REFERENCES attendance_types(id),
            from_date          TEXT    NOT NULL,   -- ISO yyyy-MM-dd
            to_date            TEXT    NOT NULL,   -- ISO yyyy-MM-dd
            value_micro        INTEGER NOT NULL    -- units × 1,000,000
        );
        CREATE INDEX ix_attendance_entries_company ON attendance_entries(company_id);

        -- v32 (Phase 8 slice 3): the per-employee computed salary lines of a Payroll voucher — one row per
        -- entry_lines row, self-describing the breakdown (employee, pay head, category, amount) so the payslip /
        -- register read it back without recomputing. Empty when Payroll is unused (ER-13). Money is micros.
        CREATE TABLE payroll_lines (
            id            INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            entry_line_id INTEGER NOT NULL REFERENCES entry_lines(id),
            employee_id   TEXT    NOT NULL,   -- the employee this computed line is for
            pay_head_id   TEXT        NULL,   -- the pay head (NULL for the net Salary-Payable line)
            category      INTEGER NOT NULL,   -- PayrollLineCategory ordinal
            amount_micro  INTEGER NOT NULL    -- computed amount, rupees × 1,000,000
        );
        CREATE INDEX ix_payroll_lines_entry_line ON payroll_lines(entry_line_id);

        -- v52 (the VOUCHER EDIT LOG): one row per Cancel / Delete / Alter / memorandum-conversion applied to a
        -- posted voucher. Before this table, Cancel was the only one of the verbs that left ANY evidence (it sets
        -- a flag and the voucher stays on the book); Delete removed the row and Alter overwrote it in place, after
        -- which nothing in the product could tell an auditor the book had been edited.
        --
        -- !! NEITHER `company_id` NOR `voucher_id` IS A FOREIGN KEY, AND BOTH OMISSIONS ARE LOAD-BEARING.
        --   * `voucher_id`: Delete's whole purpose is that the voucher is gone. A REFERENCES vouchers(id) would
        --     make the one entry that matters most - the record of a deletion - the one entry that cannot be
        --     stored. (`company_id` follows `saved_views`, which documents it as "a plain isolation key".)
        --   * `company_id`: this is the second table (after saved_views) that whole-company Save does NOT own.
        --     Save is DELETE-ALL + full re-INSERT, and it deletes the `companies` row itself mid-transaction; a
        --     companies FK would fail on that delete for any book that had ever been edited.
        --
        -- APPEND-ONLY IN THE STORE, not merely by convention: SqliteCompanyStore.DeleteCompanyRows deliberately
        -- does not delete from this table and the writer is INSERT OR IGNORE on `id`, so a save from an aggregate
        -- that never loaded the log cannot erase it and re-saving the same entry is a no-op.
        --
        -- `before_snapshot` is the pre-change voucher serialised by Domain.VoucherSnapshot - the whole object
        -- graph, so the record cannot silently narrow as Voucher gains fields. There is deliberately NO actor /
        -- user / modified_by column: this application has no identity model of any kind, and a column whose only
        -- honest value is "unknown" would invite a fabricated one.
        CREATE TABLE voucher_edit_log (
            id               TEXT    NOT NULL PRIMARY KEY,   -- VoucherEditLogEntry.Id
            company_id       TEXT    NOT NULL,               -- owning company (isolation key; no FK - see above)
            voucher_id       TEXT    NOT NULL,               -- the edited voucher (no FK - Delete removes it)
            verb             INTEGER NOT NULL,               -- VoucherEditVerb ordinal (0 Cancel, 1 Delete, 2 Alter, 3 ConvertMemorandum)
            recorded_at      TEXT    NOT NULL,               -- ISO-8601 round-trip ("o") with offset
            before_snapshot  TEXT    NOT NULL                -- VoucherSnapshot.Of(the pre-change voucher)
        );

        CREATE INDEX ix_voucher_edit_log_company ON voucher_edit_log(company_id);

        -- v57 (census 8.5 Cheque Register): the cheque BOOKS an operator holds. Declarations byte-identical to
        -- MigrateV56ToV57. help.tallysolutions.com/cheque-payments-set-up/, "Specify Cheque Range and Format in
        -- Bank Ledger" — Name of Cheque Book, From Number, To Number (the count is DERIVED, never stored).
        -- 🔴 from_number / to_number are TEXT, not INTEGER: cheque numbers carry leading zeros and a leaf
        -- numbered 000123 is not the same string as 123 on the paper an operator is holding.
        CREATE TABLE cheque_books (
            id           TEXT    NOT NULL PRIMARY KEY,
            ledger_id    TEXT    NOT NULL REFERENCES ledgers(id),
            name         TEXT    NOT NULL,
            from_number  TEXT    NOT NULL,
            to_number    TEXT    NOT NULL
        );
        CREATE INDEX ix_cheque_books_ledger ON cheque_books(ledger_id);

        -- v57 (census 8.5): the OPERATOR-SET status of one cheque leaf, plus the printed flag.
        -- 🔴 ONLY the operator-settable statuses live here (Available=0, Blank=1, Cancelled=2).
        -- Unreconciled / Reconciled / Out-of-Period are COMPUTED from the posted bank allocations; storing them
        -- is the bug that makes a register lie the moment a reconciliation is keyed.
        CREATE TABLE cheque_status_overrides (
            id             TEXT    NOT NULL PRIMARY KEY,
            cheque_book_id TEXT    NOT NULL REFERENCES cheque_books(id),
            cheque_number  TEXT    NOT NULL,
            status         INTEGER NOT NULL,
            printed        INTEGER NOT NULL DEFAULT 0
        );
        CREATE UNIQUE INDEX ux_cheque_status_book_number
            ON cheque_status_overrides(cheque_book_id, cheque_number);

        -- v57 (census 8.4): the Cheque Dimensions of one bank ledger's pre-printed leaf. At most one row per
        -- ledger. Field list from help.tallysolutions.com/docs/te9rel51/Advanced_Features/
        -- Advanced_Accounting_Features/Creation_Mode.htm, "Cheque Dimensions".
        -- 🔴 EVERY MEASURE IS TENTHS OF A MILLIMETRE AS INTEGER, NEVER REAL. See Domain/ChequeLayout.cs.
        -- The vendor's "Height (gap) between lines" is deliberately NOT a column: it is
        -- words_line2_top_tmm - words_line1_top_tmm, and two stored numbers obliged to agree is a drift bug.
        CREATE TABLE cheque_layouts (
            id                    TEXT    NOT NULL PRIMARY KEY,
            ledger_id             TEXT    NOT NULL REFERENCES ledgers(id),
            leaf_width_tmm        INTEGER NOT NULL DEFAULT 0,
            leaf_height_tmm       INTEGER NOT NULL DEFAULT 0,
            date_top_tmm          INTEGER NOT NULL DEFAULT 0,
            date_left_tmm         INTEGER NOT NULL DEFAULT 0,
            date_char_pitch_tmm   INTEGER NOT NULL DEFAULT 0,
            payee_top_tmm         INTEGER NOT NULL DEFAULT 0,
            payee_left_tmm        INTEGER NOT NULL DEFAULT 0,
            payee_width_tmm       INTEGER NOT NULL DEFAULT 1350,
            words_line1_top_tmm   INTEGER NOT NULL DEFAULT 0,
            words_line1_left_tmm  INTEGER NOT NULL DEFAULT 0,
            words_line2_top_tmm   INTEGER NOT NULL DEFAULT 0,
            words_line2_left_tmm  INTEGER NOT NULL DEFAULT 0,
            words_width_tmm       INTEGER NOT NULL DEFAULT 0,
            figures_top_tmm       INTEGER NOT NULL DEFAULT 0,
            figures_left_tmm      INTEGER NOT NULL DEFAULT 0,
            figures_width_tmm     INTEGER NOT NULL DEFAULT 0,
            sign_top_tmm          INTEGER NOT NULL DEFAULT 0,
            sign_left_tmm         INTEGER NOT NULL DEFAULT 0,
            sign_width_tmm        INTEGER NOT NULL DEFAULT 0,
            sign_height_tmm       INTEGER NOT NULL DEFAULT 0,
            salutation_1          TEXT        NULL,
            salutation_2          TEXT        NULL,
            print_currency_formal_name INTEGER NOT NULL DEFAULT 0,
            print_currency_symbol      INTEGER NOT NULL DEFAULT 0
        );
        CREATE UNIQUE INDEX ux_cheque_layouts_ledger ON cheque_layouts(ledger_id);
        """;

    /// <summary>
    /// The v1→v2 migration: adds the two bill-wise columns to <c>ledgers</c> and creates the
    /// <c>bill_allocations</c> table + index. Idempotent-friendly (ADD COLUMN with defaults, plus a
    /// fresh table), run inside a transaction that also bumps <c>schema_version</c> to 2. Existing v1
    /// databases keep all their data — the new columns default to "not bill-wise".
    /// </summary>
    public const string MigrateV1ToV2 = """
        ALTER TABLE ledgers ADD COLUMN maintain_bill_by_bill INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN default_credit_period INTEGER NULL;

        CREATE TABLE bill_allocations (
            id             INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            entry_line_id  INTEGER NOT NULL REFERENCES entry_lines(id),
            alloc_order    INTEGER NOT NULL,
            ref_type       INTEGER NOT NULL,
            name           TEXT    NOT NULL,
            amount_paisa   INTEGER NOT NULL,
            due_date       TEXT        NULL,
            credit_days    INTEGER     NULL
        );

        CREATE INDEX ix_bill_allocations_line ON bill_allocations(entry_line_id);
        """;

    /// <summary>
    /// The v2→v3 migration (catalog §6): adds the nullable <c>cost_applicable</c> column to
    /// <c>ledgers</c> and creates the <c>cost_categories</c>, <c>cost_centres</c> and
    /// <c>cost_allocations</c> tables + indexes. Run inside a transaction that also bumps
    /// <c>schema_version</c> to 3. Existing v2 databases keep all their data — the new column defaults
    /// to NULL ("auto by nature") and the new tables start empty.
    /// </summary>
    public const string MigrateV2ToV3 = """
        ALTER TABLE ledgers ADD COLUMN cost_applicable INTEGER NULL;

        CREATE TABLE cost_categories (
            id                      TEXT    NOT NULL PRIMARY KEY,
            company_id              TEXT    NOT NULL REFERENCES companies(id),
            name                    TEXT    NOT NULL,
            allocate_revenue        INTEGER NOT NULL,
            allocate_non_revenue    INTEGER NOT NULL,
            is_predefined           INTEGER NOT NULL
        );

        CREATE TABLE cost_centres (
            id            TEXT    NOT NULL PRIMARY KEY,
            company_id    TEXT    NOT NULL REFERENCES companies(id),
            name          TEXT    NOT NULL,
            category_id   TEXT    NOT NULL REFERENCES cost_categories(id),
            parent_id     TEXT        NULL REFERENCES cost_centres(id),
            alias         TEXT        NULL
        );

        CREATE TABLE cost_allocations (
            id             INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            entry_line_id  INTEGER NOT NULL REFERENCES entry_lines(id),
            alloc_order    INTEGER NOT NULL,
            category_id    TEXT    NOT NULL REFERENCES cost_categories(id),
            centre_id      TEXT    NOT NULL REFERENCES cost_centres(id),
            amount_paisa   INTEGER NOT NULL
        );

        CREATE INDEX ix_cost_categories_company ON cost_categories(company_id);
        CREATE INDEX ix_cost_centres_company    ON cost_centres(company_id);
        CREATE INDEX ix_cost_allocations_line   ON cost_allocations(entry_line_id);
        """;

    /// <summary>
    /// The v3→v4 migration (catalog §7): creates the <c>budgets</c> master table and the
    /// <c>budget_lines</c> child table + indexes. Run inside a transaction that also bumps
    /// <c>schema_version</c> to 4. Existing v3 databases keep all their data — the new tables start empty.
    /// </summary>
    public const string MigrateV3ToV4 = """
        CREATE TABLE budgets (
            id            TEXT    NOT NULL PRIMARY KEY,
            company_id    TEXT    NOT NULL REFERENCES companies(id),
            name          TEXT    NOT NULL,
            under_id      TEXT        NULL REFERENCES groups(id),
            period_from   TEXT    NOT NULL,
            period_to     TEXT    NOT NULL
        );

        CREATE TABLE budget_lines (
            id            INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            budget_id     TEXT    NOT NULL REFERENCES budgets(id),
            line_order    INTEGER NOT NULL,
            group_id      TEXT        NULL REFERENCES groups(id),
            ledger_id     TEXT        NULL REFERENCES ledgers(id),
            budget_type   INTEGER NOT NULL,
            amount_paisa  INTEGER NOT NULL
        );

        CREATE INDEX ix_budgets_company     ON budgets(company_id);
        CREATE INDEX ix_budget_lines_budget ON budget_lines(budget_id);
        """;

    /// <summary>
    /// The v4→v5 migration (catalog §8): adds the two cheque-printing columns to <c>ledgers</c> and
    /// creates the <c>bank_allocations</c> table + index. Run inside a transaction that also bumps
    /// <c>schema_version</c> to 5. Existing v4 databases keep all their data — the new columns default to
    /// "no cheque printing" and the new table starts empty.
    /// </summary>
    public const string MigrateV4ToV5 = """
        ALTER TABLE ledgers ADD COLUMN enable_cheque_printing INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN cheque_bank_name TEXT NULL;

        CREATE TABLE bank_allocations (
            id                INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            entry_line_id     INTEGER NOT NULL REFERENCES entry_lines(id),
            transaction_type  INTEGER NOT NULL,
            instrument_number TEXT    NOT NULL,
            instrument_date   TEXT        NULL,
            bank_date         TEXT        NULL
        );

        CREATE INDEX ix_bank_allocations_line ON bank_allocations(entry_line_id);
        """;

    /// <summary>
    /// The v5→v6 migration (catalog §7): adds the nullable <c>applicable_upto</c> column to
    /// <c>vouchers</c> and creates the <c>scenarios</c> master table and the
    /// <c>scenario_voucher_types</c> child table + indexes. Run inside a transaction that also bumps
    /// <c>schema_version</c> to 6. Existing v5 databases keep all their data — the new column defaults to
    /// NULL (no Reversing-Journal "Applicable upto") and the new tables start empty.
    /// </summary>
    public const string MigrateV5ToV6 = """
        ALTER TABLE vouchers ADD COLUMN applicable_upto TEXT NULL;

        CREATE TABLE scenarios (
            id               TEXT    NOT NULL PRIMARY KEY,
            company_id       TEXT    NOT NULL REFERENCES companies(id),
            name             TEXT    NOT NULL,
            include_actuals  INTEGER NOT NULL
        );

        CREATE TABLE scenario_voucher_types (
            id               INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            scenario_id      TEXT    NOT NULL REFERENCES scenarios(id),
            voucher_type_id  TEXT    NOT NULL REFERENCES voucher_types(id),
            is_included      INTEGER NOT NULL
        );

        CREATE INDEX ix_scenarios_company        ON scenarios(company_id);
        CREATE INDEX ix_scenario_vtypes_scenario ON scenario_voucher_types(scenario_id);
        """;

    /// <summary>
    /// The v6→v7 migration (catalog §7): adds the nullable interest-parameter columns to <c>ledgers</c>.
    /// Run inside a transaction that also bumps <c>schema_version</c> to 7. Existing v6 databases keep all
    /// their data — every new column defaults to NULL, i.e. "no interest block" (interest stays off).
    /// </summary>
    public const string MigrateV6ToV7 = """
        ALTER TABLE ledgers ADD COLUMN interest_enabled        INTEGER NULL;
        ALTER TABLE ledgers ADD COLUMN interest_rate_millis    INTEGER NULL;
        ALTER TABLE ledgers ADD COLUMN interest_per            INTEGER NULL;
        ALTER TABLE ledgers ADD COLUMN interest_on_balance     INTEGER NULL;
        ALTER TABLE ledgers ADD COLUMN interest_applicability  INTEGER NULL;
        ALTER TABLE ledgers ADD COLUMN interest_calc_from      TEXT    NULL;
        ALTER TABLE ledgers ADD COLUMN interest_style          INTEGER NULL;
        ALTER TABLE ledgers ADD COLUMN interest_round_method   INTEGER NULL;
        ALTER TABLE ledgers ADD COLUMN interest_round_decimals INTEGER NULL;
        """;

    /// <summary>
    /// The v7→v8 migration (catalog §2/§20 Multi-currency): creates the <c>currencies</c> and
    /// <c>exchange_rates</c> master tables, adds the nullable <c>currency_id</c> column to <c>ledgers</c>,
    /// and adds the three nullable forex columns to <c>entry_lines</c>. Run inside a transaction that also
    /// bumps <c>schema_version</c> to 8. Existing v7 databases keep all their data — the new columns default
    /// to NULL ("base currency" / "no forex") and the new tables start empty. A migrated database has NO base
    /// currency row until the company is next saved (Save seeds it from the base-currency fields).
    /// </summary>
    public const string MigrateV7ToV8 = """
        CREATE TABLE currencies (
            id               TEXT    NOT NULL PRIMARY KEY,
            company_id       TEXT    NOT NULL REFERENCES companies(id),
            symbol           TEXT    NOT NULL,
            formal_name      TEXT    NOT NULL,
            decimal_places   INTEGER NOT NULL,
            is_base          INTEGER NOT NULL
        );

        CREATE TABLE exchange_rates (
            id                 TEXT    NOT NULL PRIMARY KEY,
            company_id         TEXT    NOT NULL REFERENCES companies(id),
            currency_id        TEXT    NOT NULL REFERENCES currencies(id),
            rate_date          TEXT    NOT NULL,
            standard_rate_micro INTEGER NOT NULL,
            selling_rate_micro  INTEGER    NULL,
            buying_rate_micro   INTEGER    NULL
        );

        ALTER TABLE ledgers ADD COLUMN currency_id TEXT NULL REFERENCES currencies(id);

        ALTER TABLE entry_lines ADD COLUMN forex_currency_id  TEXT    NULL REFERENCES currencies(id);
        ALTER TABLE entry_lines ADD COLUMN forex_amount_micro INTEGER NULL;
        ALTER TABLE entry_lines ADD COLUMN forex_rate_micro   INTEGER NULL;

        CREATE INDEX ix_currencies_company      ON currencies(company_id);
        CREATE INDEX ix_exchange_rates_company  ON exchange_rates(company_id);
        CREATE INDEX ix_exchange_rates_currency ON exchange_rates(currency_id);
        """;

    /// <summary>
    /// The v8→v9 migration (catalog §9 Inventory): creates the six inventory master tables
    /// (<c>stock_groups</c>, <c>stock_categories</c>, <c>units</c>, <c>godowns</c>, <c>stock_items</c>,
    /// <c>stock_opening_balances</c>) + indexes. Pure CREATE TABLE/INDEX — no ALTER, no row rewrites — so an
    /// existing v8 database keeps all its data and the new tables simply start empty. Run inside a transaction
    /// that also bumps <c>schema_version</c> to 9. A migrated database has NO godown rows (not even Main
    /// Location) until the company is next saved; a fresh DB is stamped straight to v9 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV8ToV9 = """
        CREATE TABLE stock_groups (
            id             TEXT    NOT NULL PRIMARY KEY,
            company_id     TEXT    NOT NULL REFERENCES companies(id),
            name           TEXT    NOT NULL,
            parent_id      TEXT        NULL REFERENCES stock_groups(id),
            alias          TEXT        NULL,
            add_quantities INTEGER NOT NULL DEFAULT 1
        );

        CREATE TABLE stock_categories (
            id             TEXT    NOT NULL PRIMARY KEY,
            company_id     TEXT    NOT NULL REFERENCES companies(id),
            name           TEXT    NOT NULL,
            parent_id      TEXT        NULL REFERENCES stock_categories(id),
            alias          TEXT        NULL
        );

        CREATE TABLE units (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            symbol                 TEXT    NOT NULL,
            formal_name            TEXT    NOT NULL,
            is_compound            INTEGER NOT NULL,
            uqc                    TEXT        NULL,
            decimal_places         INTEGER NOT NULL DEFAULT 0,
            first_unit_id          TEXT        NULL REFERENCES units(id),
            tail_unit_id           TEXT        NULL REFERENCES units(id),
            conversion_numerator   INTEGER     NULL,
            conversion_denominator INTEGER     NULL
        );

        CREATE TABLE godowns (
            id               TEXT    NOT NULL PRIMARY KEY,
            company_id       TEXT    NOT NULL REFERENCES companies(id),
            name             TEXT    NOT NULL,
            parent_id        TEXT        NULL REFERENCES godowns(id),
            alias            TEXT        NULL,
            third_party      INTEGER NOT NULL DEFAULT 0,
            is_main_location INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE stock_items (
            id                  TEXT    NOT NULL PRIMARY KEY,
            company_id          TEXT    NOT NULL REFERENCES companies(id),
            name                TEXT    NOT NULL,
            stock_group_id      TEXT    NOT NULL REFERENCES stock_groups(id),
            category_id         TEXT        NULL REFERENCES stock_categories(id),
            base_unit_id        TEXT    NOT NULL REFERENCES units(id),
            alias               TEXT        NULL,
            valuation_method    INTEGER NOT NULL DEFAULT 0,
            hsn_sac_code        TEXT        NULL,
            is_taxable          INTEGER NOT NULL DEFAULT 0,
            reorder_level_micro INTEGER     NULL,
            min_order_qty_micro INTEGER     NULL
        );

        CREATE TABLE stock_opening_balances (
            id                 TEXT    NOT NULL PRIMARY KEY,
            company_id         TEXT    NOT NULL REFERENCES companies(id),
            stock_item_id      TEXT    NOT NULL REFERENCES stock_items(id),
            godown_id          TEXT    NOT NULL REFERENCES godowns(id),
            batch_label        TEXT        NULL,
            quantity_micro     INTEGER NOT NULL,
            rate_paisa         INTEGER NOT NULL,
            -- value (qty × rate) is derived on read, not stored (no drift-prone second source of truth).
            mfg_date           TEXT        NULL,
            expiry_date        TEXT        NULL
        );

        CREATE INDEX ix_stock_groups_company     ON stock_groups(company_id);
        CREATE INDEX ix_stock_categories_company ON stock_categories(company_id);
        CREATE INDEX ix_units_company            ON units(company_id);
        CREATE INDEX ix_godowns_company          ON godowns(company_id);
        CREATE INDEX ix_stock_items_company      ON stock_items(company_id);
        CREATE INDEX ix_stock_openings_company   ON stock_opening_balances(company_id);
        CREATE INDEX ix_stock_openings_item      ON stock_opening_balances(stock_item_id);
        """;

    /// <summary>
    /// The v9→v10 migration (catalog §10 Inventory &amp; order vouchers): adds the two effect-flag columns to
    /// <c>voucher_types</c> and creates the four inventory-voucher tables (<c>inventory_vouchers</c>,
    /// <c>inventory_allocations</c>, <c>order_lines</c>, <c>physical_stock_lines</c>) + indexes. Two
    /// <c>ALTER TABLE … ADD COLUMN</c> with defaults + pure CREATE TABLE/INDEX — no row rewrites — so an
    /// existing v9 database keeps all its data (the flag columns default to 0 and the new tables start empty).
    /// Run inside a transaction that also bumps <c>schema_version</c> to 10. A fresh DB is stamped straight to
    /// v10 via <see cref="CreateV1"/>; a migrated database has NO inventory-voucher rows until the company is
    /// next saved (which re-writes the correct effect flags on every voucher type).
    /// </summary>
    public const string MigrateV9ToV10 = """
        ALTER TABLE voucher_types ADD COLUMN affects_accounts INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE voucher_types ADD COLUMN affects_stock    INTEGER NOT NULL DEFAULT 0;

        CREATE TABLE inventory_vouchers (
            id          TEXT    NOT NULL PRIMARY KEY,
            company_id  TEXT    NOT NULL REFERENCES companies(id),
            type_id     TEXT    NOT NULL REFERENCES voucher_types(id),
            number      INTEGER NOT NULL,
            date        TEXT    NOT NULL,
            narration   TEXT        NULL,
            party_id    TEXT        NULL REFERENCES ledgers(id),
            cancelled   INTEGER NOT NULL DEFAULT 0,
            post_dated  INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE inventory_allocations (
            id                INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            inventory_voucher_id TEXT NOT NULL REFERENCES inventory_vouchers(id),
            line_order        INTEGER NOT NULL,
            role              INTEGER NOT NULL,
            stock_item_id     TEXT    NOT NULL REFERENCES stock_items(id),
            godown_id         TEXT    NOT NULL REFERENCES godowns(id),
            unit_id           TEXT        NULL REFERENCES units(id),
            quantity_micro    INTEGER NOT NULL,
            direction         INTEGER NOT NULL,
            rate_paisa        INTEGER     NULL,
            batch_label       TEXT        NULL
        );

        CREATE TABLE order_lines (
            id                INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            inventory_voucher_id TEXT NOT NULL REFERENCES inventory_vouchers(id),
            line_order        INTEGER NOT NULL,
            stock_item_id     TEXT    NOT NULL REFERENCES stock_items(id),
            godown_id         TEXT    NOT NULL REFERENCES godowns(id),
            quantity_micro    INTEGER NOT NULL,
            rate_paisa        INTEGER     NULL
        );

        CREATE TABLE physical_stock_lines (
            id                INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            inventory_voucher_id TEXT NOT NULL REFERENCES inventory_vouchers(id),
            line_order        INTEGER NOT NULL,
            stock_item_id     TEXT    NOT NULL REFERENCES stock_items(id),
            godown_id         TEXT    NOT NULL REFERENCES godowns(id),
            counted_qty_micro INTEGER NOT NULL,
            batch_label       TEXT        NULL
        );

        CREATE INDEX ix_inv_vouchers_company     ON inventory_vouchers(company_id);
        CREATE INDEX ix_inv_allocations_voucher  ON inventory_allocations(inventory_voucher_id);
        CREATE INDEX ix_order_lines_voucher      ON order_lines(inventory_voucher_id);
        CREATE INDEX ix_physical_lines_voucher   ON physical_stock_lines(inventory_voucher_id);
        """;

    /// <summary>
    /// The v10→v11 migration (catalog §9 per-item standard cost; slice 3.3a): adds a single nullable
    /// <c>standard_cost_paisa</c> column to <c>stock_items</c> (the Standard-Cost valuation rate in paisa).
    /// One <c>ALTER TABLE … ADD COLUMN</c> — no row rewrites — so an existing v10 database keeps all its data
    /// (the column defaults to NULL = no standard rate, i.e. Standard-Cost items fall back to last purchase
    /// cost until a rate is set). Run inside a transaction that also bumps <c>schema_version</c> to 11. A
    /// fresh DB is stamped straight to v11 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV10ToV11 = """
        ALTER TABLE stock_items ADD COLUMN standard_cost_paisa INTEGER NULL;
        """;

    /// <summary>
    /// The v11→v12 migration (catalog §10 Item-Invoice mode; slice 3.3b): creates the
    /// <c>voucher_inventory_lines</c> child table (item lines on a Purchase/Sales accounting voucher) + its
    /// index. Pure CREATE TABLE/INDEX — no ALTER, no row rewrites — so an existing v11 database keeps all its
    /// data and simply gains an empty table (there are no item-invoice lines until a company is next saved).
    /// Run inside a transaction that also bumps <c>schema_version</c> to 12. A fresh DB is stamped straight to
    /// v12 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV11ToV12 = """
        CREATE TABLE voucher_inventory_lines (
            id                INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            voucher_id        TEXT    NOT NULL REFERENCES vouchers(id),
            line_order        INTEGER NOT NULL,
            stock_item_id     TEXT    NOT NULL REFERENCES stock_items(id),
            godown_id         TEXT    NOT NULL REFERENCES godowns(id),
            quantity_micro    INTEGER NOT NULL,
            direction         INTEGER NOT NULL,
            rate_paisa        INTEGER NOT NULL,
            batch_label       TEXT        NULL
        );

        CREATE INDEX ix_voucher_inv_lines_voucher ON voucher_inventory_lines(voucher_id);
        """;

    /// <summary>
    /// v12 → v13: <b>core GST</b> (catalog §12; phase4 ER-1). Adds the company GST config columns, the
    /// <c>gst_rate_slabs</c> table, party/sales-purchase/tax-ledger GST columns on <c>ledgers</c>, the item
    /// GST block columns on <c>stock_items</c>, and the tax-line detail columns on <c>entry_lines</c> — all as
    /// <c>ALTER TABLE … ADD COLUMN</c> with GST-off / NULL defaults plus one new <c>CREATE TABLE</c>. It never
    /// rewrites an existing row: an existing v12 company reloads GST-off (byte-for-byte unchanged, ER-10). Run
    /// inside a transaction that also bumps <c>schema_version</c> to 13. A fresh DB is stamped straight to v13
    /// via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV12ToV13 = """
        ALTER TABLE companies ADD COLUMN gst_enabled         INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN gstin               TEXT        NULL;
        ALTER TABLE companies ADD COLUMN gst_home_state      TEXT        NULL;
        ALTER TABLE companies ADD COLUMN gst_reg_type        INTEGER     NULL;
        ALTER TABLE companies ADD COLUMN gst_applicable_from TEXT        NULL;
        ALTER TABLE companies ADD COLUMN gst_periodicity     INTEGER     NULL;

        CREATE TABLE gst_rate_slabs (
            id            TEXT    NOT NULL PRIMARY KEY,
            company_id    TEXT    NOT NULL REFERENCES companies(id),
            rate_bp       INTEGER NOT NULL,
            label         TEXT    NOT NULL,
            is_predefined INTEGER NOT NULL DEFAULT 0
        );

        CREATE INDEX ix_gst_rate_slabs_company ON gst_rate_slabs(company_id);

        ALTER TABLE ledgers ADD COLUMN party_gst_reg_type INTEGER NULL;
        ALTER TABLE ledgers ADD COLUMN party_gstin        TEXT    NULL;
        ALTER TABLE ledgers ADD COLUMN party_gst_state    TEXT    NULL;
        ALTER TABLE ledgers ADD COLUMN sp_gst_hsn         TEXT    NULL;
        ALTER TABLE ledgers ADD COLUMN sp_gst_taxability  INTEGER NULL;
        ALTER TABLE ledgers ADD COLUMN sp_gst_rate_bp     INTEGER NULL;
        ALTER TABLE ledgers ADD COLUMN sp_gst_supply_type INTEGER NULL;
        ALTER TABLE ledgers ADD COLUMN gst_tax_head       INTEGER NULL;
        ALTER TABLE ledgers ADD COLUMN gst_tax_direction  INTEGER NULL;

        ALTER TABLE stock_items ADD COLUMN gst_hsn_sac     TEXT    NULL;
        ALTER TABLE stock_items ADD COLUMN gst_taxability  INTEGER NULL;
        ALTER TABLE stock_items ADD COLUMN gst_rate_bp     INTEGER NULL;
        ALTER TABLE stock_items ADD COLUMN gst_supply_type INTEGER NULL;

        ALTER TABLE entry_lines ADD COLUMN gst_tax_head            INTEGER NULL;
        ALTER TABLE entry_lines ADD COLUMN gst_rate_bp             INTEGER NULL;
        ALTER TABLE entry_lines ADD COLUMN gst_taxable_value_paisa INTEGER NULL;
        """;

    /// <summary>
    /// v13 → v14: <b>saved report views</b> (RQ-8 Save View; ER-9, DP-7). Creates the <c>saved_views</c> table
    /// and its unique <c>(company_id, name)</c> index — pure CREATE TABLE/INDEX, no ALTER, no row rewrites — so
    /// an existing v13 database keeps every table and row untouched and simply gains an empty <c>saved_views</c>
    /// table. The <c>company_id</c> is a plain isolation key (no companies FK), so a view can be stored without
    /// coupling to a persisted company row. Each row holds ONLY the report configuration tuple as JSON (kind/period/depth/sort/filter/
    /// comparative/F12), never a computed figure: a saved view is always recomputed against the live company on
    /// apply, so it can never go stale (ER-9). Run inside a transaction that also bumps <c>schema_version</c> to
    /// 14. A fresh DB is stamped straight to v14 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV13ToV14 = """
        CREATE TABLE saved_views (
            id           TEXT    NOT NULL PRIMARY KEY,
            company_id   TEXT    NOT NULL,
            name         TEXT    NOT NULL,
            config_json  TEXT    NOT NULL
        );

        CREATE UNIQUE INDEX ux_saved_views_company_name ON saved_views(company_id, name COLLATE NOCASE);
        """;

    /// <summary>
    /// v14 → v15: <b>capture-only SMTP profile</b> (RQ-27; R13). Creates the <c>smtp_profile</c> table — a single
    /// per-company row holding host/port/TLS/from-address/from-name only. Pure CREATE TABLE, no ALTER, no row
    /// rewrites — so an existing v14 database keeps every table and row untouched and simply gains an empty
    /// <c>smtp_profile</c> table. The <c>company_id</c> is a plain isolation key + PRIMARY KEY (one profile per
    /// company; no companies FK, so a profile can be stored without a persisted company row). There is
    /// deliberately <b>no password/secret column</b>: a credential — if ever needed — lives in the OS secret
    /// store / environment, never in this DB. Run inside a transaction that also bumps <c>schema_version</c> to
    /// 15. A fresh DB is stamped straight to v15 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV14ToV15 = """
        CREATE TABLE smtp_profile (
            company_id   TEXT    NOT NULL PRIMARY KEY,
            host         TEXT    NOT NULL,
            port         INTEGER NOT NULL,
            use_tls      INTEGER NOT NULL,
            from_address TEXT    NOT NULL,
            from_name    TEXT        NULL
        );
        """;

    /// <summary>
    /// v15 → v16: <b>batch masters + per-batch inward cost layer</b> (Phase 6 slice 1; RQ-1..RQ-8, DP-8; ER-1).
    /// Creates the <c>batch_masters</c> table (a first-class batch per <c>(stock item, batch number)</c>, batch
    /// numbers unique WITHIN an item — not globally — with optional mfg/expiry dates, an optional resolved-from
    /// expiry-period, and an optional per-batch inward cost layer of qty-micros + rate-paisa) and its indexes,
    /// then adds an <b>additive nullable</b> <c>batch_id</c> reference to the four stock-line tables that carry a
    /// <c>batch_label</c> today (<c>stock_opening_balances</c>, <c>inventory_allocations</c>,
    /// <c>physical_stock_lines</c>, <c>voucher_inventory_lines</c>) plus the three <c>stock_items</c> batch
    /// switches (<c>maintain_in_batches</c> / <c>track_manufacturing_date</c> / <c>use_expiry_dates</c>, RQ-2),
    /// each <c>NOT NULL DEFAULT 0</c> so an existing item is byte-identical (ER-13). It is purely additive: one new
    /// <c>CREATE TABLE</c> + three indexes + four nullable + three defaulted <c>ALTER TABLE … ADD COLUMN</c> — it
    /// never rewrites an existing row and leaves every <c>batch_label</c> column intact (backward-compat, DP-10),
    /// so an existing v15
    /// database keeps all its data and simply gains one empty table and four NULL columns (non-batch data behaves
    /// byte-identically, ER-13). Run inside a transaction that also bumps <c>schema_version</c> to 16. A fresh DB
    /// is stamped straight to v16 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV15ToV16 = """
        CREATE TABLE batch_masters (
            id                TEXT    NOT NULL PRIMARY KEY,
            company_id        TEXT    NOT NULL REFERENCES companies(id),
            stock_item_id     TEXT    NOT NULL REFERENCES stock_items(id),
            batch_no          TEXT    NOT NULL,
            mfg_date          TEXT        NULL,
            expiry_date       TEXT        NULL,
            expiry_period     TEXT        NULL,
            godown_id         TEXT        NULL REFERENCES godowns(id),
            inward_qty_micro  INTEGER     NULL,
            inward_rate_paisa INTEGER     NULL
        );

        CREATE INDEX ix_batch_masters_company        ON batch_masters(company_id);
        CREATE INDEX ix_batch_masters_item           ON batch_masters(stock_item_id);
        CREATE UNIQUE INDEX ux_batch_masters_item_no ON batch_masters(stock_item_id, batch_no);

        ALTER TABLE stock_opening_balances ADD COLUMN batch_id TEXT NULL REFERENCES batch_masters(id);
        ALTER TABLE inventory_allocations  ADD COLUMN batch_id TEXT NULL REFERENCES batch_masters(id);
        ALTER TABLE physical_stock_lines   ADD COLUMN batch_id TEXT NULL REFERENCES batch_masters(id);
        ALTER TABLE voucher_inventory_lines ADD COLUMN batch_id TEXT NULL REFERENCES batch_masters(id);

        ALTER TABLE stock_items ADD COLUMN maintain_in_batches      INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE stock_items ADD COLUMN track_manufacturing_date INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE stock_items ADD COLUMN use_expiry_dates         INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>
    /// v16 → v17: <b>Bill of Materials masters</b> (Phase 6 slice 2; RQ-9; ER-1). Creates the
    /// <c>bill_of_materials</c> header table (one first-class row per named BOM on a finished-good stock item,
    /// with a per-block <c>unit_of_manufacture_micro</c>; a single item may own MULTIPLE BOMs, keyed unique by
    /// name within the item) and the <c>bom_lines</c> child table (each line is a Component / By-Product /
    /// Co-Product / Scrap with a per-block <c>qty_micro</c> and an optional carve-out / additional-cost basis of
    /// per-unit <c>rate_paisa</c> OR <c>percent_millis</c> = percent × 1,000, per DP-3), plus their indexes. It is
    /// purely additive: two new <c>CREATE TABLE</c> + four <c>CREATE INDEX</c> — no ALTER, no row rewrites — so an
    /// existing v16 database keeps every table and row untouched and simply gains two empty BOM tables
    /// (non-BOM/non-manufacturing data behaves byte-identically, ER-13). Money = INTEGER paisa; quantity =
    /// INTEGER micros (× 1,000,000); percent = INTEGER millis (× 1,000) — no float (ER-3). Run inside a
    /// transaction that also bumps <c>schema_version</c> to 17. A fresh DB is stamped straight to v17 via
    /// <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV16ToV17 = """
        CREATE TABLE bill_of_materials (
            id                          TEXT    NOT NULL PRIMARY KEY,
            company_id                  TEXT    NOT NULL REFERENCES companies(id),
            stock_item_id               TEXT    NOT NULL REFERENCES stock_items(id),
            name                        TEXT    NOT NULL,
            unit_of_manufacture_micro   INTEGER NOT NULL
        );

        CREATE TABLE bom_lines (
            id                    INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            bom_id                TEXT    NOT NULL REFERENCES bill_of_materials(id),
            line_order            INTEGER NOT NULL,
            line_type             INTEGER NOT NULL,
            component_stock_item_id TEXT  NOT NULL REFERENCES stock_items(id),
            godown_id             TEXT        NULL REFERENCES godowns(id),
            qty_micro             INTEGER NOT NULL,
            rate_paisa            INTEGER     NULL,
            percent_millis        INTEGER     NULL
        );

        CREATE INDEX ix_bom_company            ON bill_of_materials(company_id);
        CREATE INDEX ix_bom_item               ON bill_of_materials(stock_item_id);
        CREATE UNIQUE INDEX ux_bom_item_name   ON bill_of_materials(stock_item_id, name COLLATE NOCASE);
        CREATE INDEX ix_bom_lines_bom          ON bom_lines(bom_id);
        """;

    /// <summary>
    /// v17 → v18: the two <b>Manufacturing-Journal master flags</b> (Phase 6 slice 2; RQ-10/RQ-11; ER-1). Adds
    /// <c>voucher_types.use_as_manufacturing_journal</c> (RQ-11: a user-created Stock-Journal type flagged as a
    /// Manufacturing Journal — it cannot be re-derived from data, so it must be stored to round-trip losslessly)
    /// and <c>stock_items.set_components</c> (RQ-10: the finished good carries a BOM). Two
    /// <c>ALTER TABLE … ADD COLUMN … DEFAULT 0</c> — no row rewrites — so an existing v17 database keeps every
    /// row untouched and both flags default off, i.e. non-manufacturing data behaves byte-identically (ER-13). Run
    /// inside a transaction that also bumps <c>schema_version</c> to 18. A fresh DB is stamped straight to v18 via
    /// <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV17ToV18 = """
        ALTER TABLE voucher_types ADD COLUMN use_as_manufacturing_journal INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE stock_items   ADD COLUMN set_components                INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>
    /// v18 → v19: <b>Additional Cost of Purchase</b> (Phase 6 slice 3; RQ-16..RQ-20; ER-1). Adds
    /// <c>voucher_types.track_additional_costs</c> (a Purchase voucher-type flag) and
    /// <c>ledgers.method_of_appropriation</c> (a non-null value marks an additional-cost Direct-Expenses ledger —
    /// 0 = ByQuantity, 1 = ByValue), and creates the <c>additional_cost_lines</c> child table + index that backs the
    /// Stock-Journal-transfer variant (RQ-20). Two additive <c>ALTER TABLE … ADD COLUMN</c> (one <c>DEFAULT 0</c>,
    /// one <c>NULL</c>) plus one pure <c>CREATE TABLE</c>/<c>INDEX</c> — no row rewrites — so an existing v18 database
    /// keeps every row untouched: the flag defaults off and the method defaults NULL, i.e. a plain freight ledger
    /// stays purely P&amp;L (RQ-19) and non-additional-cost data behaves byte-identically (ER-13). The Purchase case
    /// needs NO new row storage (its additional cost is an ordinary <c>entry_lines</c> Dr to the Direct-Expenses
    /// ledger, from which the engine derives the apportionment). Run inside a transaction that also bumps
    /// <c>schema_version</c> to 19. A fresh DB is stamped straight to v19 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV18ToV19 = """
        ALTER TABLE voucher_types ADD COLUMN track_additional_costs  INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers       ADD COLUMN method_of_appropriation INTEGER     NULL;

        CREATE TABLE additional_cost_lines (
            id                   INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            inventory_voucher_id TEXT    NOT NULL REFERENCES inventory_vouchers(id),
            line_order           INTEGER NOT NULL,
            ledger_id            TEXT    NOT NULL REFERENCES ledgers(id),
            amount_paisa         INTEGER NOT NULL
        );

        CREATE INDEX ix_additional_cost_lines_voucher ON additional_cost_lines(inventory_voucher_id);
        """;

    /// <summary>
    /// v19 → v20: <b>Zero-valued transactions &amp; separate Actual-vs-Billed quantity</b> (Phase 6 slice 4;
    /// RQ-21..RQ-25; ER-1, ER-13; DP-7). Purely additive — four nullable Actual/Billed qty columns (two on each
    /// stock-line table, <c>voucher_inventory_lines</c> + <c>inventory_allocations</c>) plus one
    /// <c>DEFAULT 0</c> flag column on <c>companies</c> (F11 "Use separate Actual &amp; Billed Quantity") and one
    /// on <c>voucher_types</c> ("Allow zero-valued transactions"). No <c>ALTER</c> that rewrites rows, no data
    /// loss: existing v19 rows keep every value, the two flags default OFF and the four qty columns default NULL,
    /// so <c>quantity_micro</c> remains the Actual (stock) quantity and Billed ≡ Actual — non-A/B, non-zero-valued
    /// data behaves byte-identically (ER-13). Run inside a transaction that also bumps <c>schema_version</c> to 20.
    /// A fresh DB is stamped straight to v20 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV19ToV20 = """
        ALTER TABLE voucher_inventory_lines ADD COLUMN actual_qty_micro INTEGER NULL;
        ALTER TABLE voucher_inventory_lines ADD COLUMN billed_qty_micro INTEGER NULL;
        ALTER TABLE inventory_allocations   ADD COLUMN actual_qty_micro INTEGER NULL;
        ALTER TABLE inventory_allocations   ADD COLUMN billed_qty_micro INTEGER NULL;

        ALTER TABLE companies     ADD COLUMN use_separate_actual_billed_qty INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE voucher_types ADD COLUMN allow_zero_valued              INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>
    /// v20 → v21: <b>Price Levels &amp; Price Lists</b> (Phase 6 slice 5; RQ-26..RQ-31; ER-1, ER-13). Purely
    /// additive — creates the three new tables <c>price_levels</c> (a bare named per-company master),
    /// <c>price_lists</c> (one dated version header per (level, item), append-only) and <c>price_list_lines</c>
    /// (the quantity slabs: micros/paisa/millis, From≥ / To&lt;), plus two additive <c>ALTER … ADD COLUMN</c>:
    /// <c>companies.enable_multiple_price_levels</c> (F11 toggle, <c>DEFAULT 0</c>) and
    /// <c>ledgers.default_price_level_id</c> (a party's default level, nullable FK). No <c>ALTER</c> that rewrites
    /// rows, no data loss: existing v20 rows keep every value, the flag defaults OFF and the FK defaults NULL, so a
    /// non-price-level company is byte-identical (ER-13). Run inside a transaction that also bumps
    /// <c>schema_version</c> to 21. A fresh DB is stamped straight to v21 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV20ToV21 = """
        CREATE TABLE price_levels (
            id          TEXT NOT NULL PRIMARY KEY,
            company_id  TEXT NOT NULL REFERENCES companies(id),
            name        TEXT NOT NULL
        );

        CREATE TABLE price_lists (
            id              TEXT NOT NULL PRIMARY KEY,
            company_id      TEXT NOT NULL REFERENCES companies(id),
            price_level_id  TEXT NOT NULL REFERENCES price_levels(id),
            stock_item_id   TEXT NOT NULL REFERENCES stock_items(id),
            applicable_from TEXT NOT NULL
        );

        CREATE TABLE price_list_lines (
            id                      INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            price_list_id           TEXT    NOT NULL REFERENCES price_lists(id),
            line_order              INTEGER NOT NULL,
            from_qty_micro          INTEGER NOT NULL,
            to_qty_micro            INTEGER     NULL,
            rate_paisa              INTEGER NOT NULL,
            discount_percent_millis INTEGER NOT NULL DEFAULT 0
        );

        ALTER TABLE companies ADD COLUMN enable_multiple_price_levels INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers   ADD COLUMN default_price_level_id       TEXT    NULL REFERENCES price_levels(id);

        CREATE INDEX ix_price_levels_company     ON price_levels(company_id);
        CREATE UNIQUE INDEX ux_price_levels_name ON price_levels(company_id, name COLLATE NOCASE);
        CREATE INDEX ix_price_lists_company      ON price_lists(company_id);
        CREATE INDEX ix_price_lists_level_item   ON price_lists(price_level_id, stock_item_id);
        CREATE INDEX ix_price_list_lines_list    ON price_list_lines(price_list_id);
        """;

    /// <summary>
    /// v21 → v22: <b>Reorder Levels</b> (Phase 6 slice 6; RQ-32..RQ-35; ER-1, ER-13). Purely additive — creates
    /// the single new table <c>reorder_definitions</c> (a per-company master keyed uniquely by (scope, target_id):
    /// a reorder level defined per Stock Item / Group / Category, with the two independent Simple/Advanced flags,
    /// the fixed qty-micros figures, and a shared Advanced period/criteria) plus its two indexes. No
    /// <c>ALTER</c>, no row rewrite: an existing v21 database gains one empty table and every other table/row is
    /// byte-identical (ER-13). Run inside a transaction that also bumps <c>schema_version</c> to 22. A fresh DB is
    /// stamped straight to v22 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV21ToV22 = """
        CREATE TABLE reorder_definitions (
            id                   TEXT    NOT NULL PRIMARY KEY,
            company_id           TEXT    NOT NULL REFERENCES companies(id),
            scope                INTEGER NOT NULL,
            target_id            TEXT    NOT NULL,
            reorder_advanced     INTEGER NOT NULL DEFAULT 0,
            reorder_qty_micro    INTEGER     NULL,
            minqty_advanced      INTEGER NOT NULL DEFAULT 0,
            min_order_qty_micro  INTEGER     NULL,
            period_unit          INTEGER     NULL,
            period_count         INTEGER     NULL,
            criteria             INTEGER     NULL
        );

        CREATE INDEX ix_reorder_definitions_company      ON reorder_definitions(company_id);
        CREATE UNIQUE INDEX ux_reorder_definitions_scope ON reorder_definitions(scope, target_id);
        """;

    /// <summary>
    /// v22 → v23: <b>POS (single/multi-tender)</b> (Phase 6 slice 7; RQ-38..RQ-44; ER-1, ER-13; DP-6). Purely
    /// additive — one <c>ALTER TABLE voucher_types ADD COLUMN use_for_pos … DEFAULT 0</c> flag plus three new
    /// tables: <c>pos_voucher_type_config</c> (one retail-till config row per POS-flagged Sales type),
    /// <c>pos_tender_ledger_defaults</c> (the DP-4 tender-ledger class map, up to 4 rows per type) and
    /// <c>pos_tender_allocations</c> (the per-POS-voucher tender rows the balanced entry lines cannot carry), plus
    /// the allocations lookup index. No <c>ALTER</c> that rewrites rows, no data backfill: an existing v22 database
    /// keeps every row untouched, the flag defaults off, and the three tables start empty — so a non-POS company is
    /// byte-identical (ER-13). POS <b>is</b> a Sales voucher (DP-6: no persisted session object); the tender split
    /// is metadata paired with the balanced tender debit lines. Money = INTEGER paisa (no float). Run inside a
    /// transaction that also bumps <c>schema_version</c> to 23. A fresh DB is stamped straight to v23 via
    /// <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV22ToV23 = """
        ALTER TABLE voucher_types ADD COLUMN use_for_pos INTEGER NOT NULL DEFAULT 0;

        CREATE TABLE pos_voucher_type_config (
            voucher_type_id   TEXT    NOT NULL PRIMARY KEY REFERENCES voucher_types(id),
            default_godown_id TEXT        NULL REFERENCES godowns(id),
            default_party_id  TEXT        NULL REFERENCES ledgers(id),
            print_after_save  INTEGER NOT NULL DEFAULT 0,
            default_title     TEXT        NULL,
            message_1         TEXT        NULL,
            message_2         TEXT        NULL,
            declaration       TEXT        NULL
        );

        CREATE TABLE pos_tender_ledger_defaults (
            voucher_type_id  TEXT    NOT NULL REFERENCES voucher_types(id),
            tender_type      INTEGER NOT NULL,
            ledger_id        TEXT    NOT NULL REFERENCES ledgers(id),
            PRIMARY KEY (voucher_type_id, tender_type)
        );

        CREATE TABLE pos_tender_allocations (
            id             INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            voucher_id     TEXT    NOT NULL REFERENCES vouchers(id),
            tender_order   INTEGER NOT NULL,
            tender_type    INTEGER NOT NULL,
            ledger_id      TEXT    NOT NULL REFERENCES ledgers(id),
            amount_paisa   INTEGER NOT NULL,
            tendered_paisa INTEGER     NULL,
            change_paisa   INTEGER     NULL,
            card_no        TEXT        NULL,
            bank_name      TEXT        NULL,
            cheque_no      TEXT        NULL
        );

        CREATE INDEX ix_pos_tender_allocations_voucher ON pos_tender_allocations(voucher_id);
        """;

    /// <summary>
    /// v23 → v24: <b>Job Work</b> (Phase 6 slice 8; RQ-45..RQ-51; ER-1, ER-13). Purely additive — three new tables
    /// (<c>job_work_orders</c>, <c>job_work_order_lines</c>, <c>material_order_links</c>) with their indexes, plus
    /// three <c>ALTER TABLE … ADD COLUMN … DEFAULT 0</c> flags (<c>companies.enable_job_order_processing</c>,
    /// <c>voucher_types.use_for_job_work</c>, <c>voucher_types.allow_consumption</c>). No <c>ALTER</c> that rewrites
    /// rows, no data backfill: an existing v23 database keeps every row untouched, the flags default off, and the
    /// three tables start empty — so a company that never enables Job Work is byte-identical (ER-13). Accounts are
    /// unaffected (D-4: the job-charge invoice rides the existing accounting path). Run inside a transaction that
    /// also bumps <c>schema_version</c> to 24. A fresh DB is stamped straight to v24 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV23ToV24 = """
        ALTER TABLE companies     ADD COLUMN enable_job_order_processing INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE voucher_types ADD COLUMN use_for_job_work            INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE voucher_types ADD COLUMN allow_consumption           INTEGER NOT NULL DEFAULT 0;

        CREATE TABLE job_work_orders (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            inventory_voucher_id   TEXT    NOT NULL REFERENCES inventory_vouchers(id),
            direction              INTEGER NOT NULL,
            order_no               TEXT    NOT NULL,
            duration_of_process    TEXT        NULL,
            nature_of_processing   TEXT        NULL,
            fg_stock_item_id       TEXT    NOT NULL REFERENCES stock_items(id),
            fg_qty_micro           INTEGER NOT NULL,
            fg_due_date            TEXT        NULL,
            fg_godown_id           TEXT        NULL REFERENCES godowns(id),
            fg_rate_paisa          INTEGER     NULL,
            tracking_components    INTEGER NOT NULL DEFAULT 1,
            fill_components_bom_id  TEXT       NULL REFERENCES bill_of_materials(id)
        );

        CREATE TABLE job_work_order_lines (
            id                      INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            job_work_order_id       TEXT    NOT NULL REFERENCES job_work_orders(id),
            line_order              INTEGER NOT NULL,
            component_stock_item_id TEXT    NOT NULL REFERENCES stock_items(id),
            track                   INTEGER NOT NULL,
            due_date                TEXT        NULL,
            godown_id               TEXT        NULL REFERENCES godowns(id),
            qty_micro               INTEGER NOT NULL,
            rate_paisa              INTEGER     NULL
        );

        CREATE TABLE material_order_links (
            id                   INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            material_voucher_id  TEXT    NOT NULL REFERENCES inventory_vouchers(id),
            job_work_order_id    TEXT    NOT NULL REFERENCES job_work_orders(id)
        );

        CREATE INDEX ix_job_work_orders_company        ON job_work_orders(company_id);
        CREATE UNIQUE INDEX ux_job_work_orders_voucher ON job_work_orders(inventory_voucher_id);
        CREATE INDEX ix_job_work_orders_item           ON job_work_orders(fg_stock_item_id);
        CREATE INDEX ix_job_work_order_lines_order      ON job_work_order_lines(job_work_order_id);
        CREATE INDEX ix_material_order_links_voucher    ON material_order_links(material_voucher_id);
        CREATE INDEX ix_material_order_links_order      ON material_order_links(job_work_order_id);
        """;

    /// <summary>
    /// v24 → v25: <b>TDS / TCS masters + config + duty-ledger flags</b> (Phase 7 slice 1; ER-1, ER-13). Purely
    /// additive — thirteen <c>ALTER TABLE companies ADD COLUMN</c> (the shared TDS/TCS deductor config + the two
    /// enable flags), nine <c>ALTER TABLE ledgers ADD COLUMN</c> (the per-ledger TDS/TCS applicability flags + party
    /// PAN + the payable-ledger classification tag), one <c>ALTER TABLE stock_items ADD COLUMN tcs_nature_id</c>,
    /// and two new tables (<c>nature_of_payment</c>, <c>nature_of_goods</c>) with their company indexes. No
    /// <c>ALTER</c> that rewrites rows, no data backfill: an existing v24 database keeps every row untouched, the
    /// flags default 0, the columns default NULL, and the two tables start empty — so a company that never enables
    /// TDS/TCS serialises byte-identically to a v24 company (ER-13). No §206AB/§206CCA columns (omitted, FA2025).
    /// Run inside a transaction that also bumps <c>schema_version</c> to 25. A fresh DB is stamped straight to v25
    /// via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV24ToV25 = """
        ALTER TABLE companies ADD COLUMN tds_enabled                    INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN tcs_enabled                    INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN tan                            TEXT        NULL;
        ALTER TABLE companies ADD COLUMN deductor_type                  INTEGER     NULL;
        ALTER TABLE companies ADD COLUMN responsible_person_name        TEXT        NULL;
        ALTER TABLE companies ADD COLUMN responsible_person_pan         TEXT        NULL;
        ALTER TABLE companies ADD COLUMN responsible_person_designation TEXT        NULL;
        ALTER TABLE companies ADD COLUMN responsible_person_address     TEXT        NULL;
        ALTER TABLE companies ADD COLUMN surcharge_applicable           INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN cess_applicable                INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN tds_periodicity                INTEGER     NULL;
        ALTER TABLE companies ADD COLUMN tds_applicable_from            TEXT        NULL;
        ALTER TABLE companies ADD COLUMN tcs_applicable_from            TEXT        NULL;

        ALTER TABLE ledgers ADD COLUMN tds_applicable         INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN tds_nature_id          TEXT        NULL;
        ALTER TABLE ledgers ADD COLUMN deductee_type          INTEGER     NULL;
        ALTER TABLE ledgers ADD COLUMN party_pan              TEXT        NULL;
        ALTER TABLE ledgers ADD COLUMN deduct_in_same_voucher INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN tcs_applicable         INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN tcs_nature_id          TEXT        NULL;
        ALTER TABLE ledgers ADD COLUMN collectee_type         INTEGER     NULL;
        ALTER TABLE ledgers ADD COLUMN tds_tcs_class_kind     INTEGER     NULL;

        ALTER TABLE stock_items ADD COLUMN tcs_nature_id TEXT NULL;

        CREATE TABLE nature_of_payment (
            id                         TEXT    NOT NULL PRIMARY KEY,
            company_id                 TEXT    NOT NULL REFERENCES companies(id),
            section_code               TEXT    NOT NULL,
            name                       TEXT    NOT NULL,
            rate_with_pan_bp           INTEGER NOT NULL,
            rate_without_pan_bp        INTEGER NOT NULL,
            single_threshold_micro     INTEGER     NULL,
            cumulative_threshold_micro INTEGER     NULL,
            fvu_code                   TEXT    NOT NULL,
            effective_from             TEXT        NULL,
            is_predefined              INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_nature_of_payment_company ON nature_of_payment(company_id);

        CREATE TABLE nature_of_goods (
            id                  TEXT    NOT NULL PRIMARY KEY,
            company_id          TEXT    NOT NULL REFERENCES companies(id),
            collection_code     TEXT    NOT NULL,
            name                TEXT    NOT NULL,
            rate_with_pan_bp    INTEGER NOT NULL,
            rate_without_pan_bp INTEGER NOT NULL,
            threshold_micro     INTEGER     NULL,
            base_includes_gst   INTEGER NOT NULL DEFAULT 1,
            fvu_code            TEXT    NOT NULL,
            effective_from      TEXT        NULL,
            is_predefined       INTEGER NOT NULL DEFAULT 0,
            is_legacy           INTEGER NOT NULL DEFAULT 0,
            legacy_cutoff       TEXT        NULL
        );
        CREATE INDEX ix_nature_of_goods_company ON nature_of_goods(company_id);
        """;

    /// <summary>
    /// v25 → v26 (Phase 7 slice 2; TDS compute + auto-deduct): one additive <c>CREATE TABLE tds_lines</c> child of
    /// <c>entry_lines</c> + its index, run inside a transaction that bumps <c>schema_version</c> to 26. No ALTER, no
    /// row rewrites — an existing v25 database keeps every row and the new table starts empty (ER-13 byte-identical
    /// when TDS is never withheld). A fresh DB is stamped straight to v26 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV25ToV26 = """
        CREATE TABLE tds_lines (
            id                     INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            entry_line_id          INTEGER NOT NULL REFERENCES entry_lines(id),
            nature_id              TEXT    NOT NULL,
            section_code           TEXT    NOT NULL,
            assessable_value_micro INTEGER NOT NULL,
            rate_bp                INTEGER NOT NULL,
            tds_amount_micro       INTEGER NOT NULL,
            deductee_ledger_id     TEXT    NOT NULL,
            pan_applied            INTEGER NOT NULL
        );
        CREATE INDEX ix_tds_lines_entry_line ON tds_lines(entry_line_id);
        """;

    /// <summary>
    /// v26 → v27 (Phase 7 slice 3; TDS deposit + challan reconciliation): additive only — one
    /// <c>ALTER TABLE voucher_types ADD COLUMN is_stat_payment … DEFAULT 0</c> flag plus two new tables
    /// (<c>tds_challans</c>, <c>challan_voucher_links</c>) and their indexes, run inside a transaction that bumps
    /// <c>schema_version</c> to 27. No row rewrites — an existing v26 database keeps every row (the new column
    /// defaults 0, the new tables start empty), so a company that never deposits TDS is byte-identical (ER-13). A
    /// fresh DB is stamped straight to v27 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV26ToV27 = """
        ALTER TABLE voucher_types ADD COLUMN is_stat_payment INTEGER NOT NULL DEFAULT 0;

        CREATE TABLE tds_challans (
            id            TEXT    NOT NULL PRIMARY KEY,
            company_id    TEXT    NOT NULL REFERENCES companies(id),
            challan_no    TEXT    NOT NULL,
            bsr_code      TEXT    NOT NULL,
            deposit_date  TEXT    NOT NULL,
            amount_micro  INTEGER NOT NULL,
            section       TEXT    NOT NULL,
            minor_head    TEXT    NOT NULL
        );
        CREATE INDEX ix_tds_challans_company ON tds_challans(company_id);

        CREATE TABLE challan_voucher_links (
            id          INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            challan_id  TEXT    NOT NULL REFERENCES tds_challans(id),
            voucher_id  TEXT    NOT NULL REFERENCES vouchers(id)
        );
        CREATE INDEX ix_challan_voucher_links_challan ON challan_voucher_links(challan_id);
        """;

    /// <summary>
    /// v27 → v28 (Phase 7 slice 5; TCS compute + auto-collect): one additive <c>CREATE TABLE tcs_lines</c> child of
    /// <c>entry_lines</c> + its index, run inside a transaction that bumps <c>schema_version</c> to 28. No ALTER, no
    /// row rewrites — an existing v27 database keeps every row and the new table starts empty (ER-13 byte-identical
    /// when TCS is never collected). TCS is ADDITIVE (the mirror of GST), so this is a straight sibling of the v26
    /// tds_lines table. A fresh DB is stamped straight to v28 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV27ToV28 = """
        CREATE TABLE tcs_lines (
            id                     INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            entry_line_id          INTEGER NOT NULL REFERENCES entry_lines(id),
            nature_id              TEXT    NOT NULL,
            collection_code        TEXT    NOT NULL,
            assessable_value_micro INTEGER NOT NULL,
            rate_bp                INTEGER NOT NULL,
            tcs_amount_micro       INTEGER NOT NULL,
            collectee_ledger_id    TEXT    NOT NULL,
            pan_applied            INTEGER NOT NULL
        );
        CREATE INDEX ix_tcs_lines_entry_line ON tcs_lines(entry_line_id);
        """;

    /// <summary>
    /// v28 → v29 (Phase 7 slice 6; TCS deposit + challan reconciliation): additive only — two new tables
    /// (<c>tcs_challans</c>, <c>tcs_challan_voucher_links</c>) and their indexes, run inside a transaction that bumps
    /// <c>schema_version</c> to 29. No ALTER (the <c>is_stat_payment</c> voucher-type flag from v27 is reused for the
    /// TCS Stat Payment), no row rewrites — an existing v28 database keeps every row and the new tables start empty,
    /// so a company that never deposits TCS is byte-identical (ER-13). The exact sibling of the v26→v27 TDS challan
    /// migration. A fresh DB is stamped straight to v29 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV28ToV29 = """
        CREATE TABLE tcs_challans (
            id              TEXT    NOT NULL PRIMARY KEY,
            company_id      TEXT    NOT NULL REFERENCES companies(id),
            challan_no      TEXT    NOT NULL,
            bsr_code        TEXT    NOT NULL,
            deposit_date    TEXT    NOT NULL,
            amount_micro    INTEGER NOT NULL,
            collection_code TEXT    NOT NULL,
            minor_head      TEXT    NOT NULL
        );
        CREATE INDEX ix_tcs_challans_company ON tcs_challans(company_id);

        CREATE TABLE tcs_challan_voucher_links (
            id          INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            challan_id  TEXT    NOT NULL REFERENCES tcs_challans(id),
            voucher_id  TEXT    NOT NULL REFERENCES vouchers(id)
        );
        CREATE INDEX ix_tcs_challan_voucher_links_challan ON tcs_challan_voucher_links(challan_id);
        """;

    /// <summary>
    /// v29 → v30 (Phase 8 slice 1; Payroll masters + F11 config): additive only — two
    /// <c>ALTER TABLE companies ADD COLUMN … DEFAULT 0</c> (the Payroll + Payroll-Statutory F11 toggles) plus five
    /// new master tables (<c>employee_categories</c>, <c>employee_groups</c>, <c>payroll_units</c>,
    /// <c>attendance_types</c>, <c>employees</c>) with their company indexes, run inside a transaction that bumps
    /// <c>schema_version</c> to 30. No ALTER that rewrites rows, no data backfill — an existing v29 database keeps
    /// every row untouched, the two flags default 0 and the five tables start empty, so a company that never
    /// enables Payroll serialises byte-identically to a v29 company (ER-13). The <c>employee_groups</c>,
    /// <c>payroll_units</c> and <c>attendance_types</c> tables carry a self-referential <c>parent_id</c>/component
    /// FK (hierarchical / compound), matching <see cref="CreateV1"/> exactly. A fresh DB is stamped straight to
    /// v30 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV29ToV30 = """
        ALTER TABLE companies ADD COLUMN payroll_enabled           INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN payroll_statutory_enabled INTEGER NOT NULL DEFAULT 0;

        CREATE TABLE employee_categories (
            id                   TEXT    NOT NULL PRIMARY KEY,
            company_id           TEXT    NOT NULL REFERENCES companies(id),
            name                 TEXT    NOT NULL,
            allocate_revenue     INTEGER NOT NULL DEFAULT 1,
            allocate_non_revenue INTEGER NOT NULL DEFAULT 0,
            is_predefined        INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_employee_categories_company ON employee_categories(company_id);

        CREATE TABLE employee_groups (
            id                    TEXT    NOT NULL PRIMARY KEY,
            company_id            TEXT    NOT NULL REFERENCES companies(id),
            name                  TEXT    NOT NULL,
            parent_id             TEXT        NULL REFERENCES employee_groups(id),
            alias                 TEXT        NULL,
            define_salary_details INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_employee_groups_company ON employee_groups(company_id);

        CREATE TABLE payroll_units (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            symbol                 TEXT    NOT NULL,
            formal_name            TEXT    NOT NULL,
            is_compound            INTEGER NOT NULL DEFAULT 0,
            decimal_places         INTEGER NOT NULL DEFAULT 0,
            first_unit_id          TEXT        NULL REFERENCES payroll_units(id),
            tail_unit_id           TEXT        NULL REFERENCES payroll_units(id),
            conversion_numerator   INTEGER     NULL,
            conversion_denominator INTEGER     NULL
        );
        CREATE INDEX ix_payroll_units_company ON payroll_units(company_id);

        CREATE TABLE attendance_types (
            id              TEXT    NOT NULL PRIMARY KEY,
            company_id      TEXT    NOT NULL REFERENCES companies(id),
            name            TEXT    NOT NULL,
            parent_id       TEXT        NULL REFERENCES attendance_types(id),
            kind            INTEGER NOT NULL,
            payroll_unit_id TEXT        NULL REFERENCES payroll_units(id)
        );
        CREATE INDEX ix_attendance_types_company ON attendance_types(company_id);

        CREATE TABLE employees (
            id                   TEXT    NOT NULL PRIMARY KEY,
            company_id           TEXT    NOT NULL REFERENCES companies(id),
            name                 TEXT    NOT NULL,
            employee_group_id    TEXT    NOT NULL REFERENCES employee_groups(id),
            employee_category_id TEXT        NULL REFERENCES employee_categories(id),
            employee_number      TEXT        NULL,
            date_of_joining      TEXT        NULL,
            date_of_leaving      TEXT        NULL,
            designation          TEXT        NULL,
            function             TEXT        NULL,
            location             TEXT        NULL,
            gender               TEXT        NULL,
            date_of_birth        TEXT        NULL,
            pan                  TEXT        NULL,
            aadhaar              TEXT        NULL,
            uan                  TEXT        NULL,
            pf_account_number    TEXT        NULL,
            esi_number           TEXT        NULL,
            bank_account_number  TEXT        NULL,
            bank_name            TEXT        NULL,
            bank_ifsc            TEXT        NULL,
            tax_regime           INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_employees_company ON employees(company_id);
        """;

    /// <summary>
    /// v30 → v31 (Phase 8 slice 2; Pay Heads + dated Salary Structures): purely additive — five new tables
    /// (<c>pay_heads</c>, <c>pay_head_computation</c> [the computed-on basis], <c>pay_head_computation_slabs</c>
    /// [the slab bands], <c>salary_structures</c>, <c>salary_structure_lines</c>) with their indexes, run inside a
    /// transaction that bumps <c>schema_version</c> to 31. <b>No ALTER, no companies column, no row rewrites</b> —
    /// an existing v30 database keeps every row untouched and the five tables start empty, so a company that never
    /// uses Payroll serialises byte-identically to a v30 company (ER-13). The two <c>pay_head_computation*</c> child
    /// tables and <c>salary_structure_lines</c> FK <c>pay_heads(id)</c>; a pay head references only
    /// <c>groups</c>/<c>ledgers</c>/<c>attendance_types</c> (never another pay head at the row level — computed-on
    /// links live in the child table), so no self-FK ordering is needed. The DDL is byte-identical to the
    /// corresponding block in <see cref="CreateV1"/> (the migration-equivalence test enforces this). A fresh DB is
    /// stamped straight to v31 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV30ToV31 = """
        CREATE TABLE pay_heads (
            id                        TEXT    NOT NULL PRIMARY KEY,
            company_id                TEXT    NOT NULL REFERENCES companies(id),
            name                      TEXT    NOT NULL,
            display_name              TEXT        NULL,
            pay_head_type             INTEGER NOT NULL,              -- PayHeadType ordinal
            calculation_type          INTEGER NOT NULL,              -- PayHeadCalculationType ordinal
            affects_net_salary        INTEGER NOT NULL DEFAULT 1,
            under_group_id            TEXT        NULL REFERENCES groups(id),
            ledger_id                 TEXT        NULL REFERENCES ledgers(id),
            income_tax_component      INTEGER NOT NULL DEFAULT 0,    -- IncomeTaxComponent ordinal
            use_for_gratuity          INTEGER NOT NULL DEFAULT 0,
            rounding_method           INTEGER NOT NULL DEFAULT 0,    -- PayHeadRoundingMethod ordinal
            rounding_limit_paisa      INTEGER NOT NULL DEFAULT 0,
            calculation_period        INTEGER NOT NULL DEFAULT 0,    -- PayHeadCalculationPeriod ordinal
            attendance_type_id        TEXT        NULL REFERENCES attendance_types(id),
            per_day_calculation_basis INTEGER     NULL
        );
        CREATE INDEX ix_pay_heads_company ON pay_heads(company_id);

        CREATE TABLE pay_head_computation (
            id                    INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            pay_head_id           TEXT    NOT NULL REFERENCES pay_heads(id),
            component_pay_head_id TEXT    NOT NULL REFERENCES pay_heads(id),
            is_subtraction        INTEGER NOT NULL DEFAULT 0,
            ord                   INTEGER NOT NULL
        );
        CREATE INDEX ix_pay_head_computation_payhead ON pay_head_computation(pay_head_id);

        CREATE TABLE pay_head_computation_slabs (
            id                INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            pay_head_id       TEXT    NOT NULL REFERENCES pay_heads(id),
            from_amount_paisa INTEGER     NULL,
            to_amount_paisa   INTEGER     NULL,
            slab_type         INTEGER NOT NULL,                     -- PayHeadComputationSlabType ordinal
            rate_basis_points INTEGER NOT NULL DEFAULT 0,
            value_paisa       INTEGER NOT NULL DEFAULT 0,
            ord               INTEGER NOT NULL
        );
        CREATE INDEX ix_pay_head_computation_slabs_payhead ON pay_head_computation_slabs(pay_head_id);

        CREATE TABLE salary_structures (
            id             TEXT    NOT NULL PRIMARY KEY,
            company_id     TEXT    NOT NULL REFERENCES companies(id),
            scope          INTEGER NOT NULL,                        -- SalaryStructureScope ordinal
            scope_id       TEXT    NOT NULL,                        -- employee or employee_group id (polymorphic; no FK)
            effective_from TEXT    NOT NULL,                        -- ISO yyyy-MM-dd
            start_type     INTEGER NOT NULL DEFAULT 0               -- SalaryStructureStartType ordinal
        );
        CREATE INDEX ix_salary_structures_company ON salary_structures(company_id);

        CREATE TABLE salary_structure_lines (
            id                  INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            salary_structure_id TEXT    NOT NULL REFERENCES salary_structures(id),
            pay_head_id         TEXT    NOT NULL REFERENCES pay_heads(id),
            ord                 INTEGER NOT NULL,
            amount_paisa        INTEGER     NULL
        );
        CREATE INDEX ix_salary_structure_lines_structure ON salary_structure_lines(salary_structure_id);
        """;

    /// <summary>
    /// v31 → v32 (Phase 8 slice 3; Attendance + Payroll voucher engine): purely additive — one
    /// <c>ALTER TABLE pay_heads ADD COLUMN employer_expense_ledger_id</c> (the employer-contribution debit-side
    /// ledger, NULL for every existing head) plus two new tables (<c>attendance_entries</c> — the recorded
    /// attendance/production values of a non-accounting Attendance voucher; <c>payroll_lines</c> — the per-employee
    /// computed salary lines hung off <c>entry_lines</c>) with their indexes, run inside a transaction that bumps
    /// <c>schema_version</c> to 32. <b>No row rewrites, no data backfill</b> — an existing v31 database keeps every
    /// row untouched, the new column defaults NULL and the two tables start empty, so a company that never runs
    /// Payroll serialises byte-identically to a v31 company (ER-13). The DDL is byte-identical to the corresponding
    /// blocks in <see cref="CreateV1"/> (the migration-equivalence test enforces this). A fresh DB is stamped
    /// straight to v32 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV31ToV32 = """
        ALTER TABLE pay_heads ADD COLUMN employer_expense_ledger_id TEXT NULL REFERENCES ledgers(id);

        CREATE TABLE attendance_entries (
            id                 TEXT    NOT NULL PRIMARY KEY,
            company_id         TEXT    NOT NULL REFERENCES companies(id),
            employee_id        TEXT    NOT NULL REFERENCES employees(id),
            attendance_type_id TEXT    NOT NULL REFERENCES attendance_types(id),
            from_date          TEXT    NOT NULL,   -- ISO yyyy-MM-dd
            to_date            TEXT    NOT NULL,   -- ISO yyyy-MM-dd
            value_micro        INTEGER NOT NULL    -- units × 1,000,000
        );
        CREATE INDEX ix_attendance_entries_company ON attendance_entries(company_id);

        CREATE TABLE payroll_lines (
            id            INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            entry_line_id INTEGER NOT NULL REFERENCES entry_lines(id),
            employee_id   TEXT    NOT NULL,   -- the employee this computed line is for
            pay_head_id   TEXT        NULL,   -- the pay head (NULL for the net Salary-Payable line)
            category      INTEGER NOT NULL,   -- PayrollLineCategory ordinal
            amount_micro  INTEGER NOT NULL    -- computed amount, rupees × 1,000,000
        );
        CREATE INDEX ix_payroll_lines_entry_line ON payroll_lines(entry_line_id);
        """;

    /// <summary>
    /// v32 → v33 (Phase 8 slice 4; Provident Fund): purely additive — four <c>ALTER TABLE companies ADD COLUMN</c>
    /// for the establishment PF config (enrolled flag, EPF rate, establishment code, cap-at-ceiling flag), three
    /// <c>ALTER TABLE employees ADD COLUMN</c> for the per-employee PF details (PF-applicable, higher-wage opt-in,
    /// PF join date — the UAN already lives on <c>employees</c> from v30) and two <c>ALTER TABLE pay_heads ADD
    /// COLUMN</c> for the PF statutory role + PF-wage flag, run inside a transaction that bumps
    /// <c>schema_version</c> to 33. <b>No new tables, no row rewrites, no data backfill</b> — an existing v32
    /// database keeps every row untouched, the flags default off (0), the rate/cap carry their statutory defaults
    /// and the establishment code stays NULL, so a company not enrolled for PF serialises byte-identically to a
    /// v32 company (ER-13). Each added column is byte-identical to its counterpart in <see cref="CreateV1"/> (the
    /// migration-equivalence test enforces this). A fresh DB is stamped straight to v33 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV32ToV33 = """
        ALTER TABLE companies ADD COLUMN pf_config_enabled     INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN pf_epf_rate_bp        INTEGER NOT NULL DEFAULT 1200;
        ALTER TABLE companies ADD COLUMN pf_establishment_code TEXT        NULL;
        ALTER TABLE companies ADD COLUMN pf_cap_at_ceiling     INTEGER NOT NULL DEFAULT 1;

        ALTER TABLE employees ADD COLUMN pf_applicable   INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE employees ADD COLUMN pf_higher_wages INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE employees ADD COLUMN pf_join_date    TEXT        NULL;

        ALTER TABLE pay_heads ADD COLUMN pf_component     INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE pay_heads ADD COLUMN part_of_pf_wages INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>
    /// v33 → v34 (Phase 8 slice 5; Employees' State Insurance): purely additive — four <c>ALTER TABLE companies ADD
    /// COLUMN</c> for the establishment ESI config (enrolled flag, EE/ER rate defaults, 17-digit employer code), two
    /// <c>ALTER TABLE employees ADD COLUMN</c> for per-employee ESI applicability + the person-with-disability flag
    /// (the 10-digit IP number already lives in <c>esi_number</c> from v30) and three <c>ALTER TABLE pay_heads ADD
    /// COLUMN</c> for the ESI statutory
    /// role + ESI-wage flag + overtime marker, run inside a transaction that bumps <c>schema_version</c> to 34.
    /// <b>No new tables, no row rewrites, no data backfill</b> — an existing v33 database keeps every row untouched,
    /// the flags default off (0) and the rates carry their statutory defaults, so a company not enrolled for ESI
    /// serialises byte-identically to a v33 company (ER-13). Each added column is byte-identical to its counterpart
    /// in <see cref="CreateV1"/> (the migration-equivalence test enforces this). A fresh DB is stamped straight to
    /// v34 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV33ToV34 = """
        ALTER TABLE companies ADD COLUMN esi_config_enabled INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN esi_ee_rate_bp     INTEGER NOT NULL DEFAULT 75;
        ALTER TABLE companies ADD COLUMN esi_er_rate_bp     INTEGER NOT NULL DEFAULT 325;
        ALTER TABLE companies ADD COLUMN esi_employer_code  TEXT        NULL;

        ALTER TABLE employees ADD COLUMN esi_applicable INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE employees ADD COLUMN esi_person_with_disability INTEGER NOT NULL DEFAULT 0;

        ALTER TABLE pay_heads ADD COLUMN esi_component     INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE pay_heads ADD COLUMN part_of_esi_wages INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE pay_heads ADD COLUMN is_overtime       INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>
    /// v34 → v35 (Phase 8 slice 6; Professional Tax): additive — four <c>ALTER TABLE companies ADD COLUMN</c> for the
    /// establishment PT config (enrolled flag, active state, registration number, wage basis), one <c>ALTER TABLE
    /// pay_heads ADD COLUMN</c> for the PT statutory role, and one new <c>pt_slab_bands</c> table (+ its
    /// company-scoped index) holding the editable per-state slab bands — run inside a transaction that bumps
    /// <c>schema_version</c> to 35. <b>No row rewrites, no data backfill</b> — an existing v34 database keeps every
    /// row untouched, the flags default off (0), the state/registration stay NULL and the new table starts empty, so a
    /// company not enrolled for PT serialises byte-identically to a v34 company (ER-13). Each added column / table /
    /// index is byte-identical to its counterpart in <see cref="CreateV1"/> (the migration-equivalence test enforces
    /// this). A fresh DB is stamped straight to v35 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV34ToV35 = """
        ALTER TABLE companies ADD COLUMN pt_config_enabled      INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN pt_state               TEXT        NULL;
        ALTER TABLE companies ADD COLUMN pt_registration_number TEXT        NULL;
        ALTER TABLE companies ADD COLUMN pt_wage_basis          INTEGER NOT NULL DEFAULT 0;

        ALTER TABLE pay_heads ADD COLUMN pt_component INTEGER NOT NULL DEFAULT 0;

        CREATE TABLE pt_slab_bands (
            id                   TEXT    NOT NULL PRIMARY KEY,
            company_id           TEXT    NOT NULL REFERENCES companies(id),
            slab_id              TEXT    NOT NULL,
            state_code           TEXT    NOT NULL,
            gender_scope         INTEGER NOT NULL,
            band_order           INTEGER NOT NULL,
            from_wage_paisa      INTEGER NOT NULL,
            to_wage_paisa        INTEGER     NULL,
            monthly_amount_paisa INTEGER NOT NULL,
            month_overrides      TEXT    NOT NULL DEFAULT ''
        );
        CREATE INDEX ix_pt_slab_bands_company ON pt_slab_bands(company_id);
        """;

    /// <summary>
    /// v35 → v36 (Phase 8 slice 7; §192 salary TDS + Form 24Q + Form 16): additive — one <c>ALTER TABLE companies
    /// ADD COLUMN</c> for the establishment salary-TDS toggle and one new <c>employee_tax_declarations</c> table
    /// (+ its company-scoped index) holding the per-employee Form-12BB income-tax declaration — run inside a
    /// transaction that bumps <c>schema_version</c> to 36. <b>No row rewrites, no data backfill</b> — an existing v35
    /// database keeps every row untouched, the toggle defaults off (0) and the new table starts empty, so a company
    /// that never deducts salary-TDS serialises byte-identically to a v35 company (ER-13). The §192 income-tax
    /// deduction pay-head marker rides the existing <c>pay_heads.income_tax_component</c> column (no new column). Each
    /// added column / table / index is byte-identical to its counterpart in <see cref="CreateV1"/> (the
    /// migration-equivalence test enforces this). A fresh DB is stamped straight to v36 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV35ToV36 = """
        ALTER TABLE companies ADD COLUMN salary_tds_enabled INTEGER NOT NULL DEFAULT 0;

        CREATE TABLE employee_tax_declarations (
            employee_id                   TEXT    NOT NULL PRIMARY KEY,
            company_id                    TEXT    NOT NULL REFERENCES companies(id),
            section_80c_paisa             INTEGER NOT NULL DEFAULT 0,
            section_80d_paisa             INTEGER NOT NULL DEFAULT 0,
            section_80ccd1b_paisa         INTEGER NOT NULL DEFAULT 0,
            section_80ccd2_employer_paisa INTEGER NOT NULL DEFAULT 0,
            hra_exempt_paisa              INTEGER NOT NULL DEFAULT 0,
            home_loan_interest_paisa      INTEGER NOT NULL DEFAULT 0,
            other_income_paisa            INTEGER NOT NULL DEFAULT 0,
            prev_employer_salary_paisa    INTEGER NOT NULL DEFAULT 0,
            prev_employer_tds_paisa       INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_employee_tax_declarations_company ON employee_tax_declarations(company_id);
        """;

    /// <summary>
    /// v36 → v37 (Phase 8 slice 9; Gratuity provision + statutory Bonus): additive — nine <c>ALTER TABLE companies ADD
    /// COLUMN</c> for the establishment Gratuity config (enrolled flag, §4(3) cap paisa, wage basis, provision
    /// population) and statutory-Bonus config (enrolled flag, rate bp, §12 calc-ceiling paisa, minimum-wage paisa,
    /// prorate flag) — run inside a transaction that bumps <c>schema_version</c> to 37. <b>No new tables, no row
    /// rewrites, no data backfill</b> — an existing v36 database keeps every row untouched, the enrolled flags default
    /// off (0) and the other columns carry statutory defaults, so a company that provisions neither serialises
    /// byte-identically to a v36 company (ER-13). Each added column is byte-identical to its counterpart in
    /// <see cref="CreateV1"/> (the migration-equivalence test enforces this). A fresh DB is stamped straight to v37 via
    /// <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV36ToV37 = """
        ALTER TABLE companies ADD COLUMN gratuity_config_enabled  INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN gratuity_cap_paisa       INTEGER NOT NULL DEFAULT 200000000;
        ALTER TABLE companies ADD COLUMN gratuity_wage_basis      INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN gratuity_population      INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN bonus_config_enabled     INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN bonus_rate_bp            INTEGER NOT NULL DEFAULT 833;
        ALTER TABLE companies ADD COLUMN bonus_calc_ceiling_paisa INTEGER NOT NULL DEFAULT 700000;
        ALTER TABLE companies ADD COLUMN bonus_minimum_wage_paisa INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN bonus_prorate            INTEGER NOT NULL DEFAULT 1;
        """;

    /// <summary>
    /// v37 → v38 (Phase 9 slice 1; GST 2.0 dated rate framework + Compensation-Cess seam): additive — two new tables
    /// (<c>gst_rate_history</c>, <c>gst_cess_rates</c>) + their company-scoped indexes, and seven ALTER-added columns
    /// each on <c>stock_items</c> (item RSP/cess) and <c>ledgers</c> (sales-purchase RSP/cess) — run inside a
    /// transaction that bumps <c>schema_version</c> to 38. <b>No row rewrites, no data backfill</b>: an existing v37
    /// database keeps every row untouched, the new tables start empty and the new columns default 0/NULL, so a company
    /// that never enables advanced GST serialises byte-identically to a v37 company (ER-13). Each added table / column /
    /// index is byte-identical to its counterpart in <see cref="CreateV1"/> (the migration-equivalence test enforces
    /// this). A fresh DB is stamped straight to v38 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV37ToV38 = """
        CREATE TABLE gst_rate_history (
            id               TEXT    NOT NULL PRIMARY KEY,
            company_id       TEXT    NOT NULL REFERENCES companies(id),
            hsn_sac          TEXT        NULL,
            rate_bp          INTEGER NOT NULL,
            rate_class       INTEGER NOT NULL,
            effective_from   TEXT    NOT NULL,
            effective_to     TEXT        NULL,
            valuation_basis  INTEGER NOT NULL DEFAULT 0,
            label            TEXT    NOT NULL,
            is_predefined    INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_gst_rate_history_company ON gst_rate_history(company_id);

        CREATE TABLE gst_cess_rates (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            hsn_sac                TEXT        NULL,
            valuation_mode         INTEGER NOT NULL,
            cess_rate_bp           INTEGER NOT NULL DEFAULT 0,
            cess_per_unit_paisa    INTEGER NOT NULL DEFAULT 0,
            cess_rsp_factor_millis INTEGER NOT NULL DEFAULT 0,
            effective_from         TEXT    NOT NULL,
            effective_to           TEXT        NULL,
            label                  TEXT    NOT NULL,
            is_predefined          INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_gst_cess_rates_company ON gst_cess_rates(company_id);

        ALTER TABLE stock_items ADD COLUMN gst_valuation_basis      INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE stock_items ADD COLUMN cess_applicable          INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE stock_items ADD COLUMN cess_valuation_mode      INTEGER     NULL;
        ALTER TABLE stock_items ADD COLUMN cess_rate_bp             INTEGER     NULL;
        ALTER TABLE stock_items ADD COLUMN cess_per_unit_paisa      INTEGER     NULL;
        ALTER TABLE stock_items ADD COLUMN cess_rsp_factor_millis   INTEGER     NULL;
        ALTER TABLE stock_items ADD COLUMN rsp_paisa                INTEGER     NULL;

        ALTER TABLE ledgers ADD COLUMN sp_gst_valuation_basis    INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN sp_cess_applicable        INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN sp_cess_valuation_mode    INTEGER     NULL;
        ALTER TABLE ledgers ADD COLUMN sp_cess_rate_bp           INTEGER     NULL;
        ALTER TABLE ledgers ADD COLUMN sp_cess_per_unit_paisa    INTEGER     NULL;
        ALTER TABLE ledgers ADD COLUMN sp_cess_rsp_factor_millis INTEGER     NULL;
        ALTER TABLE ledgers ADD COLUMN sp_rsp_paisa              INTEGER     NULL;
        """;

    /// <summary>
    /// v38 → v39 (Phase 9 slice 2; RCM core + §34-CDN/advances seam): additive — four new tables
    /// (<c>rcm_categories</c>, <c>rcm_documents</c>, <c>gst_cdn_links</c>, <c>gst_advance_receipts</c>) + their
    /// company-scoped indexes, and the reverse-charge ALTER-added columns on <c>stock_items</c> (item RCM flags),
    /// <c>ledgers</c> (sales-purchase RCM flags + party qualifiers + the RCM Output classification discriminator),
    /// <c>entry_lines</c> (the RCM tax-line tag) and <c>voucher_types</c> (the RCM payment-voucher flag) — run inside a
    /// transaction that bumps <c>schema_version</c> to 39. <b>No row rewrites, no data backfill</b>: an existing v38
    /// database keeps every row untouched, the new tables start empty and the new columns default 0/NULL, so a company
    /// that never uses reverse charge / CDN / advances serialises byte-identically to a v38 company (ER-13). The
    /// <c>gst_cdn_links</c> / <c>gst_advance_receipts</c> tables stay unused until S2b. Each added table / column / index
    /// is byte-identical to its counterpart in <see cref="CreateV1"/> (the migration-equivalence test enforces this). A
    /// fresh DB is stamped straight to v39 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV38ToV39 = """
        CREATE TABLE rcm_categories (
            id                   TEXT    NOT NULL PRIMARY KEY,
            company_id           TEXT    NOT NULL REFERENCES companies(id),
            notification         TEXT    NOT NULL,
            stream               INTEGER NOT NULL,
            supply_nature        TEXT    NOT NULL,
            supply_type          INTEGER NOT NULL,
            hsn_sac              TEXT        NULL,
            rate_bp              INTEGER NOT NULL,
            supplier_qualifier   INTEGER NOT NULL,
            recipient_qualifier  INTEGER NOT NULL,
            effective_from       TEXT    NOT NULL,
            effective_to         TEXT        NULL,
            label                TEXT    NOT NULL,
            is_predefined        INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_rcm_categories_company ON rcm_categories(company_id);

        CREATE TABLE rcm_documents (
            id                 TEXT    NOT NULL PRIMARY KEY,
            company_id         TEXT    NOT NULL REFERENCES companies(id),
            doc_kind           INTEGER NOT NULL,
            source_voucher_id  TEXT    NOT NULL REFERENCES vouchers(id),
            series_number      INTEGER NOT NULL,
            doc_date           TEXT    NOT NULL,
            supplier_ledger_id TEXT        NULL REFERENCES ledgers(id)
        );
        CREATE INDEX ix_rcm_documents_company ON rcm_documents(company_id);

        CREATE TABLE gst_cdn_links (
            id                          TEXT    NOT NULL PRIMARY KEY,
            company_id                  TEXT    NOT NULL REFERENCES companies(id),
            cdn_voucher_id              TEXT    NOT NULL REFERENCES vouchers(id),
            cdn_type                    INTEGER NOT NULL,
            original_invoice_voucher_id TEXT        NULL REFERENCES vouchers(id),
            original_invoice_number     TEXT        NULL,
            original_invoice_date       TEXT        NULL,
            reason_code                 TEXT    NOT NULL,
            is_9b_target                INTEGER NOT NULL DEFAULT 1
        );
        CREATE INDEX ix_gst_cdn_links_company ON gst_cdn_links(company_id);

        CREATE TABLE gst_advance_receipts (
            id                             TEXT    NOT NULL PRIMARY KEY,
            company_id                     TEXT    NOT NULL REFERENCES companies(id),
            receipt_voucher_id             TEXT    NOT NULL REFERENCES vouchers(id),
            is_service                     INTEGER NOT NULL DEFAULT 1,
            advance_amount_paisa           INTEGER NOT NULL,
            rate_bp                        INTEGER NOT NULL DEFAULT 0,
            inter_state                    INTEGER NOT NULL DEFAULT 0,
            pos_state_code                 TEXT        NULL,
            advance_tax_paisa              INTEGER NOT NULL DEFAULT 0,
            adjusted_against_invoice_vid   TEXT        NULL REFERENCES vouchers(id),
            refund_voucher_id              TEXT        NULL REFERENCES vouchers(id)
        );
        CREATE INDEX ix_gst_advance_receipts_company ON gst_advance_receipts(company_id);

        ALTER TABLE stock_items ADD COLUMN reverse_charge_applicable INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE stock_items ADD COLUMN gta_forward_charge        INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE stock_items ADD COLUMN rcm_category_id           TEXT        NULL;

        ALTER TABLE ledgers ADD COLUMN sp_reverse_charge_applicable INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN sp_gta_forward_charge        INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN sp_rcm_category_id           TEXT        NULL;
        ALTER TABLE ledgers ADD COLUMN party_is_promoter            INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN party_is_body_corporate      INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN gst_class_reverse_charge     INTEGER NOT NULL DEFAULT 0;

        ALTER TABLE entry_lines ADD COLUMN gst_is_reverse_charge     INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE entry_lines ADD COLUMN gst_rcm_scheme            INTEGER     NULL;

        ALTER TABLE voucher_types ADD COLUMN is_rcm_payment_voucher  INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>
    /// v39 → v40 (Phase 9 slice 3; Composition scheme): additive — two ALTER-added columns on <c>companies</c>
    /// (<c>composition_sub_type</c>, <c>composition_opt_in_date</c>), <b>no new table</b> (CMP-08 / GSTR-4 are recomputed
    /// projections, not persisted data). Run inside a transaction that bumps <c>schema_version</c> to 40. <b>No row
    /// rewrites, no data backfill</b>: an existing v39 database keeps every row untouched and the two new columns default
    /// NULL, so a company that is not a composition dealer serialises byte-identically to a v39 company (ER-13). Both
    /// column definitions are byte-identical to their counterparts in <see cref="CreateV1"/> (the migration-equivalence
    /// test enforces this). A fresh DB is stamped straight to v40 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV39ToV40 = """
        ALTER TABLE companies ADD COLUMN composition_sub_type    INTEGER NULL;
        ALTER TABLE companies ADD COLUMN composition_opt_in_date TEXT    NULL;
        """;

    /// <summary>
    /// v40 → v41 (Phase 9 slice 4a; e-Invoice core): additive — one new table (<c>einvoice_records</c> + its index) and
    /// the e-invoice / B2C-QR / connector-mode config columns on <c>companies</c>, plus the four <c>nic_*_enc</c>
    /// protected-credential BLOB columns (ER-16). Run inside a transaction that bumps <c>schema_version</c> to 41.
    /// <b>No row rewrites, no data backfill</b>: an existing v40 database keeps every row untouched, the new table starts
    /// empty and the new columns default 0/NULL/threshold, so an e-invoicing-off company serialises byte-identically to a
    /// v40 company (ER-13). The <c>nic_*_enc</c> columns are the ONLY secret-bearing storage and are written exclusively
    /// by the credential store — the pure company INSERT/SELECT leaves them out and never reads them into
    /// <c>GstConfig</c>. Each added table / column / index is byte-identical to its counterpart in <see cref="CreateV1"/>
    /// (the migration-equivalence test enforces this — note the two AATO defaults, ₹5 cr = 5,000,000,000 and ₹500 cr =
    /// 500,000,000,000 paisa, pinned identically in both sites). A fresh DB is stamped straight to v41 via
    /// <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV40ToV41 = """
        CREATE TABLE einvoice_records (
            id                    TEXT    NOT NULL PRIMARY KEY,
            company_id            TEXT    NOT NULL REFERENCES companies(id),
            source_voucher_id     TEXT    NOT NULL REFERENCES vouchers(id),
            document_number_upper TEXT    NOT NULL,
            status                INTEGER NOT NULL DEFAULT 1,
            irn                   TEXT        NULL,
            ack_no                TEXT        NULL,
            ack_date              TEXT        NULL,
            signed_qr             TEXT        NULL,
            signed_json           BLOB        NULL,
            cancelled_on          TEXT        NULL,
            cancel_reason_code    TEXT        NULL,
            error_code            TEXT        NULL,
            error_message         TEXT        NULL
        );
        CREATE INDEX ix_einvoice_records_company ON einvoice_records(company_id);

        -- companies: e-invoice config (non-secret)
        ALTER TABLE companies ADD COLUMN einvoicing_enabled              INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN einvoice_applicable_from        TEXT        NULL;
        ALTER TABLE companies ADD COLUMN einvoice_aato_threshold_paisa   INTEGER NOT NULL DEFAULT 5000000000;
        ALTER TABLE companies ADD COLUMN einvoice_applicability_override INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN einvoice_exemption_classes      INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN einvoice_reporting_age_applies  INTEGER NOT NULL DEFAULT 0;
        -- companies: connector mode (non-secret)
        ALTER TABLE companies ADD COLUMN gst_connector_mode              INTEGER NOT NULL DEFAULT 0;
        -- companies: B2C dynamic QR config (non-secret)
        ALTER TABLE companies ADD COLUMN b2c_dynamic_qr_enabled          INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN b2c_qr_aato_threshold_paisa     INTEGER NOT NULL DEFAULT 500000000000;
        ALTER TABLE companies ADD COLUMN b2c_qr_upi_id                   TEXT        NULL;
        ALTER TABLE companies ADD COLUMN b2c_qr_payee_name               TEXT        NULL;
        -- companies: NIC live-path creds — PROTECTED-AT-REST ciphertext BLOBs, NEVER plaintext, NEVER exported (ER-16)
        ALTER TABLE companies ADD COLUMN nic_client_id_enc               BLOB        NULL;
        ALTER TABLE companies ADD COLUMN nic_client_secret_enc           BLOB        NULL;
        ALTER TABLE companies ADD COLUMN nic_api_username_enc           BLOB        NULL;
        ALTER TABLE companies ADD COLUMN nic_api_password_enc            BLOB        NULL;
        """;

    /// <summary>
    /// v41 → v42 (Phase 9 slice 5; e-Way Bill core): additive — two new tables (<c>eway_bills</c> + its index and
    /// <c>eway_state_thresholds</c> + its index) and the five non-secret e-Way config columns on <c>companies</c>. Run
    /// inside a transaction that bumps <c>schema_version</c> to 42. <b>No row rewrites, no data backfill</b>: an existing
    /// v41 database keeps every row untouched, the new tables start empty and the new columns default
    /// 0/NULL/5,000,000/0/1, so an e-Way-off company serialises byte-identically to a v41 company (ER-13). The live NIC
    /// path REUSES the shared <c>gst_connector_mode</c> + <c>nic_*_enc</c> columns from v41 — <b>no new secret column is
    /// added</b>. Each added table / column / index is byte-identical to its counterpart in <see cref="CreateV1"/> (the
    /// migration-equivalence test enforces this — note <c>eway_threshold_paisa</c> defaults 5,000,000 = ₹50,000, pinned
    /// identically in both sites). A fresh DB is stamped straight to v42 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV41ToV42 = """
        CREATE TABLE eway_bills (
            id                      TEXT    NOT NULL PRIMARY KEY,
            company_id              TEXT    NOT NULL REFERENCES companies(id),
            source_voucher_id       TEXT    NOT NULL REFERENCES vouchers(id),
            document_number_upper   TEXT    NOT NULL,
            status                  INTEGER NOT NULL DEFAULT 1,
            supply_type             TEXT        NULL,
            sub_supply_type         TEXT        NULL,
            doc_type                TEXT        NULL,
            consignment_value_paisa INTEGER NOT NULL DEFAULT 0,
            transporter_id          TEXT        NULL,
            trans_mode              INTEGER     NULL,
            vehicle_number          TEXT        NULL,
            distance_km             INTEGER NOT NULL DEFAULT 0,
            transport_doc_no        TEXT        NULL,
            ship_from_state_code    TEXT        NULL,
            ship_to_state_code      TEXT        NULL,
            is_odc                  INTEGER NOT NULL DEFAULT 0,
            ship_to_gstin           TEXT        NULL,
            closure_requested       INTEGER NOT NULL DEFAULT 0,
            closed_on               TEXT        NULL,
            ewb_number              TEXT        NULL,
            generated_at            TEXT        NULL,
            valid_upto              TEXT        NULL,
            cancelled_on            TEXT        NULL,
            cancel_reason_code      TEXT        NULL,
            error_code              TEXT        NULL,
            error_message           TEXT        NULL
        );
        CREATE INDEX ix_eway_bills_company ON eway_bills(company_id);

        CREATE TABLE eway_state_thresholds (
            id               TEXT    NOT NULL PRIMARY KEY,
            company_id       TEXT    NOT NULL REFERENCES companies(id),
            state_code       TEXT    NOT NULL,
            txn_type         INTEGER NOT NULL DEFAULT 0,
            threshold_paisa  INTEGER NOT NULL
        );
        CREATE INDEX ix_eway_state_thresholds_company ON eway_state_thresholds(company_id);

        -- companies: e-Way Bill config (non-secret)
        ALTER TABLE companies ADD COLUMN eway_bill_enabled               INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN eway_applicable_from            TEXT        NULL;
        ALTER TABLE companies ADD COLUMN eway_threshold_paisa            INTEGER NOT NULL DEFAULT 5000000;
        ALTER TABLE companies ADD COLUMN eway_consignment_basis          INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN eway_intrastate_applicable      INTEGER NOT NULL DEFAULT 1;
        """;

    /// <summary>
    /// v42 → v43 (Phase 9 slice 6; GSTR-2A/2B import + reconciliation + IMS + §17(5) seam): additive — four new tables
    /// (<c>gstr2b_snapshots</c>, <c>gstr2b_lines</c>, <c>ims_status</c>, <c>gstr2b_recon</c>) + their company-scoped
    /// indexes, two §17(5) ALTER-added columns each on <c>stock_items</c> and <c>ledgers</c>, and the two GSTR-2B
    /// reconciliation-tolerance columns on <c>companies</c> (<c>recon_value_tolerance_paisa</c> +
    /// <c>recon_date_window_days</c>, both DEFAULT 0 = exact-match) — run inside a transaction that bumps
    /// <c>schema_version</c> to 43. <b>No row rewrites, no data backfill</b>: an existing v42 database keeps every row
    /// untouched, the new tables start empty and the new columns default 0/0 (Eligible/None, exact-match tolerance), so
    /// a company that never imports 2B nor sets a §17(5) flag serialises byte-identically to a v42 company (ER-13). The
    /// <c>ims_status</c> table + the §17(5) columns stay unused until the S6b IMS/ITC-gate engines (only their schema
    /// lands now). Each added table / column / index is byte-identical to its counterpart in <see cref="CreateV1"/> (the
    /// migration-equivalence test enforces this). A fresh DB is stamped straight to v43 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV42ToV43 = """
        CREATE TABLE gstr2b_snapshots (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            statement_type         INTEGER NOT NULL DEFAULT 0,
            return_period          TEXT    NOT NULL,
            recipient_gstin        TEXT    NOT NULL,
            generated_on           TEXT        NULL,
            source_file_hash       TEXT    NOT NULL,
            imported_at            TEXT    NOT NULL,
            summary_igst_paisa     INTEGER NOT NULL DEFAULT 0,
            summary_cgst_paisa     INTEGER NOT NULL DEFAULT 0,
            summary_sgst_paisa     INTEGER NOT NULL DEFAULT 0,
            summary_cess_paisa     INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_gstr2b_snapshots_company ON gstr2b_snapshots(company_id);

        CREATE TABLE gstr2b_lines (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            snapshot_id            TEXT    NOT NULL REFERENCES gstr2b_snapshots(id),
            supplier_gstin         TEXT    NOT NULL,
            supplier_trade_name    TEXT        NULL,
            doc_type               INTEGER NOT NULL,
            doc_number             TEXT    NOT NULL,
            doc_number_norm        TEXT        NULL,
            doc_date               TEXT    NOT NULL,
            pos_state_code         TEXT        NULL,
            taxable_value_paisa    INTEGER NOT NULL DEFAULT 0,
            igst_paisa             INTEGER NOT NULL DEFAULT 0,
            cgst_paisa             INTEGER NOT NULL DEFAULT 0,
            sgst_paisa             INTEGER NOT NULL DEFAULT 0,
            cess_paisa             INTEGER NOT NULL DEFAULT 0,
            itc_available          INTEGER NOT NULL DEFAULT 1,
            itc_unavailable_reason TEXT        NULL,
            reverse_charge         INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_gstr2b_lines_company ON gstr2b_lines(company_id);
        CREATE INDEX ix_gstr2b_lines_snapshot ON gstr2b_lines(snapshot_id);

        CREATE TABLE ims_status (
            id                      TEXT    NOT NULL PRIMARY KEY,
            company_id              TEXT    NOT NULL REFERENCES companies(id),
            line_id                 TEXT    NOT NULL REFERENCES gstr2b_lines(id),
            action                  INTEGER NOT NULL DEFAULT 0,
            remarks                 TEXT        NULL,
            declared_reversal_paisa INTEGER     NULL,
            no_reversal_declared    INTEGER NOT NULL DEFAULT 0,
            acted_on                TEXT        NULL
        );
        CREATE INDEX ix_ims_status_company ON ims_status(company_id);
        CREATE INDEX ix_ims_status_line ON ims_status(line_id);

        CREATE TABLE gstr2b_recon (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            line_id                TEXT    NOT NULL REFERENCES gstr2b_lines(id),
            bucket                 INTEGER NOT NULL,
            matched_voucher_id     TEXT        NULL REFERENCES vouchers(id),
            taxable_variance_paisa INTEGER NOT NULL DEFAULT 0,
            tax_variance_paisa     INTEGER NOT NULL DEFAULT 0,
            match_pinned           INTEGER NOT NULL DEFAULT 0,
            reconciled_at          TEXT        NULL
        );
        CREATE INDEX ix_gstr2b_recon_company ON gstr2b_recon(company_id);
        CREATE INDEX ix_gstr2b_recon_line ON gstr2b_recon(line_id);

        ALTER TABLE stock_items ADD COLUMN itc_eligibility         INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE stock_items ADD COLUMN blocked_credit_category INTEGER NOT NULL DEFAULT 0;

        ALTER TABLE ledgers ADD COLUMN itc_eligibility         INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN blocked_credit_category INTEGER NOT NULL DEFAULT 0;

        ALTER TABLE companies ADD COLUMN recon_value_tolerance_paisa INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN recon_date_window_days      INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>
    /// v43 → v44 (Phase 9 slice 7; electronic ledgers + Rule-88A set-off + GST payment PMT-06/DRC-03 + ITC-reversal
    /// seam): additive — four new tables (<c>gst_setoff_lines</c> with the CGST↔SGST cross-head + cess CHECKs,
    /// <c>itc_reversals</c> with the UNIQUE idempotency key, <c>gst_challans</c>, <c>gst_drc03</c>) + their
    /// company-scoped indexes, plus one ALTER-added column each on <c>entry_lines</c> (<c>gst_adjustment_kind</c>,
    /// NULL) and <c>voucher_types</c> (<c>is_gst_stat_adjustment</c>, DEFAULT 0) — run inside a transaction that bumps
    /// <c>schema_version</c> to 44. <b>No row rewrites, no data backfill</b>: an existing v43 database keeps every row
    /// untouched, the new tables start empty and the new columns default NULL/0, so a company that never sets off /
    /// pays / reverses serialises byte-identically to a v43 company (ER-13). The <c>itc_reversals</c> table stays unused
    /// until the S7b reversal engine (only its schema lands now). Each added table / column / index is byte-identical to
    /// its counterpart in <see cref="CreateV1"/> (the migration-equivalence test enforces this). A fresh DB is stamped
    /// straight to v44 via <see cref="CreateV1"/>.
    /// </summary>
    public const string MigrateV43ToV44 = """
        CREATE TABLE gst_setoff_lines (
            id             TEXT    NOT NULL PRIMARY KEY,
            company_id     TEXT    NOT NULL REFERENCES companies(id),
            voucher_id     TEXT    NOT NULL REFERENCES vouchers(id),
            period         TEXT    NOT NULL,
            credit_head    INTEGER NOT NULL,
            liability_head INTEGER NOT NULL,
            is_cash        INTEGER NOT NULL DEFAULT 0,
            amount_paisa   INTEGER NOT NULL,
            CHECK (NOT (credit_head = 0 AND liability_head = 1)),
            CHECK (NOT (credit_head = 1 AND liability_head = 0)),
            CHECK ((credit_head = 3) = (liability_head = 3))
        );
        CREATE INDEX ix_gst_setoff_lines_company ON gst_setoff_lines(company_id);
        CREATE INDEX ix_gst_setoff_lines_voucher ON gst_setoff_lines(voucher_id);

        CREATE TABLE itc_reversals (
            id                  TEXT    NOT NULL PRIMARY KEY,
            company_id          TEXT    NOT NULL REFERENCES companies(id),
            rule                INTEGER NOT NULL,
            period              TEXT    NOT NULL,
            cgst_paisa          INTEGER NOT NULL DEFAULT 0,
            sgst_paisa          INTEGER NOT NULL DEFAULT 0,
            igst_paisa          INTEGER NOT NULL DEFAULT 0,
            cess_paisa          INTEGER NOT NULL DEFAULT 0,
            d1_basis_paisa      INTEGER     NULL,
            d2_basis_paisa      INTEGER     NULL,
            source_voucher_id   TEXT        NULL REFERENCES vouchers(id),
            source_line_id      TEXT        NULL REFERENCES gstr2b_lines(id),
            reversal_voucher_id TEXT    NOT NULL REFERENCES vouchers(id),
            reclaim_of_id       TEXT        NULL REFERENCES itc_reversals(id),
            drc03_id            TEXT        NULL REFERENCES gst_drc03(id),
            table4b_bucket      INTEGER NOT NULL DEFAULT 0,
            created_at          TEXT    NOT NULL
        );
        CREATE UNIQUE INDEX ux_itc_reversals_key ON itc_reversals(company_id, rule, period, source_voucher_id, source_line_id);
        CREATE INDEX ix_itc_reversals_company ON itc_reversals(company_id);

        CREATE TABLE gst_challans (
            id            TEXT    NOT NULL PRIMARY KEY,
            company_id    TEXT    NOT NULL REFERENCES companies(id),
            cpin          TEXT        NULL,
            cin           TEXT        NULL,
            brn           TEXT        NULL,
            deposit_date  TEXT    NOT NULL,
            major_head    INTEGER NOT NULL,
            minor_head    INTEGER NOT NULL,
            amount_paisa  INTEGER NOT NULL,
            voucher_id    TEXT    NOT NULL REFERENCES vouchers(id),
            interest_flag INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_gst_challans_company ON gst_challans(company_id);

        CREATE TABLE gst_drc03 (
            id                TEXT    NOT NULL PRIMARY KEY,
            company_id        TEXT    NOT NULL REFERENCES companies(id),
            drc03_ref         TEXT        NULL,
            cause             TEXT    NOT NULL,
            period            TEXT    NOT NULL,
            cgst_paisa        INTEGER NOT NULL DEFAULT 0,
            sgst_paisa        INTEGER NOT NULL DEFAULT 0,
            igst_paisa        INTEGER NOT NULL DEFAULT 0,
            cess_paisa        INTEGER NOT NULL DEFAULT 0,
            interest_paisa    INTEGER NOT NULL DEFAULT 0,
            drc03a_demand_ref TEXT        NULL,
            voucher_id        TEXT        NULL REFERENCES vouchers(id),
            created_at        TEXT    NOT NULL
        );
        CREATE INDEX ix_gst_drc03_company ON gst_drc03(company_id);

        ALTER TABLE entry_lines   ADD COLUMN gst_adjustment_kind    INTEGER     NULL;
        ALTER TABLE voucher_types ADD COLUMN is_gst_stat_adjustment INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>
    /// v44 → v45 (Phase 10.5 slice 7; WI-4 party <b>Mailing Details</b>): additive — four nullable TEXT columns on
    /// <c>ledgers</c> (<c>mailing_name</c>, <c>mailing_address</c>, <c>mailing_country</c>, <c>mailing_pincode</c>),
    /// run inside a transaction that bumps <c>schema_version</c> to 45. <b>No row rewrites, no data backfill</b>:
    /// every existing v44 ledger keeps its rows untouched and the new columns read NULL, so a company whose parties
    /// carry no mailing details persists and serialises byte-identically to a v44 company (ER-13).
    ///
    /// <para><b>There is deliberately no <c>mailing_state</c> column.</b> A party's State/UT already exists exactly
    /// once, as <c>party_gst_state</c>, and it is the GST place-of-supply driver (CGST+SGST vs IGST). A second,
    /// independently-stored mailing State could contradict it and silently produce the wrong tax head, so the
    /// mailing screen's State field reads and writes that same column via <c>Ledger.MailingStateCode</c>. Adding a
    /// <c>mailing_state</c> column here would reintroduce exactly the divergence this design removes.</para>
    ///
    /// <para>Each added column is byte-identical to its counterpart in <see cref="CreateV1"/> — the
    /// migration-equivalence test enforces that. A fresh DB is stamped straight to v45 via <see cref="CreateV1"/>.</para>
    /// </summary>
    public const string MigrateV44ToV45 = """
        ALTER TABLE ledgers ADD COLUMN mailing_name    TEXT NULL;
        ALTER TABLE ledgers ADD COLUMN mailing_address TEXT NULL;
        ALTER TABLE ledgers ADD COLUMN mailing_country TEXT NULL;
        ALTER TABLE ledgers ADD COLUMN mailing_pincode TEXT NULL;
        """;

    /// <summary>The four <c>ledgers</c> columns v45 adds — the exact set <see cref="MigrateV44ToV45"/> creates and
    /// <see cref="DowngradeV45ToV44"/> removes. Named once so the two can never disagree.</summary>
    public static readonly IReadOnlyList<string> V45MailingColumns =
        new[] { "mailing_name", "mailing_address", "mailing_country", "mailing_pincode" };

    /// <summary>
    /// v45 → v46 (Phase 10.5; WI-10 <b>Gap 2</b> — the <b>item-invoice line unit</b>): additive — one nullable TEXT
    /// column on <c>voucher_inventory_lines</c> (<c>unit_id</c>, referencing <c>units(id)</c>), run inside a
    /// transaction that bumps <c>schema_version</c> to 46. <b>No row rewrites, no data backfill</b>: every existing
    /// v45 item line keeps its row untouched and reads <c>unit_id</c> NULL, which means "already in the stock item's
    /// own base unit" — precisely how every pre-v46 line was interpreted — so a company with no unit-carrying line
    /// persists and serialises byte-identically to a v45 company (ER-13).
    ///
    /// <para><b>Why a new column and not <c>inventory_allocations.unit_id</c>.</b> That column exists (since v10) and
    /// carries the unit for a PURE-STOCK line, but an item-invoice line lives in a different table —
    /// <c>voucher_inventory_lines</c>, hung off the accounting <c>vouchers</c> row — and has no spare column to
    /// repurpose. This is the whole reason the slice needs a version bump at all.</para>
    ///
    /// <para><b>What the column means for money.</b> The quantity columns AND <c>rate_paisa</c> are all stated per
    /// this unit, so <c>quantity × rate</c> remains the line's value with no conversion ("2 Doz @ ₹10" = ₹20). Only a
    /// reader that normalises the quantity to the item's base unit (24 Nos) must divide the rate by the same factor.
    /// See <c>VoucherInventoryLine.UnitId</c> for the stated risk class.</para>
    ///
    /// <para>The added column is byte-identical to its counterpart in <see cref="CreateV1"/> — the
    /// migration-equivalence test enforces that. A fresh DB is stamped straight to v46 via <see cref="CreateV1"/>.</para>
    /// </summary>
    public const string MigrateV45ToV46 = """
        ALTER TABLE voucher_inventory_lines ADD COLUMN unit_id TEXT NULL REFERENCES units(id);
        """;

    /// <summary>The single <c>voucher_inventory_lines</c> column v46 adds — the exact set
    /// <see cref="MigrateV45ToV46"/> creates and <c>SchemaDowngrade.V46ToV45</c> removes. Named once so the two can
    /// never disagree.</summary>
    public static readonly IReadOnlyList<string> V46ItemLineUnitColumns = new[] { "unit_id" };

    /// <summary>
    /// v46 → v47 (voucher-numbering S3; numbering-design-v2 §6 — the per-type <b>numbering config</b>): additive —
    /// three columns on <c>voucher_types</c> (<c>prevent_duplicate</c>, <c>number_width</c>,
    /// <c>prefill_with_zero</c>, all <c>INTEGER NOT NULL DEFAULT 0</c>) plus two date-keyed affix child tables
    /// (<c>voucher_type_prefix</c>, <c>voucher_type_suffix</c>) and their by-type indexes, run inside a transaction
    /// that bumps <c>schema_version</c> to 47. <b>No row rewrites, no data backfill</b>: every existing v46 voucher
    /// type reads the three <c>DEFAULT 0</c> columns and the two tables start empty, so a company that never
    /// configures numbering persists and serialises byte-identically to a v46 company (ER-13).
    ///
    /// <para>The three <c>ALTER … ADD COLUMN … DEFAULT 0</c> and the two <c>CREATE TABLE</c> / <c>CREATE INDEX</c>
    /// statements are byte-identical to their counterparts in <see cref="CreateV1"/> — the migration-equivalence
    /// test compares <c>PRAGMA table_info</c> (name/type/notnull/<b>default</b>/pk) and normalised index SQL, so
    /// the <c>DEFAULT 0</c> literals and the index definitions MUST match on both sides. A fresh DB is stamped
    /// straight to v47 via <see cref="CreateV1"/>.</para>
    /// </summary>
    public const string MigrateV46ToV47 = """
        ALTER TABLE voucher_types ADD COLUMN prevent_duplicate  INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE voucher_types ADD COLUMN number_width       INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE voucher_types ADD COLUMN prefill_with_zero  INTEGER NOT NULL DEFAULT 0;

        CREATE TABLE voucher_type_prefix (
            id              TEXT NOT NULL PRIMARY KEY,
            voucher_type_id TEXT NOT NULL REFERENCES voucher_types(id),
            applicable_from TEXT NOT NULL,      -- ISO yyyy-MM-dd
            particulars     TEXT NOT NULL       -- separators included; may be ""
        );

        CREATE TABLE voucher_type_suffix (
            id              TEXT NOT NULL PRIMARY KEY,
            voucher_type_id TEXT NOT NULL REFERENCES voucher_types(id),
            applicable_from TEXT NOT NULL,
            particulars     TEXT NOT NULL
        );

        CREATE INDEX ix_vt_prefix_type ON voucher_type_prefix(voucher_type_id);
        CREATE INDEX ix_vt_suffix_type ON voucher_type_suffix(voucher_type_id);
        """;

    /// <summary>The three <c>voucher_types</c> columns v47 adds — the exact set <see cref="MigrateV46ToV47"/>
    /// creates and <c>SchemaDowngrade.V47ToV46</c> removes. Named once so the two can never disagree.</summary>
    public static readonly IReadOnlyList<string> V47NumberingColumns =
        new[] { "prevent_duplicate", "number_width", "prefill_with_zero" };

    /// <summary>
    /// v47 → v48 (voucher-numbering S5; numbering-design-v2 §8 — the <b>counterparty captured field</b>): additive —
    /// two nullable columns on <c>vouchers</c> (<c>reference_no</c> TEXT NULL, <c>reference_date</c> TEXT NULL, ISO
    /// yyyy-MM-dd) that hold the OTHER party's document number/date ("Supplier Invoice No." on a Purchase, "Reference
    /// No." on a Sales). This is a DISTINCT field from the GST credit/debit-note-only <c>original_invoice_number</c>
    /// on <c>gst_cdn_links</c> (which references OUR earlier invoice). Run inside a transaction that bumps
    /// <c>schema_version</c> to 48. <b>No row rewrites, no data backfill</b>: every existing v47 voucher reads the two
    /// NULL columns, so a company with no captured reference persists and serialises byte-identically to a v47
    /// company (ER-13).
    ///
    /// <para>The two <c>ALTER … ADD COLUMN … TEXT NULL</c> statements are byte-identical to their counterparts in
    /// <see cref="CreateV1"/> — the migration-equivalence test compares <c>PRAGMA table_info</c>
    /// (name/type/notnull/default/pk), so the <c>TEXT</c>/nullable contract MUST match on both sides. A fresh DB is
    /// stamped straight to v48 via <see cref="CreateV1"/>.</para>
    /// </summary>
    public const string MigrateV47ToV48 = """
        ALTER TABLE vouchers ADD COLUMN reference_no   TEXT NULL;
        ALTER TABLE vouchers ADD COLUMN reference_date TEXT NULL;
        """;

    /// <summary>The two <c>vouchers</c> columns v48 adds — the exact set <see cref="MigrateV47ToV48"/> creates and
    /// <c>SchemaDowngrade.V48ToV47</c> removes. Named once so the two can never disagree.</summary>
    public static readonly IReadOnlyList<string> V48ReferenceColumns =
        new[] { "reference_no", "reference_date" };

    /// <summary>
    /// v48 → v49 (the <b>accounting-invoice flag</b>): additive — one <c>is_accounting_invoice INTEGER NOT NULL
    /// DEFAULT 0</c> column on <c>vouchers</c> recording that the voucher was posted from the <b>Accounting Invoice</b>
    /// (service-invoice) entry mode. The printed document type then rests on a persisted FACT instead of an inference
    /// from the posted GST legs: a zero-rated (LUT/export, 0%) or wholly-exempt service invoice posts no tax leg at all
    /// yet is still a valid Rule-46 tax invoice, and a hand-keyed As-Voucher sale is excluded structurally (flag = 0)
    /// rather than by "no other path happens to stamp <c>GstLineTax</c> today".
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 49. <b>No row rewrites, no data backfill</b>:
    /// every existing v48 voucher reads the DEFAULT 0 — "not an accounting invoice" — which is exactly how v48 treated
    /// every row, so an existing company prints and serialises byte-identically (ER-13).</para>
    ///
    /// <para>The <c>ALTER … ADD COLUMN</c> is byte-identical to its counterpart in <see cref="CreateV1"/> — the
    /// migration-equivalence test compares <c>PRAGMA table_info</c> (name/type/notnull/default/pk), so the
    /// <c>INTEGER</c>/NOT NULL/<c>DEFAULT 0</c> contract MUST match on both sides. A fresh DB is stamped straight to
    /// v49 via <see cref="CreateV1"/>.</para>
    /// </summary>
    public const string MigrateV48ToV49 = """
        ALTER TABLE vouchers ADD COLUMN is_accounting_invoice INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>The single <c>vouchers</c> column v49 adds — the exact set <see cref="MigrateV48ToV49"/> creates and
    /// <c>SchemaDowngrade.V49ToV48</c> removes. Named once so the two can never disagree.</summary>
    public static readonly IReadOnlyList<string> V49AccountingInvoiceColumns =
        new[] { "is_accounting_invoice" };

    /// <summary>
    /// v49 → v50 (plan.md NS-4 — the <b>negative-stock warning toggle</b>): additive — one
    /// <c>warn_on_negative_stock INTEGER NOT NULL DEFAULT 1</c> column on <c>companies</c>, recording the
    /// company-level "Warn on Negative Stock Balance" setting. The setting is <b>advisory only</b>: negative stock
    /// itself is always permitted (NS-3 turned the posting guard into a non-throwing detector), and this flag decides
    /// nothing more than whether the operator is told.
    ///
    /// <para>⚠️ <b>THE DEFAULT-TRUE ASYMMETRY — the reason this migration is not boilerplate.</b> Every other flag
    /// column in this schema is <c>DEFAULT 0</c>, so "the column is absent" and "the flag is off" mean the same thing
    /// and a read path that forgets the column still produces the right answer. This column is <c>DEFAULT 1</c>, so
    /// they mean OPPOSITE things. <c>ALTER TABLE … ADD COLUMN … NOT NULL DEFAULT 1</c> back-fills every existing v49
    /// row with 1, which is the intended upgrade behaviour: a book that predates the setting gets warnings ON,
    /// matching the reference application's own default and matching a fresh company. A migration that used
    /// <c>DEFAULT 0</c>, or a loader that read a missing value as <c>default(bool)</c>, would silently disable
    /// warnings on every upgraded book — invisible until someone oversells. The same asymmetry binds the canonical
    /// XML attribute read, the JSON DTO's property initialiser and the downgrade round-trip; all four paths are
    /// pinned by tests.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 50. <b>No row rewrites</b> beyond the
    /// column's own default back-fill; no new tables, no indexes. The <c>ALTER … ADD COLUMN</c> is byte-identical to
    /// its counterpart in <see cref="CreateV1"/> — the migration-equivalence test compares <c>PRAGMA table_info</c>
    /// (name/type/notnull/<b>default</b>/pk), so the <c>INTEGER</c>/NOT NULL/<c>DEFAULT 1</c> contract MUST match on
    /// both sides.</para>
    /// </summary>
    public const string MigrateV49ToV50 = """
        ALTER TABLE companies ADD COLUMN warn_on_negative_stock INTEGER NOT NULL DEFAULT 1;
        """;

    /// <summary>The single <c>companies</c> column v50 adds — the exact set <see cref="MigrateV49ToV50"/> creates and
    /// <c>SchemaDowngrade.V50ToV49</c> removes. Named once so the two can never disagree.</summary>
    public static readonly IReadOnlyList<string> V50NegativeStockColumns =
        new[] { "warn_on_negative_stock" };

    /// <summary>
    /// v50 → v51 (plan.md Phase 10.10 WF-1 / register IV-1 — the <b>GST five-level hierarchy masters</b>): additive —
    /// a four-column <c>MasterGstDetails</c> block on <c>groups</c> and on <c>stock_groups</c>, the same four columns
    /// (prefixed <c>gst_default_</c>) on <c>companies</c>, and the reference application's <b>two</b> independent
    /// source-order options <c>gst_source_of_hsn_sac</c> / <c>gst_source_of_rate</c>. Fourteen columns, no new tables,
    /// no indexes.
    ///
    /// <para>⚠️ <b>THE FRESH/UPGRADED SPLIT — the reason this migration is not boilerplate, and the reason the
    /// back-fill is a statement rather than a <c>DEFAULT</c>.</b> The two source-order columns must hold DIFFERENT
    /// values on the two paths:</para>
    /// <list type="bullet">
    /// <item>A <b>fresh</b> database gets <c>0</c> = <c>GstDetailSource.LedgerFirst</c> — the reference
    /// application's shipped order (Ledger → Group → Stock Item → Stock Group → Company).</item>
    /// <item>An <b>upgraded</b> book gets <c>1</c> = <c>GstDetailSource.StockItemFirst</c>, because that is what this
    /// application has always resolved (item → ledger). Back-filling the shipped order instead would silently change
    /// the rate on the next invoice of every existing customer (R12 decision 1).</item>
    /// </list>
    /// <para>The <c>DEFAULT</c> literal cannot carry that, for a mechanical reason: the migration-equivalence test
    /// compares <c>PRAGMA table_info</c> <b>including the default</b>, so a <c>DEFAULT 1</c> here against
    /// <c>DEFAULT 0</c> in <see cref="CreateV1"/> is an immediate divergence. The back-fill is therefore an explicit
    /// <c>UPDATE</c> over the rows that already exist. It is safe precisely because it runs only on the migration
    /// path: <see cref="CreateV1"/> stamps a fresh database before any company row exists, so no fresh company can
    /// ever be caught by it.</para>
    ///
    /// <para><b>The twelve master-GST columns are all NULLABLE with no default</b>, and <c>gst_taxability</c> /
    /// <c>gst_default_taxability</c> being NULL is the marker for "this master carries no GST block" — the same
    /// marker <c>stock_items.gst_taxability</c> and <c>ledgers.sp_gst_taxability</c> have used since v13. Every
    /// pre-v51 group, stock group and company therefore reads "no block", which is exactly what it had, so no rate
    /// resolution anywhere changes and no row is rewritten.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 51. Each <c>ALTER … ADD COLUMN</c> is
    /// byte-identical to its counterpart in <see cref="CreateV1"/>. The transaction is real and was measured:
    /// pre-creating one column so the sixth <c>ALTER</c> fails leaves <c>schema_version</c> at 50 with the five
    /// earlier <c>ALTER</c>s rolled back, so a crashed upgrade cannot leave the half-migrated shape.</para>
    ///
    /// <para>🔴 <b>THE BACK-FILL DOES NOT DEFEND ITSELF — owed-review lens 1 finding 1.</b> Writing <c>1</c> here is
    /// only half the guarantee; the value also has to survive the ordinary save path. It did not: the two columns
    /// are carried in memory on <c>GstConfig</c>, which <c>SqliteCompanyStore</c> builds only for
    /// <c>gst_enabled = 1</c>, so on a migrated book with GST OFF the next whole-company save re-INSERTed
    /// <c>LedgerFirst</c> over this <c>UPDATE</c>. Measured before the fix: stored <c>1|1</c> → one ordinary save →
    /// <c>0|0</c>. <c>SqliteCompanyStore.ReadStoredSourceOrders</c> now preserves the stored value when the
    /// aggregate carries none; the remaining GST-off → GST-on transition hole is documented on
    /// <c>GstDetailSource</c>. <b>A migration's back-fill is not "done" until the writer that will overwrite it has
    /// been read.</b></para>
    /// </summary>
    public const string MigrateV50ToV51 = """
        ALTER TABLE companies ADD COLUMN gst_source_of_hsn_sac   INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN gst_source_of_rate      INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN gst_default_hsn_sac     TEXT        NULL;
        ALTER TABLE companies ADD COLUMN gst_default_taxability  INTEGER     NULL;
        ALTER TABLE companies ADD COLUMN gst_default_rate_bp     INTEGER     NULL;
        ALTER TABLE companies ADD COLUMN gst_default_supply_type INTEGER     NULL;

        ALTER TABLE groups ADD COLUMN gst_hsn_sac     TEXT        NULL;
        ALTER TABLE groups ADD COLUMN gst_taxability  INTEGER     NULL;
        ALTER TABLE groups ADD COLUMN gst_rate_bp     INTEGER     NULL;
        ALTER TABLE groups ADD COLUMN gst_supply_type INTEGER     NULL;

        ALTER TABLE stock_groups ADD COLUMN gst_hsn_sac     TEXT        NULL;
        ALTER TABLE stock_groups ADD COLUMN gst_taxability  INTEGER     NULL;
        ALTER TABLE stock_groups ADD COLUMN gst_rate_bp     INTEGER     NULL;
        ALTER TABLE stock_groups ADD COLUMN gst_supply_type INTEGER     NULL;

        -- ⚠️ THE BACK-FILL. Every company that already exists keeps resolving item-first (StockItemFirst = 1), which
        -- is what this application did before the hierarchy existed, so no shipped figure moves. This CANNOT be
        -- expressed as the column DEFAULT — that must stay 0 to match CreateV1 — and it is unreachable from a fresh
        -- database, which has no company rows when CreateV1 runs.
        UPDATE companies SET gst_source_of_hsn_sac = 1, gst_source_of_rate = 1;
        """;

    /// <summary>The six <c>companies</c> columns v51 adds — the exact set <see cref="MigrateV50ToV51"/> creates and
    /// <c>SchemaDowngrade.V51ToV50</c> removes. Named once so the two can never disagree.</summary>
    public static readonly IReadOnlyList<string> V51GstHierarchyCompanyColumns =
        new[]
        {
            "gst_source_of_hsn_sac", "gst_source_of_rate",
            "gst_default_hsn_sac", "gst_default_taxability", "gst_default_rate_bp", "gst_default_supply_type",
        };

    /// <summary>The four <c>MasterGstDetails</c> columns v51 adds to <b>both</b> <c>groups</c> and
    /// <c>stock_groups</c> — the exact set <see cref="MigrateV50ToV51"/> creates and <c>SchemaDowngrade.V51ToV50</c>
    /// removes from each. One list, because the two masters carry the identical block by design.</summary>
    public static readonly IReadOnlyList<string> V51GstHierarchyMasterColumns =
        new[] { "gst_hsn_sac", "gst_taxability", "gst_rate_bp", "gst_supply_type" };

    /// <summary>
    /// v51 → v52 (the <b>voucher edit log</b>): creates the <c>voucher_edit_log</c> table and its
    /// <c>ix_voucher_edit_log_company</c> index. <b>Pure CREATE TABLE/INDEX</b> - no <c>ALTER</c>, no new column on
    /// any existing table, no row rewrite anywhere. An existing v51 database keeps every table and every row byte
    /// for byte and simply gains an empty log.
    ///
    /// <para>⚠️ <b>THE BACK-FILL DIRECTION, stated because the last two bumps were each caught by the opposite
    /// mistake.</b> v51's lesson was that a <c>DEFAULT</c> which back-fills to the NEW behaviour silently changes
    /// shipped figures; v50's was that a <c>DEFAULT 0</c> which back-fills to the OLD one silently re-ships a bug.
    /// <b>This migration back-fills NOTHING, in either direction, because it cannot:</b> it adds no column to any
    /// existing table, so there is no <c>DEFAULT</c> literal anywhere in it and no <c>UPDATE</c> statement. The
    /// only "back-fill" is the new table's own emptiness on an upgraded book, and that empty log is the TRUTH -
    /// this application kept no record of past cancellations, deletions or alterations, so there is nothing to
    /// reconstruct and any row written here for a pre-v52 edit would be fabricated. The log therefore begins at
    /// the upgrade, and says so by being empty before it. <b>Zero shipped figures can move</b>: nothing reads this
    /// table to compute anything.</para>
    ///
    /// <para><b>No foreign keys, deliberately - see the comment block on the identical DDL in
    /// <see cref="CreateV1"/>.</b> <c>voucher_id</c> would make a Delete's own log line unstorable, and
    /// <c>company_id</c> would break whole-company <c>Save</c>, which deletes the <c>companies</c> row
    /// mid-transaction and does not own this table.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 52. The DDL is byte-identical to its
    /// counterpart in <see cref="CreateV1"/> - <c>SchemaMigrationEquivalenceTests</c> compares
    /// <c>PRAGMA table_info</c> (name/type/notnull/default/pk) and the <c>sqlite_master</c> index SQL, so the two
    /// copies must not drift.</para>
    /// </summary>
    public const string MigrateV51ToV52 = """
        -- v52 (the VOUCHER EDIT LOG): one row per Cancel / Delete / Alter / memorandum-conversion applied to a
        -- posted voucher. Before this table, Cancel was the only one of the verbs that left ANY evidence (it sets
        -- a flag and the voucher stays on the book); Delete removed the row and Alter overwrote it in place, after
        -- which nothing in the product could tell an auditor the book had been edited.
        --
        -- !! NEITHER `company_id` NOR `voucher_id` IS A FOREIGN KEY, AND BOTH OMISSIONS ARE LOAD-BEARING.
        --   * `voucher_id`: Delete's whole purpose is that the voucher is gone. A REFERENCES vouchers(id) would
        --     make the one entry that matters most - the record of a deletion - the one entry that cannot be
        --     stored. (`company_id` follows `saved_views`, which documents it as "a plain isolation key".)
        --   * `company_id`: this is the second table (after saved_views) that whole-company Save does NOT own.
        --     Save is DELETE-ALL + full re-INSERT, and it deletes the `companies` row itself mid-transaction; a
        --     companies FK would fail on that delete for any book that had ever been edited.
        --
        -- APPEND-ONLY IN THE STORE, not merely by convention: SqliteCompanyStore.DeleteCompanyRows deliberately
        -- does not delete from this table and the writer is INSERT OR IGNORE on `id`, so a save from an aggregate
        -- that never loaded the log cannot erase it and re-saving the same entry is a no-op.
        --
        -- `before_snapshot` is the pre-change voucher serialised by Domain.VoucherSnapshot - the whole object
        -- graph, so the record cannot silently narrow as Voucher gains fields. There is deliberately NO actor /
        -- user / modified_by column: this application has no identity model of any kind, and a column whose only
        -- honest value is "unknown" would invite a fabricated one.
        CREATE TABLE voucher_edit_log (
            id               TEXT    NOT NULL PRIMARY KEY,   -- VoucherEditLogEntry.Id
            company_id       TEXT    NOT NULL,               -- owning company (isolation key; no FK - see above)
            voucher_id       TEXT    NOT NULL,               -- the edited voucher (no FK - Delete removes it)
            verb             INTEGER NOT NULL,               -- VoucherEditVerb ordinal (0 Cancel, 1 Delete, 2 Alter, 3 ConvertMemorandum)
            recorded_at      TEXT    NOT NULL,               -- ISO-8601 round-trip ("o") with offset
            before_snapshot  TEXT    NOT NULL                -- VoucherSnapshot.Of(the pre-change voucher)
        );

        CREATE INDEX ix_voucher_edit_log_company ON voucher_edit_log(company_id);
        """;

    /// <summary>The single table v52 adds - the exact object <see cref="MigrateV51ToV52"/> creates and
    /// <c>SchemaDowngrade.V52ToV51</c> drops. Named once so the two can never disagree.</summary>
    public static readonly IReadOnlyList<string> V52EditLogTables = new[] { "voucher_edit_log" };

    /// <summary>
    /// v52 → v53 (W2-03; census 5.11): the two ATTESTED <b>Voucher Type user flags</b>, added as nullable-by-default
    /// <c>INTEGER NOT NULL DEFAULT 0</c> columns on <c>voucher_types</c>.
    ///
    /// <para><b>R7 — ATTESTED</b> (help.tallysolutions.com voucher-types page, fetched 2026-09-05): <i>"Enable Print
    /// voucher after saving to automatically open the Voucher Printing screen"</i> and <i>"Provide narration for each
    /// ledger in voucher to add narration for individual ledgers"</i>. The column names are ours.</para>
    ///
    /// <para><b>Purely additive, and it back-fills NOTHING.</b> Unlike <see cref="MigrateV50ToV51"/> there is no
    /// <c>UPDATE</c> here and there must not be one: a v52 voucher type had neither flag, so <c>0</c> is not a
    /// convenient default but the literal truth about every existing row. A back-fill to <c>1</c> on
    /// <c>print_after_saving</c> would silently open a print preview after every voucher an existing book accepts.
    /// </para>
    ///
    /// <para>🔴 <b>The two APPENDED <see cref="Ledger.Domain.NumberingMethod"/> ordinals need no DDL and get none.</b>
    /// <c>numbering</c> is already an INTEGER holding the enum ordinal, so <c>AutomaticManualOverride</c> (3) and
    /// <c>MultiUserAuto</c> (4) simply become storable. That is why they had to be APPENDED: renumbering the enum
    /// would have re-interpreted every <c>numbering</c> value in every existing database, with no migration able to
    /// tell which meaning a stored <c>1</c> had.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 53. The two column declarations are
    /// byte-identical to their counterparts in <see cref="CreateV1"/> — <c>SchemaMigrationEquivalenceTests</c>
    /// compares <c>PRAGMA table_info</c> (name/type/notnull/default/pk), so the two copies must not drift.</para>
    /// </summary>
    public const string MigrateV52ToV53 = """
        -- v53 (W2-03; census 5.11): the two ATTESTED Voucher Type user flags. Both default 0 — which is not a
        -- convenience but the truth about every pre-v53 row — and nothing back-fills them.
        ALTER TABLE voucher_types ADD COLUMN print_after_saving                INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE voucher_types ADD COLUMN provide_narration_for_each_ledger INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>The two <c>voucher_types</c> columns v53 adds — the exact set <see cref="MigrateV52ToV53"/> creates
    /// and <c>SchemaDowngrade.V53ToV52</c> drops. Named once so the two can never disagree.</summary>
    public static readonly IReadOnlyList<string> V53VoucherTypeFlagColumns =
        new[] { "print_after_saving", "provide_narration_for_each_ledger" };

    /// <summary>
    /// v53 → v54 (W-F2; census 10.1): <b>Credit Limits</b> on a party ledger — three columns on <c>ledgers</c>.
    ///
    /// <para><b>R7 — ATTESTED</b> (help.tallysolutions.com): <i>"Credit limits can be set for ledgers created under
    /// the groups Sundry Debtors and Sundry Creditors"</i>, with the screen's own captions <b>"Credit Limit"</b>,
    /// <b>"Credit Period"</b>, <b>"Check For Credit Dates During Voucher Entry"</b> and <b>"Override credit limit
    /// using post-dated transactions"</b> (Credit_Limits.htm / Setting_Credit_Limits.htm), corroborated on the
    /// TallyPrime-era receivables page (<c>/manage-receivables-outstanding-tally/</c>), which independently attests
    /// the party credit limit, the save-time error and the credit-days warning. The column names are ours.</para>
    ///
    /// <para>🔴 <b><c>credit_limit_paisa</c> is NULLable with NO default, and that is a correctness decision, not a
    /// style one.</b> <c>NOT NULL DEFAULT 0</c> would declare that every existing party may buy <b>nothing</b>: a
    /// limit of zero is a real and blocking value, so it cannot double as "unset". <c>NULL</c> = no limit, which is
    /// the literal truth about every pre-v54 ledger (ER-13). Paisa, matching <c>opening_balance_paisa</c> and every
    /// other money column.</para>
    ///
    /// <para>The two flags are <c>INTEGER NOT NULL DEFAULT 0</c> and back-fill nothing, exactly as v53's two flags
    /// do — <c>0</c> is what every pre-v54 row was.</para>
    ///
    /// <para>🔴 <b>There is deliberately NO <c>credit_period</c> column.</b> <c>ledgers.default_credit_period</c>
    /// already exists ("days, NULL = none") and is already edited by the Ledger master. The vendor's Multi Ledger
    /// Limit Alteration screen shows Credit Limit · Credit Period · Check For Credit Dates — we already hold the
    /// middle one, and a second stored credit period could contradict the first. This is exactly the trap the
    /// <c>mailing_state</c> note above records. Do not add one.</para>
    ///
    /// <para>No index: every access is by ledger id inside an already-loaded aggregate.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 54. The three declarations are
    /// byte-identical to their counterparts in <see cref="CreateV1"/> — <c>SchemaMigrationEquivalenceTests</c>
    /// compares <c>PRAGMA table_info</c> (name/type/notnull/default/pk), so the two copies must not drift.</para>
    /// </summary>
    public const string MigrateV53ToV54 = """
        -- v54 (W-F2; census 10.1): Credit Limits on a Sundry Debtor / Sundry Creditor ledger. The limit is NULLable
        -- with NO default because 0 is a real, blocking limit and must not double as "unset"; the two flags default
        -- 0, which is the truth about every pre-v54 row. Nothing is back-filled.
        ALTER TABLE ledgers ADD COLUMN credit_limit_paisa               INTEGER     NULL;
        ALTER TABLE ledgers ADD COLUMN check_credit_days_on_entry       INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN override_credit_limit_post_dated INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>The three <c>ledgers</c> columns v54 adds — the exact set <see cref="MigrateV53ToV54"/> creates and
    /// <c>SchemaDowngrade.V54ToV53</c> drops. Named once so the two can never disagree.</summary>
    public static readonly IReadOnlyList<string> V54CreditLimitColumns =
        new[] { "credit_limit_paisa", "check_credit_days_on_entry", "override_credit_limit_post_dated" };

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v55 — the Karnataka Professional-Tax February back-fill. Fingerprint constants first, because the migration
    // SQL, the downgrade and the tests must all speak about the SAME shipped-seed shape or the gate is theatre.
    //
    // 📌 WHY v55 AND NOT THE v54 USER RULING 16 NAMED. Ruling 16 (2026-09-06) assigned v54 to this back-fill, but
    // PR #62 (Credit Limits) had already taken and LANDED v54 on origin/main before the ruling was made. Two
    // migrations cannot share one version number, so the back-fill was renumbered to v55 on merge. Nothing about
    // the back-fill's behaviour, gating or citation changed — only the number and the rung it runs on.
    // 🔴 THE ORDER MATTERS: a v53 book runs 53 → 54 (credit limits, DDL) → 55 (this, data-only). Both effects must
    // be present when it arrives. SqliteCompanyStore's ladder runs them in that order and
    // KarnatakaPtBackfillSchemaTests.A_v53_book_climbs_the_whole_ladder_and_gets_BOTH_v54_and_v55 proves it.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The 2-digit GST state code of Karnataka — the only state <see cref="MigrateV54ToV55"/> touches.
    /// Mirrors <c>ProfessionalTax.Karnataka</c>, which is private to the ledger assembly.</summary>
    public const string V55KarnatakaStateCode = "29";

    /// <summary>The exact <c>month_overrides</c> text the defective Karnataka seed wrote: ₹300 (30,000 paisa) for
    /// month 2. The migration matches this literal and nothing else — a band carrying any OTHER February figure was
    /// typed by an operator and is left alone.</summary>
    public const string V55KarnatakaBadFebruaryOverride = "2:30000";

    /// <summary>
    /// v54 → v55 (Ruling 16, renumbered from v54 on merge): the <b>Karnataka Professional-Tax February
    /// back-fill</b>. The one migration in this schema that adds no table, no column and no index — it exists
    /// solely to correct <b>wrong money already persisted in existing books</b>.
    ///
    /// <para><b>The defect.</b> <c>ProfessionalTax.SeedSlabTables</c> shipped a Karnataka top band carrying a ₹300
    /// February over-charge that no Karnataka instrument grants. The state's own SCHEDULE [See Section 3(2)],
    /// Sl. No. 1 (https://ptax.karnataka.gov.in/documents/pt%20amendment%20bill.pdf) reads in full: <i>"Salary or
    /// wage earners whose salary or wage or both, as the case may be, for a month is Rs. 25,000-00 and above —
    /// Rs. 200-00 per month"</i>. One band, one flat monthly rate, no balancing month; statutory annual liability is
    /// 12 × ₹200 = ₹2,400 and the application deducted ₹2,500. The ₹2,500 of Article 276(2) is a constitutional CAP,
    /// not a per-state annual target, which is why the annual cap never caught the over-charge — it landed exactly
    /// <i>at</i> the cap. The seeding code was corrected on 2026-09-06, but PT slab tables are seeded ONCE at
    /// enrolment (<c>PayrollService.EnableProfessionalTax</c>) and thereafter persisted and user-editable, so that
    /// fix reaches only companies enrolled after it. This migration reaches the rest.
    ///
    /// <para>🔴 <b>Why this is fingerprint-gated, and why an unconditional UPDATE would be a SECOND defect.</b>
    /// <c>pt_slab_bands</c> carries no provenance column — no <c>is_seeded</c> flag, no <c>updated_at</c>, no
    /// audit row — so there is <b>no direct marker</b> separating an untouched seeded row from one an operator
    /// deliberately edited. What IS available is that the Karnataka seed has been byte-identical since the table was
    /// introduced at v35 (verified against the two commits that have ever touched
    /// <c>ProfessionalTax.SeedSlabTables</c>), so the shipped shape is a single known constant:
    /// <code>
    ///   band_order 0 : from 0        to 24,999.00  ₹0    overrides ""
    ///   band_order 1 : from 25,000.00 to NULL      ₹200  overrides "2:30000"
    /// </code>
    /// The UPDATE fires only when the WHOLE two-band table matches that fingerprint exactly. Any edit an operator
    /// has made — a moved threshold, a different monthly figure, a third band, a deleted band, a February figure
    /// other than ₹300 — breaks the fingerprint and the table is left untouched. The residual this cannot exclude is
    /// an operator who re-typed the shipped shape by hand; that is indistinguishable in principle, and it is a
    /// deliberate acceptance rather than an oversight: the value being removed is one the application itself put
    /// there and cannot source.</para>
    ///
    /// <para><b>Idempotent by construction.</b> A book already correct (seeded after the fix, or already migrated)
    /// fails the <c>month_overrides = '2:30000'</c> predicate and no row moves, so re-running is a no-op.</para>
    ///
    /// <para>⚠️ <b>Maharashtra must NOT be caught by this.</b> Its Schedule I says in terms "two hundred per month
    /// except for the month of February ; three hundred for the month of February", so its identical
    /// <c>2:30000</c> override is CORRECT. The <c>state_code = '29'</c> predicate is therefore load-bearing, not
    /// decorative — dropping it would silently under-deduct every Maharashtra employee.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 55, AFTER
    /// <see cref="MigrateV53ToV54"/> has run. There is no <see cref="CreateV1"/> counterpart because there is
    /// nothing to create: a fresh database seeds the corrected table directly.</para>
    /// </summary>
    public const string MigrateV54ToV55 = """
        -- v55 (Ruling 16): clear the unsourced Rs300 February over-charge off the seeded Karnataka PT top band.
        -- (ASCII deliberately: this literal is DATA that ships to SQLite, not a doc comment the compiler eats.)
        -- NO DDL. Fingerprint-gated: only a Karnataka (state 29, gender scope 0 = Any) slab table that still
        -- matches the shipped two-band seed EXACTLY is corrected, because these rows are user-editable and an
        -- unconditional UPDATE would clobber deliberate operator intent. Maharashtra's identical "2:30000" is
        -- statutory and is excluded by state_code.
        UPDATE pt_slab_bands
        SET month_overrides = ''
        WHERE state_code = '29'
          AND gender_scope = 0
          AND band_order = 1
          AND from_wage_paisa = 2500000
          AND to_wage_paisa IS NULL
          AND monthly_amount_paisa = 20000
          AND month_overrides = '2:30000'
          AND (SELECT COUNT(*) FROM pt_slab_bands sib
                WHERE sib.company_id = pt_slab_bands.company_id
                  AND sib.slab_id    = pt_slab_bands.slab_id) = 2
          AND EXISTS (SELECT 1 FROM pt_slab_bands nil
                       WHERE nil.company_id           = pt_slab_bands.company_id
                         AND nil.slab_id              = pt_slab_bands.slab_id
                         AND nil.band_order           = 0
                         AND nil.from_wage_paisa      = 0
                         AND nil.to_wage_paisa        = 2499900
                         AND nil.monthly_amount_paisa = 0
                         AND nil.month_overrides      = '');
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v56 — SECURITY CONTROL (census 16.2). Fingerprint constants first, so the migration SQL, the downgrade and
    // the tests all speak about the SAME set of objects and cannot drift.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The three tables v56 adds — the exact set <see cref="MigrateV55ToV56"/> creates and
    /// <c>SchemaDowngrade.V56ToV55</c> drops. Named once so the two can never disagree.
    /// <b>Order matters on the way down:</b> <c>company_users</c> and <c>security_level_rules</c> both FK
    /// <c>security_levels</c>, so the level table is dropped LAST.</summary>
    public static readonly IReadOnlyList<string> V56SecurityTables =
        new[] { "company_users", "security_level_rules", "security_levels" };

    /// <summary>The three <c>companies</c> columns v56 adds — the exact set <see cref="MigrateV55ToV56"/> creates
    /// and <c>SchemaDowngrade.V56ToV55</c> drops. Named once so the two can never disagree.</summary>
    public static readonly IReadOnlyList<string> V56SecurityCompanyColumns =
        new[] { "use_user_access_control", "password_min_length", "password_expiry_days" };

    /// <summary>
    /// v55 → v56 (census row 16.2 slice S3): <b>Security Control</b> — users, security levels, the Disallow/Allow
    /// facility rules, and the password policy.
    ///
    /// <para><b>R7 — ATTESTED</b> (help.tallysolutions.com/manage-users-in-tallyprime/, fetched 2026-09-07):
    /// <i>"Press Alt+K (Company) &gt; Users and Passwords. The Users for Company screen will appear."</i>;
    /// <i>"TallyPrime provides two default security levels: owner and data entry operator."</i>; the level
    /// captions <i>"Use Basic Facilities of"</i>, <i>"Days Allowed for Back Dated Vouchers"</i>, <i>"Cut-off date
    /// for Backdated vouchers"</i> and <i>"Disallow/Allow the following facilities"</i> over the six access types
    /// <b>Full Access · Create · Alter · Display · Print · Preview</b>; and <i>"Press Alt+K (Company) &gt;
    /// Password Policy"</i>. The company gate is <i>"press F12 (Configure) &gt; set … Use User Access Control …
    /// to Yes"</i> (help.tallysolutions.com/tallyvault-for-company-tally/). <b>The column names are ours</b>, as
    /// are the two password-policy KNOBS: the vendor names the capabilities (<i>"enhancing password strength and
    /// setting password expiration intervals"</i>) but publishes no field captions, so a minimum length and a day
    /// count are our concretisation and are recorded as a divergence.</para>
    ///
    /// <para>🔴 <b>R13 — HOW A PASSWORD IS STORED, and it is the whole risk of this version.</b>
    /// <c>company_users.password_hash</c> holds ONE thing: the storage string of a
    /// <c>Apex.Ledger.Security.PasswordHash</c> —
    /// <c>PBKDF2-SHA256$&lt;iterations&gt;$&lt;salt-base64&gt;$&lt;hash-base64&gt;</c> — being
    /// <b>PBKDF2-HMAC-SHA256</b>, a <b>per-user 128-bit random salt</b>, <b>600,000 iterations</b> (stored
    /// alongside so the work factor can be raised later without invalidating a row) and a <b>256-bit</b> derived
    /// key, verified with <c>CryptographicOperations.FixedTimeEquals</c>. There is <b>no reversible copy of a
    /// password anywhere in this schema</b>, no pepper (a pepper in the repo is a secret in the repo), no hint,
    /// no length, no plaintext in any log. 🔴 <b>Do NOT copy <c>SqliteNicCredentialStore</c></b>, which
    /// AES-encrypts a portal credential under a hard-coded application pepper: that is reversible protection of a
    /// secret the application must replay, correct there and categorically wrong here.</para>
    ///
    /// <para>🔴 <b>THE PRODUCT CONSEQUENCE.</b> A forgotten Owner password cannot be recovered by anyone — there
    /// is no reset, no master key, no back door, because each would be the recoverable storage this refuses. The
    /// reference product is in the same position and says so
    /// (help.tallysolutions.com/tally-prime/access-control-data-security/data-security-faq/: restore a backup
    /// taken before the password was set). The Users screen states it before a password is ever typed.</para>
    ///
    /// <para><b>Purely additive, and it back-fills NOTHING.</b> Three new tables (so no existing row is even
    /// touched) and three <c>companies</c> columns whose defaults — <c>0</c>, <c>0</c>, NULL — are the literal
    /// truth about every pre-v56 company: none had access control, none had a policy. "Column absent" and
    /// "feature off" therefore coincide, deliberately unlike <see cref="MigrateV49ToV50"/>'s <c>DEFAULT 1</c>,
    /// whose non-coincidence is the trap the schema doc already records.</para>
    ///
    /// <para>⚠️ <b><c>password_expiry_days</c> is NULLable with NO default on purpose.</b> <c>NOT NULL DEFAULT
    /// 0</c> would have to mean "expires after zero days" or "never expires" and cannot mean both; NULL = never
    /// expires is unambiguous and is what every pre-v56 company was. Same reasoning as
    /// <c>credit_limit_paisa</c> at v54.</para>
    ///
    /// <para><b>No UNIQUE constraint on <c>user_name</c>, and that is deliberate.</b> Uniqueness is per COMPANY
    /// and case-insensitive; SQLite would need a partial expression index to say that, which
    /// <c>SchemaDowngrade.DropColumns</c>'s rebuild cannot replay. The domain
    /// (<c>SecurityControl.AddUser</c>) enforces it, with a test.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 56. Every declaration below is
    /// byte-identical to its counterpart in <see cref="CreateV1"/> — <c>SchemaMigrationEquivalenceTests</c>
    /// compares <c>PRAGMA table_info</c> (name/type/notnull/default/pk) AND the named indexes, so the two copies
    /// must not drift.</para>
    /// </summary>
    public const string MigrateV55ToV56 = """
        -- v56 (census 16.2): Security Control — users, security levels, facility rules, password policy.
        -- Purely additive: three new tables plus three companies columns, all defaulting OFF, nothing back-filled.
        -- 🔴 company_users.password_hash is a ONE-WAY PBKDF2-HMAC-SHA256 verifier. Never a password, never
        -- reversible, never a bare SHA. See this constant's doc comment for the full R13 specification.
        ALTER TABLE companies ADD COLUMN use_user_access_control INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN password_min_length     INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN password_expiry_days    INTEGER     NULL;

        CREATE TABLE security_levels (
            id                       TEXT    NOT NULL PRIMARY KEY,
            company_id               TEXT    NOT NULL REFERENCES companies(id),
            name                     TEXT    NOT NULL,
            is_owner                 INTEGER NOT NULL DEFAULT 0,
            use_basic_facilities_of  TEXT        NULL,
            days_allowed_back_dated  INTEGER NOT NULL DEFAULT 0,
            cut_off_date_back_dated  TEXT        NULL,
            level_order              INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_security_levels_company ON security_levels(company_id);

        CREATE TABLE security_level_rules (
            id          TEXT    NOT NULL PRIMARY KEY,
            company_id  TEXT    NOT NULL REFERENCES companies(id),
            level_id    TEXT    NOT NULL REFERENCES security_levels(id),
            facility    TEXT    NOT NULL,
            access_type INTEGER NOT NULL,
            disallowed  INTEGER NOT NULL DEFAULT 0,
            rule_order  INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_security_level_rules_company ON security_level_rules(company_id);

        CREATE TABLE company_users (
            id              TEXT    NOT NULL PRIMARY KEY,
            company_id      TEXT    NOT NULL REFERENCES companies(id),
            level_id        TEXT    NOT NULL REFERENCES security_levels(id),
            user_name       TEXT    NOT NULL,
            password_hash   TEXT        NULL,
            password_set_on TEXT        NULL,
            is_active       INTEGER NOT NULL DEFAULT 1,
            user_order      INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_company_users_company ON company_users(company_id);
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v57 — BANKING DOCUMENTS (census 8.4 cheque printing · 8.5 Cheque Register · 8.6 Deposit Slip).
    // The object names are published here ONCE so the migration, CreateV1, the downgrade and the tests all speak
    // about the SAME set and cannot drift.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The three tables v57 adds — the exact set <see cref="MigrateV56ToV57"/> creates and
    /// <c>SchemaDowngrade.V57ToV56</c> drops. Named once so the two can never disagree.
    /// <b>Order matters on the way down:</b> <c>cheque_status_overrides</c> FKs <c>cheque_books</c>, so the book
    /// table is dropped after it, and both are dropped before the <c>ledgers</c> rebuild that follows.</summary>
    public static readonly IReadOnlyList<string> V57ChequeTables =
        new[] { "cheque_status_overrides", "cheque_books", "cheque_layouts" };

    /// <summary>The six <c>ledgers</c> columns v57 adds — the exact set <see cref="MigrateV56ToV57"/> creates and
    /// <c>SchemaDowngrade.V57ToV56</c> drops. Named once so the two can never disagree.</summary>
    public static readonly IReadOnlyList<string> V57BankingLedgerColumns =
        new[]
        {
            "bank_account_number", "bank_branch", "bank_ifsc",
            "cheque_adjust_top_tmm", "cheque_adjust_left_tmm", "print_company_name_on_cheque",
        };

    /// <summary>
    /// v56 → v57 (census rows 8.4 / 8.5 / 8.6): <b>Banking documents</b> — the cheque layout, the cheque books
    /// and their operator-set statuses, and the bank identity fields a deposit slip and a payment advice print.
    ///
    /// <para>🔴 <b>WHY THIS VERSION EXISTS: IT MAKES ~625 LINES OF SHIPPED, TESTED, COMPLETELY DEAD CODE
    /// REACHABLE.</b> <c>ChequeLayout</c>, <c>ChequePrintData</c>, <c>ChequePdf</c> and <c>ChequePrintProjector</c>
    /// all landed correct and deterministic at census row 8.4 — and <c>Ledger.ChequeLayout</c> had <b>zero
    /// writers anywhere in <c>src/</c></b>, because there was no <c>cheque_layouts</c> table to load one from. So
    /// the layout was <c>null</c> on every loaded company, <c>ChequePdf.Validate</c> refused every render with
    /// "Cheque dimensions are not set for this bank", and the cheque LEAF could never print for any operator.
    /// That is the third dead feature filed on this project; this version closes it.</para>
    ///
    /// <para><b>R7 — ATTESTED.</b> The <c>cheque_layouts</c> field list is the vendor's <b>Cheque Dimensions</b>
    /// screen, enumerated at
    /// <c>help.tallysolutions.com/docs/te9rel51/Advanced_Features/Advanced_Accounting_Features/Creation_Mode.htm</c>
    /// ("Cheque Dimensions"): per element, a distance from the top edge, a starting location from the left edge, a
    /// width area, the date's character pitch, the two amount-in-words lines, and the two signatory salutations
    /// with the signature area's width and height. <c>cheque_books</c> is
    /// <c>help.tallysolutions.com/cheque-payments-set-up/</c>, "Specify Cheque Range and Format in Bank Ledger"
    /// (Name of Cheque Book / From Number / To Number; the count is auto-calculated, so it is derived here and not
    /// stored). The status buckets <c>cheque_status_overrides</c> serves are
    /// <c>help.tallysolutions.com/cheque-register/</c>. The two adjust columns are
    /// <c>help.tallysolutions.com/docs/te9rel53/Banking/Cheque_Printing.htm</c>, "Adjust Distance From Top Edge
    /// (in mm)" / "Adjust Distance From Left Edge (in mm)"; <c>print_company_name_on_cheque</c> is
    /// <c>help.tallysolutions.com/cheque-payments-set-up/</c>, "Disable Company Name in the Pre-printed Cheques";
    /// the bank identity trio is <c>help.tallysolutions.com/deposit-slips/</c>, "Cash Deposit Slip".</para>
    ///
    /// <para>🔴 <b>UNITS: TENTHS OF A MILLIMETRE, STORED AS INTEGER — NEVER REAL.</b> This is the same rule
    /// <c>Paisa</c> exists for. A <c>double</c> millimetre would let one stored layout render two different byte
    /// streams on two machines, which breaks every PDF determinism assertion in this repository. 135 mm is
    /// <c>1350</c>, and the ONLY floating-point step in the whole pipeline is the single tenths-mm → PDF-point
    /// conversion inside the renderer.</para>
    ///
    /// <para>🔴 <b>Only the OPERATOR-SETTABLE statuses are stored.</b> <c>cheque_status_overrides.status</c> holds
    /// Available / Blank / Cancelled and nothing else. Reconciled, Unreconciled and Out-of-Period are computed
    /// from the posted bank allocations and the report period; persisting them would make the register lie the
    /// moment a reconciliation date is keyed.</para>
    ///
    /// <para><b>Purely additive, and it back-fills NOTHING.</b> Three new tables (so no existing row is even
    /// touched) and six <c>ledgers</c> columns whose defaults — NULL, NULL, NULL, 0, 0, 0 — are the literal truth
    /// about every pre-v57 ledger: none had a captured account number, branch or IFSC, none had a calibration
    /// nudge, and none printed the company name on a leaf. "Column absent" and "not captured" therefore coincide,
    /// deliberately unlike <see cref="MigrateV49ToV50"/>'s <c>DEFAULT 1</c>.</para>
    ///
    /// <para><b>No UNIQUE constraint on a cheque book's number RANGE, and that is deliberate.</b> Two books on one
    /// bank may legitimately overlap after a bank re-issues a series; the register reports an instrument that
    /// falls in no book in its own "not in range" section rather than refusing the data. The one uniqueness that
    /// IS enforced is a single status per (book, cheque number).</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 57. Every declaration below is
    /// byte-identical to its counterpart in <see cref="CreateV1"/> — <c>SchemaMigrationEquivalenceTests</c>
    /// compares <c>PRAGMA table_info</c> (name/type/notnull/default/pk) AND the named indexes, so the two copies
    /// must not drift.</para>
    /// </summary>
    public const string MigrateV56ToV57 = """
        -- v57 (census 8.4/8.5/8.6): Banking documents — cheque layout, cheque books, cheque statuses, bank identity.
        -- Purely additive: three new tables plus six ledgers columns, all NULL/0, nothing back-filled.
        -- 🔴 EVERY GEOMETRY COLUMN IS TENTHS OF A MILLIMETRE AS INTEGER, NEVER REAL. See this constant's doc comment.
        ALTER TABLE ledgers ADD COLUMN bank_account_number      TEXT        NULL;
        ALTER TABLE ledgers ADD COLUMN bank_branch              TEXT        NULL;
        ALTER TABLE ledgers ADD COLUMN bank_ifsc                TEXT        NULL;
        ALTER TABLE ledgers ADD COLUMN cheque_adjust_top_tmm    INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN cheque_adjust_left_tmm   INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN print_company_name_on_cheque INTEGER NOT NULL DEFAULT 0;

        CREATE TABLE cheque_books (
            id           TEXT    NOT NULL PRIMARY KEY,
            ledger_id    TEXT    NOT NULL REFERENCES ledgers(id),
            name         TEXT    NOT NULL,
            from_number  TEXT    NOT NULL,
            to_number    TEXT    NOT NULL
        );
        CREATE INDEX ix_cheque_books_ledger ON cheque_books(ledger_id);

        CREATE TABLE cheque_status_overrides (
            id             TEXT    NOT NULL PRIMARY KEY,
            cheque_book_id TEXT    NOT NULL REFERENCES cheque_books(id),
            cheque_number  TEXT    NOT NULL,
            status         INTEGER NOT NULL,
            printed        INTEGER NOT NULL DEFAULT 0
        );
        CREATE UNIQUE INDEX ux_cheque_status_book_number
            ON cheque_status_overrides(cheque_book_id, cheque_number);

        CREATE TABLE cheque_layouts (
            id                    TEXT    NOT NULL PRIMARY KEY,
            ledger_id             TEXT    NOT NULL REFERENCES ledgers(id),
            leaf_width_tmm        INTEGER NOT NULL DEFAULT 0,
            leaf_height_tmm       INTEGER NOT NULL DEFAULT 0,
            date_top_tmm          INTEGER NOT NULL DEFAULT 0,
            date_left_tmm         INTEGER NOT NULL DEFAULT 0,
            date_char_pitch_tmm   INTEGER NOT NULL DEFAULT 0,
            payee_top_tmm         INTEGER NOT NULL DEFAULT 0,
            payee_left_tmm        INTEGER NOT NULL DEFAULT 0,
            payee_width_tmm       INTEGER NOT NULL DEFAULT 1350,
            words_line1_top_tmm   INTEGER NOT NULL DEFAULT 0,
            words_line1_left_tmm  INTEGER NOT NULL DEFAULT 0,
            words_line2_top_tmm   INTEGER NOT NULL DEFAULT 0,
            words_line2_left_tmm  INTEGER NOT NULL DEFAULT 0,
            words_width_tmm       INTEGER NOT NULL DEFAULT 0,
            figures_top_tmm       INTEGER NOT NULL DEFAULT 0,
            figures_left_tmm      INTEGER NOT NULL DEFAULT 0,
            figures_width_tmm     INTEGER NOT NULL DEFAULT 0,
            sign_top_tmm          INTEGER NOT NULL DEFAULT 0,
            sign_left_tmm         INTEGER NOT NULL DEFAULT 0,
            sign_width_tmm        INTEGER NOT NULL DEFAULT 0,
            sign_height_tmm       INTEGER NOT NULL DEFAULT 0,
            salutation_1          TEXT        NULL,
            salutation_2          TEXT        NULL,
            print_currency_formal_name INTEGER NOT NULL DEFAULT 0,
            print_currency_symbol      INTEGER NOT NULL DEFAULT 0
        );
        CREATE UNIQUE INDEX ux_cheque_layouts_ledger ON cheque_layouts(ledger_id);
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v58 — INVENTORY COSTING & TRACKING (census 9.6 Job Costing · 9.7 Item Cost Tracking · 9.8 Tracking Numbers
    // · 9.9 Stock Journal Voucher Class). Object names are published here ONCE so the migration, CreateV1, the
    // downgrade and the tests all speak about the SAME set and cannot drift.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The one table v58 adds — the exact set <see cref="MigrateV57ToV58"/> creates and
    /// <c>SchemaDowngrade.V58ToV57</c> drops.</summary>
    public static readonly IReadOnlyList<string> V58ClassTables = new[] { "voucher_type_classes" };

    /// <summary>The three <c>companies</c> feature-flag columns v58 adds.</summary>
    public static readonly IReadOnlyList<string> V58CompanyColumns =
        new[] { "use_tracking_numbers", "enable_cost_tracking", "enable_job_costing" };

    /// <summary>The one <c>godowns</c> column v58 adds — the job/project cost-centre link.</summary>
    public static readonly IReadOnlyList<string> V58GodownColumns = new[] { "job_cost_centre_id" };

    /// <summary>The two tracking columns v58 adds to <b>each</b> stock-line table
    /// (<c>inventory_allocations</c> and <c>voucher_inventory_lines</c>). The same pair on both is the whole
    /// mechanism of 9.8 — see <see cref="MigrateV57ToV58"/>.</summary>
    public static readonly IReadOnlyList<string> V58TrackingLineColumns =
        new[] { "tracking_number", "cost_tracking_number" };

    /// <summary>
    /// v57 → v58 (census rows 9.6 / 9.7 / 9.8 / 9.9): <b>Inventory costing &amp; tracking</b> — the Tracking
    /// Number that reconciles goods against the bill, the Item Cost Tracking number, the godown→cost-centre link
    /// that makes a godown a job/project, and the Stock Journal transfer voucher class.
    ///
    /// <para>🔴 <b>9.8 IS THE KEYSTONE AND ITS WHOLE MECHANISM IS THE SHARED STRING.</b> This product keeps stock
    /// lines in exactly TWO tables: <c>inventory_allocations</c> (pure-inventory vouchers — Receipt Note, Delivery
    /// Note, Stock Journal…) and <c>voucher_inventory_lines</c> (item-invoice lines on an accounting Purchase or
    /// Sales voucher). A Receipt Note's goods and the Purchase bill that pays for them therefore live in DIFFERENT
    /// tables, and before v58 there was no operator-entered datum joining them at all — order fulfilment was
    /// <i>inferred</i> by a FIFO walk, which cannot tell "these 40 units were billed" from "40 units happened to
    /// be billed". <c>tracking_number</c> on BOTH tables is that datum. It is deliberately a plain nullable TEXT
    /// and NOT a foreign key to anything: the vendor's tracking number is free text that defaults to the voucher
    /// number, one number may span several vouchers on either side, and a note may legitimately be entered before
    /// its bill exists.</para>
    ///
    /// <para><b>R7 — ATTESTED.</b> The feature gate is <c>help.tallysolutions.com/purchase-order-tally/</c> and the
    /// vendor's F11 Inventory Features caption <i>"Use tracking numbers (enables delivery and receipt notes)"</i>;
    /// the field itself is that page's Stock Item Allocations screen — <i>"Enter a <b>Tracking No.</b> By default,
    /// the invoice number appears"</i> — and the report the unreconciled ends surface in is that page's
    /// <b>"Purchase Bills Pending"</b>, whose two sections it names verbatim as <i>"Goods Recd. but Bills not
    /// Recd.:"</i> and <i>"Bills Recd. but Goods not Recd.:"</i>. Item Cost Tracking is
    /// <c>help.tallysolutions.com/tally-prime/inventory/track-item-cost-tally/</c> (F11 <i>"Enable Cost
    /// Tracking"</i>; the <i>List of Cost Tracking Numbers</i> with its <i>New Number</i> entry; the reports under
    /// <i>Statements of Inventory → Item Cost Analysis</i>). Job Costing is
    /// <c>help.tallysolutions.com/job-costing-tally/</c> (F11 <i>"Enable Job Costing"</i>; the godown field <i>"Set
    /// job/project for job costing"</i>, which takes a <b>cost centre</b>; the <i>Job Work Analysis</i> report with
    /// its Revenue (Income) / Cost (Expenses) / Nett Profit-Loss sections). The class flag is
    /// <c>help.tallysolutions.com/voucher-types-tally/</c> — <i>"Name of Class"</i> and <i>"Use Class for
    /// Inter-Godown Transfers"</i>.</para>
    ///
    /// <para>🔴 <b>9.6 REUSES THE COST-CENTRE MACHINERY; IT DOES NOT ADD A COST DIMENSION.</b> The vendor is
    /// explicit that a job/project IS a cost centre and that the godown names one, so <c>job_cost_centre_id</c> is
    /// an FK to <c>cost_centres(id)</c> and Job Work Analysis reads the SAME <c>cost_allocations</c> rows every
    /// other cost report reads. A parallel "job" dimension would have drifted from the cost centres on the first
    /// re-allocation, and there is nothing in the vendor documentation to ground one.</para>
    ///
    /// <para>🔴 <b>9.9 IS DELIBERATELY NARROWER THAN CENSUS ROW 2.6, WHICH IS NOT THIS TRACK'S.</b> The general
    /// Voucher Class machinery (ledger pre-maps, default accounting allocations, additional-ledger rules,
    /// rounding) is row 2.6 and remains ABSENT. <c>voucher_type_classes</c> stores ONLY what the Stock Journal
    /// transfer class needs — the type link, the vendor's "Name of Class", and the one attested flag — because a
    /// Stock Journal moves stock and posts no ledger, so it needs none of 2.6's accounting apparatus. Building
    /// 2.6's columns here speculatively would have been inventing a shape no source attests.</para>
    ///
    /// <para><b>Purely additive, and it back-fills NOTHING.</b> One empty table plus seven columns whose defaults —
    /// 0, 0, 0, NULL, NULL, NULL, NULL, NULL, NULL — are the literal truth about every pre-v58 book: no company
    /// had these features on, no godown was a job, and no stock line carried either tracking datum. "Column
    /// absent" and "not set" therefore coincide, deliberately unlike <see cref="MigrateV49ToV50"/>'s
    /// <c>DEFAULT 1</c>.</para>
    ///
    /// <para><b>The two <c>REFERENCES</c> clauses added by <c>ALTER TABLE … ADD COLUMN</c> are legal precisely
    /// because their default is NULL</b> — SQLite refuses an added FK column with any other default. That is also
    /// why <c>job_cost_centre_id</c> could not have been <c>NOT NULL</c> even if a job godown were mandatory.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 58. Every declaration below is
    /// byte-identical to its counterpart in <see cref="CreateV1"/> — <c>SchemaMigrationEquivalenceTests</c>
    /// compares <c>PRAGMA table_info</c> (name/type/notnull/default/pk) AND the named indexes, so the two copies
    /// must not drift.</para>
    /// </summary>
    public const string MigrateV57ToV58 = """
        -- v58 (census 9.6/9.7/9.8/9.9): Inventory costing & tracking.
        -- Purely additive: seven columns plus one new table, all 0/NULL, nothing back-filled.
        ALTER TABLE companies ADD COLUMN use_tracking_numbers INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN enable_cost_tracking INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN enable_job_costing   INTEGER NOT NULL DEFAULT 0;

        -- 9.6: a godown IS a job/project when it names a cost centre. NULL default is REQUIRED by SQLite for an
        -- added column carrying a REFERENCES clause.
        ALTER TABLE godowns ADD COLUMN job_cost_centre_id TEXT NULL REFERENCES cost_centres(id);

        -- 9.8 + 9.7: the same two operator-entered data on BOTH stock-line tables. See this constant's doc comment.
        ALTER TABLE inventory_allocations ADD COLUMN tracking_number      TEXT NULL;
        ALTER TABLE inventory_allocations ADD COLUMN cost_tracking_number TEXT NULL;
        CREATE INDEX ix_inventory_allocations_tracking ON inventory_allocations(tracking_number);
        CREATE INDEX ix_inventory_allocations_cost_track ON inventory_allocations(cost_tracking_number);

        ALTER TABLE voucher_inventory_lines ADD COLUMN tracking_number      TEXT NULL;
        ALTER TABLE voucher_inventory_lines ADD COLUMN cost_tracking_number TEXT NULL;
        CREATE INDEX ix_voucher_inventory_lines_tracking ON voucher_inventory_lines(tracking_number);
        CREATE INDEX ix_voucher_inventory_lines_cost_track ON voucher_inventory_lines(cost_tracking_number);

        -- 9.9: the Stock Journal transfer class. NOT the general Voucher Class machinery (census 2.6).
        CREATE TABLE voucher_type_classes (
            id                                  TEXT    NOT NULL PRIMARY KEY,
            voucher_type_id                     TEXT    NOT NULL REFERENCES voucher_types(id),
            name                                TEXT    NOT NULL,
            use_class_for_inter_godown_transfers INTEGER NOT NULL DEFAULT 0   -- 0/1
        );
        CREATE UNIQUE INDEX ux_voucher_type_classes_type_name ON voucher_type_classes(voucher_type_id, name);
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v59 — STATE VAT & CENTRAL SALES TAX for the goods GST never absorbed (census 15.1 State VAT · 15.2 the Tax
    // Rate on the ledger and stock-item masters · 15.5 VAT Computation · 15.6 CST declaration forms). Object names
    // are published here ONCE so the migration, CreateV1, the downgrade and the tests all speak about the SAME set
    // and cannot drift.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The seven <c>companies</c> columns v59 adds — the vendor's Company VAT Details screen. The exact
    /// set <see cref="MigrateV58ToV59"/> creates and <c>SchemaDowngrade.V59ToV58</c> drops.</summary>
    public static readonly IReadOnlyList<string> V59VatCompanyColumns = new[]
    {
        "vat_enabled", "vat_tin", "vat_interstate_st_number", "vat_applicable_from",
        "vat_periodicity", "vat_dealer_type", "vat_cst_rate_form_c_bp",
    };

    /// <summary>The five <c>ledgers</c> columns v59 adds — two describing THIS sales/purchase ledger's VAT
    /// treatment, three recording the counterparty's VAT identity on a party ledger.</summary>
    public static readonly IReadOnlyList<string> V59VatLedgerColumns = new[]
    {
        "vat_applicable", "vat_tax_rate_bp", "party_vat_tin", "party_cst_number", "party_vat_dealer_type",
    };

    /// <summary>The two <c>stock_items</c> columns v59 adds. 🔴 <c>non_gst_goods_class</c> is the GATE the whole
    /// of census area 15 hangs on — see <see cref="MigrateV58ToV59"/>.</summary>
    public static readonly IReadOnlyList<string> V59VatStockItemColumns =
        new[] { "non_gst_goods_class", "vat_tax_rate_bp" };

    /// <summary>The four <c>vouchers</c> columns v59 adds — the CST declaration form and its series/number/date
    /// (census 15.6).</summary>
    public static readonly IReadOnlyList<string> V59CstVoucherColumns =
        new[] { "cst_form_type", "cst_form_series_no", "cst_form_number", "cst_form_date" };

    /// <summary>
    /// v58 → v59 (census rows 15.1 / 15.2 / 15.5 / 15.6): <b>State VAT and Central Sales Tax</b> — the taxes GST
    /// replaced everywhere EXCEPT on the narrow set of goods it never absorbed.
    ///
    /// <para>🔴 <b><c>stock_items.non_gst_goods_class</c> IS THE LOAD-BEARING COLUMN OF THIS WHOLE VERSION, AND
    /// EVERY OTHER COLUMN HERE IS INERT WITHOUT IT.</b> VAT and CST did not die in 2017; they were subsumed for
    /// ordinary goods and left standing for two classes that the Constitution and the CGST Act keep outside GST:
    /// <b>alcoholic liquor for human consumption</b> — outside GST permanently by Art. 366(12A) and by CGST Act
    /// s.9(1) ("<i>on all intra-State supplies of goods or services or both, <b>except on the supply of alcoholic
    /// liquor for human consumption</b></i>") — and <b>the five petroleum products</b> of CGST Act s.9(2)
    /// ("<i>The central tax on the supply of <b>petroleum crude, high speed diesel, motor spirit (commonly known
    /// as petrol), natural gas and aviation turbine fuel</b> shall be levied with effect from such date as may be
    /// notified…</i>"), both quoted from cbic-gst.gov.in's own copy of the Act. So a VAT rate field offered on an
    /// ordinary GST item is <b>worse than no field at all</b>: it invites an operator to compute, and then to
    /// file, a tax abolished for their trade. This column is why the product can refuse rather than merely hide.
    /// It is <c>INTEGER NOT NULL DEFAULT 0</c> (= <c>NonGstGoodsClass.None</c>, ordinary goods) so every existing
    /// item is correctly classified by the migration itself, without a back-fill.</para>
    ///
    /// <para><b>R7 — every column below is a vendor field, and the vendor page is named.</b> The Company VAT
    /// Details screen (<c>vat_*</c> on <c>companies</c>) is
    /// <c>help.tallysolutions.com/tally-prime/vat-masters/india-vat-enable-vat-tally/</c> — "<i>Press F11
    /// (Features) &gt; set the option <b>Enable Value Added Tax (VAT)</b> to Yes, to open the <b>Company VAT
    /// Details</b> screen … Enter the company <b>TIN</b> and <b>Interstate sales tax number</b></i>" — together
    /// with <c>…/india-vat-configuring-accounts-only-company-tally/</c>, which adds "<i><b>VAT applicable
    /// from</b> date</i>", the "<i>Periodicity … Monthly or Quarterly</i>" election and "<i><b>CST Rate Against
    /// Form C</b></i>". The master fields (<c>ledgers</c>, <c>stock_items</c>) are
    /// <c>…/getting-started/configuring-vat-masters-tally/</c> — "<i>VAT Applicable</i>", "<i>Set/Alter VAT
    /// details</i>", "<i>Tax rate</i>" on both the Stock Item Master and the Ledger Master — and the party block
    /// is <c>…/vat-masters/india-vat-party-ledger-tally/</c> ("<i>Type of Dealer</i>", "<i>TIN/Sales Tax
    /// No.</i>", "<i>CST No.</i>"). The four <c>vouchers</c> columns are the three fillable fields of
    /// <c>help.tallysolutions.com/tally-prime/reports/forms-receivables-tally/</c> ("<i>Form Series Number</i>",
    /// "<i>Form Number</i>", "<i>Form Date</i>") plus the form type enumerated on
    /// <c>…/reports/vat-declaration-forms-tally/</c>.</para>
    ///
    /// <para>🔴 <b><c>vat_cst_rate_form_c_bp</c> CARRIES NO SEEDED RATE, AND THE OMISSION IS THE DISCIPLINE, NOT
    /// AN OVERSIGHT.</b> The concessional inter-State rate against Form C is widely stated as 2% (CST Act 1956
    /// s.8(1)). This slice could NOT retrieve that sentence from an official source — <c>indiacode.nic.in</c>
    /// returned HTTP 403 on two PDF copies of the Act and refused the connection on a third — and a statutory
    /// rate shipped on a source that did not hold up is already an OPEN, unresolved user decision on this project
    /// (the 4% cess). So the column is NULLable with no DEFAULT, every VAT/CST figure in the product traces to a
    /// rate a human keyed on the vendor's own field, and nothing is asserted from memory.</para>
    ///
    /// <para>🔴 <b>THERE IS DELIBERATELY NO "TAX TYPE" COLUMN.</b> The vendor's masters carry a <i>Tax Type</i>
    /// beside <i>Tax Rate</i>, and its LABEL is attested — but no vendor page reached for this slice publishes
    /// the VALUES it takes. Shipping a picker whose options this project invented would put fabricated
    /// classifications into a statutory master. The Input-versus-Output distinction the VAT Computation report
    /// actually needs is derived from the VOUCHER (a purchase gives credit, a sale creates liability), which is
    /// how the vendor's own report is sectioned, so the omission costs the feature nothing.</para>
    ///
    /// <para><b>Purely additive, and it back-fills NOTHING.</b> Eighteen columns across four tables whose
    /// defaults — 0, 0, 0 and NULL everywhere else — are the literal truth about every pre-v59 book: no company
    /// had VAT enabled, no ledger carried a VAT rate or a counterparty TIN, every item was ordinary GST goods,
    /// and no voucher was covered by a declaration form. "Column absent" and "not set" therefore coincide,
    /// deliberately unlike <see cref="MigrateV49ToV50"/>'s <c>DEFAULT 1</c>.</para>
    ///
    /// <para>⚠️ <b>THIS VERSION DELIBERATELY ADDS NO INDEX, AND THE ONE IT NEARLY ADDED IS WORTH RECORDING.</b>
    /// A composite <c>vouchers(company_id, cst_form_type)</c> index was written and then removed: <b>nothing in
    /// this product queries a voucher by SQL predicate</b>. The store loads a company's whole aggregate and both
    /// Declaration Forms reports are pure in-memory projections over <c>Company.Vouchers</c>, exactly like every
    /// other report here — so the index would have cost every voucher INSERT a B-tree write to serve no reader.
    /// It also broke twenty-one legacy migration fixtures, whose hand-written minimal <c>vouchers</c> table is
    /// <c>(id TEXT NOT NULL PRIMARY KEY)</c> with no <c>company_id</c>; patching those to keep dead DDL alive
    /// would have been the wrong repair. If a SQL-side reader ever appears, add the index then and with a
    /// measurement.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 59. Every declaration below is
    /// byte-identical to its counterpart in <see cref="CreateV1"/> — <c>SchemaMigrationEquivalenceTests</c>
    /// compares <c>PRAGMA table_info</c> (name/type/notnull/default/pk) AND the named indexes, so the two copies
    /// must not drift.</para>
    /// </summary>
    public const string MigrateV58ToV59 = """
        -- v59 (census 15.1/15.2/15.5/15.6): State VAT & Central Sales Tax, for the goods GST never absorbed.
        -- Purely additive: eighteen columns across four tables, all 0/NULL, nothing back-filled.

        -- 15.1: the vendor's Company VAT Details screen (F11 "Enable Value Added Tax (VAT)").
        -- vat_cst_rate_form_c_bp is NULLable with NO default: no statutory rate is asserted anywhere in this
        -- build. See this constant's doc comment.
        ALTER TABLE companies ADD COLUMN vat_enabled              INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN vat_tin                  TEXT        NULL;
        ALTER TABLE companies ADD COLUMN vat_interstate_st_number TEXT        NULL;
        ALTER TABLE companies ADD COLUMN vat_applicable_from      TEXT        NULL;
        ALTER TABLE companies ADD COLUMN vat_periodicity          INTEGER     NULL;
        ALTER TABLE companies ADD COLUMN vat_dealer_type          INTEGER     NULL;
        ALTER TABLE companies ADD COLUMN vat_cst_rate_form_c_bp   INTEGER     NULL;

        -- 15.2: the ledger master. Two INDEPENDENT blocks on one table — vat_applicable/vat_tax_rate_bp are
        -- THIS ledger's own treatment; the party_* three record the OTHER side's VAT identity.
        ALTER TABLE ledgers ADD COLUMN vat_applicable        INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE ledgers ADD COLUMN vat_tax_rate_bp       INTEGER     NULL;
        ALTER TABLE ledgers ADD COLUMN party_vat_tin         TEXT        NULL;
        ALTER TABLE ledgers ADD COLUMN party_cst_number      TEXT        NULL;
        ALTER TABLE ledgers ADD COLUMN party_vat_dealer_type INTEGER     NULL;

        -- 15.2 + THE GATE. non_gst_goods_class DEFAULT 0 = NonGstGoodsClass.None = ordinary GST goods, which is
        -- what every pre-v59 item is — so the migration classifies the whole existing catalogue correctly
        -- without touching a single row, and VatService then REFUSES a VAT rate on any of them.
        ALTER TABLE stock_items ADD COLUMN non_gst_goods_class INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE stock_items ADD COLUMN vat_tax_rate_bp     INTEGER     NULL;

        -- 15.6: the CST declaration form on the voucher. A NULL cst_form_number is exactly what "pending" means
        -- on the Forms Receivable / Forms Issuable reports.
        ALTER TABLE vouchers ADD COLUMN cst_form_type      INTEGER     NULL;
        ALTER TABLE vouchers ADD COLUMN cst_form_series_no TEXT        NULL;
        ALTER TABLE vouchers ADD COLUMN cst_form_number    TEXT        NULL;
        ALTER TABLE vouchers ADD COLUMN cst_form_date      TEXT        NULL;
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v60 — THE MASTER-LEVEL GAPS (census 2.2 Group behavioural flags · 3.6 Alternate units per stock item).
    // Object names are published here ONCE so the migration, CreateV1, the downgrade and the tests all speak
    // about the SAME set and cannot drift.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The five <c>groups</c> columns v60 adds — the vendor's Group master behavioural fields. The exact
    /// set <see cref="MigrateV59ToV60"/> creates and <c>SchemaDowngrade.V60ToV59</c> drops.</summary>
    public static readonly IReadOnlyList<string> V60GroupBehaviourColumns = new[]
    {
        "behaves_like_sub_ledger", "nett_balances_for_reporting", "used_for_calculation",
        "affects_gross_profits", "purchase_allocation_method",
    };

    /// <summary>The two <c>stock_items</c> columns v60 adds — the Alternate Unit and its conversion factor.</summary>
    public static readonly IReadOnlyList<string> V60AlternateUnitColumns =
        new[] { "alternate_unit_id", "alternate_conversion_micro" };

    /// <summary>
    /// v59 → v60 (census rows 2.2 / 3.6): <b>the two master-level gaps</b> — the vendor's five behavioural fields
    /// on the accounting Group master, and the optional Alternate Unit on the Stock Item master.
    ///
    /// <para><b>R7 — ATTESTED, BOTH ROWS.</b> The Group fields are
    /// <c>help.tallysolutions.com/groups-in-tallyprime/</c>, whose Group Creation / Alteration screen names all
    /// five verbatim: <i>"Nature of Group"</i> (Assets / Liabilities / Expenses / Income, shown only under
    /// <i>Primary</i>), <i>"Does it affect Gross Profits"</i>, <i>"Group behaves like a sub-ledger"</i>,
    /// <i>"Nett Debit/Credit Balances for Reporting"</i>, <i>"Used for calculation (for example: taxes,
    /// discounts)"</i>, and <i>"Method to allocate when used in purchase invoice"</i> with options <i>Not
    /// Applicable / Appropriate by Qty / Appropriate by Value</i>. The Alternate Unit is
    /// <c>help.tallysolutions.com/units-of-measurement/</c> (page corrected 2026-10-23, IV-173 — the previously
    /// cited <c>…/manage-stock-item-tally/</c> carries no conversion-factor sentence): "<i>where: Provide the
    /// conversion factor between the simple or compound unit and the alternate unit.</i>"</para>
    ///
    /// <para>🔴 <b>"Nature of Group" ADDS NO COLUMN, AND THAT IS THE POINT.</b> <c>groups.nature</c> has existed
    /// since v1; what did not exist was any way for an operator to REACH it, because a new PRIMARY group could not
    /// be created at all (defect T1-31 — the parent picker held only existing groups and both
    /// <c>GroupService.CreateGroup</c> and the master screen refused a null parent), and the vendor shows
    /// <i>Nature of Group</i> only under <i>Primary</i>. The fix for that is in the service and the screen, not
    /// here. A migration that had added a second "nature" column would have created two sources of truth for the
    /// side of the Balance Sheet a whole sub-tree prints on.</para>
    ///
    /// <para>🔴 <b>NOTHING IS BACK-FILLED, AND THE SEEDED TRADING HEADS ARE DELIBERATELY LEFT AT 0.</b> It is
    /// tempting to stamp <c>affects_gross_profits = 1</c> on the seeded <i>Direct Expenses</i> and <i>Direct
    /// Incomes</i>, since that is what they are. It is refused for two reasons. First, it would be a silent data
    /// change to every shipped book. Second, and decisively, <b>no report would read it</b>:
    /// <c>ProfitAndLoss.ComputeGrossProfit</c> matches those four heads by NAME and always has, so the flag is
    /// consulted only for a CUSTOM primary group — a thing no pre-v60 book can contain. A 1 there would be a
    /// figure written into the database that nothing looks at, indistinguishable from a live setting.</para>
    ///
    /// <para><b>The two Stock Item columns store an item's SHAPE, never a quantity.</b>
    /// <c>alternate_conversion_micro</c> is base units per ONE alternate unit at the schema's usual
    /// <see cref="QuantityScale"/>, so "1 Box = 10 Nos" is 10 000 000 and a fractional factor round-trips exactly.
    /// Every stock table keeps the single base-unit quantity column it already had; the alternate expression is
    /// DERIVED on display by <c>AlternateUnitConversion</c>. There is deliberately no second stored quantity for a
    /// report and an invoice to disagree about.</para>
    ///
    /// <para><b>The <c>REFERENCES</c> clause on <c>alternate_unit_id</c> is legal precisely because its default is
    /// NULL</b> — SQLite refuses an added FK column with any other default. That is also why it could not have been
    /// <c>NOT NULL</c>.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 60. Every declaration below is
    /// byte-identical to its counterpart in <see cref="CreateV1"/> — <c>SchemaMigrationEquivalenceTests</c>
    /// compares <c>PRAGMA table_info</c> (name/type/notnull/default/pk) AND the named indexes, so the two copies
    /// must not drift. v60 adds no index: neither column set is a lookup key, and an index nothing queries is
    /// write cost for nothing.</para>
    /// </summary>
    public const string MigrateV59ToV60 = """
        -- v60 (census 2.2/3.6): the master-level gaps. Purely additive: seven columns across two tables, all
        -- 0/NULL, nothing back-filled — the seeded trading heads included. See this constant's doc comment.

        -- 2.2: the vendor's five Group behavioural fields. "Nature of Group" adds NO column — groups.nature has
        -- existed since v1 and the gap was reachability (T1-31), which is fixed in GroupService and the screen.
        ALTER TABLE groups ADD COLUMN behaves_like_sub_ledger     INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE groups ADD COLUMN nett_balances_for_reporting INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE groups ADD COLUMN used_for_calculation        INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE groups ADD COLUMN affects_gross_profits       INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE groups ADD COLUMN purchase_allocation_method  INTEGER     NULL;

        -- 3.6: the Stock Item's Alternate Unit and its factor. NULL default is REQUIRED by SQLite for an added
        -- column carrying a REFERENCES clause. No quantity is stored in the alternate unit anywhere.
        ALTER TABLE stock_items ADD COLUMN alternate_unit_id          TEXT    NULL REFERENCES units(id);
        ALTER TABLE stock_items ADD COLUMN alternate_conversion_micro INTEGER NULL;
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v61 — MULTIPLE GST REGISTRATIONS (census 6.23) and the GST CLASSIFICATION MASTER (census 6.25). Object
    // names are published here ONCE so the migration, CreateV1, the downgrade and the tests all speak about the
    // SAME set and cannot drift.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The two tables v61 adds — the exact set <see cref="MigrateV60ToV61"/> creates and
    /// <c>SchemaDowngrade.V61ToV60</c> drops.</summary>
    public static readonly IReadOnlyList<string> V61Tables =
        new[] { "gst_registrations", "gst_classifications" };

    /// <summary>The two indexes v61 adds, one per table (both are per-company lookups, which is the only way
    /// either table is ever read).</summary>
    public static readonly IReadOnlyList<string> V61Indexes =
        new[] { "ix_gst_registrations_company", "ix_gst_classifications_company" };

    /// <summary>The one <c>companies</c> column v61 adds — the operator's override of the first registration's
    /// vendor <i>Registration Name</i>.</summary>
    public static readonly IReadOnlyList<string> V61CompanyColumns =
        new[] { "gst_primary_registration_name" };

    /// <summary>The one <c>vouchers</c> column v61 adds — the registration the voucher was recorded under.</summary>
    public static readonly IReadOnlyList<string> V61VoucherColumns = new[] { "gst_registration_id" };

    /// <summary>
    /// v60 → v61 (census rows 6.23 / 6.25): <b>multiple GST registrations inside one company</b>, and the
    /// <b>GST Classification</b> master.
    ///
    /// <para><b>R7 — ATTESTED, BOTH ROWS, AND THE FIRST ONE'S ARCHITECTURE IS ATTESTED TOO.</b> 6.23 is
    /// <c>help.tallysolutions.com/set-up-gst-details-in-company/</c>: the product has "<i>the facility of
    /// maintaining a single Company data with multiple GST registrations, while enabling you to record
    /// transactions and view report for any specific GST registration or all GST registrations</i>", set up by
    /// turning "<i>Create another GST Registration for the Company</i>" to <i>Yes</i>, with a
    /// <i>Registration Name</i> the product "<i>auto-generates … based on the State … for example Karnataka
    /// Registration</i>"; and vouchers are attributed by "<i>press F3 (Company/Tax Registration) and select the
    /// registration under which you want to create the voucher</i>". 6.25 is
    /// <c>help.tallysolutions.com/tally-prime/gst-master-setup/india-gst-create-use-and-update-gst-classifications-tally/</c>:
    /// "<i>GST Classifications … are a powerful tool for recording tax rates and other details for categories of
    /// goods and services that attract a common GST rate</i>", created at <i>Gateway of Tally &gt; Create &gt; …
    /// GST Classification</i> with the HSN/SAC and GST-Rate sections this table mirrors.</para>
    ///
    /// <para>🔴 <b>THE ONE THING TO UNDERSTAND ABOUT THIS MIGRATION: IT BACK-FILLS NOTHING, AND THAT IS THE
    /// SAFETY PROPERTY, NOT A SHORTCUT.</b> The obvious design — promote every company's existing GSTIN into a
    /// row of <c>gst_registrations</c>, then stamp that row's id onto all of its vouchers — would have run a
    /// data-moving <c>UPDATE</c> over every voucher in every shipped book, on the field that decides which GST
    /// return a supply is filed in. Instead the first registration <b>stays in the <c>companies</c> columns it
    /// has always lived in</b>, and <c>vouchers.gst_registration_id</c> is defined so that <b>NULL means exactly
    /// that registration</b>. Every pre-v61 voucher is already NULL, so every pre-v61 voucher already attributes
    /// correctly — the back-fill is a no-op and is exact <i>by construction</i>, not because a statement is
    /// believed to have run correctly once. There is deliberately no <c>UPDATE</c> below.</para>
    ///
    /// <para>🔴 <b>AND THE RETURNS ARE GATED IN CODE, NOT BY DISCIPLINE.</b> Every GST return this product ships
    /// — GSTR-1, GSTR-3B, GSTR-9, GSTR-4, CMP-08, the e-Invoice and e-Way surfaces, 2B reconciliation, ITC —
    /// funnels through <c>GstReportSupport.PostedDirectionalVouchers</c> / <c>RcmLines</c>. Both now REFUSE to
    /// yield anything for a company holding more than one registration unless the caller names which one, because
    /// a return folded over two registrations is a <b>wrong filed document</b>, not a wrong screen. A company
    /// with one registration never reaches that refusal and computes byte-identically to v60 (ER-13).</para>
    ///
    /// <para><b>The classification is a master, not a sixth hierarchy level.</b> The vendor applies one by
    /// assignment ("<i>Press Alt+S (Set Rate), and select the GST Classification</i>", after which "<i>tax details
    /// automatically populate</i>"), i.e. a COPY into the target master's own GST block. No page states where a
    /// classification would sit in the documented rate hierarchy, so none is invented and <b>no resolved rate
    /// changes on any existing book</b>. <c>nature_of_transaction</c> is stored and shown and read by nothing —
    /// the vendor names the field but publishes neither its value set nor any arithmetic that follows from it.</para>
    ///
    /// <para><b>Central and State tax get no columns</b> because the vendor shows them auto-calculated from the
    /// integrated rate. Storing them would create two figures that could disagree about a tax rate; they are
    /// derived halves of <c>rate_bp</c> on the domain object instead.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 61. Every declaration below is
    /// byte-identical to its counterpart in <see cref="CreateV1"/> — <c>SchemaMigrationEquivalenceTests</c>
    /// compares <c>PRAGMA table_info</c> (name/type/notnull/default/pk) AND the named indexes, so the two copies
    /// must not drift. The <c>REFERENCES gst_registrations(id)</c> clause on the added <c>vouchers</c> column is
    /// legal only because its default is NULL — SQLite refuses an added FK column with any other default, which
    /// is the same constraint <see cref="MigrateV59ToV60"/> records for <c>alternate_unit_id</c>.</para>
    /// </summary>
    public const string MigrateV60ToV61 = """
        -- v61 (census 6.23/6.25): multiple GST registrations in one company, and the GST Classification master.
        -- Purely additive: two tables, two indexes, one companies column, one vouchers column. NOTHING is
        -- back-filled and there is no UPDATE here — NULL on vouchers.gst_registration_id already means "the
        -- company's own registration". See this constant's doc comment.

        -- 6.23: the ADDITIONAL registrations only. The first stays in the companies columns that already hold it.
        CREATE TABLE gst_registrations (
            id                         TEXT    NOT NULL PRIMARY KEY,
            company_id                 TEXT    NOT NULL REFERENCES companies(id),
            name                       TEXT    NOT NULL,   -- vendor "Registration Name", e.g. "Karnataka Registration"
            state_code                 TEXT    NOT NULL,   -- 2-digit GST State/UT code; unique per company
            gstin                      TEXT        NULL,   -- 15-char GSTIN/UIN
            registration_type          INTEGER NOT NULL DEFAULT 0,  -- GstRegistrationType ordinal (Regular = 0)
            applicable_from            TEXT        NULL,   -- ISO yyyy-MM-dd
            periodicity                INTEGER NOT NULL DEFAULT 0,  -- GstReturnPeriodicity ordinal (Monthly = 0)
            assessee_other_territory   INTEGER NOT NULL DEFAULT 0   -- 0/1 vendor "Assessee of Other Territory"
        );
        CREATE INDEX ix_gst_registrations_company ON gst_registrations(company_id);

        -- 6.25: the GST Classification master. central/state tax are DERIVED halves of rate_bp, never stored.
        CREATE TABLE gst_classifications (
            id                     TEXT    NOT NULL PRIMARY KEY,
            company_id             TEXT    NOT NULL REFERENCES companies(id),
            name                   TEXT    NOT NULL,   -- unique per company (case-insensitively)
            hsn_sac                TEXT        NULL,   -- 4/6/8 digits
            description            TEXT        NULL,   -- vendor "Description"
            taxability             INTEGER NOT NULL DEFAULT 0,  -- GstTaxability ordinal (Taxable = 0)
            rate_bp                INTEGER     NULL,   -- INTEGRATED tax rate in basis points; NULL = none declared
            supply_type            INTEGER NOT NULL DEFAULT 0,  -- GstSupplyType ordinal (Goods = 0)
            nature_of_transaction  TEXT        NULL,   -- vendor "Nature of Transaction"; CAPTURED AND INERT
            cess_valuation_mode    INTEGER NOT NULL DEFAULT 0,  -- CessValuationMode ordinal
            cess_rate_bp           INTEGER NOT NULL DEFAULT 0,  -- ad-valorem cess, basis points
            cess_per_unit_paisa    INTEGER NOT NULL DEFAULT 0   -- vendor "Cess Rate per Unit", paisa
        );
        CREATE INDEX ix_gst_classifications_company ON gst_classifications(company_id);

        -- 6.23: the operator's override of the FIRST registration's vendor "Registration Name". NULL on every
        -- pre-v61 company ⇒ the vendor's auto-generated "<State> Registration".
        ALTER TABLE companies ADD COLUMN gst_primary_registration_name TEXT NULL;

        -- 6.23: the registration a voucher was recorded UNDER. NULL — every pre-v61 voucher — is the company's
        -- own registration, so this column needs (and gets) NO back-fill. NULL default is also REQUIRED by SQLite
        -- for an added column carrying a REFERENCES clause.
        ALTER TABLE vouchers ADD COLUMN gst_registration_id TEXT NULL REFERENCES gst_registrations(id);
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v67 — THE AREA-2/3 MASTER-FIELD STORAGE MIGRATION (census rows 2.4, 2.7, 2.9, 2.11 and 3.7; cluster C2).
    // Object names are published here ONCE so the migration, CreateV1, the downgrade and the tests all speak
    // about the SAME set and cannot drift.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The eleven <c>voucher_types</c> columns v67 adds (census 2.4) — the exact set
    /// <see cref="MigrateV66ToV67"/> adds and <c>SchemaDowngrade.V67ToV66</c> removes.</summary>
    public static readonly IReadOnlyList<string> V67VoucherTypeColumns =
        new[]
        {
            "use_effective_dates", "optional_by_default", "default_accounting_allocations",
            "whatsapp_after_saving", "generate_payment_link_after_saving",
            "default_print_template", "default_print_title", "default_bank_ledger_id",
            "default_jurisdiction", "print_declaration", "print_terms_and_conditions",
        };

    /// <summary>The one <c>cost_categories</c> column v67 adds (census 2.7).</summary>
    public static readonly IReadOnlyList<string> V67CostCategoryColumns = new[] { "alias" };

    /// <summary>The one <c>budget_lines</c> column v67 adds (census 2.9).</summary>
    public static readonly IReadOnlyList<string> V67BudgetLineColumns = new[] { "cost_centre_id" };

    /// <summary>The five <c>currencies</c> columns v67 adds (census 2.11). The sixth vendor formatting option,
    /// <i>Number of decimal places</i>, is the pre-existing <c>decimal_places</c> and is NOT re-added.</summary>
    public static readonly IReadOnlyList<string> V67CurrencyColumns =
        new[]
        {
            "show_amounts_in_millions", "suffix_symbol_to_amount", "space_between_amount_and_symbol",
            "decimal_word", "decimal_places_for_words",
        };

    /// <summary>The two <c>godowns</c> columns v67 adds (census 3.7) — each one F12-gated by its
    /// <see cref="V67CompanyColumns"/> switch.</summary>
    public static readonly IReadOnlyList<string> V67GodownColumns =
        new[] { "allow_storage_of_materials", "address" };

    /// <summary>The two <c>companies</c> F12 switches v67 adds (census 3.7) that GATE
    /// <see cref="V67GodownColumns"/>.</summary>
    public static readonly IReadOnlyList<string> V67CompanyColumns =
        new[] { "config_allow_storage_of_materials", "config_use_address_for_locations" };

    /// <summary>
    /// v66 → v67 (census rows <b>2.4</b> Voucher Type master, <b>2.7</b> Cost Category master, <b>2.9</b> Budget
    /// master, <b>2.11</b> Currency master, <b>3.7</b> Godown master): <b>twenty-two</b> columns across six
    /// tables, in ONE migration rather than five bumps, because no two of them interact and a single rung is
    /// one downgrade chain instead of five.
    ///
    /// <para>🔴 <b>EVERY CAPTION BELOW WAS OPENED BY CONTENT ON help.tallysolutions.com ON 2026-10-16 AND IS
    /// QUOTED VERBATIM IN <see cref="CreateV1"/> BESIDE ITS COLUMN.</b> The four pages are
    /// <c>voucher-types-tally/</c>, <c>cost-centre-or-profit-centre-tally/</c>, <c>budgets-tally/</c>,
    /// <c>create-alter-or-delete-currencies/</c> and
    /// <c>inventory-storage-using-godowns-locations-tally/</c>. Nothing here is inferred from the internal
    /// catalog, and nothing is taken from a Tally.ERP 9 page (R7, ruling 14).</para>
    ///
    /// <para>🔴 <b>WHAT IS DELIBERATELY NOT HERE — census row 2.10 (Scenario master), AND THE REASON IS THAT THE
    /// VENDOR ANSWERED THE ROW'S OWN PRECONDITION AGAINST IT.</b> Row 2.10 names <i>"no period"</i> as a gap and
    /// this migration was briefed to add a scenario period from/to. <b>It does not, because the vendor's
    /// TallyPrime Scenario Creation screen HAS NO PERIOD FIELD.</b>
    /// <c>help.tallysolutions.com/tally-prime/financial-controlling/scenarios-tally/</c>, opened by content
    /// 2026-10-16, lists the screen's fields as <i>Name</i>, <i>Include actuals</i> and the voucher types to
    /// <i>Include</i> / <i>Exclude</i>; the period is chosen on the REPORT the scenario is applied to, not on
    /// the master. Adding <c>scenarios.period_from</c> / <c>period_to</c> would have been an INVENTION shipped
    /// under a fidelity row, and a round-trip test over it would have pinned the wrong answer. The census cell
    /// is wrong on this clause and is left for A14/A12 to correct; no column is added for it.</para>
    ///
    /// <para>🔴 <b>THE GODOWN PAIR IS F12-GATED AND THAT IS WHY IT IS FOUR COLUMNS, NOT TWO.</b> The vendor
    /// shows neither <i>Allow storage of materials</i> nor the Locations address on the Godown Creation screen
    /// until its F12 (Configure) switch is set — <i>"setting this option to Yes to displays the Allow storage of
    /// materials option on the Godown Creation screen"</i>, under the page's own rule <i>"What you see on the
    /// screen can vary based on your choices. Press F12 (Configure) to change the options."</i> So each godown
    /// column arrives with a company-level switch (<see cref="V67CompanyColumns"/>) that gates its display.
    /// Adding the two godown fields unconditionally would ITSELF be a divergence, and no round-trip test would
    /// have caught the wrong build.</para>
    ///
    /// <para>🔴 <b>NOTHING IS BACK-FILLED — there is no <c>UPDATE</c> in this migration at all, and that is
    /// exact by construction rather than by a statement that ran correctly once.</b> Every added flag's DEFAULT
    /// is the behaviour this build already had: 0 for the five voucher-type flags, the three currency
    /// formatting flags and the two F12 switches; <b>1</b> for <c>godowns.allow_storage_of_materials</c>,
    /// because the vendor says <i>"By default, each godown can store materials"</i> and that is precisely what
    /// every pre-v67 godown did. Every added text/id column is NULL, meaning "not set", which is what every
    /// pre-v67 row meant. <c>currencies.decimal_places_for_words</c> is <b>NULLable with no default</b> on
    /// purpose: 0 places is not "fall back to <c>decimal_places</c>", and falling back is the pre-v67
    /// behaviour. ER-13 holds on all twenty-two.</para>
    ///
    /// <para>🔴 <b>NO <c>DEFAULT</c> CLAUSE DRIFT.</b> <c>ALTER TABLE … ADD COLUMN</c> and the
    /// <see cref="CreateV1"/> declarations must agree on name/type/notnull/default/pk —
    /// <c>SchemaMigrationEquivalenceTests</c> compares <c>PRAGMA table_info</c> across a full v1 → current
    /// replay, so the two copies of each line must not drift. The NULL defaults on
    /// <c>voucher_types.default_bank_ledger_id</c> and <c>budget_lines.cost_centre_id</c> are also
    /// <b>required</b> by SQLite for an added column carrying a <c>REFERENCES</c> clause.</para>
    ///
    /// <para>⚠️ <b>FIVE OF THE SIX TABLES ARE FK PARENTS</b> — <c>voucher_types</c>, <c>cost_categories</c>,
    /// <c>currencies</c>, <c>godowns</c> and <c>companies</c> are all referenced — so
    /// <c>SchemaDowngrade.V67ToV66</c> MUST use <c>RebuildPreservingShape</c> and not <c>DropColumns</c> on
    /// every one of them: a <c>CREATE … AS SELECT</c> rebuild of a parent silently loses the PRIMARY KEY, the
    /// <c>foreign key mismatch</c> failure <c>SchemaDowngrade.V56ToV55</c> records. <c>budget_lines</c> is the
    /// one child, and it is rebuilt the same way for the same reason it is safer to: see
    /// <c>SchemaDowngrade.V67ToV66</c> for the one residual that rebuild carries.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 67.</para>
    /// </summary>
    public const string MigrateV66ToV67 = """
        -- v67 (census 2.4, 2.7, 2.9, 2.11, 3.7 — cluster C2). Twenty-two columns across six tables. Every
        -- caption is vendor-verbatim; see this constant's doc comment for the five pages and for why census row
        -- 2.10's "no period" clause is DECLINED rather than built. Declarations byte-identical to their
        -- counterparts in CreateV1. There is deliberately no UPDATE.

        -- census 2.4: the eleven remaining attested Voucher Type fields (help.tallysolutions.com/voucher-types-
        -- tally/). All five flags 0 and all six text fields NULL = exactly what this build did before v67.
        ALTER TABLE voucher_types ADD COLUMN use_effective_dates               INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE voucher_types ADD COLUMN optional_by_default               INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE voucher_types ADD COLUMN default_accounting_allocations    INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE voucher_types ADD COLUMN whatsapp_after_saving             INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE voucher_types ADD COLUMN generate_payment_link_after_saving INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE voucher_types ADD COLUMN default_print_template            TEXT        NULL;
        ALTER TABLE voucher_types ADD COLUMN default_print_title               TEXT        NULL;
        ALTER TABLE voucher_types ADD COLUMN default_bank_ledger_id            TEXT        NULL REFERENCES ledgers(id);
        ALTER TABLE voucher_types ADD COLUMN default_jurisdiction              TEXT        NULL;
        ALTER TABLE voucher_types ADD COLUMN print_declaration                 TEXT        NULL;
        ALTER TABLE voucher_types ADD COLUMN print_terms_and_conditions        TEXT        NULL;

        -- census 2.7: the Cost CATEGORY alias the vendor attests and cost_centres has carried since v3. NULL =
        -- no alias = every pre-v67 category.
        ALTER TABLE cost_categories ADD COLUMN alias                   TEXT        NULL;

        -- census 2.9: the third budget target — a cost centre. NULL on every pre-v67 line, each of which is a
        -- group or a ledger target. NULL default REQUIRED by SQLite for an added REFERENCES column.
        ALTER TABLE budget_lines ADD COLUMN cost_centre_id TEXT       NULL REFERENCES cost_centres(id);

        -- census 2.11: five of the vendor's SIX currency formatting options. The sixth, "Number of decimal
        -- places", is the pre-existing currencies.decimal_places and is NOT added again. decimal_places_for_words
        -- is NULLable with NO default because 0 places is not "fall back to decimal_places", and falling back is
        -- the pre-v67 behaviour.
        ALTER TABLE currencies ADD COLUMN show_amounts_in_millions        INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE currencies ADD COLUMN suffix_symbol_to_amount         INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE currencies ADD COLUMN space_between_amount_and_symbol INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE currencies ADD COLUMN decimal_word                    TEXT        NULL;
        ALTER TABLE currencies ADD COLUMN decimal_places_for_words        INTEGER     NULL;

        -- census 3.7: the two Godown Creation fields. DEFAULT 1 on allow_storage_of_materials is the VENDOR'S
        -- OWN default ("By default, each godown can store materials") and the only behaviour this build had.
        ALTER TABLE godowns ADD COLUMN allow_storage_of_materials INTEGER NOT NULL DEFAULT 1;
        ALTER TABLE godowns ADD COLUMN address            TEXT       NULL;

        -- census 3.7: the two F12 (Configure) switches that GATE the two godown columns above. Both 0 — a
        -- pre-v67 company had neither switch — so the Godown Creation screen shows exactly what it showed.
        ALTER TABLE companies ADD COLUMN config_allow_storage_of_materials INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE companies ADD COLUMN config_use_address_for_locations  INTEGER NOT NULL DEFAULT 0;
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v70 — A BUDGET'S PARENT IS ANOTHER BUDGET (census row 2.9, "no nested budget"). One table, one foreign key.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The scratch table <see cref="MigrateV69ToV70"/> parks the budget headers in while <c>budgets</c> is
    /// re-declared. It never survives the transaction; a test asserts it is gone.</summary>
    public const string V70BudgetsScratchTable = "budgets_v69_scratch";

    /// <summary>
    /// v69 → v70 (census row <b>2.9</b>, the open clause <i>"no nested budget"</i>): re-points
    /// <c>budgets.under_id</c> from <c>REFERENCES groups(id)</c> to <c>REFERENCES budgets(id)</c>, so a budget can be
    /// filed under another budget and the List of Budgets can show the hierarchy.
    ///
    /// <para>🔴 <b>Fidelity (R7, ruling 14).</b> <c>help.tallysolutions.com/budgets-tally/</c>, the November 3, 2025
    /// version (web.archive.org snapshot 20260310093634, re-read BY CONTENT 2026-11-22): <i>"Suppose, you want to
    /// create a budget for the overall department, you need to create the budget under Primary from the List of
    /// Budgets. After the Department Budget is created, you can further go ahead and create specific Department
    /// Budgets such as Sales Department Budget, Marketing Department Budget and so on under the main Department
    /// Budget. This shows the budget structure in a hierarchical form."</i> ⚠️ <b>The live page (re-written
    /// November 19, 2026) now reads, under Create a Budget, <i>"Under: Select Primary or any other predefined
    /// groups"</i></b> while still saying <i>"create multiple budgets with a hierarchical structure"</i>. The two
    /// versions conflict; this rung follows the one that explains the hierarchy, and the conflict is recorded in
    /// docs/invented-vs-cloned.md §2AD (IV-325).</para>
    ///
    /// <para>🔴 <b>WHY A REBUILD AND NOT AN ALTER.</b> SQLite cannot change a column's <c>REFERENCES</c> target in
    /// place. The headers are copied to <see cref="V70BudgetsScratchTable"/>, <c>budgets</c> is dropped and
    /// re-declared with the EXACT text <see cref="CreateV1"/> carries (so the migrated <c>sqlite_master.sql</c> is
    /// byte-identical to a fresh book's — a <c>RENAME</c> would have rewritten the name into a quoted
    /// <c>"budgets"</c>), the rows are copied back in their original <c>rowid</c> order (the reader orders by
    /// <c>rowid</c>), and the one index is recreated. <c>budgets</c> is the FK PARENT of
    /// <c>budget_lines.budget_id</c>, so the store runs this with <c>PRAGMA foreign_keys = OFF</c> around the
    /// transaction and checks <c>PRAGMA foreign_key_check</c> before it commits; the primary key, the ids and so
    /// every budget line survive untouched.</para>
    ///
    /// <para>🔴 <b>EVERY LEGACY <c>under_id</c> IS CLEARED, ON PURPOSE.</b> Under v69 the column could hold only a
    /// GROUP id (the FK enforced it), and no screen had written one since W10 gb removed the group picker. A group
    /// id is not a budget id, so carrying it across would be an FK violation, and re-reading it as "under this
    /// group" would preserve a meaning the vendor shape never had. Every such budget becomes Primary, which is
    /// what every budget this product's screen has written already was.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 70.</para>
    /// </summary>
    public const string MigrateV69ToV70 = """
        CREATE TABLE budgets_v69_scratch AS
            SELECT rowid AS old_rowid, id, company_id, name, period_from, period_to FROM budgets;
        DROP TABLE budgets;
        CREATE TABLE budgets (
            id            TEXT    NOT NULL PRIMARY KEY,
            company_id    TEXT    NOT NULL REFERENCES companies(id),
            name          TEXT    NOT NULL,
            under_id      TEXT        NULL REFERENCES budgets(id),   -- v70 (census 2.9): the parent BUDGET; NULL = Primary
            period_from   TEXT    NOT NULL,   -- ISO yyyy-MM-dd
            period_to     TEXT    NOT NULL    -- ISO yyyy-MM-dd, ≥ period_from
        );
        INSERT INTO budgets (id, company_id, name, under_id, period_from, period_to)
            SELECT id, company_id, name, NULL, period_from, period_to
            FROM budgets_v69_scratch ORDER BY old_rowid;
        DROP TABLE budgets_v69_scratch;
        CREATE INDEX ix_budgets_company         ON budgets(company_id);
        """;

    // ────────────────────────────────────────
    // v76 — THE ANNUAL-COMPUTATION MARK (T2-212 (5), wave 19 track pd). Object names are published here ONCE so the
    // migration, CreateV1, the downgrade and the tests all speak about the SAME set.
    // ────────────────────────────────────────

    /// <summary>The <c>vouchers</c> column v76 adds.</summary>
    public static readonly IReadOnlyList<string> V76VoucherColumns = new[] { "gst_annual_override" };

    /// <summary>
    /// v75 → v76 (T2-212 (5)): a voucher's standing on the GST Annual Computation set by hand — accepted as valid (1) or
    /// ignored with conflicts (2) — the stored flag behind Ctrl+J's <i>Transactions Accepted as Valid</i> and <i>Vouchers
    /// Ignored with Conflicts</i>.
    ///
    /// <para>🔴 <b>NOTHING IS BACK-FILLED.</b> The column defaults to 0, which reads "not marked": every pre-v76 voucher
    /// reads exactly as it did at v75 (ER-13). There is no <c>UPDATE</c>.</para>
    ///
    /// <para>Keyed by its table so the store can skip it for a MINIMAL legacy fixture that never built it, the guard
    /// the v73 to v75 rungs use. Run inside a transaction that bumps <c>schema_version</c> to 76.</para>
    /// </summary>
    public static readonly IReadOnlyList<(string Table, string Sql)> MigrateV75ToV76Steps = new[]
    {
        ("vouchers", "ALTER TABLE vouchers ADD COLUMN gst_annual_override INTEGER NOT NULL DEFAULT 0;"),
    };

    /// <summary>The whole v76 rung as one script — for a caller that knows the table exists.</summary>
    public static string MigrateV75ToV76 => string.Join(Environment.NewLine, MigrateV75ToV76Steps.Select(st => st.Sql));

    // ────────────────────────────────────────
    // v75 — THE GST PARTY TYPE AND THE IMPORT-OF-GOODS FLAG (T2-212, wave 18 track nd). Object names are published
    // here ONCE so the migration, CreateV1, the downgrade and the tests all speak about the SAME set.
    // ────────────────────────────────────────

    /// <summary>The <c>ledgers</c> column v75 adds.</summary>
    public static readonly IReadOnlyList<string> V75LedgerColumns = new[] { "party_gst_party_type" };

    /// <summary>The <c>vouchers</c> column v75 adds.</summary>
    public static readonly IReadOnlyList<string> V75VoucherColumns = new[] { "import_of_goods" };

    /// <summary>
    /// v74 → v75 (T2-212): a party ledger's GST party type — SEZ or deemed export — and a purchase's import-of-goods
    /// flag, which GSTR-9 Tables 4D / 4E / 5B / 6E and the annual computation's rows of those names read.
    ///
    /// <para>🔴 <b>NOTHING IS BACK-FILLED.</b> Both columns default to 0, which reads "an ordinary party" and "not an
    /// import": every pre-v75 row reads exactly as it did at v74 (ER-13). There is no <c>UPDATE</c>.</para>
    ///
    /// <para>Keyed by its table so the store can skip it for a MINIMAL legacy fixture that never built it, the guard
    /// the v73 and v74 rungs use. Run inside a transaction that bumps <c>schema_version</c> to 75.</para>
    /// </summary>
    public static readonly IReadOnlyList<(string Table, string Sql)> MigrateV74ToV75Steps = new[]
    {
        ("ledgers", "ALTER TABLE ledgers ADD COLUMN party_gst_party_type     INTEGER NOT NULL DEFAULT 0;"),
        ("vouchers", "ALTER TABLE vouchers ADD COLUMN import_of_goods     INTEGER NOT NULL DEFAULT 0;"),
    };

    /// <summary>The whole v75 rung as one script — for a caller that knows both tables exist.</summary>
    public static string MigrateV74ToV75 => string.Join(Environment.NewLine, MigrateV74ToV75Steps.Select(st => st.Sql));

    // ────────────────────────────────────────
    // v74 — THE KEYED TERMS OF A DISCOUNTED ITEM-INVOICE LINE (T2-11, wave 17 track ma). Object names are published
    // here ONCE so the migration, CreateV1, the downgrade and the tests all speak about the SAME set.
    // ────────────────────────────────────────

    /// <summary>The two <c>voucher_inventory_lines</c> columns v74 adds.</summary>
    public static readonly IReadOnlyList<string> V74VoucherInventoryLineColumns =
        new[] { "list_rate_paisa", "discount_percent_millis" };

    /// <summary>
    /// v73 → v74 (T2-11): the list rate and the discount % the operator keyed on an item-invoice line, beside the
    /// discounted <c>rate_paisa</c> that posts. Only the product was stored before, so a sales item invoice could not
    /// be re-opened. <c>discount_percent_millis</c> is percent × 1,000, the scale <c>price_list_lines</c> uses.
    ///
    /// <para>🔴 <b>NOTHING IS BACK-FILLED, AND NOTHING MAY BE.</b> A pre-v74 line may hold a discounted rate whose list
    /// rate was never written down; both columns stay NULL, which reads "not recorded". There is no <c>UPDATE</c>, so
    /// every pre-v74 row and every figure on it reads exactly as it did at v73 (ER-13).</para>
    ///
    /// <para>Keyed by its table so the store can skip it for a MINIMAL legacy fixture that never built it, the guard
    /// the v73 rung uses. Run inside a transaction that bumps <c>schema_version</c> to 74.</para>
    /// </summary>
    public static readonly IReadOnlyList<(string Table, string Sql)> MigrateV73ToV74Steps = new[]
    {
        ("voucher_inventory_lines",
            "ALTER TABLE voucher_inventory_lines ADD COLUMN list_rate_paisa         INTEGER NULL;"),
        ("voucher_inventory_lines",
            "ALTER TABLE voucher_inventory_lines ADD COLUMN discount_percent_millis INTEGER NULL;"),
    };

    /// <summary>The whole v74 rung as one script — for a caller that knows the table exists.</summary>
    public static string MigrateV73ToV74 => string.Join(Environment.NewLine, MigrateV73ToV74Steps.Select(st => st.Sql));

    // ────────────────────────────────────────
    // v73 — THE TRANSPORTER CATEGORY (T2-188, wave 15 track kb). Object names are published here ONCE so the
    // migration, CreateV1, the downgrade and the tests all speak about the SAME set.
    // ────────────────────────────────────────

    /// <summary>The <c>nature_of_payment</c> column v73 adds.</summary>
    public static readonly IReadOnlyList<string> V73NatureOfPaymentColumns = new[] { "allow_transporter_category" };

    /// <summary>The <c>ledgers</c> column v73 adds.</summary>
    public static readonly IReadOnlyList<string> V73LedgerColumns = new[] { "is_transporter" };

    /// <summary>The <c>tds_lines</c> column v73 adds.</summary>
    public static readonly IReadOnlyList<string> V73TdsLineColumns = new[] { "exempt_in_lieu_of_pan" };

    /// <summary>
    /// v72 → v73 (T2-188): three 0/1 columns, one per table — <c>nature_of_payment.allow_transporter_category</c> (the
    /// vendor's F12 <i>Allow transporter category</i> option), <c>ledgers.is_transporter</c> (the party is a declared
    /// transporter; ours, IV-443) and <c>tds_lines.exempt_in_lieu_of_pan</c> (the posted line deducted nothing under the
    /// carve-out and is reported under <i>Exempt in lieu of PAN</i> in Form 26Q).
    ///
    /// <para>🔴 <b>Fidelity (R7, ruling 14), opened BY CONTENT 2026-12-03.</b> help.tallysolutions.com/create-tds-masters/
    /// (last updated 2026-11-18): <i>"Set Allow transporter category to Yes, to capture the value of transaction recorded
    /// with party having PAN, under Exempt in lieu of PAN available in Form 26Q."</i> Statute: Income-tax Act, 1961
    /// §194C(6); Income-tax Act, 2025 §393(4) Table Sl. No. 8(a) (incometaxindia.gov.in).</para>
    ///
    /// <para>🔴 <b>NOTHING IS BACK-FILLED.</b> DEFAULT 0 is "option off / not a transporter / not exempt", which is what
    /// every pre-v73 row was (none of the three existed), so every TDS computation and every return reads exactly as
    /// it did at v72 (ER-13). There is no <c>UPDATE</c>.</para>
    ///
    /// <para>Each step is keyed by its table so the store can skip a table a MINIMAL legacy test fixture never built
    /// (the same guard the v71 rung uses). Run inside a transaction that bumps <c>schema_version</c> to 73.</para>
    /// </summary>
    public static readonly IReadOnlyList<(string Table, string Sql)> MigrateV72ToV73Steps = new[]
    {
        ("nature_of_payment",
            "ALTER TABLE nature_of_payment ADD COLUMN allow_transporter_category INTEGER NOT NULL DEFAULT 0;"),
        ("ledgers",
            "ALTER TABLE ledgers ADD COLUMN is_transporter           INTEGER NOT NULL DEFAULT 0;"),
        ("tds_lines",
            "ALTER TABLE tds_lines ADD COLUMN exempt_in_lieu_of_pan  INTEGER NOT NULL DEFAULT 0;"),
    };

    /// <summary>The whole v73 rung as one script (every step, in order) — for a caller that knows all three tables
    /// exist. The store runs <see cref="MigrateV72ToV73Steps"/> step by step instead.</summary>
    public static string MigrateV72ToV73 => string.Join(Environment.NewLine, MigrateV72ToV73Steps.Select(st => st.Sql));

    // ────────────────────────────────────────
    // v72 — DATED TDS / TCS RATE HISTORY (census rows 6.28 clause ii and 6.36). Object names are published here ONCE
    // so the migration, CreateV1, the downgrade and the tests all speak about the SAME set.
    // ────────────────────────────────────────

    /// <summary>The two tables v72 adds — the exact set <see cref="MigrateV71ToV72"/> creates and
    /// <c>SchemaDowngrade.V72ToV71</c> drops.</summary>
    public static readonly IReadOnlyList<string> V72Tables =
        new[] { "nature_of_payment_rate_lines", "nature_of_goods_rate_lines" };

    /// <summary>The two indexes v72 adds, one per <see cref="V72Tables"/> entry.</summary>
    public static readonly IReadOnlyList<string> V72Indexes =
        new[] { "ix_nature_of_payment_rate_lines_company", "ix_nature_of_goods_rate_lines_company" };

    /// <summary>
    /// v71 → v72 (census row <b>6.28</b> clause (ii) <i>"no dated rate history"</i>, and row <b>6.36</b>'s dated TCS
    /// history): two CHILD tables of <c>companies</c> holding the later dated rate lines of a Nature of Payment and a
    /// Nature of Goods.
    ///
    /// <para>🔴 <b>Fidelity (R7, ruling 14), opened BY CONTENT 2026-12-02.</b> help.tallysolutions.com/create-tds-masters/
    /// (last updated 2026-11-18): <i>"To view the history of Rate and Exemption Limit Details provided for different
    /// dates, press Ctrl+I (More Details) &gt; type or select TDS Details (History)"</i>; help.tallysolutions.com/
    /// tcs-faq-tally/ (last updated 2026-11-24): <i>"Press Ctrl+I (More Details) &gt; TCS Details (History)."</i>,
    /// <i>"Add a new line below the existing one."</i>, <i>"Applicable from: 01-Apr-2026."</i></para>
    ///
    /// <para>🔴 <b>NOTHING IS BACK-FILLED.</b> The master row's own rate and threshold columns are the FIRST line of
    /// the history and govern from the start of the books, exactly as they did at v71; a line here is a LATER
    /// revision. So an empty table is the v71 book, figure for figure (ER-13), and there is no INSERT or UPDATE here.
    /// Copying the master's figures into a "first line" row instead would hold one fact in two places that a later
    /// alteration could drive apart (IV-418). The nature id is a bare id (no FK): <c>nature_of_payment</c> and
    /// <c>nature_of_goods</c> are deleted and rewritten on every save, as <c>ledgers</c> and <c>tds_lines</c> already
    /// assume.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 72.</para>
    /// </summary>
    public const string MigrateV71ToV72 = """
        -- v72 (census 6.28 clause ii / 6.36): the DATED rate lines of a Nature of Payment / Nature of Goods. Purely
        -- additive: two CHILD tables of companies, two indexes, no column on any existing table, and NOTHING is
        -- back-filled — the master row is the first line, so an empty table is the v71 book figure for figure.
        CREATE TABLE nature_of_payment_rate_lines (
            company_id                 TEXT    NOT NULL REFERENCES companies(id),
            nature_id                  TEXT    NOT NULL,   -- bare nature_of_payment id (no FK, like ledgers and tds_lines)
            applicable_from            TEXT    NOT NULL,   -- ISO yyyy-MM-dd; the first date this line governs
            rate_with_pan_bp           INTEGER NOT NULL,   -- basis points (1000 = 10%)
            rate_without_pan_bp        INTEGER NOT NULL,   -- §206AA no-PAN rate in basis points
            single_threshold_micro     INTEGER     NULL,   -- single-transaction threshold, rupees × 1,000,000
            cumulative_threshold_micro INTEGER     NULL,   -- cumulative-FY threshold, rupees × 1,000,000
            PRIMARY KEY (nature_id, applicable_from)
        );
        CREATE INDEX ix_nature_of_payment_rate_lines_company ON nature_of_payment_rate_lines(company_id);
        CREATE TABLE nature_of_goods_rate_lines (
            company_id                 TEXT    NOT NULL REFERENCES companies(id),
            nature_id                  TEXT    NOT NULL,   -- bare nature_of_goods id (no FK, like ledgers and tcs_lines)
            applicable_from            TEXT    NOT NULL,   -- ISO yyyy-MM-dd; the first date this line governs
            rate_with_pan_bp           INTEGER NOT NULL,   -- basis points
            rate_without_pan_bp        INTEGER NOT NULL,   -- §206CC no-PAN rate in basis points
            threshold_micro            INTEGER     NULL,   -- value threshold, rupees × 1,000,000
            PRIMARY KEY (nature_id, applicable_from)
        );
        CREATE INDEX ix_nature_of_goods_rate_lines_company ON nature_of_goods_rate_lines(company_id);
        """;

    // ────────────────────────────────────────
    // v71 — THE NATURE OF REMITTANCE ON THE NATURE OF PAYMENT MASTER (census row 6.28, clause i). Object names are
    // published here ONCE so the migration, CreateV1, the downgrade and the tests all speak about the SAME set.
    // ────────────────────────────────────────

    /// <summary>The one <c>nature_of_payment</c> column v71 adds — the exact set <see cref="MigrateV70ToV71"/> adds
    /// and <c>SchemaDowngrade.V71ToV70</c> removes.</summary>
    public static readonly IReadOnlyList<string> V71NatureOfPaymentColumns = new[] { "nature_of_remittance" };

    /// <summary>
    /// v70 → v71 (census row <b>6.28</b>, clause (i) <i>"no Nature of Remittance"</i>): ONE nullable column,
    /// <c>nature_of_payment.nature_of_remittance</c>, holding the numeric remittance code the operator enters on the
    /// Nature of Payment master.
    ///
    /// <para>🔴 <b>Fidelity (R7, ruling 14).</b> help.tallysolutions.com/tds-faq-tally/, opened BY CONTENT
    /// 2026-11-24: <i>"manually enter the applicable Nature of Remittance in the Nature of Payment master."</i>; and
    /// help.tallysolutions.com/tally-prime/india-tds/form-27q-tally/ (FVU 8.2, Field 36): <i>"Enter the applicable
    /// numeric Nature of Remittance code in Field 36 as per Annexure 8."</i> The value is captured, stored and
    /// round-tripped; this product has no non-resident TDS return, so nothing files it (IV-378).</para>
    ///
    /// <para>🔴 <b>NOTHING IS BACK-FILLED.</b> NULL = "none entered", which is what every pre-v71 nature was
    /// (there was no field), so every TDS computation and every return reads exactly as it did at v70 (ER-13).
    /// There is no <c>UPDATE</c> in this migration. <c>nature_of_payment</c> is referenced by bare ids only (no
    /// foreign key names it), so the downgrade can rebuild it with <c>RebuildPreservingShape</c> and nothing
    /// dangles.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 71.</para>
    /// </summary>
    public const string MigrateV70ToV71 = """
        -- v71 (census 6.28 clause i): the Nature of Remittance on the Nature of Payment master. NULL = none
        -- entered = every pre-v71 nature, so there is deliberately no UPDATE. Declaration byte-identical to its
        -- counterpart in CreateV1.
        ALTER TABLE nature_of_payment ADD COLUMN nature_of_remittance       TEXT        NULL;
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v69 — THE OPTIONAL FLAG ON THE PURE-STOCK AGGREGATE (census row 5.7). Object names are published here ONCE so
    // the migration, CreateV1, the downgrade and the tests all speak about the SAME set.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The one <c>inventory_vouchers</c> column v69 adds — the exact set <see cref="MigrateV68ToV69"/> adds
    /// and <c>SchemaDowngrade.V69ToV68</c> removes.</summary>
    public static readonly IReadOnlyList<string> V69InventoryVoucherColumns = new[] { "optional" };

    /// <summary>
    /// v68 → v69 (census row <b>5.7</b>, Optional voucher): ONE column, <c>inventory_vouchers.optional</c>, which
    /// gives the pure-stock aggregate the Ctrl+L flag the accounting aggregate has carried since the start
    /// (<c>vouchers.optional</c>). The same rung also gives <c>voucher_edit_log.verb</c> its sixth ordinal,
    /// <c>SetPostDated = 5</c> (census row 5.8) — no DDL, because the column is already an INTEGER ordinal; the
    /// version marker is what tells an older build it cannot read that ordinal.
    ///
    /// <para>🔴 <b>Fidelity (R7, ruling 14).</b> help.tallysolutions.com/tally-prime/accounting/accounting-entry-tally/,
    /// opened BY CONTENT 2026-11-02: <i>"Any voucher in TallyPrime can be marked as Optional by pressing Ctrl+L
    /// (Optional) during voucher entry or in alteration mode."</i></para>
    ///
    /// <para>🔴 <b>NOTHING IS BACK-FILLED.</b> DEFAULT 0 = live, which is what every pre-v69 stock voucher was
    /// (there was no way to mark one Optional), so every closing stock reads exactly as it did at v68 (ER-13).
    /// There is no <c>UPDATE</c> in this migration.</para>
    ///
    /// <para>⚠️ <c>inventory_vouchers</c> is an FK <b>PARENT</b> (allocations, order lines, physical lines,
    /// additional-cost lines, job-work orders and material links all reference it), so
    /// <c>SchemaDowngrade.V69ToV68</c> uses <c>RebuildPreservingShape</c>, which keeps the PRIMARY KEY.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 69.</para>
    /// </summary>
    public const string MigrateV68ToV69 = """
        -- v69 (census 5.7): Ctrl+L on a stock/order voucher. DEFAULT 0 = live = every pre-v69 voucher, so there is
        -- deliberately no UPDATE. Declaration byte-identical to its counterpart in CreateV1.
        ALTER TABLE inventory_vouchers ADD COLUMN optional              INTEGER NOT NULL DEFAULT 0;
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v68 — THE PER-LEDGER NARRATION (census row 5.11, the second voucher-type user flag). Object names are
    // published here ONCE so the migration, CreateV1, the downgrade and the tests all speak about the SAME set.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The one <c>entry_lines</c> column v68 adds — the exact set <see cref="MigrateV67ToV68"/> adds and
    /// <c>SchemaDowngrade.V68ToV67</c> removes.</summary>
    public static readonly IReadOnlyList<string> V68EntryLineColumns = new[] { "narration" };

    /// <summary>
    /// v67 → v68 (census row <b>5.11</b>, Voucher-type user flags): ONE nullable column,
    /// <c>entry_lines.narration</c>, which gives the voucher type's <i>Provide narration for each ledger in
    /// voucher</i> flag (stored since v53 and, until this rung, read by nothing) the storage its behaviour needs.
    ///
    /// <para>🔴 <b>Fidelity (R7, ruling 14).</b> help.tallysolutions.com/voucher-types-tally/, opened BY CONTENT
    /// 2026-10-25, under <i>Configure Voucher Types → Set up transaction options</i>: <i>"Enable Provide narration
    /// for each ledger in voucher to add narration for individual ledgers"</i>. The narration therefore belongs to
    /// a LINE (one ledger posting), not to the voucher — which is why it lands on <c>entry_lines</c> and not on
    /// <c>vouchers.narration</c>, which keeps the voucher-level narration it has always held.</para>
    ///
    /// <para>🔴 <b>NOTHING IS BACK-FILLED.</b> NULL means "no line narration", which is exactly what every pre-v68
    /// line was, so every voucher reads, prints and exports exactly as it did at v67 (ER-13). There is no
    /// <c>UPDATE</c> in this migration.</para>
    ///
    /// <para>⚠️ <c>entry_lines</c> is an FK <b>PARENT</b> (bill, cost, bank, TDS, TCS and payroll detail all
    /// reference <c>entry_lines(id)</c>), so <c>SchemaDowngrade.V68ToV67</c> uses <c>RebuildPreservingShape</c>,
    /// which keeps the PRIMARY KEY; see that rung for the AUTOINCREMENT residual it carries.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 68.</para>
    /// </summary>
    public const string MigrateV67ToV68 = """
        -- v68 (census 5.11): the per-ledger narration. NULL = no line narration = every pre-v68 line, so there is
        -- deliberately no UPDATE. Declaration byte-identical to its counterpart in CreateV1.
        ALTER TABLE entry_lines ADD COLUMN narration             TEXT        NULL;
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v66 — VOUCHER-LEVEL GST REGISTRATION ATTRIBUTION'S STATEMENT HALF, AND THE PER-VOUCHER-TYPE INSERTION
    // BEHAVIOUR (USER RULING 30(3)+(4); census rows 5.5 and 6.23; gap register T2-121(ii), T2-125). Object names
    // are published here ONCE so the migration, CreateV1, the downgrade and the tests all speak about the SAME set
    // and cannot drift.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The one <c>voucher_types</c> column v66 adds — the exact set <see cref="MigrateV65ToV66"/> adds
    /// and <c>SchemaDowngrade.V66ToV65</c> removes.</summary>
    public static readonly IReadOnlyList<string> V66VoucherTypeColumns =
        new[] { "retain_original_voucher_no" };

    /// <summary>The one <c>gstr2b_snapshots</c> column v66 adds — the exact set <see cref="MigrateV65ToV66"/>
    /// adds and <c>SchemaDowngrade.V66ToV65</c> removes.</summary>
    public static readonly IReadOnlyList<string> V66Gstr2bSnapshotColumns =
        new[] { "gst_registration_id" };

    /// <summary>
    /// v65 → v66 (<b>USER RULING 30(3) and 30(4)</b>): the <b>two</b> columns that carry ruling 30's queued
    /// schema items, in ONE migration rather than two bumps.
    ///
    /// <para>🔴 <b>WHAT RULING 30 QUEUED, AND WHICH OF IT IS AND IS NOT HERE — stated in full, because the
    /// ruling named five things and this constant carries two of them.</b>
    /// <list type="number">
    ///   <item><b>(i) IN — census row 5.5, the per-voucher-type <i>"Numbering behaviour on the
    ///   insertion/deletion"</i> switch.</b> <c>voucher_types.retain_original_voucher_no</c>; see
    ///   <c>VoucherType.RetainOriginalVoucherNo</c> for the vendor quotes and
    ///   <c>Services.VoucherInsertion.Plan</c> for where it is honoured.</item>
    ///   <item><b>(ii) NOT IN — census row 5.10, alphanumeric voucher numbers.</b>
    ///   <c>Voucher.Number</c> is <c>int</c> and the vendor's Manual method permits arbitrary alphanumeric, so
    ///   closing it <b>changes a KEY TYPE</b> across ~90 source files and ~269 call sites. <b>It needs its own
    ///   wave.</b> Half-converting a key type is the one shape that cannot be made safe inside a migration that
    ///   is also doing four other things, so it is declined loudly rather than attempted. Row 5.10 stays
    ///   <c>PARTIAL</c> and stays blocked.</item>
    ///   <item><b>(iii) IN, and it needed NO DDL — the <c>SetOptional</c> edit-log ordinal.</b>
    ///   <c>voucher_edit_log.verb</c> is already an INTEGER ordinal column, so
    ///   <c>VoucherEditVerb.SetOptional = 4</c> adds a VALUE, not a column. It is nevertheless part of THIS
    ///   version rather than a free-floating change, because a v65 build reading a <c>4</c> would not know the
    ///   verb, and the version marker is what tells it so.</item>
    ///   <item>🔴 <b>(iv) NOT A MIGRATION AT ALL — the two dropped saved-view report parameters, and the premise
    ///   in the gap register is FALSE.</b> <c>T2-125(iv)</c> states that <i>"<c>SavedReportView</c> is persisted
    ///   through <c>Schema.cs</c> / <c>SqliteCompanyStore</c> / <c>Repositories.cs</c>, so extending it IS a
    ///   migration"</i>. It is not. <c>saved_views</c> has FOUR columns —
    ///   <c>id, company_id, name, config_json</c> — and the whole view is one opaque JSON blob in the last of
    ///   them (see the <c>saved_views</c> declaration in <see cref="CreateV1"/> and
    ///   <c>SqliteCompanyStore.Save(Guid, string, SavedReportView)</c>, whose SQL writes
    ///   <c>config_json = $json</c> and nothing else). Adding a field to the record therefore round-trips with
    ///   no schema change: a pre-v66 blob simply omits the key and the record's own default applies. <b>No
    ///   column is added here for it.</b></item>
    ///   <item><b>(v) IN — attribution storage, the STATEMENT half.</b>
    ///   <c>gstr2b_snapshots.gst_registration_id</c>. 🔴 <b>The VOUCHER half already exists and is NOT added
    ///   again:</b> <c>vouchers.gst_registration_id</c> has been on the book since v61 (see
    ///   <see cref="MigrateV60ToV61"/>), which is why the four findings behind T2-121(i) are about a missing
    ///   voucher-entry SURFACE and a missing import path rather than missing storage. What had no anchor at all
    ///   was the imported statement, and that is this column.</item>
    /// </list></para>
    ///
    /// <para>🔴 <b>BOTH COLUMNS BACK-FILL NOTHING, AND THAT IS EXACT BY CONSTRUCTION RATHER THAN BY A STATEMENT
    /// THAT RAN CORRECTLY ONCE — there is no <c>UPDATE</c> in this migration at all.</b>
    /// <c>retain_original_voucher_no</c> DEFAULT <b>0</b> is the vendor's own documented default
    /// (<i>Renumber Vouchers</i>) and is the only behaviour this build had before v66, so every existing type
    /// plans the identical insertion. <c>gst_registration_id</c> NULL means <i>the company's own first
    /// registration</i> — the same contract <c>vouchers.gst_registration_id</c> carries — and every pre-v66
    /// snapshot was imported against the primary's GSTIN, because the import path hard-coded it and the parser
    /// refused any other. ER-13 holds on both.</para>
    ///
    /// <para>🔴 <b>NO <c>DEFAULT</c> CLAUSE DRIFT.</b> <c>ALTER TABLE … ADD COLUMN</c> and the
    /// <see cref="CreateV1"/> declarations must agree on name/type/notnull/default/pk —
    /// <c>SchemaMigrationEquivalenceTests</c> compares <c>PRAGMA table_info</c> across a full v1 → current
    /// replay, so the two copies of each line must not drift. The NULL default on
    /// <c>gst_registration_id</c> is also <b>required</b> by SQLite for an added column carrying a
    /// <c>REFERENCES</c> clause, exactly as <see cref="MigrateV60ToV61"/> records for the voucher column.</para>
    ///
    /// <para>⚠️ <b>BOTH TABLES ARE FK PARENTS</b> — <c>inventory_vouchers.type_id</c> and
    /// <c>vouchers.type_id</c> reference <c>voucher_types(id)</c>, and <c>gstr2b_lines.snapshot_id</c>
    /// references <c>gstr2b_snapshots(id)</c> — so the inverse <c>SchemaDowngrade.V66ToV65</c> MUST use
    /// <c>RebuildPreservingShape</c> and not <c>DropColumns</c>: a <c>CREATE … AS SELECT</c> rebuild of a parent
    /// silently loses the PRIMARY KEY, the <c>foreign key mismatch</c> failure <c>SchemaDowngrade.V56ToV55</c>
    /// records.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 66.</para>
    /// </summary>
    public const string MigrateV65ToV66 = """
        -- v66 (USER RULING 30(3)+(4); census 5.5 and 6.23; T2-121(ii), T2-125). See this constant's doc comment
        -- for which of ruling 30's five queued items are here, which needed no DDL, and which is declined.
        -- Declarations byte-identical to their counterparts in CreateV1. There is deliberately no UPDATE.

        -- census 5.5: the per-type "Numbering behaviour on the insertion/deletion" switch. 0 = Renumber Vouchers
        -- = the vendor's own default and the only behaviour this build had before v66, so every existing type
        -- plans the identical insertion and nothing is back-filled (ER-13).
        ALTER TABLE voucher_types ADD COLUMN retain_original_voucher_no        INTEGER NOT NULL DEFAULT 0;

        -- census 6.23 / T2-121(ii): WHICH registration an imported GSTR-2B/2A was imported FOR. NULL — every
        -- pre-v66 snapshot — is the company's own first registration, so this column needs (and gets) NO
        -- back-fill. NULL default is also REQUIRED by SQLite for an added column carrying a REFERENCES clause.
        ALTER TABLE gstr2b_snapshots ADD COLUMN gst_registration_id    TEXT        NULL REFERENCES gst_registrations(id);
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v65 — THE MARKET VALUATION DIMENSION, AND THE REMEDIATION OF A COSTING METHOD THAT VALUED CLOSING STOCK AT
    // THE SELLING PRICE (census 3.4, defect T0-2, register IV-6; USER RULING 26). Object names are published here
    // ONCE so the migration, CreateV1, the downgrade and the tests all speak about the SAME set and cannot drift.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The three <c>stock_items</c> columns v65 adds — the exact set <see cref="MigrateV64ToV65"/> adds
    /// and <c>SchemaDowngrade.V65ToV64</c> removes.</summary>
    public static readonly IReadOnlyList<string> V65StockItemColumns =
        new[] { "market_valuation_method", "standard_price_paisa", "valuation_remediated_from" };

    /// <summary>
    /// 🔴 <b>The costing method every <c>LastSaleCost</c> item is migrated ONTO — ordinal 4,
    /// <c>StockValuationMethod.LastPurchaseCost</c>.</b> Published as a named constant so the migration SQL, the
    /// operator-facing warning and the tests cannot disagree about what a remediated book was moved to.
    /// </summary>
    public const int V65RemediationTargetMethod = 4;

    /// <summary>The retired <c>StockValuationMethod.LastSaleCost</c> ordinal that v65 migrates away from.</summary>
    public const int V65RetiredSaleCostMethod = 5;

    /// <summary>
    /// v64 → v65 (census row <b>3.4 Costing methods and Market Valuation</b>, defect <b>T0-2</b>, register
    /// <b>IV-6</b>; <b>USER RULING 26</b>): adds the missing <b>Market Valuation</b> dimension and <b>moves every
    /// book off a costing method that was valuing closing stock at our own selling price</b>.
    ///
    /// <para>🔴 <b>THE DEFECT, IN MONEY.</b> <c>LastSaleCost</c> was offered in the <i>costing</i> picker and
    /// valued closing stock at the most recent <b>sale</b> rate. Buy 100 @ ₹100, sell 40 @ ₹150, closing 60: it
    /// reported Stock-in-Hand <b>₹9,000</b> where every real costing method reports <b>₹6,000</b> — the Balance
    /// Sheet overstated by the whole margin, COGS understated by the same, and unrealised profit recognised on
    /// goods still sitting in the godown. The reference product files this basis under <b>Market Valuation</b>
    /// ("Last Sales Price"), where it auto-fills a selling price and reaches no asset value.</para>
    ///
    /// <para><b>R7 — ATTESTED.</b> <c>https://help.tallysolutions.com/stock-valuation-methods-tallyprime/</c>
    /// ("How to Apply Stock Valuation Methods in TallyPrime | TallyHelp"), read 2026-09-21, re-verified 2026-10-01.
    /// It presents two separate fields: costing methods "<i>enable you to identify the worth of your business
    /// inventory</i>", market valuation methods "<i>help you to auto-fill the selling price of the items while
    /// recording sales</i>", and it lists Last Sales Price under the latter.</para>
    ///
    /// <para>🔴 <b>WHAT THIS MIGRATION ACTUALLY CHANGES ON DISK — the only <c>UPDATE</c> in the wave, and it moves
    /// real money.</b> Every <c>stock_items</c> row whose <c>valuation_method</c> is
    /// <see cref="V65RetiredSaleCostMethod"/> (5) is rewritten to <see cref="V65RemediationTargetMethod"/> (4),
    /// and its <c>valuation_remediated_from</c> is stamped with 5. Ruling 26 is explicit that such books'
    /// closing stock value changes on the day they upgrade, and that the user chose this over grandfathering two
    /// valuation models forever. <b>Because it is a silent balance movement, the stamp is not optional
    /// bookkeeping</b> — it is what lets the application tell that operator, on open, what changed and why, while
    /// staying silent for every book that never chose the method.</para>
    ///
    /// <para>🔴 <b>WHY <c>LastPurchaseCost</c> AND NOT THE DEFAULT — migrating to the wrong basis is its own
    /// wrong-money event, so the choice is argued, not assumed.</b>
    /// <list type="number">
    ///   <item><b>It preserves the shape of the operator's own decision.</b> They chose a flat rate taken from the
    ///   single most recent transaction. Last Purchase Cost is that identical basis on the cost side — the
    ///   vendor's own adjacent costing method — rather than a different model imposed on them.</item>
    ///   <item><b>It is the smallest possible movement, and for many books it is ZERO.</b> The old
    ///   <c>LastSaleCost</c> code path already fell back to the last purchase rate whenever an item had no rated
    ///   sale. So every item that was never sold at a rate — new stock, slow movers, an entire book that only
    ///   purchases — values at <b>exactly the same paisa</b> after this migration as before it. The change is
    ///   confined to items that really were being valued at a sale price, which is precisely the defect.</item>
    ///   <item><b>It cannot embed margin.</b> A purchase rate is a cost we actually paid. That is the one property
    ///   the retired method lacked and the whole reason it had to go; <c>AverageCost</c> would also satisfy this,
    ///   but it would move the value of every affected item including the ones losing nothing, for no gain.</item>
    /// </list></para>
    ///
    /// <para><b>Also added, and inert by construction.</b> <c>market_valuation_method</c> DEFAULT <b>0</b> =
    /// <c>AtZeroPrice</c> = auto-fill nothing, which is byte-identical to what every pre-v65 book did, since the
    /// dimension did not exist at all. <c>standard_price_paisa</c> is NULL everywhere. Neither is read by any
    /// Balance Sheet or P&amp;L path — <c>MarketValuationService</c> produces a selling <i>price</i> only. This
    /// build does <b>not</b> assert what the reference product defaults the market-valuation field to, because it
    /// could not source that; it picks the one option of the four that can state no wrong number.</para>
    ///
    /// <para>🔴 <b>NO <c>DEFAULT</c> CLAUSE DRIFT.</b> <c>ALTER TABLE … ADD COLUMN</c> and the
    /// <see cref="CreateV1"/> declarations must agree on name/type/notnull/default/pk —
    /// <c>SchemaMigrationEquivalenceTests</c> compares <c>PRAGMA table_info</c> across a full v1 → current replay,
    /// so the two copies of these three lines must not drift.</para>
    ///
    /// <para>⚠️ <b><c>stock_items</c> IS AN FK PARENT</b> (a dozen tables reference <c>stock_items(id)</c>), so the
    /// inverse <c>SchemaDowngrade.V65ToV64</c> MUST use <c>RebuildPreservingShape</c> and not <c>DropColumns</c> —
    /// a <c>CREATE … AS SELECT</c> rebuild silently loses the primary key, the failure <c>V56ToV55</c> records.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 65.</para>
    /// </summary>
    public const string MigrateV64ToV65 = """
        -- v65 (census 3.4 / defect T0-2 / USER RULING 26): the Market Valuation dimension, and the remediation of
        -- a costing method that valued closing stock at the SELLING price. See this constant's doc comment.
        -- Declarations byte-identical to their counterparts in CreateV1.
        ALTER TABLE stock_items ADD COLUMN market_valuation_method   INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE stock_items ADD COLUMN standard_price_paisa      INTEGER     NULL;
        ALTER TABLE stock_items ADD COLUMN valuation_remediated_from INTEGER     NULL;

        -- 🔴 THE ONE UPDATE, AND IT MOVES THE BALANCE SHEET OF EVERY BOOK IT TOUCHES (ruling 26, accepted
        -- explicitly by the user). Items costed at the retired LastSaleCost ordinal (5) move to LastPurchaseCost
        -- (4) and record where they came from, so the next open can warn THAT operator and nobody else. An item
        -- that was never sold at a rate already valued at its last purchase rate under the old fallback chain, so
        -- for those the value does not move at all.
        UPDATE stock_items
           SET valuation_remediated_from = 5,
               valuation_method          = 4
         WHERE valuation_method = 5;
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v64 — THE ESTABLISHMENT'S OWN DATED HEALTH & EDUCATION CESS RATE (defect T1-26 / the 4% cess ruling). Object
    // names are published here ONCE so the migration, CreateV1, the downgrade and the tests all speak about the SAME
    // set and cannot drift.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The one table v64 adds — the exact set <see cref="MigrateV63ToV64"/> creates and
    /// <c>SchemaDowngrade.V64ToV63</c> drops.</summary>
    public static readonly IReadOnlyList<string> V64Tables = new[] { "income_tax_cess_rates" };

    /// <summary>The one index v64 adds (a by-company lookup, which is the only way the table is ever read).</summary>
    public static readonly IReadOnlyList<string> V64Indexes = new[] { "ix_income_tax_cess_rates_company" };

    /// <summary>
    /// v63 → v64 (defect <b>T1-26</b> and the user's ruling on the <b>4% Health &amp; Education Cess</b>): a
    /// per-company, <b>effective-from-dated</b> cess rate.
    ///
    /// <para>🔴 <b>WHAT THE RULING OWED AND WHAT THIS VERSION SUPPLIES.</b> The cess used to be
    /// <c>public const decimal CessRate = 0.04m;</c> — a single compile-time number applied to a <b>live payroll
    /// deduction</b> for every company and every period. The ruling is that it ships <b>dated</b>,
    /// <b>company-configurable</b> and <b>defaulting to 4%</b>. Dating and configurability are what need storage;
    /// this table is the whole of that storage. The default needs <b>no</b> storage at all, and deliberately gets
    /// none — see the next paragraph.</para>
    ///
    /// <para>🔴 <b>IT BACK-FILLS NOTHING, AND THAT IS THE (c) LIMB OF THE RULING RATHER THAN AN OMISSION.</b> There is
    /// <b>no INSERT and no UPDATE</b> here. An empty <c>income_tax_cess_rates</c> means "this establishment has not
    /// set a rate", which the engine reads as "charge the statutory rate for the year" — and every financial year
    /// this build can source publishes 4%. So every existing payslip, Form 16 Part B figure and Form 24Q Annexure II
    /// figure recomputes to <b>the same paisa</b> after the upgrade. Seeding a 4% row instead would have been
    /// strictly worse in two ways: it would assert 4% as this company's own decision when nobody decided it, and it
    /// would freeze 4% forward past any future statutory change. A silent change to a shipped payroll deduction is
    /// the worst failure available on this path, so the no-change property is asserted by a dedicated test rather
    /// than argued for here.</para>
    ///
    /// <para>🔴 <b>PURELY ADDITIVE, AND IT ADDS NO COLUMN TO ANY EXISTING TABLE — which is why the downgrade is a
    /// plain DROP.</b> A version that put the rate on <c>companies</c> would have forced
    /// <c>SchemaDowngrade.RebuildPreservingShape</c> on an FK <b>parent</b>, the manoeuvre whose PK-losing failure
    /// mode <c>V56ToV55</c> records. One new child table needs none of it: <c>V64ToV63</c> drops one index and one
    /// table and stamps the marker back, and that IS the true inverse for any book that has not set a rate.</para>
    ///
    /// <para><b>Why a dated ROW rather than a single current value.</b> A lone column could carry today's rate but
    /// not the rate a past period was computed on, so re-opening an old payroll would silently re-price it — the same
    /// class of defect as T1-26 itself, one level down. A row per effective date is the smallest shape that makes a
    /// historical re-computation reproducible. Resolution is anchored on the payroll period's END date
    /// (<c>Company.ResolveIncomeTaxCessRate</c>), matching the dated salary structure and the v63 dated computation
    /// slab so the three cannot disagree about which period a date belongs to.</para>
    ///
    /// <para><b>SOURCE for the 4% default (R7 / ruling 14).</b> Income Tax Department e-filing portal,
    /// <c>https://www.incometax.gov.in/iec/foportal/help/individual/return-applicable-1</c> (AY 2026-27) and
    /// <c>.../return-applicable-3</c> (AY 2025-26), both retrieved 2026-09-15: "<i>Health &amp; Education cess @ 4% to
    /// be paid on the amount of income tax plus Surcharge</i>". The rate itself lives in <c>SalaryTaxRates</c>, dated
    /// per year; this table only ever holds a company's departure from it.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 64. Both declarations are byte-identical to
    /// their counterparts in <see cref="CreateV1"/> — <c>SchemaMigrationEquivalenceTests</c> compares
    /// <c>PRAGMA table_info</c> (name/type/notnull/default/pk), so the two copies must not drift.</para>
    /// </summary>
    public const string MigrateV63ToV64 = """
        -- v64 (defect T1-26 / the 4% cess ruling): the establishment's OWN dated Health & Education Cess rate.
        -- Purely additive: one CHILD table of companies, one index, and NO column on any existing table.
        -- NOTHING is back-filled and there is no INSERT or UPDATE here — an EMPTY table means "charge the statutory
        -- rate for the year", which is the 4% every sourceable year publishes, so every existing payslip and every
        -- existing Form 16 / Form 24Q figure recomputes to the same paisa. See this constant's doc comment.
        CREATE TABLE income_tax_cess_rates (
            id                TEXT    NOT NULL PRIMARY KEY,
            company_id        TEXT    NOT NULL REFERENCES companies(id),
            effective_from    TEXT    NOT NULL,   -- ISO yyyy-MM-dd; the first date this rate applies to
            rate_basis_points INTEGER NOT NULL    -- 10000 = 100%, so the statutory 4% is 400
        );
        CREATE INDEX ix_income_tax_cess_rates_company ON income_tax_cess_rates(company_id);
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v63 — DATED PAY-HEAD COMPUTATION SLABS (census 7.19 Labour Welfare Fund). Object names are published here
    // ONCE so the migration, CreateV1, the downgrade and the tests all speak about the SAME set and cannot drift.
    //
    // 🔴 THIS RUNG WAS BUILT AS 61 → 63 AND HAS BEEN RE-POINTED TO 62 → 63; THE HISTORY IS KEPT BECAUSE IT
    // EXPLAINS THE NUMBERING. v62 (Voucher Class) was built by a SIBLING TRACK in the same wave and had not landed
    // on origin/main when this branch was cut (origin/main was 87f79d4, CurrentVersion 61), so ruling 22 assigned
    // THIS track v63 and the step originally spanned 61 → 63 in one move, guarded on `version == 61`. That was
    // correct while it stood alone and is WRONG now: v62 landed on main (973d933), its step sits directly above
    // this one in SqliteCompanyStore.MigrateIfNeeded, and a v61 book is already at 62 by the time this rung is
    // reached. The guard is therefore `version == 62` and this constant is named for what it actually does. The
    // two migrations commute — v63 touches one payroll child table and nothing v62 adds — so the re-point is
    // exact rather than a reconciliation. Nothing about the DDL below changed.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The two <c>pay_head_computation_slabs</c> columns v63 adds — the exact set
    /// <see cref="MigrateV62ToV63"/> creates and <c>SchemaDowngrade.V63ToV62</c> drops.</summary>
    public static readonly IReadOnlyList<string> V63SlabColumns =
        new[] { "effective_from", "effective_to" };

    /// <summary>
    /// v62 → v63 (census row 7.19, <b>Labour Welfare Fund deduction</b>): an <b>Effective From / Effective To</b>
    /// window on each pay-head computation slab.
    ///
    /// <para><b>R7 — ATTESTED.</b> <c>help.tallysolutions.com/tally-prime/payroll/payroll-faq/</c>, "How to create
    /// Labour Welfare Fund Pay Head?": "<i>Select <b>Deductions From Employees</b> in the <b>Pay head type</b>
    /// field. In <b>Computation Information</b> section, define the <b>Effective From</b> and <b>Value</b> as
    /// applicable.</i>" with the load-bearing note "<i><b>Note</b>: The value will be deducted only for the month
    /// (December) specified in the Pay Head.</i>" (retrieved and read 2026-09-14). So in the reference product LWF
    /// is an <b>ordinary user-defined pay head</b> whose computation rows are <b>dated</b>, and the dating is what
    /// confines the deduction to the month the levy actually falls in.</para>
    ///
    /// <para>🔴 <b>WHY THIS NEEDED STORAGE AT ALL — THE DEFECT IT PREVENTS IS A TWELVE-FOLD OVER-DEDUCTION FROM A
    /// LIVE PAYSLIP.</b> Before v63 a <c>pay_head_computation_slabs</c> row carried
    /// <c>from_amount_paisa</c>/<c>to_amount_paisa</c>/<c>slab_type</c>/<c>rate_basis_points</c>/<c>value_paisa</c>/<c>ord</c>
    /// and <b>no date of any kind</b>, and there was no month gate anywhere on a pay head — so a FlatValue
    /// deduction head fired in <b>every</b> payroll period. An LWF head carrying an <b>annual</b> or
    /// <b>half-yearly</b> contribution would therefore have been deducted <b>twelve times a year</b>. That is a
    /// strictly worse instance of the Karnataka professional-tax over-charge (₹100 per employee per year) which
    /// already cost this project a Tier 0 fix plus the v55 back-fill migration. The salary structure's own
    /// <c>EffectiveFrom</c> does <b>not</b> rescue it: a structure is superseded <i>forward</i>, so a December
    /// structure deducts from December <i>onward, forever</i>. There is no zero-storage construction that is
    /// correct, which is why census 7.19 was held ABSENT — <b>blocked on storage</b> — rather than guessed at.</para>
    ///
    /// <para>🔴 <b>NO STATE RATE TABLE IS SEEDED, AND THAT IS THE FAITHFUL CLONE, NOT A SHORTFALL.</b> The
    /// reference product ships <b>no</b> LWF rate data: its own documentation has the user "<i>define the Effective
    /// From and Value as applicable</i>". LWF is a <b>state</b> levy whose amount, wage ceiling, employer/employee
    /// split and <b>periodicity</b> (several states collect <b>half-yearly</b>, others annually — not monthly) are
    /// fixed by each State's own Act and notifications. Seeding a national-looking table would be <b>inventing</b>
    /// something the reference product does not have, on a path that takes money off somebody's salary. So v63
    /// ships the <b>mechanism</b> and the user supplies their State's figure — which is exactly what the vendor
    /// does. No rate, ceiling or periodicity is asserted anywhere in this change.</para>
    ///
    /// <para><b>Semantics, anchored on the period END date.</b> A slab is in force for a payroll period iff
    /// <c>(effective_from IS NULL OR effective_from &lt;= periodTo)</c> AND
    /// <c>(effective_to IS NULL OR periodTo &lt;= effective_to)</c>. The anchor is <c>periodTo</c> because that is
    /// already this engine's convention for resolving the dated <c>SalaryStructure</c> in force ("the structure in
    /// force on the period-end date"), so the two cannot disagree about which period a date belongs to. Both
    /// columns NULL ⇒ in force in every period ⇒ <b>byte-identical arithmetic to v61</b> for every pay head that
    /// exists today (ER-13); the dated window is opt-in per slab.</para>
    ///
    /// <para>Run inside a transaction that bumps <c>schema_version</c> to 63. Both declarations are byte-identical
    /// to their counterparts in <see cref="CreateV1"/> — <c>SchemaMigrationEquivalenceTests</c> compares
    /// <c>PRAGMA table_info</c> (name/type/notnull/default/pk), so the two copies must not drift. Purely additive:
    /// two nullable columns on one payroll child table, no index, no back-fill, <b>no UPDATE</b>.</para>
    /// </summary>
    public const string MigrateV62ToV63 = """
        -- v63 (census 7.19): the vendor's Computation Information "Effective From" window on a computation slab.
        -- Purely additive: two nullable TEXT columns on one payroll child table. NOTHING is back-filled and there
        -- is no UPDATE here — BOTH NULL already means "in force in every period", which is what every pre-v63 slab
        -- did, so every existing payslip recomputes to the same paisa. See this constant's doc comment.
        ALTER TABLE pay_head_computation_slabs ADD COLUMN effective_from TEXT NULL;
        ALTER TABLE pay_head_computation_slabs ADD COLUMN effective_to   TEXT NULL;
        """;

    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    // v62 — VOUCHER CLASS, the general machinery (census row 2.6). Object names are published here ONCE so the
    // migration, CreateV1, the downgrade and the tests all speak about the SAME set and cannot drift.
    // ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The two tables v62 adds — the exact set <see cref="MigrateV61ToV62"/> creates and
    /// <c>SchemaDowngrade.V62ToV61</c> drops.</summary>
    public static readonly IReadOnlyList<string> V62Tables =
        new[] { "voucher_class_ledger_allocations", "voucher_class_additional_entries" };

    /// <summary>The two indexes v62 adds, one per table (both are by-class lookups, which is the only way either
    /// table is ever read).</summary>
    public static readonly IReadOnlyList<string> V62Indexes =
        new[] { "ix_voucher_class_ledger_allocations_class", "ix_voucher_class_additional_entries_class" };

    /// <summary>
    /// v61 → v62 (census row <b>2.6 Voucher Class</b>): the <b>general</b> voucher-class machinery — the vendor's
    /// <b>Default Accounting Allocations for all items in Invoice</b> (the ledger pre-map) and its <b>Additional
    /// Accounting Entries</b> (freight, a per-unit duty, the invoice round-off), with their Type of Calculation,
    /// Value Basis, Rounding Method, Rounding Limit and Remove if Zero.
    ///
    /// <para>🔴 <b>THIS VERSION EXTENDS census 9.9's TABLE; IT DOES NOT START A SECOND CLASS SYSTEM.</b> v58
    /// created <c>voucher_type_classes</c> and deliberately kept it to the two fields a Stock Journal transfer
    /// class actually has. Both tables here are CHILDREN of that row, keyed by <c>voucher_class_id</c>, so a class
    /// has one identity and one name however it is used. Nothing in <c>voucher_type_classes</c> changes.</para>
    ///
    /// <para>🔴 <b>PURELY ADDITIVE, AND IT ADDS NO COLUMN TO ANY EXISTING TABLE — which is why the downgrade is a
    /// plain DROP.</b> A version that added a column to <c>voucher_types</c> or <c>ledgers</c> would force
    /// <c>SchemaDowngrade.RebuildPreservingShape</c> on an FK PARENT, the manoeuvre whose PK-losing failure mode
    /// <c>V56ToV55</c> records. Two new child tables need none of it: <c>V62ToV61</c> drops two indexes and two
    /// tables and stamps the marker back, and that IS the true inverse for any book that has not yet written a
    /// class allocation.</para>
    ///
    /// <para>🔴 <b>IT BACK-FILLS NOTHING, AND EMPTY IS THE TRUTH RATHER THAN A DEFAULT.</b> Every class that
    /// exists in a pre-v62 book is a Stock Journal transfer class — the only kind v58 could express — and such a
    /// class posts no ledger entry at all. So "no allocations, no additional entries" is not a placeholder
    /// standing in for unknown data; it is exactly what those classes do, and any UPDATE here would invent
    /// postings for books that never had them.</para>
    ///
    /// <para><b>R7 — ATTESTED.</b> <c>help.tallysolutions.com/tally-prime/accounting/voucher-types-tally/</c> for
    /// the class itself and the <i>"Default Accounting Allocations for all items in Invoice"</i> table;
    /// <c>help.tallysolutions.com/tally-prime/importer-excise-masters/ei-configure-vch-class-customs-duty-tally/</c>
    /// for the <b>Additional Accounting Entries</b> columns (Ledger Name · Type of Calculation · Value Basis ·
    /// Rounding Method · Rounding Limit · Remove if Zero); and
    /// <c>help.tallysolutions.com/round-off-invoice-and-ledger-values/</c> for the four rounding methods, the
    /// meaning of the rounding limit, and the round-off ledger that carries <i>"the difference between the
    /// original and rounded amounts … automatically balancing the invoice"</i>. The per-option citations are on
    /// <c>Apex.Ledger.Domain.VoucherClassCalculationType</c> and <c>VoucherClassRoundingMethod</c>.</para>
    /// </summary>
    public const string MigrateV61ToV62 = """
        -- v62 (census 2.6): the general Voucher Class machinery. Purely additive: two CHILD tables of the
        -- voucher_type_classes row v58 already created, two indexes, and NO column on any existing table.
        -- NOTHING is back-filled and there is no UPDATE here — every pre-v62 class is a Stock Journal transfer
        -- class, which posts no ledger entry, so empty is the literal truth about it. See this constant's
        -- doc comment.

        -- 2.6: the vendor's "Default Accounting Allocations for all items in Invoice" — the LEDGER PRE-MAP.
        -- percent_bp is BASIS POINTS (10000 = 100%), never a decimal percentage. See CreateV1 for why.
        CREATE TABLE voucher_class_ledger_allocations (
            id               TEXT    NOT NULL PRIMARY KEY,
            voucher_class_id TEXT    NOT NULL REFERENCES voucher_type_classes(id),
            ledger_id        TEXT    NOT NULL REFERENCES ledgers(id),
            percent_bp       INTEGER NOT NULL DEFAULT 0,
            allocation_order INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_voucher_class_ledger_allocations_class
            ON voucher_class_ledger_allocations(voucher_class_id);

        -- 2.6: the vendor's "Additional Accounting Entries". NO apportionment column, on purpose — that is
        -- ledgers.method_of_appropriation, which this product already has. See VoucherClassAdditionalEntry.
        CREATE TABLE voucher_class_additional_entries (
            id                   TEXT    NOT NULL PRIMARY KEY,
            voucher_class_id     TEXT    NOT NULL REFERENCES voucher_type_classes(id),
            ledger_id            TEXT    NOT NULL REFERENCES ledgers(id),
            calculation_type     INTEGER NOT NULL DEFAULT 0,
            value_basis_paisa    INTEGER NOT NULL DEFAULT 0,
            rounding_method      INTEGER NOT NULL DEFAULT 0,
            rounding_limit_paisa INTEGER NOT NULL DEFAULT 0,
            remove_if_zero       INTEGER NOT NULL DEFAULT 0,
            entry_order          INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_voucher_class_additional_entries_class
            ON voucher_class_additional_entries(voucher_class_id);
        """;
}
