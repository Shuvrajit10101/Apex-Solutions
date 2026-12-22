# W0-2 — Company Create/Alter: Corpus Grounding

**What this is:** the R7 fidelity grounding for `plan.md` item **W0-2** (census **S2**) — the Company
Create/Alter screen, which is the fix for **T0-8** (every printed invoice carries a blank seller address
block, breaching CGST Rule 46) and for **T1-6** (company creation captures one field).

**What this is NOT:** a design. Nothing here says what our screen should look like, which fields it should
carry, or in what order. It records **what TallyPrime does, per the corpus** and **what our code does today**,
so that a design can be argued from evidence instead of invented.

**Pass:** A14 Tally Domain/Corpus Expert, read-only, from the 10 git-ignored PDFs at `…\Apex Solutions(end)\tally\`
via `pdftotext -layout`. The original pass existed only in a session transcript; this file is the write-down.

**Baseline for every code claim:** worktree `…\.claude\worktrees\recursing-swirles-3138c6`. The original
write-down was at HEAD **`fa651ae`**, schema **v50**, and nothing was built, run or edited to produce it.

> ⚠️ **Re-anchored 2026-08-15 to HEAD `85f82dd` + the W0-2a working tree.** Every print-path `file:line` in §7
> drifted: `85f82dd` is itself a GST print/report rewrite (it moved `VoucherPrintProjector.cs` by 145 lines and
> `InvoicePdf.cs` by 91), and **W0-2a then edited `VoucherPrintProjector.cs` again**. The numbers below are the
> post-W0-2a ones. **`Schema.cs` is deliberately cited by TEXT, not by line**, because the GST-hierarchy slice
> shifts that file by 118 lines — whichever slice landed second would otherwise ship a dead citation.
> *(Corrected 2026-08-16: this said "an unrelated **uncommitted** GST-hierarchy slice shares this worktree".
> Both slices landed together in `e49b88e`; the citation-by-text rule stands on its own merits and is kept.)*
> See §7.7.
>
> The repo's doc-vs-code gate does **not** protect against this class: `DocumentCodeAgreementTests` proves a
> cited line is inside its file, never that the line says what the sentence claims. It was green with a dozen
> wrong numbers in this file.

**Date:** 2026-08-14; §7/§8/§9/§10 revised 2026-08-15 (W0-2a review).

> ✅ **§8's design blocker is RESOLVED — the user ruled INHERIT on 2026-08-15.** *(This line read "§8 contains a
> design blocker that requires a USER DECISION before any code is written" from 2026-08-14 until the ruling. It
> is superseded, not deleted: §8 keeps the whole argument, because the evidence is what the ruling was made
> against.)* The blocker was real: our company row already carries the exact State duplication that `Schema.cs`
> forbids on the party row (*search for* `Do not add mailing_state`; cited by text per §7.7), and the corpus
> points at a third answer — **inheritance** — that neither side implements. **That third answer is what the user
> chose.** See §8's resolution banner.
>
> **This document is cited by `plan.md`'s W0-2b row (`plan.md:1677-1697`), and §8's blocker was carried there as
> an explicit R12 USER GATE (`plan.md:1698-1783`), now marked RESOLVED with the ruling recorded as RULING 3 at
> the end of that block.** *(Line numbers rot — if they miss, search `plan.md` for* `W0-2b (S2 / T1-6` *and for*
> `USER GATE (R12)`*.)* A blocker that lives only in `docs/` gates nothing, and so does a ruling (R6:
> `plan.md` is the single source of truth — read the ruling THERE, not here).
>
> ⚠️ **Citations corrected 2026-08-15.** These pointed at `plan.md:1529-1535` / `:1536-1550`, which is the
> **voucher-alteration** block — nothing in that range mentions the company screen. A reader following them to
> verify the gate existed landed on VL-2/VL-3/VL-4 and found no gate, which is precisely the failure this
> header warns about. The gate text itself was, and is, genuinely present and correctly worded. *(They were
> re-anchored a second time in the same edit, because splitting the row into W0-2a/W0-2b moved them again — the
> hazard is structural, not a one-off.)*
>
> **The print half shipped separately as `W0-2a`** (2026-08-15): it reads `Company.Address`, `Country` and
> `Pin`, never `Company.State`, so it was independent of the gate under all three shapes — and remains correct
> under the shape that was chosen, since INHERIT keeps the GST home State authoritative for GST. **`W0-2b`, the
> Create/Alter screen, is now UNBLOCKED but NOT STARTED — no code for it exists.** See §8.

---

## 0. Markers

**[V]** = re-verified first-hand during this write-down, at HEAD `fa651ae`, by opening the file or extracting
the PDF page. **[A14]** = relayed from the original A14 pass and **not re-verified here** — trustworthy, but if
you are about to act on it, extract the page yourself. **UNVERIFIED** = the corpus does not answer it; §9 is the
list, and it is the most valuable part of this document because it is what stops a future session inventing.

---

## 1. Corpus inventory and weighting

| PDF | Weight | What it carries |
|---|---|---|
| `664311548-Tally-Prime-Book.pdf` | **PRIMARY** | Field-by-field Company Creation walkthrough (PDF p.12-15); company GST Details (PDF p.177-178). **[V]** The Book's printed "Page 8" = PDF p.12 — **offset 4**, confirmed on both ranges. |
| `696054070-TALLY-PRIME-STUDY-GUIDE.pdf` | **PRIMARY** | Company Creation **with the real section headings** (p.57-60); Alter/Select/Shut (p.61); Group Company worked example (p.267-268). |
| `680842180-Tally-With-GST-Notes.pdf` | secondary | Newer GST Details grouping (p.1). **[A14]** |
| `703679456-TALLY-PRIME-WITH-GST-Notes-PDF.pdf` | secondary, **MIXED VINTAGE** | Its Multi-Address section says "Tally.ERP9" (p.38) and it uses the ERP-9 `F11 > F3 Statutory & Taxation` path (p.122). Treat its screen paths as ERP-9-era unless corroborated. **[A14]** |
| `712654832-Fundamental-of-Accounting-…-Note1.pdf` | secondary | Create/Shut/Alter/Delete paths (p.4-5). **[A14]** |
| `719244897-Tally-Book.pdf` | secondary | Create/Alter/Delete shortcuts (p.2-3); print-side "Show company address" config (p.76, p.99). **[A14]** |
| `567608375`, `654430402`, `517196318` | — | Exercise/problem sets. No company-screen field detail. **[A14]** |

### 1.1 🔴 `659947760-Tally-Prime-Short-Key.pdf` is REJECTED as a source — do not cite it

**[V]** Extracted p.1-3 this session. Its two-column table is misaligned against its own key column, and the
misalignment is visible in the extraction itself: row 36 reads `Alt+2 → Sales Order` and is then followed by two
orphaned labels — `Delivery Note`, `Duplicate Entry` — carrying no key at all. Everything downstream of a break
like that is shifted.

What it asserts, and what the primary source says instead:

| Short-Key PDF asserts **[V]** | Book `664311548` p.15 says **[V]** |
|---|---|
| `F3` = Email (row 10) | `F3` = **Change Company** |
| `Alt+F3` = Print (row 11) | `Alt+F3` = **Open (Select) Company** |
| `Ctrl+F3` = Change Company (row 12) | `Ctrl+F3` = **Shut (Close) Company** |
| `F11` = Switch Company (row 13) | — (F11 is Company Features) |
| `F12` = Shut Company (row 14) | — (F12 is configuration) |
| `Ctrl+A` = Zoom (row 17) | `Ctrl+A` = **Accept/save** (Book p.14, SG p.268) |
| `F6` = Contra (row 29) | — |
| `F7` = Payment (row 30) | — |

The last two also contradict this project's **settled keyboard contract**, in which **F4 = Contra**.

**This is a corpus-hygiene ruling, and it must not be quietly undone.** A future session that finds this PDF and
takes a shortcut from it will import a two-row shift into the product. If you disagree, re-extract p.1-3 and
argue with the orphaned-label evidence — do not simply cite the file.

---

## 2. Company Creation — fields in screen order

Order and headings are the **Study Guide's** (p.57-60 **[V]**, headings are literal); the Book (p.13 **[V]**)
corroborates every field.

**Ungrouped header:** **1** Directory — "the data storage location … By default, the data storage will be inside
the installation folder" · **2** Name (the Book calls it "Company Name").

**Primary Mailing Details:** **3** Mailing Name — auto-filled from Name, editable ("the mailing name of company
will be automatically updated as per the given name of the company, however, the mailing name can be changed").
🔴 The Book is explicit about what this field is *for*: **"Type Company's Short name here for Show in
Invoice/Bill"** — **this is the name that prints on the invoice**. · **4** Address — "Update the complete address
details of company"; free text, multi-line · **5** Statutory Compliance for = Country ("Choose the country name
as India"); the Book labels this field "Country" · **6** State (from a list) · **7** Pin Code (the Group-Company
example spells it "Pincode", SG p.268).

**Contact Details:** **8** Telephone No · **9** E-Mail · **10** Mobile No · **11** Fax no · **12** Website.

**Books and Financial Year Details:** **13** Financial Year From (the Book: "Financial year begins from") — "will
be automatically displayed", Indian FY 1-Apr → 31-Mar, overridable · **14** Books beginning from — defaults to
the FY start, differs only for a mid-year incorporation. Both sources agree, and the Book gives the worked case:
company created 01.07.2021 ⇒ FY begins 01.04.2021, books begin 01.07.2021.

**Security Control:** **15** Tally Vault Password · **16** User Access Control.

**Base Currency Information:** **17** Base Currency Symbol · **18** Formal Name (INR for India) · **19** Suffix
Symbol to Amount · **20** Add space between amount and symbol · **21** Show amount in Millions · **22** Number of
decimal Places (2) · **23** Word representing amount after decimal ("Paisa" by default) · **24** No of decimal
places for amount in words (2).

### 2.1 ⚠️ The field order is contested — and one source contradicts itself

**[V]** Two separate order conflicts, both confirmed by extraction this session:

1. **Contact block.** Study Guide p.59 prose gives Telephone → **E-Mail** → **Mobile** → Fax → Website. The Book
   p.13 gives Telephone → **Mobile** → Fax → **Email** → Website. Both documents are "TallyPrime".
   ⚠️ **CORRECTED 2026-08-17 (W0-2b review, lens 3).** This entry said the **Study Guide's own worked example
   at p.268 uses the BOOK's order**, and concluded "one source disagreeing with itself". **The example is
   on the WRONG SCREEN.** Re-extracted this session (`pdftotext -layout -f 267 -l 268
   696054070-TALLY-PRIME-STUDY-GUIDE.pdf`): p.267 step 3 reads *"In Company Creation screen, press
   **Alt+R(Group Company)**"* and step 4 reads *"In **Group Company Creation** screen, provide required
   informations as follows:"* — everything under it, contact fields included, belongs to **Group Company
   Creation**, which §3 and §5.1 of this document treat as a different screen. **The accurate statement is
   two primary sources disagreeing** (SG p.59 prose versus Book p.13), which the corpus still cannot settle —
   so the conclusion (do not ship the contact block on a guessed order) is unchanged, but the evidence for it
   is one source weaker than this entry claimed.
2. **Country vs State.** 🔴 **New, not in the original A14 pass:** the Book p.13 lists **Address → State →
   Country → Pin Code**; the Study Guide p.58-59 lists **Address → Statutory Compliance for (Country) → State →
   Pin Code**. The two primaries invert the middle pair.
   ⚠️ **2026-08-17:** the shipped screen follows the **Book** (State → Country). That is **one primary source
   chosen over another**, not a conflict the corpus resolved — see the correction on point 1, which removes
   the p.268 tie-break from this pair too. `docs/full-clone-census.md` row 9 carried the same overstatement
   and has been corrected with it.

### 2.2 🔴 Mandatory fields: the corpus never marks any company field mandatory

The closest thing is `712654832` p.4 ("Company Name: Super Traders / Fill up: Address, State and other optional
details"), which is ambiguous about what "optional" attaches to. **[A14]** Report as UNVERIFIED (§9 item 1).

The absence is **meaningful, not an omission**: the same Study Guide *does* explicitly mark PAN mandatory on a
**Ledger**. It knows how to say "mandatory" and does not say it here. **[A14]**

### 2.3 Post-save

**[V]** SG p.60: "After saving the company, takes you to the Company Features screen, which displays that the
company is created successfully." **F11 opens automatically after a save.**

🔴 **WE DEPART FROM THIS, and it is recorded rather than quietly dropped (§9 item 21).**
`MainWindowViewModel.OpenCompany` calls `ShowGateway()`; there is no F11 hand-off anywhere in `src/`, and
`docs/tally-feature-catalog.md` §2 states the same behaviour this page does. Two sources agree against the
shipped screen — this is the strongest-evidenced open departure on the company surface.

---

## 3. Alter Company vs Creation

**Routes.** **[V]** Book p.15: `Gateway of Tally > Alt+K > Alter`. **[V]** SG p.61 / p.267 use the same `Alt+K`
company menu. **[A14]** `703679456` p.2 `F3: Company Info > Alter`; `712654832` p.5 `F3 : Company > Alter Company`.

**Delete lives on the Alter screen.** **[V]** Book p.15, verbatim: `Gateway of Tally > Alt+K > Alter > Alt+D >
Press Two times 'Enter' Button`.

**What Alter has that Creation does not:** **only** the `Alt+D` delete action. **No field is documented as
Alter-only.**

**What Creation has that Alter does not:** **only** Directory (inherently creation-time), and `Alt+R` → Group
Company (**[V]** SG p.267 step 3; **[V]** Book p.14 gives it as `Alt+K > Create > Alt+R`), whose creation screen
adds **Member Companies** (**[V]** SG p.268).

**Editable after creation.** **[V]** The Book states Alter's purpose directly: companies "will alter or edit
their information when they have changed company **address** or **contact number** or **email** and other any
information" (p.15). Those three are explicitly editable.

🔴 **UNVERIFIED:** no source states that **any** company field becomes read-only after creation. Whether
Financial Year From, Books beginning from, or Base Currency lock once vouchers exist is **unknown**. Do not
assume either way (§9 item 2).

---

## 4. Statutory / GST Details — the most important structural finding

**GST details are NOT on the Company Creation screen.** They are reached through **F11 (Company Features)**, and
the **GSTIN — the Rule 46(a) particular — lives only there.**

**[V]** Current TallyPrime route, Book PDF p.177 (printed p.173), verbatim: `GOT > F11` → activate "Enable Goods
& Services Tax (GST)" → "Press `Enter' to filling all GST details" → the GST Details screen appears.
**[A14]** Corroborated by `680842180` p.1.

**[A14]** An older ERP-9-era route with a different prompt exists in `703679456` p.122: `F11 > F3 Statutory &
Taxation` / "Enable Goods and Services Tax (GST) set to Yes" / "**Set/Alter GST Details** set to Yes" / "GST
Details subscreen appears".

⚠️ **Two different mechanisms.** The "Set/Alter GST details" yes/no phrasing is abundantly attested for **party
ledgers** and **stock items**, but for the **company** it appears only in the ERP-9-vintage document. **Use the
Enter-opens-sub-screen form for company-level fidelity.**

### 4.1 Fields on the company GST Details screen

**[V]** All ten extracted verbatim from Book PDF p.177-178 this session:

- **State** — "Select your state from list. **By default shows the State name as selected in the Company
  Creation screen.** This helps in identifying local and interstate transactions according to the party's state."
  🔴 **This is the crux of §7.** TallyPrime **inherits** the GST State from the Creation screen rather than
  storing a second one. The page also opens with the standing warning: *"In company creation time State must be
  selected right."*
- **Registration Type** — Regular / Composition.
- **Assessee of Other Territory** — for units inside SEZ/EEZ.
- **GST applicable from** — "Enter the date you want to start using or Implement GST … You cannot use GST
  transactions before to this date."
- **GSTIN/UIN** — "Tally will warn you in case you entered a wrong GSTIN. **This GSTIN/UIN number printed in
  your Invoice.**"
- **Periodicity of GSTR-1** — Monthly / Quarterly.
- **Set/Alter GST rate details** → opens a rate sub-screen (description, HSN/SAC, type of goods/services, rate).
- **Enable tax liability on advance receipt.**
- **Enable tax liability on reverse charge** (purchase from unregistered dealer).
- **Enable GST classification.**
- **Provide LUT/Bond details.**

**[A14]** A newer grouping in `680842180` p.1 splits these into "GST Registration details" (State, Registration
type, GSTIN/UIN) and "Invoice features" (e-way bill applicable, e-invoicing applicable). **[A14]** Accept with
`Ctrl+A`, then `Ctrl+A` again (Book p.180).

---

## 5. The address block and CGST Rule 46

### 5.1 One Address field, not numbered lines

TallyPrime gives **one multi-line free-text Address field** plus **separate State, Country, Pin Code**. It is
**not** a set of numbered "Address Line 1/2/3" fields.

**[V]** Evidence, the Group Company worked example at SG p.268 — three physical lines sit under a single
`Address:` label, and the structured fields follow:

```
Address: 13A, Picnic Garden Road
    3rd Lane
    Kolkata
State: West Bengal
Country: India
Pincode: 700039
Telephone: 23568901
Mobile: 9856230147
Fax: 23568902
E-Mail: tutorjoes@gmail.com
Website: www.tutorjoes.in
```

🔴 **UNVERIFIED:** the corpus never states a **maximum** number of address lines. Do not invent one (§9 item 3).

### 5.2 Multiple addresses are a separate opt-in

**[A14]** `F11` "Maintain Multiple Mailing Details for Company & Ledgers?" = Yes → "Set/Alter multiple mailing
details" = Yes → an Address Type screen (`703679456` p.38-41). **That section self-identifies as Tally.ERP9** —
the **feature** is attested, the **TallyPrime path** is UNVERIFIED (§9 item 7).

### 5.3 Print-side gating is separate from capture

**[A14]** `Configure → Company details → "Show company name: Yes / Show company address: Yes"`
(`719244897` p.76, p.99; `703679456` p.41). Capturing the address and printing it are two different switches.

### 5.4 CGST Rule 46 — the statutory particulars

✅ **[V] FIRST-PARTY, 2026-08-15 — §9 item 10 is CLOSED.** Fetched from CBIC's own consolidated rules PDF,
`https://cbic-gst.gov.in/pdf/01062021-CGST-Rules-2017-Part-A-Rules.pdf` (the 01-06-2021 consolidation), and
extracted with `pdftotext -layout`. **Verbatim:**

> **46. Tax invoice.**-Subject to rule 54, a tax invoice referred to in section 31 shall be issued by
> the registered person containing the following particulars, namely,-
> **(a)** name, address and Goods and Services Tax Identification Number of the supplier;

Also **(b)** a consecutive serial number not exceeding sixteen characters, unique for a financial year;
**(d)** name, address and GSTIN/UIN of the **recipient if registered**; **(e)** name and address of an
**unregistered** recipient plus the address of delivery with State and code where taxable value ≥ ₹50,000;
**(n)** place of supply with the State name for an **inter-State** supply.

> 🔴 **Two corrections the first-party fetch produced.** The secondary text this document previously relied on
> was substantively right and **verbally wrong in two places**:
> 1. The opening is *"Subject to rule **54**"*, not *"subject to rule 7"*. (CBIC's HTML page
>    `https://cbic-gst.gov.in/gst-invoice-rules.html` renders this chapter with the **draft** Invoice-Rules
>    numbering, where the same text appears as "Rule 1" and cites "rule 7". The **notified** consolidated rule
>    is Rule 46 and cites rule 54. Cite the PDF, not the HTML page.)
> 2. Clause (a) spells out *"Goods and Services Tax Identification Number"*; **"GSTIN" is our abbreviation, not
>    the statute's words**. Anywhere this document or the code quotes (a) as "name, address and GSTIN of the
>    supplier", that is a paraphrase and should not be presented inside quotation marks as statutory text.
>
> **Superseded sourcing caveat (kept for the record).** The original write-down took this text from
> `https://gstzen.in/a/tax-invoice-cgst-rule-46.html` because the CBIC endpoint `taxinformation.cbic.gov.in`
> failed TLS chain validation from the A14 environment, and flagged that a first-party fetch "still has to
> happen … at the design gate". W0-2a consumed this text as the justification for a behaviour change on a
> statutory document, so the fetch was performed. **`cbic-gst.gov.in` resolves and serves cleanly**; the TLS
> failure was specific to the `taxinformation.` host.

### 5.5 The mapping

| Rule 46 particular | TallyPrime field | Where it lives |
|---|---|---|
| **46(a)** supplier **name** | Mailing Name | Company **Creation** (Book p.13 is explicit: "for Show in Invoice/Bill") |
| **46(a)** supplier **address** | Address + State + Pin Code | Company **Creation** |
| **46(a)** supplier **GSTIN** | GSTIN/UIN | **F11 GST Details — not Creation** |
| **46(b)** serial number | voucher numbering | already built |

🔴 **Scoping fact.** Rule 46 requires only **name, address and GSTIN**. **Pin Code, Telephone, Mobile, Fax,
E-Mail and Website are Tally-fidelity fields, not compliance fields.** A design that trims scope should trim
there, and a design that ships all of them should say it is doing so for fidelity, not for the statute.

---

## 6. Navigation and keyboard

**Reaching Creation.** **[V]** `Gateway of Tally > Alt+K (Company menu) > Create` (Book p.12; SG p.57).
**[A14]** Or `F3 (Company) > Create Company` (`712654832` p.4; `703679456` p.1; `719244897` p.2-3).

**On the Creation screen.** **[V]** `Alt+R` → Group Company creation (SG p.267). **[V]** `F12` → "Press F12 to
get more options as required for the company" (SG p.58) — 🔴 **its contents are UNVERIFIED**; no source
enumerates them (§9 item 4).

**Accept/save.** The corpus gives **both** forms and does not reconcile them: **[V]** `Ctrl+A` ("After Fill All
Option in Company Screen Press `Ctrl+A'", Book p.14; SG p.268 step 5) and **[V]** Enter-then-Enter ("accept the
screen by pressing Enter and again Enter to accept and save", SG p.60).

**Company navigation shortcuts.** **[V]** Book p.15, stated as explicit worked steps rather than as a table row —
this passage is what validates the mis-interleaved shortcut table on Book p.435, because reading-order alignment
of that table reproduces these three exactly:

| Key | Action |
|---|---|
| `F3` | change/switch company (from **open** companies) |
| `Alt+F3` | select/open a company (from the data path) |
| `Ctrl+F3` | shut the loaded company |
| `F11` | Company Features |
| `F12` | configuration for the current report/view |
| `Alt+D` | delete (from the **Alter** screen) |

🔴 **UNVERIFIED: Escape behaviour on the Company Creation screen.** The Book's p.435 table does not list `Esc` in
the company region, and the only source that does is the **rejected** `659947760` (§9 item 5). **[A14]** for the
p.435 negative.

---

## 7. Comparison to our code — re-verified at HEAD `fa651ae`

Every `file:line` below was opened during this write-down. Where the original A14 pass gave a line number that
has since drifted, the **corrected** number is given and the drift is called out; §10 lists them all.

### 7.1 The domain type

**[V]** `src/Apex.Ledger/Domain/Company.cs` — `:59` `Guid Id` · `:62` `string Name` (required, non-empty) ·
`:65` `string MailingName` ("Defaults to Name, editable") · `:67` `string? Address` · `:68` `string Country =
"India"` · `:69` `string? State` · `:70` `string? Pin` · `:73` `DateOnly FinancialYearStart` · `:76` `DateOnly
BooksBeginFrom` · `:78` `string BaseCurrencySymbol = "₹"` · `:79` `string BaseCurrencyName = "INR"` · `:80`
`int DecimalPlaces = 2` · `:81` `string DecimalUnitName = "Paisa"` · `:89` `GstConfig? Gst` · `:100`/`:104`
`TdsConfig?`/`TcsConfig?`. Plus `:348` `PrimaryCostCategoryName`, `:351` `MainLocationName`, and the F11 toggle
set.

✅ **[V] The plan's "11 profile fields that already exist" (`plan.md:1679`) is EXACT.** Excluding `Name`, they
are precisely eleven: MailingName, Address, Country, State, Pin, FinancialYearStart, BooksBeginFrom,
BaseCurrencySymbol, BaseCurrencyName, DecimalPlaces, DecimalUnitName. *(Citation corrected 2026-08-15 from
`plan.md:1525`, which is a voucher-alteration ruling. The field lines themselves shifted when W0-2a added doc
comments and `EnsureValid` to `Company.cs`; see §7.7.)*

### 7.2 The printer

> 🔴 **[V] RE-ANCHORED AGAIN 2026-08-21, AND THE MECHANISM IS THE FINDING (T0-11 review C20/L3-06).**
> The T0-11 citation-repair pass re-anchored exactly **three** pointers in the bullet list below
> (`:734-740` → `:778-784`, `:740` → `:781`, `:742` → `:783`) and left the rest stale beside them — and
> then wrote, in §10, that it *"correctly re-anchored the **live** pointers in §7.2/§7.3"*, which is the sentence
> that stops the next reader checking. It had not: five further live pointers in this list, and both of
> §7.3's, were still wrong, one of them (`SupplierPostalAddressText`) contradicting the value the SAME commit
> range wrote into `plan.md` for the same symbol.
> **🔴 WHY EXACTLY THOSE THREE WERE THE ONES IT FOUND, which is the durable half:** they were the only
> pointers here that carried a **file name**. The rest used this section's bare `` `:NN` `` shorthand, and
> **both** guards key on `File.ext:NN` — `DocumentCodeAgreementTests` (reach) and
> `LoadBearingCitationContentTests` (content). **A bare `:NN` is therefore checked by NOTHING**, which is why
> it could be wrong for two print rewrites running with no signal at all. The shorthand is expanded
> throughout §7.2 and §7.3 so every pointer sits inside a guard, and **eleven anchors covering this
> section were added to `tests/Apex.Ledger.Tests/LoadBearingCitationContentTests.cs`** — that file's own
> lesson (*"point the tool at the code nobody has read yet"*) applied a fourth time, after the fourteen
> T0-11 anchors landed in the census, the ADR and RQ-11 and **none** in the file that had actually drifted.
> **Measured at HEAD on 2026-08-21** (`VoucherPrintProjector.cs` is 1,132 lines, `InvoicePdf.cs` 816), and
> every pointer below now resolves **by content**, not merely by reach.
>
> **[V] Re-anchored 2026-08-15 to the post-W0-2a tree.** The numbers here were `fa651ae`'s and every one of them
> had drifted — first through `85f82dd`'s print rewrite, then through W0-2a's own edit. The **shape** of the
> finding changed too: `AddressLines` is no longer `SplitAddress(company.Address)`.

**[V]** `src/Apex.Desktop/Services/VoucherPrintProjector.cs:1199-1205` `SellerBlock`:

- `Name` = `CompanyDisplayName` (`VoucherPrintProjector.cs:1151-1152` — MailingName falling back to Name,
  **matching Tally's convention exactly**)
- `AddressLines` = `SplitAddress(SupplierPostalAddressText(company))`
  (`VoucherPrintProjector.cs:1204`) — **changed by W0-2a.**
  `SupplierPostalAddressText` (`VoucherPrintProjector.cs:1220-1223`) returns `null` unless `company.Address` is
  non-blank, and otherwise defers to the shared `PostalAddressText` (`VoucherPrintProjector.cs:1321-1328`),
  which appends Country then `"PIN: " + Pin`, each skipped when blank.
- `Gstin` = `GstReportSupport.SupplierGstinOf(company, voucher) ?? ""` (wave 18, `IV-538`: the issuing registration's)
- `StateText` = `StateText(GstReportSupport.SupplierStateCodeOf(company, voucher))`
  (`VoucherPrintProjector.cs:1206`) — **unchanged; still never `company.State`.**

Called from `VoucherPrintProjector.cs:550` on the item pass,
and from `VoucherPrintProjector.cs:835` on the service pass.
`SplitAddress` (`VoucherPrintProjector.cs:1356-1358`) returns `Array.Empty` on null/whitespace.

**[V]** `src/Apex.Ledger.Io/InvoicePdf.cs:939` declares `DrawPartyBlock`;
it is called at `InvoicePdf.cs:615` with the caption `"Supplier:"`.
The address `foreach` (`InvoicePdf.cs:945`) never executes when the list is empty, and the State line
(`InvoicePdf.cs:951-955`) is skipped when `StateText` is blank.
**So what a GST-off company prints today is:** `"Supplier:"` / `<company name>` / `"GSTIN: Unregistered"`
— **the address emits nothing at all**: no placeholder, no blank line; the block silently collapses.

> 🔴 **[V] The address guard is load-bearing, and it is why W0-2a is ER-13-safe.** `companies.country` is
> `TEXT NOT NULL` and `Company.Country` defaults to `"India"`, while **nothing in `src/Apex.Desktop` ever assigns
> it** — so every company in every book on disk has `Country = "India"` and a blank `Address`. Appending Country
> unconditionally would have made every invoice, and every reprint of every historical invoice, gain a supplier
> block containing exactly one line, `"India"`, where it previously had none. Measured: deleting the
> `SupplierPostalAddressText` guard reddens 3 of the 19 tests in `VoucherInvoicePrintViewModelTests`.

**T0-8 confirmed exactly as the census states.** **[V]** The census's supporting claim also still holds: across
`src/Apex.Desktop` there is **no assignment site** for `Company.MailingName` or `Company.Address` (the only
`MailingName` writes in the Desktop layer are `LedgerMasterViewModel.cs:582, 803, 965, 988, 1152`, which are the
**party** mailing block, a different object). The only writers anywhere are `ApplyJournal.cs:343-344` and
`ImportPlan.cs:1195-1196` — **and note those same blocks assign `State` and `Pin` three lines further down**
(`ApplyJournal.cs:346-347`, `ImportPlan.cs:1208-1209`), which is the fact §7.3(i) had missed.

> **[V] Census drift, for whoever maintains it:** `docs/full-clone-census.md:86` cited
> `VoucherPrintProjector.cs:756-761` for `SellerBlock` and described it as reading "`company.MailingName` and
> `company.Address`". That was true at the census baseline `468a96e`. **Updated 2026-08-15**: the method is at
> `:721-727` and now reads `MailingName`, `Address`, `Country` and `Pin`. **T0-8 itself remains OPEN** — the
> write half (the screen) did not ship.

### 7.3 🔴 Two findings the census does not record

**(i) `Company.State` is never printed on an invoice — and as of W0-2a, `Company.Pin` and `Company.Country`
ARE.** `SellerBlock` takes its State from the GST registration (`GstReportSupport.SupplierStateCodeOf`)
(`VoucherPrintProjector.cs:1206`), **not** from `company.State`.
The **buyer** side has appended Country and PIN since WI-4 — **[V]** `BuyerAddressText`
(`VoucherPrintProjector.cs:1297-1301`) routes through the shared `PostalAddressText`
(`VoucherPrintProjector.cs:1102-1110`).

> 🔴 **HALF OF THIS SECTION WAS MADE FALSE BY W0-2a, AND IS REWRITTEN HERE (2026-08-15).** It previously read
> "`Company.State` **and** `Company.Pin` are never printed … nothing appends `Pin` … **The seller block has no
> equivalent.**" The seller block now HAS the equivalent: `:724` is
> `SplitAddress(SupplierPostalAddressText(company))`, which appends Country and `"PIN: "`. The buyer/seller
> asymmetry this section documented is **closed for PIN and Country** and **remains open only for State**.
> This matters because §7.3 is the evidence base the R12 gate rested on, and `plan.md:1691` sends the next
> session here.

> ⚠️ **Corrected during the original write-down (still stands).** The A14 pass stated that populating
> `Company.Address` alone "would still print a seller address with **NO State line** and NO PIN". The no-State
> half is **too strong**: `InvoicePdf.cs:951-955` *does* draw a `"State: …"` line whenever `StateText` is
> non-empty. The accurate statement is: **no State line derived from `Company.State` can ever print**. A
> GST-enabled company prints its **GST home State**; a GST-off company prints no State line at all.

> 🔴 **[V] AND THE "GOES NOWHERE" GLOSS WAS ALWAYS WRONG — this is the important correction.** This section used
> to conclude that "a postal State typed into `Company.State` would go nowhere", and `plan.md` carried the same
> words into the user gate. **`Company.State` and `Company.Pin` are read and written by the canonical XML/JSON
> export–import round-trip**, and always have been: `CanonicalMapper.cs:66-67` maps them, `CanonicalXml.cs:55`
> writes `state`/`pin` onto the company element, `CanonicalXml.cs:1024-1025` reads them back, and
> `ImportPlan.cs:1208-1209` assigns them onto the domain company. `CanonicalRoundTripTests.cs:259` has asserted
> the State survives export all along. **The accurate claim is narrower and entirely about the PRINT path: no
> print path reads `Company.State`.** The column is not dormant — every book imported from canonical XML carries
> real values in it. §8 depends on this distinction; see the migration consequence there.
>
> *(Tellingly, `CanonicalXml.cs:709-712` (re-pointed 2026-12-03 from ~~`:708-711`~~, schema v73 (T2-188) added the ledger `isTransporter` attribute above it — the cited comment is unchanged, only its line number moved; re-pointed 2026-10-16 from ~~`:702-705`~~, v67 census 2.7 added the cost-category alias attribute above it — the cited comment is unchanged, only its line number moved) documents the **party** side deliberately having no `state` attribute —
> "No `state` attribute: the party State rides on `partyGst/@stateCode`, the single stored State that drives GST
> place of supply." The asymmetry is a conscious design that was simply never mirrored on the company side.)*
>
> W0-2a added the missing floor: `Company.Pin` now goes through the same six-digit validation as the recipient
> PIN (`IndianPinCode`, called by `Company.EnsureValid` at `Company.cs:97` and applied at the import boundary,
> `ImportPlan.cs:1203`). Before that, a canonical document carrying `pin="abcdef"` would have printed
> `PIN: abcdef` on a tax invoice.

**(ii) The GSTIN half of Rule 46(a) is already typeable.** **[V]** `GstConfigViewModel.cs:377-386` exposes
`Gstin` (`:377`), `HomeState` (`:380`), `RegistrationType` (`:383`) and `Periodicity` (`:386`) through the live
"GST — Statutory" screen (**[V]** `MainWindowViewModel.cs:3641-3648` `ShowGstConfig`). **T0-8 is purely a
postal-address defect, not a GSTIN defect.**

### 7.4 Field map

**HAVE and typeable today:** `Name`; and via **GST — Statutory**: GSTIN/UIN, GST State, Registration Type,
Periodicity of GSTR-1.

> 🔴 **FALSE as originally written — corrected here.** The A14 pass also listed **"GST applicable from"** as
> typeable today. It is **not**. **[V]** The domain member exists (`src/Apex.Ledger/Domain/GstConfig.cs:39`
> `DateOnly? ApplicableFrom`) and the column is persisted (`SqliteCompanyStore.cs:4502` `gst_applicable_from`),
> but **no Desktop source file or `.axaml` exposes it** — a grep across `src/Apex.Desktop/ViewModels` and
> `src/Apex.Desktop/Views` returns hits only for price lists, voucher numbering, e-invoice and e-Way. The
> `ShowGstConfig` doc comment (`MainWindowViewModel.cs:3636-3639`) enumerates the screen itself and lists only
> the Enable toggle, GSTIN, Home State/UT, registration type and return periodicity. It belongs in the next
> bucket, not this one. Note this is a **GST-screen** gap, not a Company-Creation gap — Tally puts that field on
> F11 (§4.1), so W0-2 is not obviously the item that should fix it.

**HAVE on domain + schema, NOT TYPEABLE ANYWHERE — the W0-2 payload:**

| Tally field | Our member / column |
|---|---|
| Mailing Name | `MailingName` / `mailing_name` |
| Address | `Address` / `address` |
| Statutory Compliance for | `Country` / `country` |
| State | `State` / `state` |
| Pin Code | `Pin` / `pin` |
| Financial Year From | `FinancialYearStart` / `financial_year_start` |
| Books beginning from | `BooksBeginFrom` / `books_begin_from` |
| Base Currency Symbol | `BaseCurrencySymbol` / `base_currency_symbol` |
| Number of decimal Places | `DecimalPlaces` / `decimal_places` |

**HAVE under a different name:** Formal Name → `BaseCurrencyName` / `base_currency_name` · Word representing
amount after decimal → `DecimalUnitName` / `decimal_unit_name`.

**MISSING ENTIRELY** — no domain member, no column. **[V]** Re-confirmed by grep over `Company.cs` and the
`companies` DDL in `Schema.cs`: Telephone No · E-Mail · Mobile No · Fax No · Website · Suffix Symbol to Amount ·
Add space between amount and symbol · Show amount in Millions · No of decimal places for amount in words ·
TallyVault Password · User Access Control · **Directory** (our model is one `.db` per company chosen by the
storage layer — **a deliberate architectural difference, not a gap**) · **PAN/TAN at company level** (a `tan`
column exists at `SqliteCompanyStore.cs:4504`, but only as the **TDS deductor identity**).

**OURS HAS, TALLY'S CREATION SCREEN DOES NOT:** `PrimaryCostCategoryName`, `MainLocationName`, and the persisted
statutory/payroll config block.

### 7.5 The "only Name" claim is true, and proven

**[V]** `src/Apex.Desktop/Views/MainWindow.axaml:228-244` is the entire create-company form: a single `TextBox`
bound to `NewCompanyName` (`:236`), a **static** label "Financial year begins 1-Apr; base currency ₹ INR."
(`:238`), and a "Create (Ctrl+A)" button (`:240`).

**[V]** `src/Apex.Desktop/ViewModels/MainWindowViewModel.cs:827-839` `CreateCompany()` trims the name, refuses
empty, calls `CompanyFactory.CreateSeeded(name)`, saves, opens. `ShowCreateCompany()` at `:815-824` sets
`ScreenTitle = "Company Creation"`. **One field, one binding.**

**[V]** `src/Apex.Ledger/Services/CompanyFactory.cs:17-25` **already accepts** `financialYearStart` /
`booksBeginFrom` as optional parameters (`:19-20`) — **the UI simply never passes them.**

🔴 **[V]** Its default (`:22`) is `new DateOnly(DateTime.Today.Year, 4, 1)` — **the current calendar year** — so a
company created in Jan-Mar is stamped an FY-start of 1-Apr **of that same calendar year**, a date in the
**future** relative to the live Indian FY. **Census T1-6 confirmed and sharpened.**

**[V] No Alter screen exists.** The `Screen` enum (`MainWindowViewModel.cs:17`, members from `:19`) has
`CompanySelect` (`:19`), `CreateCompany` (`:20`), `BackupCompany` (`:43`), `RestoreCompany` (`:44`) — and **no
`AlterCompany`**. A grep for `AlterCompany` across all of `src/` returns **zero hits**.

### 7.6 Schema

**[V] For the 11 existing fields: NO MIGRATION.** `src/Apex.Persistence.Sqlite/Schema.cs:166-181` — the
`companies` table carries `name`, `mailing_name`, `address`, `country`, `state`, `pin`, `financial_year_start`,
`books_begin_from`, `base_currency_symbol`, `base_currency_name`, `decimal_places`, `decimal_unit_name`,
`primary_cost_category`, `main_location` — **all present since v1**.

**[V] Write path.** `SqliteCompanyStore.cs:4489` `DELETE FROM companies WHERE id = $cid`, then `InsertCompany` at
`:4492`, whose `INSERT` at `:4497` lists all eleven (`:4498-4501`). **Save is a delete-and-reinsert full
rewrite**, so an Alter screen needs **no new UPDATE statement**: mutate the domain object and call the existing
`_storage.Save(company)`.

**[V] Read path.** `:1275` `FROM companies WHERE id = $id`, mapped at `:1288-1300`.

**[V] For the 5 Tally contact fields** (Telephone / E-Mail / Mobile / Fax / Website): **yes, a migration.** The
precedent is directly at hand: **v45** did exactly this on the **buyer** side — it added `mailing_name`,
`mailing_address`, `mailing_country`, `mailing_pincode` to `ledgers` as four nullable TEXT columns (search
`Schema.cs` for `mailing_pincode`) — and that is what made the buyer address printable. Being nullable with no
default, such columns cannot perturb existing rows, so the standing `SchemaMigrationEquivalenceTests` plus that
precedent are sufficient for the purely additive shape.

> 🔴 **DO NOT HARD-CODE v51. Corrected 2026-08-15; state re-corrected 2026-08-16.** This section said
> "`Schema.CurrentVersion` is **50** at `fa651ae`, so the next is **v51**". That was arithmetic, not a
> reservation, and **v51 is SPENT** — the GST five-level-hierarchy slice (Phase 10.10 WF-1) sets
> `CurrentVersion = 51`, defines `MigrateV50ToV51`, adds six `companies` columns and registers its own
> `SchemaDowngrade` entry. ⚠️ **This sentence described that slice as "an unrelated, still-uncommitted … slice
> in this same worktree". It is COMMITTED AND PUSHED, as `e49b88e` — the same commit that rewrote this
> document** (owed review 2026-08-16, lens 3 finding 8). **Two migrations sharing one version number is a
> book-eater**: whichever lands second is skipped entirely on any database already stamped 51, leaving columns
> the code believes exist.
>
> **And v52/v53 are reserved as well — do not assume "next free" means v52.** `plan.md`'s Phase 10.10 carries a
> **binding allocation** (*"binding allocation, replacing three colliding …"*): **WF-1 = v51, WF-2 = v52,
> WF-3 = v53.** *(Corrected 2026-08-15: this paragraph previously said "v52 if the GST-hierarchy slice
> lands first", which reads the collision one slice deep and would have walked straight into WF-2's number.)*
>
> 🔴 **AND v54 IS NOT RESERVED FOR W0-2b EITHER — corrected 2026-08-16 (lens 3 finding 14).** This paragraph
> said *"the first genuinely free number for W0-2b is therefore **v54**"*; `plan.md`'s WF-8 row independently
> said a persisted closure flag *"would take v54"*. **Two rows, one number, neither referencing the other — the
> same book-eater, one number further down.** The allocation now **ends at v53**: v54 goes to whichever of the
> two ships a migration first, and that slice amends `plan.md`'s allocation line in the same commit. Expected —
> not binding — outcome: **W0-2b = v54**. **And check first whether W0-2b needs a migration at all**: this
> document's own premise is that the profile fields already exist in the schema.
>
> **Re-read `Schema.CurrentVersion` AND that allocation at the moment W0-2b is implemented**, and write the
> migration against the **post-v51** `companies` table, not the `fa651ae` one. **W0-2a ships no schema change at
> all**, so it does not participate in this collision.

### 7.7 🔴 Worktree contention — historical; both slices are COMMITTED

⚠️ **CORRECTED 2026-08-16 (owed review, lens 3 finding 8). This section opened "This worktree carries two
independent uncommitted slices", and that was the premise of the whole section. It is FALSE: both W0-2a (the
print half) and the GST five-level hierarchy landed together in `e49b88e` — the same commit that rewrote this
document by +347 lines. The contention is over; what follows is kept because its consequences outlive it.**
The two slices overlap on `Schema.cs`, `SchemaDowngrade.cs` and `SqliteCompanyStore.cs`.

> **Who the other slice is, so it is not mistaken for rogue work.** It is **Phase 10.10's WF-1** (register IV-1),
> and `plan.md`'s **binding allocation gives it v51** — it is not squatting on the number. Two things about it
> matter to any reader here: **(a)** only its **masters and plumbing** landed — the resolver did not, so the two
> source-order columns are **persisted but inert** and IV-1 is still shipping; and **(b)** it carries a recorded
> **R6 deviation** — its design agent died and the slice was built from a reconstructed scope with no design of
> record, so it has **not** passed a design gate. See `plan.md` slice **S4 (WF-1)**. ⚠️ **This bullet used to end
> "or its own A10 review" — that review was PAID on 2026-08-16 (three lenses, 34 findings, fixed forward on top
> of `e49b88e`); the missing DESIGN gate is not retroactively granted by it.** Read S4's carry-forwards (a)–(h)
> before touching the GST hierarchy.

- **`Schema.cs` line citations are unstable here** — the GST slice inserts ~118 lines ahead of the `companies`
  block and the `mailing_state` prohibition. This document therefore cites `Schema.cs` **by unique text**
  (e.g. *search for* `Do not add mailing_state`) rather than by line, and so does
  `VoucherPrintProjector.SellerBlock`'s doc comment. A `.cs`-comment line citation has **no gate behind it at
  all** (`DocumentCodeAgreementTests` scans only `*.md`), which is why the load-bearing one was moved to text.
- **W0-2b must not be written against `fa651ae`'s schema.** Re-derive the `companies` table shape first.

---

## 8. 🔴🔴 The design blocker — this needs a USER DECISION before any code

**[V]** `Schema.cs` carries an explicit standing prohibition on the **party** side — *search the file for* `Do
not add mailing_state`; it is cited by text, not line, per §7.7 — verbatim:

> there is deliberately **NO** `mailing_state` column. The party's State/UT is `party_gst_state` above, which
> drives GST place of supply (CGST+SGST vs IGST); a second stored State could contradict it and silently produce
> the wrong tax head, so the mailing screen's State field reads/writes that one column through
> `Ledger.MailingStateCode`. **Do not add `mailing_state`.**

**The company side already has the very duplication the party side forbids.** **[V]** A postal `companies.state`
**and** a GST `companies.gst_home_state` (both in the `companies` DDL in `Schema.cs`; cited by text per §7.7),
with the printer reading **only the latter** (`VoucherPrintProjector.cs:1206`).

**A Company Alter screen that exposes `Company.State` as an editable field creates a second, divergent supplier
State that no PRINT path reads** — the exact failure mode that comment was written to prevent, and worse than the
party case, because here the divergent column *already exists* and is *already persisted*.

> 🔴 **CORRECTED 2026-08-15 — the column is NOT dead, and the gate must not be decided as though it were.**
> This section, and the `plan.md` gate that quotes it, described `companies.state` as a field "no code reads" /
> that "goes nowhere". **That is true only of the print path.** The canonical XML/JSON round-trip has always
> carried `state` and `pin` (§7.3(i) lists the five call sites; `CanonicalRoundTripTests.cs:259` asserts it, and
> W0-2a added `CanonicalCompanyPostalRoundTripTests` to pin `Pin` and the import boundary as well). **Every book
> imported from canonical XML holds real values in `companies.state`.**
>
> **This changes what "suppress the postal one" costs.** It is *not* a free column drop. Dropping or merging
> `companies.state`/`pin` would (a) **silently discard values already persisted** in any book imported from
> canonical XML, and (b) **change canonical XML output so export→import is no longer identity**, breaking the
> round-trip contract.
>
> **And the repo's standing migration check would not notice either loss.**
> `SchemaMigrationEquivalenceTests` builds a v1 database, inserts **exactly one row** —
> `INSERT INTO schema_version(version) VALUES (1)` — and **no data rows at all**, then compares migrated-vs-fresh
> **schema shape** via `PRAGMA table_info` and `sqlite_master` index SQL. It is driven off
> `Schema.CurrentVersion`, so a new version *is* picked up automatically and nothing is silently skipped — but
> every assertion is over column name/type/notnull/default/pk **on an empty database**. A migration that dropped
> `companies.state`, or merged it into `gst_home_state` with a lossy `UPDATE`, leaves both databases
> structurally identical and **passes green**.
>
> **Therefore, whichever shape is chosen, a consolidating design MUST state where the existing
> `companies.state` data GOES** (merged into `gst_home_state`? preserved as a deprecated column?) **and ship a
> data-preservation test over a POPULATED pre-migration book** — odd-value fixtures, a real State string and PIN,
> asserted byte-for-byte after migration, plus canonical-XML export unchanged for the fields that survive. A
> column-shape test is not evidence.

**[V] The corpus points at a third answer.** TallyPrime's GST Details State "**by default shows the State name as
selected in the Company Creation screen**" (Book p.177) — it **inherits** rather than duplicating, and the same
page gives the reason: "This helps in identifying local and interstate transactions according to the party's
state," under a standing warning that "In company creation time State must be selected right."

So there are at least three shapes on the table — expose both (divergence risk), suppress the postal one (breaks
the §7.5 field-map and Tally's screen), or wire one to the other as Tally does (matches the corpus, but changes
what `gst_home_state` means and touches the GST screen, which is outside W0-2 as written).

**This needs a decision, not a guess.** Nothing in this document chooses.

> ## ✅✅ RESOLVED 2026-08-15 — THE USER CHOSE **INHERIT**. THIS BLOCKER IS CLOSED.
>
> The third shape — *wire one to the other as TallyPrime does* — is the ruling, and it is the one this section's
> own corpus evidence (Book p.177, quoted directly above) points at. **The authoritative record of the ruling is
> `plan.md`'s W0-2b R12 gate, RULING 3** (R6: `plan.md` is the single source of truth; this document is
> secondary). In summary:
>
> - The **postal `Company.State` is the SOURCE OF TRUTH** — the State typed on the Create/Alter screen.
> - **`GstConfig.HomeStateCode` DEFAULTS FROM IT at creation** and **stays editable** for a genuine divergence
>   (a registration in a State other than the postal one).
> - A **consistency guard WARNS** when the two differ. A warning, not a refusal.
> - **Both columns are kept — no drop, no merge, no destructive migration.**
>
> **What this retires:** *expose both* and *suppress the postal one*. Because nothing is dropped or merged, **the
> data-preservation obligation stated in the correction above does NOT bind W0-2b** — it was conditional on a
> *consolidating* shape, and the chosen shape is additive. The `Do not add mailing_state` prohibition is
> untouched and still binds the **party** side; this ruling concerns the company row only.
>
> **🔴 None of it is built.** The inheritance rule, the guard and the screen are all W0-2b deliverables and all
> unwritten: `CreateCompany()` still captures only the name, `Company.State` still has no assignment site in
> `src/Apex.Desktop`, and no consistency guard exists. W0-2a (the print half) is compatible by construction — it
> reads the GST home State and never `Company.State`, which under INHERIT is still exactly right.

---

## 9. What could not be verified from the corpus

*Preserved verbatim from the A14 pass. This list is the point of an R7 document: it is what stops a future
session inventing.*

1. Which company fields are **mandatory**.
2. Which fields become **non-editable after creation**.
3. The **maximum number of address lines**.
4. The **contents of F12** on Company Creation.
5. **Esc behaviour** on Company Creation.
6. **Defaults** for Suffix Symbol to Amount, Add space between amount and symbol, Show amount in Millions,
   TallyVault Password, User Access Control (the Book shows the author's **chosen walkthrough values**, not
   documented defaults).
7. The **current-TallyPrime path** for multi-address company mailing details.
8. Whether current TallyPrime uses a literal **"Set/Alter GST Details" yes/no prompt at COMPANY level**.
9. The **exact contact-block field order** (the two primary sources disagree — and see §2.1, where one of them
   disagrees with itself).
10. ~~**Rule 46 verbatim text came from GSTZen, not CBIC**~~ — ✅ **CLOSED 2026-08-15.** Fetched first-party from
    CBIC's consolidated rules PDF and quoted verbatim in §5.4, which also records the two wordings the secondary
    source got wrong. A §9 entry that gets *used* rather than resolved is worse than one still open, because the
    list stops being a reliable inventory of what is unsourced — this one was being used, so it was resolved.

11. 🔴 **The printed ORDER of the postal components, and the "PIN: " label — UNVERIFIED AND CHOSEN AGAINST THE
    CORPUS.** W0-2a prints the supplier block as **Address → Country → PIN → State → GSTIN**, because
    `InvoicePdf.DrawPartyBlock` (`InvoicePdf.cs:939`) draws every `AddressLines` entry (`InvoicePdf.cs:945`)
    before the State line (`InvoicePdf.cs:951-955`).
    **[V] The corpus consistently orders these Address → State → Country → Pin Code**, and labels
    the last one "Pin Code" / "Pincode" where we print `"PIN: "`:
    - `664311548-Tally-Prime-Book.pdf` PDF p.13 (extracted 2026-08-15): *Address · State · Country · Pin Code*.
    - `696054070-TALLY-PRIME-STUDY-GUIDE.pdf` PDF p.268 (extracted 2026-08-15), worked example: *Address: 13A,
      Picnic Garden Road / 3rd Lane / Kolkata · State: West Bengal · Country: India · Pincode: 700039*.
    - Even SG p.58-59's prose, which inverts Country and State against the Book, still puts Pin Code **last**.

    **Both corpus sources are CAPTURE-SCREEN field orders, not printed-invoice specimens** — the corpus contains
    no supplier-block print specimen — so they are indicative, not binding. But they are the only evidence there
    is, and **we do not match them**. Two further facts make this a recorded departure rather than a neutral
    choice: (1) before W0-2a the supplier block printed *Address → State → GSTIN*, which **agreed** with the
    corpus on the one point it expressed, so this is a change to a statutory document; and (2) matching the
    corpus would require moving the State into the address builder, which changes the shipped **WI-4 recipient**
    block's printed order too — a second statutory-document change that belongs in its own slice with its own
    grounding. **Deferred to W0-2b as an explicit follow-up**; recorded here and in `SellerBlock`'s doc comment
    so it is not silently inherited.

### New entries — 12 to 23, added 2026-08-16 when the Create/Alter screen was built
### (items 21-23 and four corrections added 2026-08-17 after the three-lens review)

*Numbering continues from 11 so the two lists concatenate without collision. Items 1–9 and 11 remain **open**
and the screen closes none of them; item 10 is closed. Three of the existing entries became **load-bearing**
while this screen was designed, and that is recorded first, because an unsourced entry that is being LEANT ON
is more dangerous than one merely still open:*

- **Item 9 (the contact-block field order) is now load-bearing.** It is the reason the five contact fields
  (Telephone No · E-Mail · Mobile No · Fax No · Website) are **out of scope** and the screen simply does not
  show them. The two primary sources give different orders **and one of them contradicts its own worked
  example**, so shipping five fields would force an order the corpus does not support into a screen whose
  whole justification is corpus fidelity. **Do not ship them by picking an order.** They are also fidelity
  rather than compliance — Rule 46(a) is *name, address and GSTIN* — so nothing statutory waits on them.
- **Item 2 (which fields become non-editable after creation) is why the two book-date fields are editable
  with a warning** rather than locked. No source says any company field locks after creation, so a lock would
  be inventing a restriction; letting them move silently on a book that already has vouchers is a
  wrong-figures hazard, because every period report is keyed off them. The middle course is a project
  decision — **and the warning itself is unattested; see item 14.**
- **Item 6 (undocumented Base-Currency defaults) is why the three currency-formatting toggles are out**
  (Suffix Symbol to Amount · Add space between amount and symbol · Show amount in Millions), even though they
  would be cheap: shipping them means inventing their defaults.

**12. Whether TallyPrime warns when the postal State and the GST State disagree, and what it says.**
The corpus attests the **default** — the GST Details State *"by default shows the State name as selected in the
Company Creation screen"* (`664311548-Tally-Prime-Book.pdf` PDF p.177) — and a standing exhortation on the same
page, *"In company creation time State must be selected right."* **It says nothing about what happens when the
two diverge.** The consistency guard, its two-screen placement and its exact wording are **entirely a project
decision made under the R12 ruling**, not fidelity. Nothing in this build may be cited as evidence that
TallyPrime warns.

**13. Whether TallyPrime's Company Creation State list is the same list as its GST state-code list.**
The corpus says only *"State (from a list)"* (§2 field 6) and never enumerates the Company Creation list. The
postal picker is bound to the GST state-code master — codes 01–38 plus 97, and deliberately neither 96 nor 99.
**Whether TallyPrime's postal list is that same set, a superset (a foreign postal address), or free text with a
lookup is UNVERIFIED.** The consequence is concrete: under this build a company **cannot record a non-Indian
postal State**, and that restriction is ours.

**14. Whether TallyPrime warns before changing "Financial year begins from" / "Books beginning from" on a book
that already has vouchers.** Item 2 records that no source says the fields lock. **No source says anything about
a warning either.** The advisory shown on alteration is a project decision.

**15. Whether TallyPrime's Company Alter screen permits changing the company NAME, and what it does to the data
folder if it does.** The Book states Alter's purpose as editing *"company address or contact number or email and
other any information"* (p.15) — it neither includes nor excludes the Name. The Name is display-only on
alteration here for a **storage** reason of ours: the `.db` filename **is** the company name, and the
company-select list takes each display name back from the filename, so a rename without a file move would fork
the book into two files with no error. **If a later session finds that TallyPrime does support rename, this is a
gap to close, not a decision to defend.**

**16. The accept confirmation's shape on the Company screen.** The corpus gives **both** `Ctrl+A` (Book p.14;
SG p.268) and **Enter-then-Enter** (SG p.60) and, per §6, does not reconcile them. This application's shipped
convention is `Ctrl+A` **or** Enter → **`Accept …? (Y/N)`** → `Y`. **The second key is `Y`, not `Enter`, and that
divergence is ours across all the existing master screens**; the company screens joined the same list for
consistency. **UNVERIFIED whether TallyPrime's company screen has a Y/N prompt at all.**

**17. The route to Company Alter, and where the row sits.** The corpus route is `Alt+K` → the **company menu** →
Alter (Book p.15 [V]; SG p.61 [V] *"press Alt+K and open the company menu → Click ALTER option in it"*;
SG p.267 step 2 [V] *"press Alt+K (Company) Create"*). We ship **no accelerator**.

⚠️ **CORRECTED 2026-08-17 — the reason first recorded here was wrong.** It said `Alt+K` *"is already bound in
this application to the saved-views list"*. Measured: `src/Apex.Desktop/Views/MainWindow.axaml.cs` binds it
as `e.Key == Key.K && e.KeyModifiers.HasFlag(KeyModifiers.Alt) && vm.IsReportContext` — **report context only**,
and on the Gateway root column, where this row lives, `Alt+K` is **unbound**. The dispatcher already scopes that
chord by context, so a Gateway-scoped one would follow the existing pattern rather than create the arbitration
hazard the old wording cited.

🔴 **POINTER REPAIRED 2026-08-18 — the sentence above is right and its LINE NUMBER was false.** The 2026-08-17
correction cited `MainWindow.axaml.cs` **line 653**. Line 653 is `vm.TogglePostDated();` — the **`Ctrl+T`
post-dated toggle**, a completely different chord. The guard quoted above is the file's **only** `Key.K` test and
sits at **line 757**, under the comment *"`Alt+K` (RQ-8) opens the 'Saved Views' list"* at line 754, with
`vm.OpenSavedViews();` at line 759. **The claim always held; only the pointer was false** — and the repo's
citation gate stayed green the entire time, because a wrong line inside a 1,807-line file is still a valid line
(`DocumentCodeAgreementTests` proves reach, never content; see the §7.7 note and §10's R2-6 row). **Per
§7.7 the pointer is now carried by TEXT**: search `MainWindow.axaml.cs` for `vm.OpenSavedViews()`. That
dispatcher is the most citation-hostile file in `src/` — it grows every phase — so the line numbers above are a
convenience for a reader, not the evidence.

**The honest reason is scope: the attested route is a chord that opens a COMPANY MENU, and we have no company
menu.** Binding `Alt+K` straight to this one page would be an invented shortcut wearing an attested chord —
worse than none, because it would read as fidelity. **The company menu (Create / Select / Alter / Shut, SG
p.61) is OWED, not refused.**

**Placement — also corrected 2026-08-17.** The row shipped under a NEW **Company** section placed **above**
Masters. `docs/invented-vs-cloned.md` **IV-29** already catalogues this Gateway as invented, names *"the menu
GREW A SECTION PER PHASE"* as the cause, and prescribes *"add 'Alter' to MASTERS"* — so the first shipped
shape was three moves in the direction the register says is wrong, and it silently moved the Gateway's default
keyboard highlight off Masters → Create for every entry into the screen. **"Alter Company" now sits under
MASTERS.** The remaining divergence is recorded in IV-29: TallyPrime's Masters → Alter is a *master*
alteration submenu, whereas our row alters the *company*.

**18. Whether TallyPrime's printed supplier block follows its capture order.** Item 11 already records that the
corpus contains **no supplier-block print specimen**, so the capture orders are indicative only. **A new fact
belongs on that entry:** the capture screen puts **State before Country**, following the **Book p.13** (and
against the Study Guide's prose — see the 2026-08-17 correction at §2.1, which withdraws the p.268 example as a
tie-break because it is the Group Company Creation screen), while the printer emits **Country before State**.
**Capture order and print order now differ deliberately, and the corpus cannot say whether that is right.**
Recorded so a later reader does not read the mismatch as an accident. Aligning them still means moving the State
into the shared address builder and therefore changing the shipped **recipient** block too — the reason item 11
deferred it in the first place.

**19. What "Mailing Name" does on ALTER when it was never separately set.** The corpus says it auto-fills from
Name **at creation** and is editable (§2 field 3), and the constructor does the same. **It is silent on whether
TallyPrime re-syncs Mailing Name when the Name changes on Alter.** Moot while the Name is display-only — **it
stops being moot the day rename ships**, which is why it is recorded now.

**20. Whether TallyPrime persists a company-level State independently of the GST one at all.** The ruling keeps
both columns and makes the postal one the source of truth. **The corpus shows one State field on Company
Creation and one on GST Details, and describes the second as defaulting from the first — it never says whether
the second is STORED separately or merely displayed.** Both are stored and round-tripped here. **The ruling
settles what WE do; it does not settle what TallyPrime does**, and this build must not be read as evidence of
the latter.

🔴 **2026-08-17 — THIS ENTRY WAS BEING CONTRADICTED BY THE CENSUS.** `docs/full-clone-census.md` row 9 listed
the display-versus-stamp shape under *"What IS sourced"*, citing this same Book p.177 sentence — while this
entry, written by the same slice, said the corpus *"never says whether the second is STORED separately or
merely displayed"*. **This entry is the correct one.** The corpus attests the DEFAULTING; the display-not-stamp
shape is ours, and its actual evidence is internal — the store binds `gst_home_state` whenever a `GstConfig`
object exists but rebuilds it only when `gst_enabled = 1` (`GstConfigViewModel.cs:565-583`). The census row has
been corrected to cite the store asymmetry instead.

**21. Whether the post-save hand-off to F11 Company Features is required, and what happens if it is skipped.**
This one is **not** unverified — it is a **recorded DEPARTURE**, filed here because §9 is where a later session
looks. SG p.60 [V] says saving takes you to the Company Features screen, and `docs/tally-feature-catalog.md` §2
says the same; `MainWindowViewModel.OpenCompany` goes to the Gateway and there is no `ShowCompanyFeatures`
anywhere in `src/`. Two sources agree against us. **Not fixed in W0-2b** — routing creation into the F11
statutory page changes the first-run flow of every fixture and every existing book, which is its own slice —
but it must not be read as unnoticed.

**22. The field LABELS — closed 2026-08-17, and the two that remain ours.** Six of the twelve shipped labels
originally matched neither primary source ("Year begins from", "Books begin from", "Symbol", "Decimal
places", "Decimal unit"), and the census claimed the field set and screen order as sourced while saying
nothing about labels. The screen now uses the corpus wording verbatim: **Financial year begins from** ·
**Books beginning from** · **Base Currency symbol** · **Formal Name** · **Number of decimal places** ·
**Word representing amount after decimal** (Book pp.13-14; SG pp.59-60). **Two remain a CHOICE between the two
primaries, not a departure:** we ship **"Name"** (SG p.58) where the Book p.13 says *"Company Name"*, and
**"Country"** (Book p.13) where the SG p.59 says *"Statutory Compliance for"* — the latter chosen for the
same reason as the State/Country order, i.e. the Book, and it is a choice rather than evidence.

**23. What `Esc` does on a half-typed Company Creation screen.** Item 5 records that the corpus does not
describe Escape's behaviour on this screen. **The cost of ours changed with this slice and was not revisited:**
`Esc` on Company Creation returns to Company Select (`MainWindowViewModel`, `case Screen.CreateCompany`), and
re-entering calls `ResetCreateCompanyProfile()`, so eleven typed fields are discarded with no confirmation
where one field used to be. **Unchanged by W0-2b deliberately** — a confirm-on-discard prompt is a
keyboard-contract decision that belongs with the keyboard slice, not with an address-capture one — but the
cost is now eleven fields, and that is recorded rather than inherited silently.

---

## 10. Corrections log — what this write-down changed against the A14 pass

Recorded rather than silently fixed, because a claim that **was** true and is now stale is itself information.

### Line numbers corrected (drift; the claim itself stands)

> 🔴 **NEITHER number column below is a live pointer, and a re-anchoring pass falsified one of them once.**
> Both are **frozen**: column 2 records *what the A14 pass said* (a historical claim, wrong by drift — that
> wrongness is the whole content of the row), and column 3 records what was correct **at commit `fa651ae`**, which
> its own header names. Re-anchoring either against a later working tree does not repair the row, it destroys it.
>
> **What happened.** The T0-11 S1/S2 slices added lines to `VoucherPrintProjector.cs`, and the citation-repair pass
> that followed re-anchored ~~*the live pointers in §7.2/§7.3*~~ **three** of the live pointers in §7.2
> (`:734-740` → `:778-784`, `:740` → `:781`, `:742` → `:783`) — **the claim of completeness is struck
> 2026-08-21 (T0-11 review C20/L3-06): five more in the same bullet list and both of §7.3's were left stale,
> and §7.3 — which this document itself calls "the evidence base the R12 gate rested on" — received zero
> repairs in that range. All are repaired and anchored as of 2026-08-21; see the banner at the head of
> §7.2 for the mechanism, which is that a bare `` `:NN` `` is invisible to every guard in the repository.**
> The same pass also swept this row up with them, rewriting column 2 from the original
> **`VoucherPrintProjector.cs:762-770`** to `:772-780`. **Restored above.** The rewritten value was false in every
> frame at once: at `fa651ae` `:751-759` is `PlaceOfSupply`, which is precisely the wrong place the A14 pass pointed
> at and what this row exists to record, while `:772-780` at `fa651ae` is something else again and in the current
> tree is mid-way through `SellerBlock`'s doc comment — `BuyerAddressText` having moved on to `:853`.
>
> Column 3 was **not** touched and is **correct as it stands**: at `fa651ae` the `BuyerAddressText` declaration is on
> line 739 and its body runs 740-748, exactly as written. Verified by reading
> `git show fa651ae:src/Apex.Desktop/Services/VoucherPrintProjector.cs`, not inferred from the table.

| Claim | A14 pass said | Correct at `fa651ae` |
|---|---|---|
| `BuyerAddressText` (buyer Country + PIN append) | `VoucherPrintProjector.cs:762-770` | **`:739-748`** — the declaration is at `:739`; body `:740-748` |
| `CreateCompany()` | `MainWindowViewModel.cs:826-838` | **`:827-839`** — `:826` is the doc comment |
| GST screen bindable properties | `GstConfigViewModel.cs:373-382` | **`:377-386`** — `Gstin` `:377`, `HomeState` `:380`, `RegistrationType` `:383`, `Periodicity` `:386` |
| `companies` table column list | `Schema.cs:167-179` | **`:166-181`** — the table opens at `:166`, and `primary_cost_category` / `main_location`, which the A14 list included, are at `:180-181` |

### Round 2 — corrected 2026-08-15 during the W0-2a review (adversarial, three lenses)

*The first round corrected the A14 pass against `fa651ae`. This round corrects **this document** against
`85f82dd` + the W0-2a working tree. It is longer than round 1, which is the point of keeping the log.*

| # | Claim as written | Status |
|---|---|---|
| R2-1 | `plan.md:1525` / `:1529-1535` / `:1536-1550` for the W0-2 row and the R12 gate | **WRONG TARGET** — that range is the **voucher-alteration** block. Correct **after this edit's own row-split, and re-anchored again once the RULING-3 record landed**: W0-2a `plan.md:1633-1676`, W0-2b row `:1677-1697`, gate `:1698-1783`, "11 fields" `:1679`, the grounding pointer `:1691`. **Three re-anchorings of the same pointers in two days is the standing evidence that a `plan.md:NN` citation is the least durable kind there is** — prefer a unique heading phrase. The gate was real and correctly worded; only the pointers were wrong — which is worse than usual here, because the header's whole argument is that a gate must be findable in `plan.md`. |
| R2-2 | Every §7.2/§7.3 print-path `file:line` | **ALL DRIFTED**, twice: `85f82dd` is itself a print/report rewrite, then W0-2a edited the file again. Re-anchored throughout §7.2/§7.3. |
| R2-3 | "`Company.State` **and** `Company.Pin` are never printed … the seller block has no equivalent" | **HALF FALSE as of W0-2a.** `Pin` and `Country` now print. Rewritten in §7.3(i). |
| R2-4 | "a postal State typed into `Company.State` would **go nowhere**" (echoed verbatim in the `plan.md` gate) | **WRONG, AND ALWAYS WAS.** The canonical XML/JSON round-trip carries `state` and `pin`. True claim: *no PRINT path reads it.* This changes the cost of the gate's "suppress the postal one" option — see §8. |
| R2-5 | §7.6 "so the next is **v51**" | **v51 IS SPENT.** *(Corrected 2026-08-16, owed review lens 3 finding 8: this cell said "TAKEN by a concurrent **uncommitted** slice in this same worktree" — that slice is Phase 10.10's WF-1 and it is **committed and pushed as `e49b88e`**, in the same commit as W0-2a.)* Never hard-code a version; read `Schema.CurrentVersion` and `plan.md`'s binding allocation at implementation time. **v54 is not reserved for W0-2b either** — see §7.6. |
| R2-6 | `Schema.cs:808-811` for the `mailing_state` prohibition | **Right for `HEAD`, wrong for the tree it ships in** (840/843 there). Now cited **by text** everywhere, including in the C# doc comment — where no gate exists at all. §7.7. |
| R2-7 | Rule 46 text sourced from GSTZen, §9 item 10 left open | **CLOSED** — first-party CBIC fetch performed; §5.4. It also caught two wrong wordings ("rule 7"→**rule 54**; "GSTIN" is our abbreviation, not the statute's). |
| R2-8 | *(new)* the printed component ORDER | **Departs from the corpus and is now recorded as such** — §9 item 11. |
| R2-9 | *(new)* `SchemaMigrationEquivalenceTests` as cover for a company-column migration | **It is shape-only, on an EMPTY database** — verified: one `INSERT`, no data rows. Does not protect values. §8. |

### Round 3 — 2026-08-15, the user's ruling

| # | Claim as written | Status |
|---|---|---|
| R3-1 | §8 and the header: "this needs a USER DECISION before any code is written" / "Nothing in this document chooses" | **RESOLVED, not corrected.** The user ruled **INHERIT** — the third shape, the one §8's own corpus evidence (Book p.177) points at. §8 keeps its full argument and gains a resolution banner; the authoritative record is `plan.md`'s RULING 3. |
| R3-2 | §8's data-preservation obligation ("any consolidating shape MUST ship a populated-book migration test") | **Still true as written, but NO LONGER BINDING on W0-2b** — it was conditional on a *consolidating* shape, and INHERIT drops and merges nothing. Kept because it binds any future consolidation. |
| R3-3 | Every `plan.md:NN` pointer in this document | **RE-ANCHORED A THIRD TIME** (see R2-1). Three re-anchorings in two days; `plan.md:NN` is the least durable citation form in this repo. |

### Claims now false, or too strong

1. **"GST applicable from" listed as typeable today — FALSE.** See §7.4. The domain member and column exist; no
   UI exposes it.
2. **"populating `Company.Address` alone would still print … NO State line" — too strong.** See §7.3(i).
   `InvoicePdf.cs:951-955` draws a State line whenever `StateText` is non-empty; the accurate claim is that no
   State line derived from `Company.State` can ever print.

### Sharpened by re-extraction

3. **The contact-order conflict is worse than "two sources disagree"** — the Study Guide's own worked example
   (p.268) sides with the Book against the Study Guide's own prose (p.59). §2.1.
4. **A second order conflict, unrecorded by the A14 pass:** Book p.13 puts State before Country; SG p.58-59 puts
   Country before State. §2.1.
5. **The State-inheritance line carries a rationale** the A14 pass truncated — "This helps in identifying local
   and interstate transactions according to the party's state" — plus the standing warning "In company creation
   time State must be selected right." Both strengthen §8. §4.1.
6. **The rejected Short-Key PDF's misalignment is visible in the extraction itself** (row 36 `Alt+2 → Sales
   Order` followed by two key-less orphan labels), which is stronger evidence than "asserted to be misaligned".
   §1.1.

### Not re-verified during this write-down — marked **[A14]** in place

The secondary-PDF claims (`680842180`, `703679456`, `712654832`, `719244897`), the Book p.180 double-`Ctrl+A`
accept, the Book p.435 shortcut-table negative on `Esc`, the SG ledger-PAN-mandatory contrast, the ERP-9-vintage
multi-address path, the print-side "Show company address" config, and the **Rule 46 statutory text and its
GSTZen sourcing** (the CBIC fetch was **not** retried). Each is flagged inline. Prioritisation was per the task:
the rejected Short-Key ruling, the GST-Details State-inheritance line, and the single-Address-field structure
were re-extracted first-hand and all three hold.
