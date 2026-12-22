# Invented vs cloned — the register

**Author:** A1 (Business Analyst) · **Date:** 2026-08-06 · **Status:** for review
**Fidelity target:** TallyPrime. Tally 7.2 is a checklist only, never the spec.
**Question this document answers:** *where did we build our own behaviour when TallyPrime already publishes one,
and what does the customer suffer for it?*

---

## ⚠️ RE-VERIFIED 2026-08-15 AGAINST HEAD `c56e5c3` — READ THIS BEFORE TRUSTING ANY ROW

Every one of the 35 rows was re-opened against the current worktree on **2026-08-15**. Corrections are marked
**†** and carried as a `†` line directly under the affected row's severity line, and in the Index. **Nothing was
silently rewritten** — the original claim is always quoted beside the correction. Four classes of change:

**1 · FOUR ROWS ARE NOW FIXED IN CODE.** They are left in place, struck through in the Index and re-verdicted in
the body, because a register that quietly deletes a row loses the record of why the fix was needed:

| Row | Fixed by | Proof at HEAD |
|---|---|---|
| **IV-5** Ctrl+B posts vouchers | `f2abdbb` | The app-wide arm is gone; `MainWindow.axaml.cs:386-409` is a RESERVED block that says "Ctrl+B IS FREE AND RESERVED — DO NOT BIND IT". `BillSettlementService.SettleAndPost` is deleted; settlement is now Alt+A scoped to Outstandings (`MainWindow.axaml.cs:604-615`) and **opens** a voucher. |
| **IV-7** Interest "Always" on the opening balance | `c408037` | `InterestCalculation.AlwaysLines` (`:218-239`) now accrues off `WalkRunningBalance` (`:258-275`), per movement inside the window. |
| **IV-9** Negative stock hard block | `a12e651` (schema v50) | `EnsureNoNegativeStockAnywhere` is **deleted**; `InventoryPostingService.cs:176` `DetectNegativeStock()` never throws, and `Company.cs:268` `WarnOnNegativeStock = true` gates the warning at `:184-185`. |
| **IV-10** Reorder Status ignores Sales Orders Due | `7e0457b` | `ReorderStatus.cs:120` `var nettAvailable = closing + pendingPO - soDue;`, shortfall off Nett Available at `:123`, `max(shortfall, MOQ)` at `:128-130`, DD-4 retired at `:63-67`. |

**2 · THREE ROWS ARE HALF-FIXED and their unqualified wording is now misleading** — IV-4, IV-8, IV-20. Each
carries a `†` correction naming which half moved and which half is live.

**3 · ~30 ROWS CARRY DRIFTED `file:line` CITATIONS.** `MainWindow.axaml.cs` moved ~+84 lines in the 800-900
band, `MainWindowViewModel.cs` ~+41 in the 5800 band, and **every `plan.md:NNN` citation in this register is
stale** (`plan.md` shifted +20 to +70 depending on the region). Corrected in place.

**4 · TWO SOURCING CLAIMS ARE OVERSTATED** — see the `†` lines on **IV-1** (the corpus is *not* silent on the
GST hierarchy *levels*, only on their ordering) and **IV-19** (the census measured 71 of 77, not "~50").

🔴 **AMENDED 2026-09-03 — THE REGISTER IS NO LONGER 35 ROWS. A NEW BLOCK, §2A, ADDS EIGHT: IV-36 … IV-43.**
They are the divergences the **T0-4 GST rate hierarchy** invented when its resolution half shipped (slices
S1/S2a/S2b), and they live in their own block for the reason the next paragraph gives — re-cutting §2's tables
would rewrite this document's record of what it found on 2026-08-06, which this header forbids. **The register
is 43 rows, of which 39 are open** (31 open at HEAD before that block, plus eight, none fixed). **IV-1 is
half-fixed and carries a ††† block**: the RESOLVER shipped; **CAPTURE did not**, the HSN half did not, and five
master-block rate readers are still unreconciled with it. ⚠️ **The eight new rows rest on VENDOR sources with a
SILENT corpus, and §2A's header states the ruling-9 category of every one of them and the fact that the corpus
was not on disk to re-measure this pass.**

🔴 **The counts in §1 and §2 below were NOT re-cut and are now wrong as totals.** They still say 35 rows /
8 CRITICAL / 11 HIGH, which counted IV-5, IV-7, IV-9 and IV-10 as open. **31 rows are open at HEAD** (5 CRITICAL,
9 HIGH). The per-row detail is authoritative; the summary arithmetic is not. Re-cutting the tables was declined
deliberately — it would have rewritten the document's own history of what it found on 2026-08-06.

🔴 **`659947760-Tally-Prime-Short-Key.pdf` (SHORTKEY) is now REJECTED outright, not merely "untrusted".**
`docs/w0-2-company-screen-grounding.md:52-76` (2026-08-14) rules it out as a source: its table is misaligned
against its own key column, the break is visible in the extraction (row 36 `Alt+2 → Sales Order` followed by two
key-less orphan labels), and it asserts `F3` = Email, `Ctrl+A` = Zoom, `F6` = Contra. **No row here rests on it
alone** — every SHORTKEY mention below is flagged "corroboration only" and is independently carried by
`help.tallysolutions.com` or BOOK — but **do not add a new citation to it, and do not treat its corroboration as
adding confidence.** The corpus-tag note below still calls it "shifted by one"; the measured shift is **two rows**.

---

**Inputs merged** — four independent hunts, run this session, deduplicated here:

| Hunt | Lens | Raw findings |
|---|---|---|
| `iv-claims` | uncited claims about Tally sitting in our own code comments | 6 |
| `iv-algos` | algorithms we invented where Tally publishes one | 11 |
| `iv-rulings` | deliberate deviations and deferrals, re-examined | 8 |
| `iv-analogue` | Tally idioms we never cloned, and gestures we invented | 12 |
| | **raw total** | **37** |
| | merged (entry-mode pair → IV-20; Ctrl+B key-squat → IV-5) | −2 |
| | reclassified as **not a divergence** (F10) → §5 | −1 |
| | **register rows** | **35** |

---

## How to read this document

**Ranking rule.** Rows are ordered by **what a real business actually suffers** — not by how large the code
change is, and not by severity label. A wrong tax figure outranks an unfamiliar keystroke. Something an
accountant would query outranks something only a power user notices. A missing capability that makes a
routine task impossible outranks a cosmetic divergence. **IV-1 is the worst item in the product.**

**Three kinds of problem, and they need three kinds of urgency.** These are not thirty-five instances of the
same thing:

| Class | What it is | Rows | Count |
|---|---|---|---|
| **A — wrong figures** | the app computes a number that is arithmetically wrong. It reaches an invoice, a return, a Balance Sheet or a payment. Nobody notices until an auditor, a supplier or a tax officer does. | IV-1, IV-2, IV-6, IV-7, IV-8, IV-10, IV-11, IV-14, IV-17, IV-22, IV-33 | **11** |
| **B — missing fundamentals** | not a divergence at all — a capability TallyPrime has that we simply do not have, which makes a routine task impossible. | IV-3, IV-4, IV-9, IV-12, IV-13, IV-15, IV-18, IV-19, IV-21, IV-25 | **10** |
| **C — divergences** | we do something, TallyPrime does it differently. Costs familiarity, keystrokes and trust. | IV-5, IV-16, IV-20, IV-23, IV-24, IV-26, IV-27, IV-28, IV-29, IV-30, IV-31, IV-32, IV-34, IV-35 | **14** |

Class A is a correctness emergency and should be scheduled as one. Class B is a product-completeness backlog.
Class C is a fidelity backlog. **Do not let Class C's size hide Class A's eleven rows** — that is exactly how
a wrong tax figure survives a review.

**One row in Class C moves money anyway: IV-5.** It is filed as a divergence because the *gesture* is what
diverges, but the consequence is posted vouchers the customer cannot remove.

**Evidence marks.** Each row's Tally-side claim carries one:

| Mark | Meaning |
|---|---|
| **[corpus]** | extracted from a licensed PDF with `pdftotext -layout` during the hunt, page/line given |
| **[web]** | `help.tallysolutions.com` or an official GST portal only — the licensed corpus is silent |
| **[code]** | our side, read from source in this worktree |
| **[none]** | the claim in our code has *no* source on either side — that is the finding |

**Corpus tags** (git-ignored, never committed, at `…\Apex Solutions(end)\tally\`):
**BOOK** = `664311548-Tally-Prime-Book.pdf` · **SG** = `696054070-TALLY-PRIME-STUDY-GUIDE.pdf` ·
**GSTN** = `703679456-TALLY-PRIME-WITH-GST-Notes-PDF.pdf` · **TB2** = `719244897-Tally-Book.pdf` ·
**SHORTKEY** = `659947760-Tally-Prime-Short-Key.pdf` (**untrusted** — its voucher-key block is shifted by one;
used only as corroboration, never alone).

> 🔴 **† 2026-08-15 — NEVER CITE A BARE `D`-NUMBER. Three registers use the same letter for different rows.**
> `docs/tally-fidelity-defects.md` has its own **D1/D3/D4/D7**; `docs/tally-gap-decisions.md` has a *different*
> **D3/D7/D12/D13**; and the eight "diverged rule" copies use yet a third **D1–D8**. Every `D`-reference in this
> document has been qualified with its owning file as part of this pass. Confusion between them has already cost
> this project real time.

**Companion documents.** `docs/tally-fidelity-defects.md` holds the 19-row defect register (D1–D18, U-A);
`docs/tally-gap-decisions.md` holds the decision set (D22, D23, X1, X6); `docs/voucher-entry-specification.md`
holds the condition matrix. Where a row here maps onto one of those IDs, it is given. **This register does
not repeat them** — it records the *invented-vs-cloned* dimension, which cuts across all three.

---

## 1. Executive summary

**35 distinct items** survive deduplication of the four hunts.

| Severity | Count | Meaning |
|---|---|---|
| **CRITICAL** | 8 | a wrong figure on a document the customer files, pays or is paid on — or correct data made permanently uncorrectable |
| **HIGH** | 11 | a routine task is impossible, or a figure a business acts on is wrong |
| **MEDIUM** | 12 | wrong or missing, with a workaround the operator must discover |
| **LOW** | 4 | costs familiarity or trust, not money |

By area:

| Area | Count | Rows |
|---|---|---|
| **TAX** — tax & money | 7 | IV-1, IV-2, IV-7, IV-8, IV-14, IV-15, IV-22 |
| **VAL** — valuation & inventory | 5 | IV-6, IV-9, IV-10, IV-11, IV-33 |
| **ENT** — entry & navigation | 17 | IV-3, IV-4, IV-5, IV-13, IV-16, IV-17, IV-18, IV-20, IV-24, IV-25, IV-27, IV-28, IV-29, IV-30, IV-31, IV-32, IV-34 |
| **MST** — masters | 3 | IV-12, IV-21, IV-26 |
| **RPT** — reports | 3 | IV-19, IV-23, IV-35 |

### The single worst item

**IV-1 — GST rate resolution runs TallyPrime's hierarchy backwards, and three of its five levels do not
exist.** `GstService.ResolveBase` walks Stock Item → Sales/Purchase ledger → give up, under a rule we named
ourselves ("most-granular-wins"). TallyPrime's shipped default is the opposite order —
**Ledger → Group → Stock Item → Stock Group → Company** — with the reverse selectable at F11. We have no
Accounting-Group level, no Stock-Group level and no Company level at all.

It is the worst item because it is the only one that is *simultaneously*: (a) arithmetically wrong on the
customer's own money, (b) triggered by the **normal** Tally habit of setting the rate on the sales ledger,
(c) invisible — nothing warns, the invoice simply carries the wrong tax, (d) carried onward into GSTR-1
rate-wise and GSTR-3B 3.1(a), where it becomes a filed under-declaration with interest and penalty exposure,
and (e) a **hard block** for the equally normal habit of setting rates once on a Stock Group, because the
missing level falls through to our unresolved-rate refusal (D8). A ledger at 18% against an item at 5% on a
₹1,00,000 intra-state sale: TallyPrime prints ₹1,18,000, we print ₹1,05,000. **₹13,000 of output tax
under-collected per invoice, silently.**

### Second, and different in kind

**IV-3 + IV-4 together** — a saved voucher can never be altered, and nothing anywhere in the shipped UI can
delete a voucher, ledger, group or company. These are not fidelity nits and not divergences; they are the two
most-used corrective actions in any accounting package, absent. On a "can the customer run their books at
all" ranking they are joint first. They are ranked below IV-1/IV-2 only because the framing that governs this
register puts a wrong tax figure above a missing keystroke — but note that **IV-3 and IV-4 make every other
row on this list permanent**: any voucher a Class-A defect posts wrongly can never be corrected or removed.

### The shape of the problem

Four root causes produce most of the thirty-five:

1. **We invented an algorithm and then wrote it into a comment as if it were Tally's.** IV-1
   ("most-granular-wins"), IV-8 (the Per divisors), IV-11 (the "best-available-cost chain"), IV-23 (the five
   ageing buckets), IV-33 (the by-value→by-quantity swap). In every case the comment is now the only
   specification anyone has, and it reads as sourced.
2. **The engine has the Tally behaviour; the UI never called it.** IV-4 (`LedgerService.Delete` exists,
   documented as "Alt+D", never called from `Apex.Desktop`), IV-16 (`LedgerService.Cancel` likewise), IV-22
   (`applyInvoiceRoundOff` has no production caller that passes `true`), IV-13 (`Manual`/`None` exist in the
   enum, unreachable). Four rows are a wiring gap, not a design gap — the cheapest fixes on the list.
3. **"Default" quietly became "only".** IV-9 is the clearest: DP-7 authorised a hard block *by default* with a
   company flag deferred to Phase 6; six phases shipped and the flag does not exist, so what we shipped is a
   wider deviation than the decision that authorised it.
4. **Accelerators were chosen from the first letter of our own feature name.** IV-5, IV-28, IV-30, IV-31 —
   Ctrl+B for "Bill", Ctrl+R for "Rate", Alt+R for "Reconciliation", Ctrl+F for "Filing" — each bound
   app-wide with `e.Handled = true`, so the four TallyPrime meanings can never be added without unpicking
   these first.

**Read §6 before scheduling any of this.** The register is a floor, not a census.

---

## 2. THE REGISTER — ranked by customer impact, worst first

### Index

**† = citation or verdict corrected 2026-08-15 against HEAD `c56e5c3`. ~~Struck rows are FIXED IN CODE~~ and
are no longer open defects — they are kept for the record, with the fixing commit named in the row body.**

| # | Sev | Class | Area | Item | Primary `file:line` |
|---|---|---|---|---|---|
| **IV-1** | CRITICAL | A | TAX | GST rate hierarchy runs backwards; the missing levels now exist as masters, nothing reads them (corrected 2026-08-16) — **††† 2026-09-03: the RESOLUTION half is FIXED (T0-4 S1/S2a/S2b); the row stays OPEN for CAPTURE, the HSN half and the five unreconciled bypasses** | **†††** `src/Apex.Ledger/Services/GstService.cs` `Hierarchy` / `WalkFor` *(was `GstService.cs:396`)* |
| **IV-2** | CRITICAL | A | TAX | §194Q TDS on the whole purchase value, not the excess | `TdsService.cs:74` |
| **IV-3** | CRITICAL | B | ENT | A saved voucher can never be altered | `VoucherDetailViewModel.cs:15` |
| **IV-4** | CRITICAL | B | ENT | Nothing can delete a voucher, ledger, group or company | **†** `LedgerService.cs:99` *(was `:112`)* |
| ~~**IV-5**~~ | ~~CRITICAL~~ | C | ENT | ~~Ctrl+B posts real, irreversible receipt/payment vouchers~~ — **† FIXED `f2abdbb`** | **†** binding deleted; `MainWindow.axaml.cs:386-409` reserves Ctrl+B |
| **IV-6** | CRITICAL | A | VAL | "Last Sale Cost" values closing stock at selling price | `StockValuationMethod.cs:31` |
| ~~**IV-7**~~ | ~~CRITICAL~~ | A | TAX | ~~Interest "Always" accrues only on the opening balance~~ — **† FIXED `c408037`** | **†** `InterestCalculation.cs:218-239` now walks the running balance |
| **IV-8** | CRITICAL | A | TAX | Interest "Per" divisors annualised; Calendar Month × 12 — **† half fixed; ×12 held on purpose pending T8** | **†** `InterestCalculation.cs:473-484` *(was `:213`)* |
| ~~**IV-9**~~ | ~~HIGH~~ | B | VAL | ~~Negative stock is an unrelaxable hard block~~ — **† FIXED `a12e651`, schema v50** | **†** guard deleted; `InventoryPostingService.cs:176`, `Company.cs:268` |
| ~~**IV-10**~~ | ~~HIGH~~ | A | VAL | ~~Reorder Status never nets Sales Orders Due~~ — **† FIXED `7e0457b`** | **†** `ReorderStatus.cs:120-133` *(was `:77`)* |
| **IV-11** | HIGH | A | VAL | Rateless-inward "best-available-cost chain" contaminates FIFO/LIFO | `StockValuationService.cs:496` |
| **IV-12** | HIGH | B | MST | A top-level (Primary) account group cannot be created | `GroupService.cs:13` |
| **IV-13** | HIGH | B | ENT | No Voucher No. field; Manual and None are unreachable | **†** `VoucherEntryViewModel.cs:1039` *(was `:935`)* |
| **IV-14** | HIGH | A | TAX | Intra-state CGST and SGST deliberately differ by one paisa | `GstService.cs:526` |
| **IV-15** | HIGH | B | TAX | e-invoice number guard is not FY-scoped; FY restart deferred on a circular rationale | **†** `Company.cs:681-682` *(was `:660`)* |
| **IV-16** | HIGH | C | ENT | Alt+X means the opposite of Tally's Alt+X | `MainWindowViewModel.cs:4831` |
| **IV-17** | HIGH | A | ENT | 2-digit years resolve on .NET's 1930–2029 pivot | `ApexDate.cs:36` |
| **IV-18** | HIGH | B | ENT | Alt+G "Go To" does not exist | `MainWindow.axaml.cs:182` |
| **IV-19** | HIGH | B | RPT | Drill-down stops at two screens; **† 71 of 77 report surfaces** are dead ends *(the "~50" below is the census-corrected figure)* | `MainWindowViewModel.cs:2083` |
| **IV-20** | MEDIUM | C | ENT | Entry mode: ~~wrong default~~ **† (a) FIXED `f277318`**, and (b) never remembered — **still open** | **†** `VoucherEntryViewModel.cs:155` + `:141-144` *(was `:91`)* |
| **IV-21** | MEDIUM | B | MST | No Alt+H Multi-Masters — one form per ledger | `MainWindowViewModel.cs:1180` |
| **IV-22** | MEDIUM | A | TAX | Invoice round-off hardcoded to the rupee, and never switched on | `GstService.cs:729` |
| **IV-23** | MEDIUM | C | RPT | Ageing buckets are ours; no age-by-bill-date | `Outstandings.cs:85` |
| **IV-24** | MEDIUM | C | ENT | Automatic numbering is `max+1`: gaps, and not date-ordered | **††** `LedgerService.cs:169` *(was `:154`; before that `:171`, past EOF when the file was 162 lines — see the ††-block)* |
| **IV-25** | MEDIUM | B | ENT | Three of TallyPrime's five numbering methods | **†** `NumberingMethod.cs:9` *(was `:8`)* |
| **IV-26** | MEDIUM | C | MST | Predefined groups cannot be renamed | `MasterAlterationRules.cs:211` |
| **IV-27** | MEDIUM | C | ENT | "Accept? Yes/No" exists on masters only; vouchers save silently | **†** `MainWindowViewModel.cs:4882` *(was `:4873`)* |
| **IV-28** | MEDIUM | C | ENT | Three TallyPrime report keys squatted app-wide | **†** `MainWindow.axaml.cs:331` *(was `:290`)* |
| **IV-29** | MEDIUM | C | ENT | Gateway sections and vocabulary are ours; **"Alter Company" landed under Masters 2026-08-17 — partially fixed** | **†** `MainWindowViewModel.cs:1047` *(was `:912`)* |
| **IV-30** | MEDIUM | C | ENT | Bare-letter menu hotkeys auto-assigned by row position | `GatewayColumn.cs:381` |
| **IV-31** | MEDIUM | C | ENT | The button bar paints seven non-keys in the accelerator colour | **†** `MainWindowViewModel.cs:6728` *(was `:6756`)* |
| **IV-32** | LOW | C | ENT | Report-line gestures absent: Alt+2, Ctrl+U, Alt+U, Ctrl+N | **†** `MainWindow.axaml.cs:182` — a pointer into the dispatcher, not a positive citation *(was `:875`)* |
| **IV-33** | LOW | A | VAL | A by-value additional-cost pool silently becomes a by-quantity spread | `AdditionalCostApportionment.cs:217` |
| **IV-34** | LOW | C | ENT | Ctrl+F7 = Physical Stock is attributed to a source with no locator | `SeedVoucherTypes.cs:33` |
| **IV-35** | LOW | C | RPT | "Tally-faithful blank-at-zero" is uncited and governs 100 call sites | **†** `IndianFormat.cs:30` *(was `:37`)* |

---

### IV-1 · GST rate resolution runs TallyPrime's hierarchy backwards; the missing levels now EXIST as masters and nothing READS them
**CRITICAL** · Class **A** · Area **TAX** · relates to `tally-fidelity-defects.md` D8

> **🔴 ††† 2026-09-03 — THE RESOLVER SHIPPED. THE ROW TITLE AND THE 2026-08-16 †† BLOCK BELOW ARE NOW HALF
> FALSE AND ARE LEFT STANDING AS THE RECORD OF WHAT THAT DATE FOUND. READ THIS FIRST.** T0-4 slices **S1 / S2a /
> S2b** landed the five-level walk. **The row is still OPEN, and again for a different reason than it says.** The
> accurate statement is now: **the levels exist, the RESOLVER exists, the CAPTURE does not.**
> - **What is now FIXED, and what the fix is grounded on.** `GstService` walks all five rungs as **data** — one
>   ordered list per `GstDetailSource` (`LedgerFirstWalk` / `StockItemFirstWalk`) driving ONE loop, transcribed
>   from the two vendor order strings this row's own Citation cell already records, with **stop-at-first-hit**
>   and **Company last**. `MasterAncestry` supplies the two ancestry rungs under a cycle guard. The ER-5
>   unresolved sentinel moved from two rungs in to **behind Company**, so the D8 hard block can no longer fire on
>   a customer who set the rate where the reference product tells them to. `ResolveDetailBlock` gives cess and
>   reverse charge the **same winning rung** as the rate. The invented **"most-granular-wins (DP-6)"** class doc
>   the *How it got in* cell condemns is **deleted**, and the two stale comments this row cites are gone with it.
> - **The ₹13,000 worked example in the *What the customer experiences* cell is now the CORRECT behaviour on a
>   v51+ book, not the defect.** Under the honoured `LedgerFirst` order the 18% sales ledger wins over the 5%
>   item, exactly as that cell says TallyPrime does. **The cell is left unedited** because it is the clearest
>   statement of what the defect cost, and because on a pre-v51 book — back-filled to `StockItemFirst` — the
>   old figure is still what the product does, by deliberate migration design.
> - 🔴 **R12 — USER RULING, 2026-09-03:** `LedgerFirst` is honoured; on books created from v51 onward the
>   **sales/purchase ledger outranks the stock item**. Books migrated from earlier schemas are back-filled to
>   `StockItemFirst` and resolve exactly as before, so no posted book changes.
> - **A live defect closed as a side effect:** canonical import already PARSED the Group / Stock Group / Company
>   GST blocks and **silently discarded** them. They are now read.
> - 🔴 **WHY THE ROW STAYS OPEN — three named pieces.** **(1) CAPTURE.** Census row **3.13** is still `ABSENT`:
>   `AccountGroupMasterViewModel` and `StockGroupMasterViewModel` contain **zero** `Gst` hits, neither master has
>   a GST field in `MainWindow.axaml`, and the importer is still the only writer. The gap is **sharper** than
>   before the resolver landed, not softer — the walk now reads blocks an operator cannot type. **(2) THE HSN
>   HALF.** `SourceOfHsnSacDetails` still has no reader; `GstReportSupport.HsnSacOf` still takes only a stock
>   item. **(3) FIVE UNRECONCILED BYPASSES** — census **T0-17**, two of which feed INV-01 and EWB-01.
> - **Where the detail now lives, so this row is not the only place to look:** the fidelity record is
>   `docs/full-clone-census.md` **§1.3 item 15** (`[GRADE: COMPARED]`, PARTIAL, ruling-9 categories, two OPEN R12
>   questions with measured figures); the eight things the chain invented are **IV-36 … IV-43** in §2A below;
>   the residue it left is census **T0-17 … T0-20**.
> - ⚠️ **THE *Fix* CELL'S "STILL OWED" LIST IS NOW PART-DISCHARGED AND IS NOT REWRITTEN.** Of its five clauses,
>   three shipped (the five-level walk defaulting to Ledger-first; the sentinel moved behind Company; the DP-6
>   doc deleted), one shipped only in part (*"cover all four item-first lookups"* — the resolver, cess and RCM
>   now share one walk, but the five D9 bypasses do not, which is T0-17), and one did **not** ship at all (the
>   **F11 switch** — `SourceOfGstRate` is settable only through import, not through any screen).

> **🔴 †† 2026-08-16 — THE ROW TITLE AND FIVE SENTENCES BELOW WERE FALSIFIED BY `e49b88e` AND ARE CORRECTED
> HERE (owed review of WF-1, lens 3 finding 9). READ THIS BEFORE ANYTHING ELSE IN THE ROW.** The row is **still
> OPEN**, but it is open for a *different reason* than it says, and it was overstating in the direction that
> **understates what shipped** — a session reading the old text alone would have **rebuilt the masters that
> already exist.** The accurate statement is: **the levels exist; the RESOLVER does not.**
> - The title said *"three of its five levels do not exist"*. They exist as masters:
>   `src/Apex.Ledger/Domain/MasterGstDetails.cs` is carried by `src/Apex.Ledger/Domain/Group.cs`,
>   `src/Apex.Ledger/Domain/StockGroup.cs` and `GstConfig.DefaultGst`, persisted at schema **v51**, with full
>   canonical XML/JSON parity and import validation.
> - The 2026-08-15 dagger below says *"`StockGroup.cs` still has no GST member"* and the *What we invented* cell
>   says *"carries no GST member anywhere in the file"*. **Both are now false** — `StockGroup.cs` declares
>   `public MasterGstDetails? Gst { get; set; }`. The dagger's own claim that "all code citations re-read and
>   unchanged" was true when written and is not now; it is left standing, with this correction above it, because
>   the sourcing correction it carries is still right.
> - The summary table's *"3 of 5 levels missing"* and the Tier-1 list's *"Group, Stock Group and Company levels
>   absent"* are corrected in place.
> - **What is still TRUE, and why the row stays open:** `GstService.cs`, `RcmService.cs` and `Reports/Gstr1.cs`
>   are **untouched**; `SourceOfHsnSacDetails` / `SourceOfGstRate` have **no reader outside the persistence and
>   Io layers**; every rate still resolves item-first; the D8 hard block still fires; the invented
>   "most-granular-wins (DP-6)" class doc is **still there**. Census **T0-4 stays OPEN**. See `plan.md` slice
>   **S4** for what landed, the R6 deviation it landed under, and the review's carry-forwards.
> - *(Pre-existing drift, unrelated to `e49b88e`: the *What we invented* cell cites `GstService.cs:412-414` for
>   "no company default rate field"; that comment is at `:416-418`. `GstService.cs` is untouched by `e49b88e`,
>   so this predates it.)*

> **† 2026-08-15 — verdict STANDS, one sourcing claim CORRECTED.** All code citations re-read and **unchanged**
> (`GstService.cs:396-415`, `:14-15`, `:412-414`; `StockGroup.cs` still has no GST member — ⚠️ **false since
> `e49b88e`, see the †† correction above**; `memory.md:405` and
> `:380-381` exact). **But the Citation cell's "Corpus **silent**" is overstated.** Re-extracted this session with
> `pdftotext -layout`: `703679456-TALLY-PRIME-WITH-GST-Notes-PDF.pdf`, extracted **lines 2661-2665**, enumerates
> *"GST can be implemented in Tally prime by using any one method of the following: 1. Defining at Company Level
> 2. Defining at Stock Group Level 3. Defining at Stock item level 4. Defining at Ledger Level 5. Creating GST
> Classification"*. **The corpus therefore names Company, Stock Group, Stock Item and Ledger as GST-rate levels —
> so "we have no source for the missing levels" is false.** What the corpus does *not* give is the **resolution
> order**, and the literal grep is still right: 0 hits for "hierarchy" in a GST-rate sense across all ten PDFs
> (the only two hits, BOOK :546 and SG :1969, are about *account-group* hierarchy). Note the corpus's fifth item
> is **GST Classification**, not the accounting **Group** that TallyHelp's order carries — the two lists are not
> the same five. Also recorded at `plan.md:1188-1190`.

| | |
|---|---|
| **What the customer experiences** | A dealer sets 18% on the "Sales — 18%" ledger (the normal Tally habit) and 5% on a stock item. On a ₹1,00,000 intra-state sale TallyPrime charges 18% = ₹18,000 (CGST 9,000 + SGST 9,000) and prints ₹1,18,000. We charge 5% = ₹5,000 and print ₹1,05,000 — **₹13,000 of output tax under-collected on every such invoice**, carried into GSTR-1 rate-wise and GSTR-3B 3.1(a) as a filed under-declaration. In the other direction, an item-level rate set for one branch silently overrides the ledger rate Tally would have honoured. And because our chain has **no Stock Group and no Company level at all**, a customer who follows Tally's normal practice of setting a rate once on a Stock Group gets an "unresolved rate" **hard block** (D8) on every line of that group. |
| **What we invented** | `src/Apex.Ledger/Services/GstService.cs:396-415` — `ResolveBase` walks Stock Item (`:398-404`) → Sales/Purchase ledger (`:405-411`) → unresolved sentinel (`:415`), under a rule we named ourselves and wrote into the class doc at `:14-15`: **"most-granular-wins (DP-6)"**. ⚠️ **CORRECTED 2026-08-16 — this cell used to continue "`src/Apex.Ledger/Domain/StockGroup.cs` carries no GST member anywhere in the file". Since `e49b88e` it does**: `src/Apex.Ledger/Domain/StockGroup.cs` declares `public MasterGstDetails? Gst { get; set; }`, as does `src/Apex.Ledger/Domain/Group.cs`, and `GstConfig` carries `DefaultGst` plus the two source-order options. **What is still invented and still shipping is the RESOLVER, not the absence of masters** — `GstService.cs` is untouched, nothing reads the new members, and there is still no F11 switch. (`GstService.cs:412-414` was cited for "no company default rate field"; that comment is now at `:416-418` — pre-existing drift, `GstService.cs` is untouched by `e49b88e`.) **[code]** |
| **What Tally does** | Resolves GST Rate and HSN/SAC through a **five-level** hierarchy, stopping at the first master that carries the detail. Shipped default: **Ledger → Group → Stock Item → Stock Group → Company**. The alternative — Stock Item → Stock Group → Ledger → Group → Company — is selectable at F11 > Set/Alter Company GST Rate and other details > Additional Configurations. |
| **Citation** | **[web]** `help.tallysolutions.com/tally-prime/gst-master-setup/india-gst-manage-hsn-code-sac-and-tax-rates-tally/` — "HSN/SAC & GST Rate Hierarchy in TallyPrime", both hierarchy strings quoted verbatim. Corpus **silent**: 0 hits for "hierarchy" in a GST-rate sense across all ten PDFs. ⚠️ **This cell records the two hierarchy STRINGS — i.e. ONE selectable alternative — and NOTHING about the two lookups (HSN/SAC and rate) being SEPARATELY selectable.** `GstDetailSource` used to point here for that claim and the pointer was dangling; the claim lives only in `plan.md`'s Phase 10.10 "R7 fidelity — sources of record" bullet, is `[web]`, and **A14 never ran on it** (owed review 2026-08-16, lens 3 finding 5). It carries two shipped schema columns. Corpus measured this review: 0 hits for "Source of HSN/SAC", 0 for "Source of GST Rate", across all ten PDFs. |
| **How it got in** | A plan decision, uncited. `memory.md:405` records it under "User-approved DPs" as "rate resolution item→ledger→company"; `memory.md:380-381` repeats it in the Phase-4 slice note. No Tally source was consulted, and the invented label was then written into the class doc where it now reads as a specification. |
| **Fix** | ~~Add a GST details block to `StockGroup` and to the accounting `Group`, plus a company-level default rate on `GstConfig`.~~ **✅ DONE — `e49b88e`, schema v51** (`MasterGstDetails` on both masters + `GstConfig.DefaultGst`, plus the two source-order options, with SQLite and canonical XML/JSON parity). **STILL OWED, and the whole reason this row is open:** implement the five-level walk in `ResolveBase` with the F11 "source of GST Rate & HSN/SAC" switch, defaulting to Ledger → Group → Stock Item → Stock Group → Company; cover **all four** item-first lookups, not just `ResolveBase` (`plan.md` orchestrator ruling 1); keep the taxability short-circuit, but move the fail-fast to *after* the Company level so D8's hard block can never fire on a customer who set the rate where Tally tells them to; and delete the invented "most-granular-wins (DP-6)" class doc. **Read `plan.md` slice S4's carry-forwards (a)–(h) first** — the back-fill's real scope, the validation reachability limit and the missing rate upper bound all bear on the resolver. |

---

### IV-2 · §194Q TDS is computed on the whole purchase value, not on the value exceeding ₹50 lakh
**CRITICAL** · Class **A** · Area **TAX**

> **† 2026-08-15 — verdict STANDS; every citation exact, zero drift.** `TdsService.cs:74`, `ThresholdCrossed`
> `:88-94`, `TcsService.cs:139-146`, `SeedTdsTcsRates.cs:63` and `memory.md:1035` are all unchanged.
> `NatureOfPayment` still has **no** "calculate on value exceeding the threshold" field — its members are
> Id / SectionCode / Name / RateWithPanBp / RateWithoutPanBp / SingleTransactionThreshold / CumulativeThreshold /
> FvuSectionCode / EffectiveFrom / IsPredefined. Corroborated by `docs/full-clone-census.md` T0-1, which names
> this row and records that WF-2 was planned in Phase 10.10 and **has not landed**.

| | |
|---|---|
| **What the customer experiences** | A trader whose annual purchases from one supplier reach ₹60,00,000 has **₹6,000 withheld by us where TallyPrime withholds ₹1,000**. The supplier is short-paid ₹5,000 and disputes the payment. The Form 26Q we produce reports a ₹60,00,000 assessable value against a ₹6,000 deduction that the seller's 26AS cannot be reconciled to. The over-deduction repeats on **every subsequent bill in the year**, because the full value is charged each time rather than the incremental excess. |
| **What we invented** | `src/Apex.Ledger/Services/TdsService.cs:74` — `var tds = NearestRupee(assessableValue.Amount * rateBp / 10_000m);`, gated by `ThresholdCrossed` at `:88-94`. The threshold is a **pure gate**: once crossed, the full assessable is charged. `NatureOfPayment` has no "calculate on value exceeding the threshold" field at all. Our own engine disagrees with itself — the mirror carve **is** implemented for TCS §206C(1H) at `src/Apex.Ledger/Services/TcsService.cs:139-146`. And the seed comment states the rule the code does not implement: `src/Apex.Ledger/Seed/SeedTdsTcsRates.cs:63` "§194Q Purchase of goods: 0.1% on value over ₹50,00,000/FY". **[code]** |
| **What Tally does** | Carries **"Calculate tax on value exceeding the threshold/exemption limit"** on the TDS Nature of Payment master and, when set, deducts only on the excess. Its worked example: purchase of Rs. 60 lakhs from a seller with PAN ⇒ TDS on Rs. 10 lakhs at 0.1%. |
| **Citation** | **[web]** `help.tallysolutions.com/tds-on-purchase-of-goods-under-section-194q/` — the option name and the 60-lakh/10-lakh worked example. Corroborated at `help.tallysolutions.com/tds-transactions-tally/` ("50 lakhs participate under Exemption limit and the amount crossing the threshold limit … participate in the Deduction at Normal Rate"). Corpus silent on §194Q mechanics. |
| **How it got in** | Never questioned. The threshold model (single-transaction OR cumulative, gate only) was written once in `ThresholdCrossed` and reused; `memory.md:1035` records the design as "tests the section threshold (single-transaction OR cumulative-FY)" with no mention of a chargeable-base carve. The seed comment asserting the correct rule was written and never checked against the code. |
| **Fix** | Add `CalculateOnValueExceedingThreshold` to `NatureOfPayment` (default Yes for §194Q, matching Tally's documented use) and give `TdsService` the same `ChargeableBase(nature, current, prior)` helper `TcsService.cs:139-146` already has: `excess = (prior + current) − threshold`, clamped to `[0, current]`. Keep `AssessableValue` as the full value so the FY projection stays exact — exactly as the TCS path does. **Then reconcile the two services**, because having the rule right on one side and wrong on the other is how this survived. |

---

### IV-3 · A saved voucher can never be altered — the drill target is read-only and no alter path exists
**CRITICAL** · Class **B** · Area **ENT**

> **† 2026-08-15 — verdict STANDS** (`AlterVoucher|OpenVoucherForAlter|EditVoucher|ReplaceVoucher|UpdateVoucher`
> still returns **zero hits** repo-wide; `IsAltering` still exists only on the three master VMs).
> **Citations corrected:** `OpenVoucherDetail` `:2124-2135` → **`:2125-2133`** · the "exactly as Tally does it"
> comment `:5804-5817` → **`:5845-5847`** and the `IsAltering` block `:5804-5842` → **`:5846-5881`** ·
> `plan.md:335` → **`plan.md:399`**. `VoucherDetailViewModel.cs:15`, `:3144` and `:3312` are unchanged.

| | |
|---|---|
| **What the customer experiences** | A typo in a posted voucher — wrong amount, wrong ledger, wrong narration, wrong date — is **permanent**. The habit that makes Tally operators fast (key at speed, fix in the Day Book afterwards) is unavailable. The only remedy is a compensating journal, which a Tally user would never think to write, and which leaves both the wrong voucher and the correction visible in every register, every ledger and every statement they hand their accountant. |
| **What we invented** | Drilling a Day Book or register row opens `VoucherDetailViewModel`, whose own summary states it is "a terminal (non-drillable) leaf column in the cascade — **read-only**, so it never mutates the books" (`src/Apex.Desktop/ViewModels/VoucherDetailViewModel.cs:15`), opened by `MainWindowViewModel.OpenVoucherDetail` (`:2124-2135`). Repo-wide search for `AlterVoucher`, `OpenVoucherForAlter`, `EditVoucher`, `ReplaceVoucher`, `UpdateVoucher` — **zero hits across the solution**. Alteration exists for masters only, and only three: Ledger and Group via `AlterHighlightedChartRow` (`:3144`), Stock Item via `AlterHighlightedStockItemRow` (`:3312`). **[code]** |
| **What Tally does** | Enter on a register or Day Book row opens the voucher in **alteration mode** — the same entry screen, pre-filled — re-accepted with Ctrl+A. The corpus teaches this as *the* correction workflow for every voucher type, phrased "Show/Edit Entry". |
| **Citation** | **[corpus]** BOOK p.28 — "How to Show/Edit contra Voucher Entry in Tally Prime? Step: GOT > Display More Reports > Account Books > Contra Register > Select Month & Show/Edit Entry"; repeated verbatim for Receipt (p.29), Payment (p.32), and for the Purchase, Sales and Journal registers (extracted lines 1499, 1676, 1735). **[web]** `help.tallysolutions.com/keyboard-shortcuts-tally-prime/` — "Ctrl+Enter — To drill-down and open a voucher for display". |
| **How it got in** | Never questioned. `plan.md:335` lists "Ctrl+A save, Alt+D/Alt+X" among the voucher gestures, but the drill was built to RQ-7 as a read-only viewer and **no plan item ever added the alter path**. The master side got `IsAltering` (`MainWindowViewModel.cs:5804-5817`, whose comment says it works "exactly as Tally does it"); the voucher side never did. |
| **Fix** | Make the voucher drill open the matching entry view model pre-filled in an alteration mode, re-using the master pattern already proven in `MainWindowViewModel.ActivateSelected` (one screen serves Create and Alter; Ctrl+A runs whichever verb it was opened for). Re-post through `LedgerService` so the voucher is **replaced** rather than a second one added, keeping its number. |

---

### IV-4 · Alt+D exists nowhere: nothing in the UI can delete a voucher, ledger, group or company
**CRITICAL** · Class **B** · Area **ENT**

> **† 2026-08-15 — the DEFECT STANDS; two of its supporting sub-claims are now FALSE and the title overstates.**
> **(1) "The string 'Alt+D' appears zero times anywhere in `src/`" is no longer true** — commit `6a28d15` added
> `MainWindow.axaml.cs:1080, 1085-1087`, and it also appears at `LedgerService.cs:8, 99` and
> `InventoryPostingService.cs:136`. **(2) The bare `Key.D` Day-Book jump moved and narrowed**: it is now
> `MainWindow.axaml.cs:959` `case Key.D when CanQuickJump(vm, e):`, and `CanQuickJump` (`:1096-1097`) requires
> `e.KeyModifiers == KeyModifiers.None`, **so Alt+D no longer opens the Day Book** — `:1084-1087` reserves the
> chord for a later delete slice. **What has NOT changed is the defect itself:** Alt+D still deletes nothing.
> The only `.Delete(` calls in `src/Apex.Desktop` remain `CompanyStorage.cs:105/142` and
> `MainWindowViewModel.cs:2488 DeleteSelectedSavedView`; `LedgerService.Delete` still has no Desktop caller.
> **Citations corrected:** `LedgerService.cs:112` → **`:99`** · `MainWindow.axaml.cs:875` → **`:959`** ·
> `plan.md:268` → **`plan.md:290`** · `MainWindowViewModel.cs:4895-4923` → **`:4893-4930`** (`RequestMasterAccept()`
> at `:4904`). `docs/voucher-entry-specification.md:101` is **unchanged and still false** — the Fix instruction to
> correct it had not been carried out; it is corrected there now, dated 2026-08-15.
>
> **†† 2026-09-05 (b1 + b4 landings, PRs #47 and #49) — THE TITLE IS NOW WRONG IN TWO OF ITS FOUR NOUNS, AND THE
> 2026-08-15 LINE "Alt+D still deletes nothing" IS SUPERSEDED.** `Alt+D` now really deletes: **a COMPANY**
> (`DeletionTarget.Company` → `PerformOpenCompanyDeletion`, behind the Y/N confirmation, removing the `.db` and
> landing on Company Select — census row **1.4**, now `COMPLETE`), and **four of the eight PAYROLL MASTER kinds**
> (`DeletionTarget.PayrollMaster` — census row **7.16**, now `PARTIAL` at 4 of 8). The enum is now
> `{ None, Voucher, Ledger, Group, StockItem, PayrollMaster, Company }`.
> ⚠️ **The row is NOT struck, because what remains open is still substantial:** the **voucher**, **ledger** and
> **group** arms named in the title are the ones still to re-derive against HEAD, and the payroll half is only
> half done — pay head is blocked on **T2-38** (an engine gap: `PayHeadService` has no `Alter` at all), and
> salary structure and tax declaration are unscoped.
> 🔴 **This note deliberately does NOT re-audit the whole entry.** The failure mode this document keeps catching
> is the sweeping correction that itself goes stale within one commit — so it records only what these two
> landings changed. **Whoever next touches IV-4 should re-derive all four nouns against HEAD rather than trusting
> the title, the 2026-08-15 note, or this one.**

| | |
|---|---|
| **What the customer experiences** | A duplicated or plainly wrong voucher stays in the books forever; a ledger created by mistake can never be removed and clutters every picker and every Trial Balance from then on. The operator's first reflex — select the row, press Alt+D — produces **nothing at all**: no action, no message. That reads as the app being broken rather than as a missing feature, and it is the state they are in every time they mis-key something. |
| **What we invented** | The string "Alt+D" appears **zero times** anywhere in `src/`. The only bare `Key.D` arm in the ~700-line dispatcher is the Day-Book quick jump (`src/Apex.Desktop/Views/MainWindow.axaml.cs:875`); the XAML has no `KeyBinding`/`HotKey` for it either. The engine's delete is written *and documented as the Tally gesture* — `src/Apex.Ledger/Services/LedgerService.cs:112` "Alt+D — remove entirely; may leave a gap in numbering" — and **no code in `Apex.Desktop` ever calls it** (the only `.Delete(` calls in the Desktop project are a file delete in `CompanyStorage` and `SavedViews.Delete()`). **[code]** |
| **What Tally does** | Alt+D is the universal delete gesture — a voucher from a report, a ledger, a group, a company, a column in a report — each behind a Yes/No confirmation. |
| **Citation** | **[web]** `help.tallysolutions.com/keyboard-shortcuts-tally-prime/` — "Alt+D — To delete a voucher — Bottom bar". **[corpus]** SG p.67 "Ledger Deletion" and p.69 "Group Deletion": "…which you want to delete Press Alt+D supply Yes to confirm Deletion". BOOK pp.28/29/32 — "For Delete Entry Press `Alt+D' on Selected Entry". GSTN extracted line 30, deleting a company — "Press Alt+D to Delete. A confirmation message appears". |
| **How it got in** | An **uncited claim in our own spec**: `docs/voucher-entry-specification.md:101` records the interrupt row as "Esc/Alt+D present". It is not present. `plan.md:268` specified Delete (Alt+D) correctly — the engine half shipped and the gesture half never did. |
| **Fix** | Bind Alt+D on the Day Book / register drill and on the Chart of Accounts and master lists, routing vouchers to `LedgerService.Delete` and masters to their remove paths, behind the Y/N confirmation the WI-11 prompt already provides (`MainWindowViewModel.cs:4895-4923`). **Correct `docs/voucher-entry-specification.md:101` in the same change** so the false claim cannot survive another review. |

---

### IV-5 · ~~Ctrl+B posts real receipt/payment vouchers~~ — **FIXED IN CODE**
**CRITICAL** · Class **C** · Area **ENT** · ✅ **CLOSED 2026-08-15**

> **† 2026-08-15 — FIXED by `f2abdbb` ("settlement comes off Ctrl+B — Alt+A now OPENS a voucher instead of
> posting one", Phase 10.11 S2). Everything below describes the pre-fix state and is retained only as the record
> of why the fix was needed. Do not schedule it.** Verified at HEAD `c56e5c3`:
> - The app-wide arm at `MainWindow.axaml.cs:346-351` is **deleted**. In its place `:386-409` is a reservation
>   block: *"Ctrl+B IS FREE AND RESERVED — DO NOT BIND IT. (Phase 10.11 S2 / VL-4 / register row IV-5.)"*
> - `MainWindowViewModel.SettleBills()` (`:5617-5620`) is **deleted**, replaced by
>   `OpenSettlementVoucherFromOutstandings()` (doc at `:5626-5648`), bound to **Alt+A scoped to Outstandings**
>   (`MainWindow.axaml.cs:604-615`) — it **opens** a Receipt/Payment pre-loaded with the bills, which is exactly
>   what the Fix cell below prescribed.
> - `OutstandingsViewModel.SettleSelected()` (`:117`) is **deleted** (`:44-47` records the removal);
>   `BillSettlementService.SettleAndPost` is **deleted** and `:9` now reads *"it only produces domain objects, and
>   it **posts nothing**"*. The literal-"Cash" ledger (`:127`) and full-amount rule (`:163`) are gone with it.
>
> **One residual, deliberately NOT closed by that commit:** Basis of Values still does not exist (grep for
> "Basis of Values" / "ScaleFactor" still returns zero), so Ctrl+B is free but does nothing. That is an
> *absence*, not the defect this row recorded, and it belongs with IV-32's report-gesture backlog.

| | |
|---|---|
| **What the customer experiences** | A Tally user opens Bills Receivable, presses Ctrl+B expecting to switch the scale to millions, and **instead posts a batch of receipt vouchers against their debtors**. Because nothing in the shipped UI can delete or cancel a posted voucher (IV-3, IV-4), those receipts are permanent. Even used deliberately the feature cannot express a real settlement: no part payment, no cheque, no bank — every settlement is full-value **cash**, and it fails outright if the company's cash ledger is called anything other than "Cash". |
| **What we invented** | Ctrl+B is bound **app-wide and unconditionally** (`src/Apex.Desktop/Views/MainWindow.axaml.cs:346-351`, which handles and returns regardless of screen) to `MainWindowViewModel.SettleBills()` (`:5617-5620`) → `OutstandingsViewModel.SettleSelected()` (`src/Apex.Desktop/ViewModels/OutstandingsViewModel.cs:117`). For every spacebar-selected bill it posts a real Receipt or Payment through `BillSettlementService.SettleAndPost` — always the bill's **full** pending amount (`:163`), always through a ledger literally named "Cash" (`:127`), dated at the report's as-of, **with no preview, no confirmation and no undo**. There is no Basis-of-Values feature anywhere: repo-wide grep for "Basis of Values", "ScaleFactor", "Scale Factor" returns zero hits. **[code]** |
| **What Tally does** | Ctrl+B is **Basis of Values** — a right-button report option that re-bases how figures are computed and presented (scale factor, stock valuation method, type of voucher entries). **It writes nothing to the books.** TallyPrime's Bills Outstanding report has no settlement action at all; a bill is settled by keying a Receipt/Payment voucher and choosing Against Reference from the List of Pending Bills, where the operator picks the bill, the amount and the cash/bank ledger. |
| **Citation** | **[web]** `help.tallysolutions.com/keyboard-shortcuts-tally-prime/` — "Ctrl+B — To view values in different ways in a report — Right button". **[corpus]** SG p.92 §5.5 "Against Reference" — the bill is selected from the list of pending bills and the amount may be broken across several. Corpus silent on any report-side settle action in all ten PDFs. |
| **How it got in** | A plan decision: `plan.md` §5/C-3 specified a "Settle-Bill (Ctrl+B) helper", and `src/Apex.Ledger/Services/BillSettlementService.cs:6-13` carries that name in its own doc comment. **The key was chosen for the mnemonic "Bill"** and never checked against TallyPrime's Ctrl+B. |
| **Fix** | Take settlement off Ctrl+B and off the report. Selecting bills should **open** a Receipt/Payment voucher pre-loaded with those bills as Agst Ref allocations, so the operator confirms date, cash/bank ledger and per-bill amounts and presses Accept — which is what Tally makes them do anyway. Free Ctrl+B for Basis of Values. If the current behaviour must survive an interim: scope the binding to the Outstandings screen, require an explicit confirm, and let the operator choose the ledger and the amount. |

---

### IV-6 · Our costing-method list mixes in a market-valuation method and omits four of Tally's; "Last Sale Cost" values closing stock at selling price
**CRITICAL** · Class **A** · Area **VAL**

> **† 2026-08-15 — verdict STANDS; every citation exact, zero drift.** `StockValuationMethod.cs:13-32` and `:31`,
> `StockValuationService.cs:82-83` and `:85`, `StockItem.cs:43`, `StockValuationMethod.cs:3-8` and `memory.md:362`
> are all unchanged. A repo-wide grep for `MarketValuation|AtZeroCost|MonthlyAverageCost|FifoPerpetual` returns
> **zero hits across zero files** — no split, no added Tally method. Corroborated by `docs/full-clone-census.md`
> **T0-2**, which names this row; and its **T0-3** adds a defect this row did not record — **`StandardCost` is
> offered in the dropdown (`StockItemMasterViewModel.cs:333`) while its input field does not exist anywhere in
> `MainWindow.axaml`**, so choosing it silently falls through to `LastPurchaseRate` (`StockValuationService.cs:86-87`).
> ⚠️ One incidental note: `memory.md:362`'s companion phrase *"hard no-negative-stock guard"* is itself now stale
> (see IV-9).

| | |
|---|---|
| **What the customer experiences** | An operator picks "Last Sale Cost" believing it a Tally option and gets **closing stock valued at his own selling price**. Buy 100 @ ₹100, sell 40 @ ₹150, closing 60: we report Stock-in-Hand ₹9,000; every TallyPrime costing method reports ₹6,000. **Balance Sheet overstated ₹3,000, COGS understated ₹3,000, profit overstated ₹3,000** — unrealised margin booked as profit, which an auditor will reject. Separately, an operator who wants At Zero Cost (the documented way to hold consumables at nil), Monthly Avg. Cost, or annual FIFO/LIFO cannot get them; our FIFO is silently Tally's **FIFO Perpetual**, which values differently the moment the books cross a year end. |
| **What we invented** | `src/Apex.Ledger/Domain/StockValuationMethod.cs:13-32` defines six methods: AverageCost, Fifo, Lifo, StandardCost, LastPurchaseCost, **LastSaleCost**. `src/Apex.Ledger/Services/StockValuationService.cs:85` values an item's **closing stock** at the most recent rated *outward* rate under LastSaleCost. Fifo/Lifo (`:82-83`) replay from company inception — the perpetual variant only. `src/Apex.Ledger/Domain/StockItem.cs:43` has one valuation field and **no market-valuation field at all**. **[code]** |
| **What Tally does** | Splits the two into **separate per-item fields**. Costing Methods: At Zero Cost, Avg. Cost, FIFO, FIFO Perpetual, Last Purchase Cost, LIFO Annual, LIFO Perpetual, Monthly Avg. Cost, Std. Cost. **Market Valuation Methods** (a distinct field, valuing the market column only, never closing cost): At Zero Price, Avg. Price, **Last Sale Price**, Std. Price — "the selling price of the stock item is based on the last price at which the stock item was sold". |
| **Citation** | **[web]** `help.tallysolutions.com/stock-valuation-methods-tallyprime/` — the page is explicitly sectioned "Costing Methods" and "Market Valuation Methods". Corpus **silent**: 0 hits for FIFO, LIFO, "costing method" or "Average Cost" across all ten PDFs. |
| **How it got in** | Never questioned. The enum's own doc (`StockValuationMethod.cs:3-8`) cites only "catalog §9 clone-note; requirements RQ-21", and `memory.md:362` records the deliverable as "six valuation methods" with no source for *which* six. The corpus could not have supplied them — it never names a costing method. |
| **Fix** | Split the field. Keep a `CostingMethod` enum limited to Tally's nine (add `AtZeroCost`, `MonthlyAverageCost`, `FifoPerpetual`, `LifoPerpetual`; rename `Fifo`/`Lifo` to the annual variants) and add a separate `MarketValuationMethod` feeding only a market-value column. **Migrate any item currently on `LastSaleCost` to Last Purchase Cost and flag it** — its Stock-in-Hand figure has been wrong for the life of the book, and the customer's prior-year Balance Sheets are affected. |

---

### IV-7 · ~~Interest "Always" accrues only on the balance that existed at the start of the report window~~ — **FIXED IN CODE**
**CRITICAL** · Class **A** · Area **TAX** · ✅ **CLOSED 2026-08-15**

> **† 2026-08-15 — FIXED by `c408037` (WF-4 + WF-5). Retained as the record of the defect; do not schedule it.**
> The flat-opening-balance code at `InterestCalculation.cs:110-119` **no longer exists**. `AlwaysLines` is now
> `:218-239`, and its principal comes from `:226` `var carriedIn = WalkRunningBalance(company, ledger, windowStart,
> to, out var movements);` with per-movement segmentation at `:227-236` — i.e. exactly the running-balance accrual
> the Fix cell below prescribed. `WalkRunningBalance` (`:258-275`) reads every dated movement inside the window, so
> a zero opening no longer suppresses the row. The uncited comment at `:108-109` is gone; the class doc now states
> the behaviour at `:127-130`: *"**Always** — accrues on the **running balance** … A bill raised inside the window
> therefore starts earning the day after it is raised."* **Other citations in this row drifted too:**
> `PostDueLines` `:134-165` → **`:285`**; the day+1 rule `:145` → **`:298`**.

| | |
|---|---|
| **What the customer experiences** | A debtor with a nil opening balance is invoiced ₹1,00,000 on 10-Apr at 18%. The operator runs Interest Calculation for 01-Apr to 30-Apr. TallyPrime shows interest from 11-Apr to 30-Apr (≈ ₹936.99 on a 365-day basis). **We show no row at all** — the ledger's balance at 01-Apr was zero. The customer bills the party nothing for that month, and re-running the report for May starts the accrual on 01-May, so the twenty days are **lost permanently, not deferred**. Any business whose receivables turn over inside the reporting period under-bills interest on essentially all of it. |
| **What we invented** | `src/Apex.Ledger/Reports/InterestCalculation.cs:110-119` — the principal is `LedgerBalances.Closing(company, ledger, windowStart)` taken once at the window start and **held flat** to the end date; a zero opening returns no line at all (`:117`). Nothing in `AlwaysLines` reads the vouchers inside `[from, to]`. **[code]** |
| **What Tally does** | "Always — this Option calculate interest **from next day of transaction**." Interest under Always runs per transaction from the day after it is entered, so a bill raised inside the reporting period accrues from its own date. |
| **Citation** | **[corpus]** BOOK printed p.118, extracted line 4264; corroborated at line 4272 ("Date of Applicability — this Option calculate interest from next day of transaction"). |
| **How it got in** | Never questioned. The comment at `:108-109` states the design plainly — "the ledger closing balance carried into the window … held flat across the accrual window" — with **no citation**. The Post-Due path was built per-bill (`:134-165`) while the Always path was left on the opening-balance shortcut. |
| **Fix** | Replace the flat opening-balance principal with a **running-balance accrual**: walk the ledger's dated movements inside the window, accrue each segment on the balance in force, and start each transaction's own accrual the day after its date — the same day+1 rule `PostDueLines` already applies at `:145`. The Ctrl+B Outstandings engine already exposes the movement set. |

---

### IV-8 · Interest "Per" divisors are all annualised — and Calendar Month multiplies the month length by twelve
**CRITICAL** · Class **A** · Area **TAX** · **† HALF FIXED — the ×12 defect is LIVE, and held live ON PURPOSE**

> **† 2026-08-15 — the arithmetic defect STANDS and is deliberate; the documentation half is FIXED.**
> **(1) The defect is still live.** `BasisFor` moved from `:213-220` to **`InterestCalculation.cs:473-484`**, and
> **`:481` still reads `InterestPer.CalendarMonth => DateTime.DaysInMonth(segmentStart.Year, segmentStart.Month) * 12,`**
> with `ThirtyDayMonth => 360` at `:480`. Applied at `:410` (was `:183`), basis now resolved **per accrual segment**
> at `:408` — a real improvement from `c408037`, but not this defect. **(2) It is held live by an explicit gate,
> not by neglect.** `InterestCalculation.cs:157-183` is a banner: *"THE DIVISOR VALUES BELOW ARE NOT THIS SLICE'S
> TO CHANGE … the `DaysInMonth × 12` arm — the IV-8b defect — STAYS until T8 lands"*, with the reasoning that the
> two possible answers prescribe **different** replacements and there is no safe interim (hedging toward per-annum
> would move a live figure *further* from the corpus answer, and `DaysInYear` would collapse Calendar Month into
> Calendar Year). **T8 is the blocking user measurement** — ₹44,000 at 10%, Per = 30-Day Month, 30-day window
> (`docs/NEXT_SESSION_KICKOFF.md:221-222`; §6 U-2 below). **(3) One sub-claim is now FALSE:** *"the code contradicts
> its own domain doc"*. `InterestPer.cs` was rewritten — `CalendarMonth` is now at `:48` and its doc at `:39-47`
> states the real behaviour: *"⚠ Resolves to that month's length × 12 today — 336, 348, 360 or 372 — which is not a
> real period length and is the defect IV-8b records."* The paraphrase formerly at `:56-58` no longer exists.

| | |
|---|---|
| **What the customer experiences** | Two separate harms. **(1)** A customer who picks "30-Day Month" and one who picks "365-Day Year" get results 1.4% apart from us, where the corpus's definitions put them roughly **12× apart** — ₹44,000 at 10% over 30 days is ₹366.67 from us against the ₹4,400 the book's own monthly illustration gives. **(2)** Independent of that question, Calendar Month makes the month length the denominator's *multiplicand*: the same ₹1,00,000 at 12% for 28 days accrues **₹1,000.00 in February** (basis 336) and **₹903.23 in January** (basis 372) — a 10.7% swing driven by nothing but which month the bill fell in. No reading of the corpus produces that. |
| **What we invented** | `src/Apex.Ledger/Reports/InterestCalculation.cs:213-220` `BasisFor`: ThirtyDayMonth ⇒ **360**, ThreeSixtyFiveDayYear ⇒ 365, CalendarMonth ⇒ **`DateTime.DaysInMonth(start.Year, start.Month) * 12`**, CalendarYear ⇒ 365/366; applied at `:183` as `principal × (rate/100) × days / basis`. `src/Apex.Ledger/Domain/InterestPer.cs:28` documents CalendarMonth as "Actual days in the calendar month(s) the accrual spans" — **the code contradicts its own domain doc**. **[code]** |
| **What Tally does** | Each Per style names the day count of the period the rate is quoted against: "30 Day Month — … on the basis of 30 Day in one Month"; "365 Day Month — … on the basis of 365 Day in one Year"; "Calendar Month — … Month-wise (28, 29, 30 or 31 Days)"; "Calendar Year — … Year-wise (365 or 366)". The same chapter's simple-interest illustration puts a 10% monthly rate on ₹44,000 at ₹4,400 per month. |
| **Citation** | **[corpus]** BOOK printed p.117 (extracted lines 4237-4248) for the four Per definitions; printed p.116 (lines 4177-4183) for the ₹44,000 @ 10% = ₹4,400 illustration. TallyHelp's interest pages name the four styles but give **no** divisor or worked example — see §6 U-2. |
| **How it got in** | Uncited. The XML doc at `:56-58` states the basis rule as "360 (30-day month), 365 (365-day year), or the actual calendar days in the month/year" — a paraphrase of the corpus that then quietly annualises two of the four. `memory.md`'s Phase-2 interest notes carry no worked figure to check it against. |
| **Fix** | Make `BasisFor` return the **period's own day count** — 30, 365, `DateTime.DaysInMonth(start)`, `DaysInYear(start)` — so the rate is applied per the selected period as the corpus defines it. Before shipping, settle the per-period-vs-per-annum question by running one interest report in a real TallyPrime (Rate 10%, Per = 30-Day Month, 30-day window). **The Calendar-Month × 12 defect needs fixing under either answer.** |

---

### IV-9 · ~~Negative stock ships as an unconditional, unrelaxable block~~ — **FIXED IN CODE (posting half)**
**HIGH** · Class **B** · Area **VAL** · `tally-fidelity-defects.md` D7 · ✅ **CLOSED 2026-08-15 for the posting half**

> **† 2026-08-15 — THIS ROW READ THE OPPOSITE OF THE CODE. FIXED by `a12e651` ("negative stock warns instead of
> blocking", schema **v50**), which landed the same day this register was written and was never folded back in.**
> Everything below describes the pre-fix state. Verified at HEAD `c56e5c3`:
> - **`EnsureNoNegativeStockAnywhere` is deleted.** `InventoryPostingService.cs:348` is now an unrelated Job-Work
>   throw, and the message *"Negative stock is not allowed."* (`:400`) does not exist anywhere in `src/`.
> - The guard became a **detector**: `:176` `public IReadOnlyList<NegativeStockShortfall> DetectNegativeStock()`
>   — never throws, never mutates (doc `:158-176`). All four old call sites (`LedgerService.cs:60`,
>   `InventoryPostingService.cs:81/:101/:117`) are un-blocked; the class doc at `:37-44` now states
>   *"⚠️ Negative stock is NOT blocked (plan.md NS-3; changed at schema v50)."*
> - **The "no relaxation anywhere" grep claim is FALSE.** The flag exists: `Company.cs:268`
>   `public bool WarnOnNegativeStock { get; set; } = true;`, consulted at exactly one place,
>   `InventoryPostingService.cs:184-185` `NegativeStockWarnings()`. DP-7's deferred company flag **shipped**.
> - **The "permanently dead menu item" sub-claim is FALSE.** `ReportsViewModel.BuildNegativeStock` (`:2656`, over
>   `NegativeStock.Build`) can now return rows, because negative stock is reachable.
>
> 🔴 **TWO HALVES REMAIN OPEN, and they are CODE defects, not documentation ones:**
> **(a) The warning never reaches the operator.** `NegativeStockWarnings()` has **zero callers outside
> `Apex.Ledger`** — no `src/Apex.Desktop` file references it, so "warn-only" currently warns nobody.
> **(b) There is no control surface for the flag** — zero `WarnOnNegativeStock` hits in `src/Apex.Desktop`, so a
> company that wants the block back cannot ask for it. Both are tracked as `docs/NEXT_SESSION_KICKOFF.md` queue
> item 4 (W0-5). **The valuation half (NS-8) is untouched and still blocked** — see
> `docs/NEXT_SESSION_KICKOFF.md:192-199`: eight reverted attempts, and the fix is now believed to be *deleting*
> the invented repayment model rather than writing a ninth.

| | |
|---|---|
| **What the customer experiences** | The commonest sequence in Indian trading — **invoice the goods out today, book the supplier's purchase bill when it arrives next week** — is impossible; the operator is stopped at Accept and loses the keyed invoice. Because the guard rescans the entire timeline on every post, one such situation can make the **whole company unpostable** rather than failing one voucher. And our own Negative Stock exception report is structurally incapable of ever showing a row, so it is a permanently dead menu item. |
| **What we invented** | `InventoryPostingService.EnsureNoNegativeStockAnywhere` (`src/Apex.Ledger/Services/InventoryPostingService.cs:348`) rescans every (item, godown, batch) key at every affected date and throws at `:400` — "Negative stock is not allowed." Invoked on every accounting post, inventory post, Cancel and Delete (`LedgerService.cs:60`, `InventoryPostingService.cs:81`, `:101`, `:117`). **No relaxation anywhere**: `grep -rn "AllowNegativeStock\|allowNegative" src/` returns zero hits. The authorising decision did not say that — `docs/phase3-inventory-requirements.md:323` (DP-7) recommended "hard-block **by default** (ER-5); a company flag to 'allow negative stock (warn only)' is **deferred to Phase 6**". Phases 6, 7, 8, 9, 10.5 and 10.9 have all shipped; the flag does not exist. **"Default" quietly became "only".** **[code]** |
| **What Tally does** | Does **not** block. Negative stock is a state it permits; the operator gets an *optional alert*, configured on the voucher screen via F12 as "Warn on negative stock balance", and the invoice or delivery note is still accepted. That TallyPrime also ships a Negative Stock exception report (Display > Exception Reports) is corroborating evidence: it surfaces a state it lets you reach. |
| **Citation** | **[web]** TallyHelp Sales FAQ and Stock Items FAQ; ERP-9-era "Configuring Warning Message for Negative Stock Balance" and "Negative Stock Report". Corpus **silent** — zero hits for "negative stock" / "allow negative" / "negative balance" across all ten PDFs, re-run this session, confirming D7. |
| **How it got in** | A considered plan decision (DP-7) with an honest engineering rationale — but grounded in **our** valuation engine, not in Tally; DP-7 cites no corpus and asks no fidelity question. Scope then crept from "default + a deferred flag" to "unconditional" because the deferred half was never scheduled. The failed valuation attempts recorded in `memory.md` (Phase 10.8) show the engineering rationale was real: **this is a genuine trade-off whose second half was forgotten, not ignorance.** |
| **Fix** | Two separable pieces. **(a)** Keep the block but make it the company/voucher-screen setting DP-7 authorised, defaulting to Tally's shape (allow, warn) once (b) lands. **(b)** The prerequisite is already specified as NS-8 in `memory.md`'s 2026-07-29 entry — per-(item, godown, batch) valuation **and** cost-flowing stock-journal transfers, built together — and must be oracle-gated via `tools/HeadOracle`. **Do not relax the guard before NS-8.** Observe a real TallyPrime with the F12 option both ways before freezing the UX, since the corpus is silent. |

---

### IV-10 · ~~Reorder Status never nets Sales Orders Due~~ — **FIXED IN CODE**
**HIGH** · Class **A** · Area **VAL** · ✅ **CLOSED 2026-08-15**

> **† 2026-08-15 — FIXED by `7e0457b` (WF-7). Retained as the record; do not schedule it.** Verified at HEAD:
> `var shortfall = reorderLevel - closing;` (`:77-78`) is **gone**. `ReorderStatus.cs:120` now reads
> `var nettAvailable = closing + pendingPO - soDue;`, shortfall off Nett Available at `:123`, `max(shortfall, MOQ)`
> at `:128-130`, and Nett Available is emitted as a row column. The `:98` "drop any item whose closing exceeds the
> level" filter is gone (`:69-73`: *"No listing filter beyond the reorder level itself"*), the double-subtraction
> at `:90` is gone (`:125-130`), and **DD-4 is retired by user decision** at `:63-67`; `DD-4` no longer appears in
> `docs/phase6-advanced-inventory-requirements.md` at all.
>
> ⚠️ **The Fix cell below is REFUTED IN BOTH CLAUSES and must not be re-applied** (WF-7 review, recorded at
> `plan.md:1191-1195`). (i) An **unguarded** `max(shortfall, MOQ)` returns the MOQ at *zero* shortfall — the very
> PR-8 behaviour the user retired. (ii) *"list every item with a positive shortfall"* still filters — on shortfall
> instead of closing quantity — and drops the PO-covered row the corpus shows on screen `[CORPUS-BOOK p.164]`.
> What shipped instead: every item that resolves a reorder level is listed, per TallyHelp's *"all stock items in
> the selected group/category display"* with **F8 (Reorder Only)** as the operator's filter.

| | |
|---|---|
| **What the customer experiences** | Reorder level 100 Nos, closing 120, no PO pending, **60 Nos committed on open sales orders**, MOQ 25. TallyPrime: Nett Available 60, Shortfall 40, Order to be Placed 40 — the buyer raises a PO. **We do not list the item at all** (closing 120 > level 100), so nothing is ordered and 60 units go undelivered. A milder case: level 100, closing 90, sales orders due 50, MOQ 25 — Tally orders 60, we order 25, and the customer is 35 units short. This is precisely the out-of-stock scenario the corpus opens the reorder chapter with. |
| **What we invented** | `src/Apex.Ledger/Reports/ReorderStatus.cs:77-78` `var shortfall = reorderLevel - closing;` — **closing stock only**. Pending purchase orders are netted afterwards off the order quantity (`:90`), and sales orders due are fetched (`:75`) but explicitly excluded from the arithmetic: the class doc at `:41-42` states "Sales Orders Due is shown for context but is **not** netted (DD-4)". `:98` then drops any item whose closing quantity exceeds the level, whatever is committed against it. **[code]** |
| **What Tally does** | The Reorder Status report carries a **Nett Available** column = closing stock + purchase orders pending − sales orders due, and "the shortfall in the stock item is calculated based on the nett available stock and reorder Level". "When the Shortfall is less than the Min Order Quantity, the quantity displayed in Min Order Quantity appears under Order to be Placed." |
| **Citation** | **[web]** `help.tallysolutions.com/reorder-stock-items-reorder-status-and-reorder-quantity/` and `…/Reports/Display_Inventory_Reports/Reorder_Status.htm` — the column set: Closing Stock, Purch Orders Pending, Sales Orders Due, Nett Available, Reorder Level, Shortfall, Min Reorder Qty, Order to be Placed. **[corpus]** BOOK pp.158-162 walks the screens but states no formula. |
| **How it got in** | An explicit, uncited design decision recorded as **DD-4** in the class doc (`:41-42`) and in `docs/phase6-advanced-inventory-requirements.md`. Made without the Reorder Status column definitions in hand — the corpus never prints them, and no help page was consulted. |
| **Fix** | `nettAvailable = closing + pendingPO − salesOrdersDue`; `shortfall = max(reorderLevel − nettAvailable, 0)`; list every item with a positive shortfall regardless of raw closing quantity; `Order to be Placed = max(shortfall, MOQ)`. **Drop the separate pendingPO subtraction at `:90`** — it double-counts once purchase orders are inside Nett Available. Add a Nett Available column so the row reconciles on screen. (The max/MOQ half rests on an inference — see §6 U-6.) |

---

### IV-11 · The no-rate-inward "best-available-cost chain" is our own invention, and it costs a FIFO/LIFO lot at the weighted average
**HIGH** · Class **A** · Area **VAL**

> **† 2026-08-15 — verdict STANDS; every citation exact, zero drift.** `StockValuationService.cs:496-502`,
> `:18-29`, `:400-407`, `:415-423`, `:86-87` and — the one that proves the cross-method contamination without any
> Tally fact — **`:286`** `var unit = e.Rate ?? cost.NoRateInwardCost(RunningAverage(runningQty, runningCost));`
> are all unchanged. `AtZeroCost` still does not exist anywhere in `src/`.

| | |
|---|---|
| **What the customer experiences** | A FIFO item with In 100 @ ₹100 and In 100 @ ₹200, then a Stock-Journal destination of 50 units carrying no rate: we push a FIFO layer of 50 at the running average ₹150, **adding ₹7,500 to Stock-in-Hand**. A Stock Journal does not post to accounts, so that ₹7,500 arrives on the Balance Sheet **with no counter-entry**. The customer sees Stock-in-Hand rise ₹7,500 with no purchase behind it, and the item's stated method (FIFO) did not produce the number. Under Last Purchase Cost the same chain means an item never purchased at a rate is valued at an averaged figure rather than the ₹0 its stated method implies. |
| **What we invented** | `src/Apex.Ledger/Services/StockValuationService.cs:496-502` — `NoRateInwardCost` = running average → `StockItem.StandardCost` → last rated inward rate → 0, presented in the class doc (`:18-29`) as a four-step contract. Two further chains hang off it: `LastPurchaseRate` (`:400-407`) and `LastSaleRate` (`:415-423`); and the StandardCost **method itself** falls back to the last purchase rate when no standard cost is set (`:86-87`). Provable regardless of Tally: **`BuildLayers` at `:286` applies the running-average-headed chain when pushing a layer for a FIFO or LIFO item**, so one item's layer stack mixes two costing models. **[code]** |
| **What Tally does** | Publishes each costing method as a flat definition with **no fallback** — Last Purchase Cost: "The inventory will be valued based on the last purchase cost of that item"; Standard Cost: "Once you define the Standard Cost, the rate is applicable for inventories irrespective of price" — and publishes a separate, explicit method, **At Zero Cost**: "The value of stock items will always be zero, irrespective of the cost incurred." No cascade between methods is documented anywhere. |
| **Citation** | **[web]** `help.tallysolutions.com/stock-valuation-methods-tallyprime/` — the nine costing-method definitions including At Zero Cost. Corpus silent on costing entirely. **Note the split**: what Tally does with a *rateless inward* is UNVERIFIED (§6 U-3); the **cross-method contamination is not** — it is proven from our own code. |
| **How it got in** | An uncited comment that became the specification. The four-step chain is asserted in the class XML doc (`:18-29`) justified as "never a crash, never a non-paisa value, never a silent ₹0 for real units when any cost signal exists" — an **engineering preference, not a Tally rule**, with no source for any of it. |
| **Fix** | Add Tally's **At Zero Cost** so "value at nothing" is a choice the operator makes rather than a fallback we invent, then collapse the chains: a rateless inward on a FIFO/LIFO item should take that method's own basis (the last rated inward for a layer method), not the running average; Last Purchase Cost with no rated purchase should yield the published answer. Settle the Tally-side rateless behaviour by observation before choosing the replacement, and **correct the class doc either way** — as written it specifies behaviour no source supports. |

---

### IV-12 · A top-level (Primary) account group cannot be created — and the comment that forbids it is uncited and wrong
**HIGH** · Class **B** · Area **MST** · relates to `tally-fidelity-defects.md` D17

> **† 2026-08-15 — verdict STANDS; one citation off by one.** `GroupService.cs:13-17`, `:96`,
> `AccountGroupMasterViewModel.cs:26`, `:156`, `:226` and all five sibling-master "Primary" pickers are
> **unchanged and exact**. **Corrected:** the throw is at **`GroupService.cs:53-55`**, not `:52-54`
> (`:53` `if (parentId is not { } pid)`, `:55` the message); the nature is derived at `:61`.

| | |
|---|---|
| **What the customer experiences** | An accountant **cannot create a top-level head of account**. Every custom group must hang under one of the 28 seeded groups, so a business that wants its own primary head — the standard way to add a new Balance-Sheet or P&L head in Tally — must misfile it under an existing head, where it inherits that head's nature and prints on that side of the Balance Sheet forever. It also blocks importing any Tally book containing a user-created primary group. |
| **What we invented** | `src/Apex.Ledger/Services/GroupService.cs:13-17` states as fact that "a **parent (Under) is required and must exist**" and that "the nature is DERIVED from the parent's primary ancestor, **never accepted from the caller** … the user picks only the parent". **No citation for either clause.** Enforced literally: `:52-54` throws "A parent group (Under) is required" when `parentId` is null; `AccountGroupMasterViewModel.cs:26` and `:156` repeat the claim, and the Under picker is built only from existing groups. **The codebase's own counter-evidence:** every other master ships a Primary option — `GodownMasterViewModel.cs:53`, `StockCategoryMasterViewModel.cs:51`, `CostCentreMasterViewModel.cs:55`, `EmployeeGroupMasterViewModel.cs:54`, `AttendanceTypeMasterViewModel.cs:80` — and `AccountGroupMasterViewModel.cs:226` even *renders* the word "Primary" for a top-level group it cannot create. **[code]** |
| **What Tally does** | "Under: Select **Primary** or any other predefined groups, based on your requirement", and "**Nature of Group**: Appears only if the group is created under **Primary**" — the user then chooses Assets / Liabilities / Expenses / Income. So Tally (a) permits a parentless group and (b) **does not derive** the nature in exactly the case our comment says it does. |
| **Citation** | **[web]** `help.tallysolutions.com/tally-prime/masters-tally/groups-in-tallyprime/`, fields "Under" and "Nature of Group". **[corpus]** SG p.67 (extracted line 2085) "One can also create groups under the Primary group category, if required"; the same Primary-or-sub-group wording for the sibling masters at SG p.107 (Stock Group), p.109 (Stock Category), p.99 (Cost Centre), p.111 (Godown). |
| **How it got in** | An uncited comment. The claim was written into the service's XML doc as a bullet of "the same discipline the other masters ship with", implemented as a throw, then copied verbatim into the ViewModel doc twice. **Nothing else supports it — and the rest of the codebase does the opposite for every sibling master.** |
| **Fix** | Add a "Primary" sentinel to the Under picker; allow `CreateGroup(name, parentId: null, …)`; when the parent is null, **capture** Nature of Group from the user (Assets/Liabilities/Income/Expenses) instead of deriving it, keeping `ValidateNatureAgainstParent` for the parented case only. Replace the comment at `:13-17` with the two citations above, scoping the derive-the-nature rule to non-Primary groups. |

---

### IV-13 · There is no Voucher No. field: the number is an int, the screen renders it read-only, and Manual/None are unreachable
**HIGH** · Class **B** · Area **ENT** · `tally-fidelity-defects.md` D9 · `tally-gap-decisions.md` D23

> **† 2026-08-15 — verdict STANDS; heavy citation drift.** `Voucher.cs:20`, `VoucherNumberFormatter.cs:22`,
> `VoucherNumberingConfigViewModel.cs:114-115`, `MainWindow.axaml:2056` and `:3544` are unchanged, and no
> voucher-number `TextBox` exists anywhere. **Corrected:** `VoucherEntryViewModel.cs:990` → **`:984`** ·
> `MainWindow.axaml:3894` → **`:3882`** · `:4104` → **`:4107`** · `LedgerService.cs:48` → **`:51-52`** ·
> `InventoryPostingService.cs:53` → **`:91-92`** · `plan.md:611-613` → **`plan.md:677-679`** ·
> `docs/tally-gap-decisions.md:563` → D23's heading is now **`:560`**.

| | |
|---|---|
| **What the customer experiences** | An operator migrating a live book **cannot key the invoice number their existing series uses**. They cannot enter the pre-printed number on a manual bill book, cannot correct a wrong number, and cannot override one voucher without changing the whole type. A firm whose numbers look like "APX/25-26/0147" can only approximate it with a type-wide prefix, which applies to every voucher of that type, cannot vary per voucher, and still cannot express a non-numeric core. On the fidelity target this is **one field and one keystroke**. |
| **What we invented** | Three choices compound. **(1)** `Voucher.Number` is an `int` (`src/Apex.Ledger/Domain/Voucher.cs:20`) and the human number is an unpersisted projection (`VoucherNumberFormatter.Render`, `src/Apex.Ledger/Services/VoucherNumberFormatter.cs:22`). **(2)** The entry screen exposes it as a **read-only preview**: `[ObservableProperty] private int _voucherNumber` (`src/Apex.Desktop/ViewModels/VoucherEntryViewModel.cs:990`), bound in a non-editable `<Run Text="{Binding FormattedVoucherNumber}"/>` (`MainWindow.axaml:2056`, `:3544`, `:3879`, `:4104`). **There is no TextBox for a voucher number anywhere.** **(3)** The method cannot be changed: `MethodDisplay` is a string getter marked "DISPLAY-ONLY this slice … editing it is deferred (S5+)" (`VoucherNumberingConfigViewModel.cs:114-115`), no code in `src/Apex.Desktop/` assigns `Numbering`, and there is **no Voucher Type master at all** (D9). The engines branch only on `Automatic` (`LedgerService.cs:48`, `InventoryPostingService.cs:53`), so `Manual` and `None` exist in the enum and the schema but are unreachable. **[code]** |
| **What Tally does** | Voucher No. is an ordinary **editable** header field. Under Manual the operator enters each number individually; under Automatic (Manual Override) an auto-assigned number can be typed over — TallyHelp's worked example is auto-numbered 10 overridden to 21, after which the next prefills as 22 — with an optional prevent-duplicate check. Real Indian voucher numbers are alphanumeric. |
| **Citation** | **[web]** `help.tallysolutions.com/use-voucher-numbering-methods/` — Manual, Automatic (Manual Override) with the 10→21→22 example, duplicate prevention. **[corpus]** SG Illustration 1 (extracted lines 1065-1069) — "Voucher No. 3", "Voucher No. M/15/7", "Bill No. 2015/F/3". **Honest scope:** the official page does not state in words whether the Manual field accepts alphanumerics, so the int-vs-string half is corpus-*implied* (§6 U-9). The read-only half is proven from our own code and needs nothing further. |
| **How it got in** | Never questioned **as a set**. Each piece was individually reasonable — the int is the sequence seed and the identity (`plan.md:611-613`), and method-editing was explicitly "deferred (S5+)" in the config VM's own comment — but S5 shipped the counterparty reference field instead. `docs/tally-gap-decisions.md:563` (D23) asks only about *adding* methods; nobody asked whether the three we have are **reachable**. |
| **Fix** | Sequence: **(a)** make Voucher No. an editable header field bound to a string, honoured when the type's method is Manual or Automatic-with-override; **(b)** widen the persisted number to carry an operator-supplied string alongside the int seed (the seed can stay for `max+1`); **(c)** make the method selectable — either in the F12 numbering config (lifting the S5 deferral, a one-property change) or as part of the Voucher Type master D10 proposes. Until (c) lands, state plainly that Apex supports **one** numbering method, not three. |

---

### IV-14 · Intra-state CGST and SGST are deliberately allowed to differ by one paisa
**HIGH** · Class **A** · Area **TAX**

> **† 2026-08-15 — verdict STANDS.** `GstService.cs:526-527` and `:518` are byte-for-byte unchanged;
> `memory.md:414-417` exact. **Corrected:** the per-rate-group re-split `:671` → **`:702`** (accumulated at
> `:713-714`; `:671` is now `var cgst = 0m; var sgst = 0m; var igst = 0m;`) · the "differ by exactly 1 paisa"
> doc sentence `:510-513` → **`:511-513`** · the original Tally-shaped code in `memory.md:381-382` is at **`:382`**.

| | |
|---|---|
| **What the customer experiences** | Taxable ₹1,000.05 at 18% intra-state: we post **CGST ₹90.00 and SGST ₹90.01**. TallyPrime posts ₹90.00 and ₹90.00. The printed invoice shows two "9%" lines with **different amounts** — the first thing any Indian accountant or GST officer reads as an error — and the GSTR-1 rate-wise table inherits the asymmetry. On an e-invoice the payload trips **IRP validation 2227**. It is one paisa, but it is on the face of the document. |
| **What we invented** | `src/Apex.Ledger/Services/GstService.cs:526-527` — `var cgst = new Money(total.Amount / 2m).RoundToPaisa(); var sgst = new Money(total.Amount - cgst.Amount);` where `total` is the single rounded IGST-equivalent computed at `:518`. The XML doc at `:510-513` states the consequence outright: "on an odd total they legitimately differ by exactly 1 paisa (SGST carries the remainder)". The split is re-run per rate group at `:671`ff, so it reaches the **posted tax lines**, not just the display. **[code]** |
| **What Tally does** | Computes each head on the taxable value at its own half rate, so CGST and SGST are **equal**. The rule is hard enough that the e-invoice portal validates it: IRP error **2227**, "SGST and CGST Amounts should be equal for HSN – {0} and Sl. No {1}". |
| **Citation** | **[web]** `einvoice6.gst.gov.in/content/validation-rules/` (IRP validation error 2227). The licensed corpus prints only round-rupee GST illustrations and cannot settle a paisa-level rule — recorded honestly as web-only on the Tally side. |
| **How it got in** | **An orchestrator/review ruling that overturned the correct code.** `memory.md:414-417` records that an A10 adversarial review found the halves being rounded independently, called it CRITICAL, and replaced it with compute-total-then-split to satisfy a **self-invented invariant**, "CGST+SGST == IGST == round(V×rate) by construction". `memory.md:381-382` shows the original code was the Tally-shaped one. No Tally source was consulted before overturning it. |
| **Fix** | Restore per-head rounding — `CGST = SGST = round_paisa(taxable × halfBp / 10000)` — and **drop the CGST+SGST == IGST invariant**, which is not a rule Tally or the law asserts (an intra-state and an inter-state supply of the same value are separate documents and need not foot to each other). Keep the per-rate-group aggregation; only the split changes. Re-run the exhaustive paise sweep with the new expectation. |

---

### IV-15 · The e-invoice document-number guard is not FY-scoped — and the FY restart was deferred on a circular rationale
**HIGH** · Class **B** · Area **TAX** · `tally-gap-decisions.md` D22

> **† 2026-08-15 — verdict STANDS; the guard is still unscoped.** `Company.HasEInvoiceDocumentNumber` is now at
> **`Company.cs:681-682`** (was `:660`) and still compares against **every** e-invoice record ever created, with
> no financial-year term; the refusal message still throws at `EInvoiceService.cs:162-164`. **Corrected:**
> `EInvoiceService.cs:115` → **`:138-141`** (`DocumentNumberOf` … `var rendered = company.FormatVoucherNumber(voucher);`
> — the "rendered string, not the bare int" proof) · `plan.md:618` → **`plan.md:683-685`** ·
> `docs/tally-gap-decisions.md:541` → **`:550`** (D22's heading is now `:543`).

| | |
|---|---|
| **What the customer experiences** | Most Indian businesses restart invoice numbering on 1 April; **they cannot**. Their Apex sales series runs 1..4,812 across five years while their previous books, their GSTR-1 and their accountant all expect 1..900 per year. Worse, **the guard bites even without the feature**: a company that legitimately reuses "INV/001" in a new financial year — which Rule 46(b) permits and the IRP accepts — is refused by our own e-invoice preparation with "Document number 'INV/001' is already used by an e-invoice record and cannot be reused", with no way past it. **That is our app blocking a statutorily compliant document.** |
| **What we invented** | `plan.md:618` defers the FY restart on the rationale that "the bare `Voucher.Number` **IS** the statutory document number … so a naive FY reset makes the `int` collide across years and **hard-blocks** the new-FY `#1` e-invoice." **The collision is manufactured by our own code**: `Company.HasEInvoiceDocumentNumber` (`src/Apex.Ledger/Domain/Company.cs:660`) compares a candidate against **every e-invoice record ever created**, with no FY scoping — `_eInvoiceRecords.Any(r => string.Equals(r.DocumentNumberUpper, documentNumber, OrdinalIgnoreCase))`. The premise is also stale on its own branch: since Phase 10.7 S2 the number handed to the IRP is the **rendered string**, not the bare int (`src/Apex.Ledger/Services/EInvoiceService.cs:115`). **[code]** |
| **What Tally does** | Ships **Restart Numbering** as a first-class part of voucher-type numbering — Starting Number, Periodicity (Daily/Weekly/Monthly/Yearly/Never) and Applicable From, with more than one restart date permitted. The statutory scheme it serves is FY-scoped by construction: CGST Rule 46(b) requires a serial number unique **for a financial year**, and the NIC e-invoice system computes the IRN as a hash of supplier GSTIN + **Year** + document type + document number, checking only that the "same invoice from same supplier pertaining to same financial year" is not re-uploaded. **Restarting at 1 on 1 April is what the IRP expects, not something it rejects.** |
| **Citation** | **[web]** `help.tallysolutions.com/use-voucher-numbering-methods/` and `…/Restart_Voucher_Numbering.htm`. **[web]** `einvoice1.gst.gov.in/Documents/GST_eInvoiceSystemDetailedOverview.pdf` and `/Others/Faqs` — IRN hash inputs and the per-FY duplicate check. Corpus screenshot-only on this feature. |
| **How it got in** | An orchestrator/user ruling at `plan.md:618` whose rationale nobody re-checked against the IRP's actual uniqueness rule. `docs/tally-gap-decisions.md:541` (D22) then **repeated it approvingly** — "the original reason is a good one" — inheriting the premise rather than testing it. Neither document cites the IRN hash inputs or Rule 46(b). This is the same shape as the AverageCost tautology `memory.md` already convicts itself of: the deferral's evidence is our own echo. |
| **Fix** | **First fix the guard — it is a live defect independently of the feature:** scope `Company.HasEInvoiceDocumentNumber` by financial year, keyed on the source voucher's date, mirroring the IRP. Once done, the stated obstacle to FY restart evaporates and **D22 should be re-put to the user as build-it, not as A-stay-deferred**. When built, implement Tally's actual shape — restart rows `{Applicable From, Starting Number, Periodicity}` feeding a period-scoped `NextNumber` — **not** merely dated prefix rows: a rolling prefix changes the label while the sequence keeps climbing, and that is not the Tally feature. |

---

### IV-16 · Alt+X means the opposite of Tally's Alt+X: it destroys unsaved keying instead of cancelling a saved voucher
**HIGH** · Class **C** · Area **ENT**

> **† 2026-08-15 — verdict STANDS.** `MainWindow.axaml.cs:350` still routes Alt+X to `vm.CancelVoucher()`, and
> `LedgerService.Cancel` still has no Desktop caller (every `.Cancel(` in `MainWindowViewModel.cs:4835-4845` is a
> per-screen VM Cancel). `LedgerService.cs:8` unchanged. **Corrected:** `MainWindow.axaml.cs:309-314` →
> **`:349-354`** · `LedgerService.cs:95-99` → **`:87-97`** · the Escape pop `:847-849` → **`:931`** ·
> `MainWindowViewModel.cs:4830-4831` → **`:4831-4832`** · `plan.md:267` → **`plan.md:289`**.
> **New since the register:** `plan.md:1414-1415` now carries a *planned* fix (VL-3) naming IV-16 — planned, unbuilt.

| | |
|---|---|
| **What the customer experiences** | Two harms from one key. The operator's Tally reflex for "void this voucher but keep the number" **does nothing** on a saved voucher, so the audit-safe alternative to deletion — the one an auditor expects for a spoiled invoice — is unreachable. And if they press Alt+X out of habit while a screen is open, **an entry they have been keying for twenty minutes vanishes with no prompt**. |
| **What we invented** | Alt+X is bound app-wide (`src/Apex.Desktop/Views/MainWindow.axaml.cs:309-314`) to `MainWindowViewModel.CancelVoucher()` (`src/Apex.Desktop/ViewModels/MainWindowViewModel.cs:4830-4831`, "cancel the in-progress voucher (no save) and pop its page column"). It abandons whatever is being keyed on ~40 screens, with no confirmation. The engine's real Alt+X — `LedgerService.Cancel(Guid)` (`src/Apex.Ledger/Services/LedgerService.cs:95-99`, "mark cancelled; keeps the number in sequence, zero effect on balances") — is **never called from the Desktop project**. **[code]** |
| **What Tally does** | Alt+X cancels a **saved** voucher: the number stays in sequence, the entry is nulled, and the cancelled voucher remains visible in the Day Book. Abandoning an in-progress entry is **Escape**. |
| **Citation** | **[web]** `help.tallysolutions.com/keyboard-shortcuts-tally-prime/` — "Alt+X — To cancel a voucher — Bottom bar". **[corpus]** BOOK p.433 shortcut table — Alt+X against "To cancel a voucher" / "To cancel a voucher from a report"; SHORTKEY item 55 (corroboration only). `plan.md:267` states the TallyPrime semantics **correctly**. |
| **How it got in** | Never questioned; the word "cancel" was read as "cancel this dialog" rather than as Tally's transaction verb. The engine author knew the difference — `LedgerService.cs:8` distinguishes "Cancel (Alt+X, keep number)" from "Delete (Alt+D, may gap numbering)" — and the UI binding contradicted it. |
| **Fix** | Move abandon-entry to Escape (which already pops the column at `MainWindow.axaml.cs:847-849`) and re-point Alt+X at `LedgerService.Cancel` on the selected voucher in the Day Book / register drill, rendering cancelled vouchers in the register the way Tally does rather than hiding them. Ships naturally with IV-3/IV-4. |

---

### IV-17 · The lenient date parser accepts 2-digit years on .NET's 1930–2029 pivot
**HIGH** · Class **A** · Area **ENT**

> **† 2026-08-15 — verdict STANDS.** `ApexDate.cs:36`, `:40` and `:75` are unchanged, and the file still contains
> no `TwoDigitYearMax` or `GregorianCalendar`; `BatchMasterViewModel.cs:184-191` and `:266` unchanged.
> **Corrected:** the test citation `ApexDateTests.cs:95` → the 2-digit cases are the `InlineData` at **`:91-92`**
> (`"03-Apr-24"`, `"03/04/24"`) — still the only two, still inside the pivot · `docs/ca-audit-backlog.md:1281`
> → **`:1280`**.

| | |
|---|---|
| **What the customer experiences** | Batch expiry is the live one. `BatchMasterViewModel` parses the expiry field through this ladder (`src/Apex.Desktop/ViewModels/BatchMasterViewModel.cs:184-191` → `:266` → `ApexDate.TryParse`), and pharma/FMCG expiry dates are routinely 2030 and later. An operator typing **"31/12/30" gets a batch that silently expired in 1930**: it is flagged expired on every report, **FEFO picks it first**, and nothing on screen says the year was reinterpreted — the field echoes back "31-Dec-1930" in a format the operator did not use and may not re-read. The same applies to any post-2029 due date or applicable-from date. |
| **What we invented** | `ApexDate.Ladder` includes `"dd-MMM-yy"`, `"d-MMM-yy"` (`src/Apex.Desktop/Services/ApexDate.cs:36`) and `"dd-MM-yy"`, `"d-M-yy"` (`:40`), parsed via `DateOnly.TryParseExact(..., CultureInfo.InvariantCulture, ...)` at `:75`. InvariantCulture's Gregorian calendar carries `TwoDigitYearMax = 2029`, so any 2-digit year 30–99 resolves into the **1900s**. `tests/Apex.Desktop.Tests/ApexDateTests.cs` exercises 2-digit years only at "24" (`:95`) — inside the pivot, where the bug cannot show. **[code]** |
| **What Tally does** | **UNVERIFIED** (§6 U-11). Neither the corpus nor the official pages state TallyPrime's pivot. What the corpus *does* establish is that Tally renders 2-digit years and accepts day-first all-numeric input, so 2-digit years are unquestionably in the accepted-input set — which is precisely why the pivot matters. **Note this row is a defect on any pivot Tally could plausibly have**: 1930 is not a date any user of an Indian accounting package means. |
| **Citation** | **[corpus]** rendered 2-digit dates at SG lines 5008, 5725 and GSTN line 962; day-first numeric input at BOOK lines 13078, 4727-4728, 6240. In-repo: `docs/ca-audit-backlog.md:1279-1283`. Framework behaviour: .NET `Calendar.TwoDigitYearMax` = 2029 for the invariant Gregorian calendar. |
| **How it got in** | **An explicit "answer this before specifying" item the slice shipped past.** `docs/ca-audit-backlog.md:1281` lists "Tally's 2-digit-year pivot rule (does '23' mean 2023?)" under "STILL UNVERIFIED (… **must be answered before 4b is specified**, because the accepted-input set IS the requirement)" and calls it "a correctness trap in an accounting app — a wrong pivot silently posts to the wrong FY". WI-5 shipped anyway (`0dad03f`). The ladder was designed around the day-first-vs-month-first bug (which it fixes well) and the **year** question travelled with it unexamined. |
| **Fix** | Two lines. Either **drop `yy` from the ladder** — the canonical echo is 4-digit, so nothing in the app produces a 2-digit year to round-trip — or parse with an explicit `GregorianCalendar` whose `TwoDigitYearMax` is set forward (e.g. current year + 20). Then pin it: theory rows asserting "31/12/30" → 2030 and "01/04/99" → the intended century, **which today would fail**. Separately ask A14 to settle Tally's own pivot so the choice is fidelity-grounded rather than merely safe. |

---

### IV-18 · Alt+G "Go To" does not exist — the corpus offers it as the second route to nearly every screen
**HIGH** · Class **B** · Area **ENT**

> **† 2026-08-15 — verdict STANDS, independently corroborated.** "Alt+G", "Ctrl+G" and "Go To" still return
> **zero source hits** across `src/`, and the dispatcher rooted at `MainWindow.axaml.cs:182` has no arm for
> either. `docs/full-clone-census.md` T2-7 measured the same thing by a different route: *"Zero `Key.G`
> occurrences in `src/Apex.Desktop`"*. `docs/voucher-entry-specification.md:83` unchanged.
> **Corrected:** `plan.md:94-95` → **`plan.md:116`** (NFR-2's own line is `:115`) · `plan.md:381` → **`:445`**.

| | |
|---|---|
| **What the customer experiences** | With ~160 screens behind a cascade, the single habit that makes an experienced operator fast — **Alt+G, type "gstr", Enter** — is gone; they must instead remember which of eight sibling Reports sub-groups holds a screen and arrow through columns to reach it. It is also **the most-cited navigation instruction in the training material their staff learn from**, so every course exercise fails at step one. |
| **What we invented** | "Alt+G", "Ctrl+G" and "Go To" appear **zero times** anywhere in `src/`. The key dispatcher (`src/Apex.Desktop/Views/MainWindow.axaml.cs:182` onward, ~700 lines of first-match-wins arms) has no arm for either key. Every screen is reachable only by walking the Miller-column cascade or by that screen's own accelerator. **[code]** |
| **What Tally does** | Alt+G / Ctrl+G opens **Go To**: type a few characters of any report, master or voucher and jump straight to it from anywhere, without leaving the current screen. It is the primary navigation idiom of TallyPrime and the reason the product advertises "multi-tasking". |
| **Citation** | **[corpus]** BOOK p.430, the **first row** of its shortcut table — "Alt+G/Ctrl+G — To primarily open & switch to a different report, and create masters and vouchers in the flow of work — Across Tally Prime"; used as the literal step for GSTR-3B (lines 7545, 7684), GSTR-2 (7866), Form 26Q (10268), TDS Challan (10324), Form 27EQ (10829), TCS Challan (10882). SG gives it as the alternate route on essentially every walkthrough (pp.66, 67, 73). **[web]** `help.tallysolutions.com/keyboard-shortcuts-tally-prime/`. |
| **How it got in** | **Specified and never built.** `plan.md` NFR-2 (`:94-95`) requires "single-window navigation (GOT hub, Alt+G Go To, Ctrl+G Switch To)" and `plan.md:381` lists "Go To multi-tasking" as a baseline enrichment; `docs/voucher-entry-specification.md:83` then quietly downgraded it to "Alt+G equivalent not surveyed here", and no phase picked it up. |
| **Fix** | Add a Go To overlay on Alt+G/Ctrl+G: a prefix-filtered list over the **same route table** that `HandleMenuLetter` / `SelectRootItem` / `BuildRootColumn` already drive, opening the chosen destination as a cascade column. This is a search over an index the app already owns, not new navigation machinery. |

---

### IV-19 · Drill-down stops at two screens; roughly fifty report screens are dead-end tables
**HIGH** · Class **B** · Area **RPT** · **† the number in this title is WRONG — it is 71 of 77**

> **† 2026-08-15 — verdict STANDS, the COUNT is corrected UPWARD.** Code re-read: `DrillSelectedRow()`
> (`MainWindowViewModel.cs:2083-2100`) is **byte-for-byte unchanged** — `Screen.LedgerVouchers` at `:2086`,
> `Screen.Report` at `:2093`, `return false` for everything else at `:2099`. Only two view models still carry any
> Drill member. **But "~50" understates the defect by ~40%.** `docs/full-clone-census.md` T1-9 measured it:
> **"71 of 77 report surfaces are dead ends. 6 of 45 `ReportKind` values drill; 0 of 32 dedicated report Screens
> drill"** (`ReportsViewModel.cs:1093-1120`; `MainWindowViewModel.cs:2083-2100`), and it names this row explicitly:
> *"This corrects IV-19, which says '~50' and counts only the separate Screens."* The census also files the
> discrepancy in its Tier 3 REGISTER AND PLAN FALSEHOODS table (`full-clone-census.md:142`). **The census figure is
> the one to plan against** — it counted both `ReportKind` values and dedicated Screens; this row counted only the
> latter. Two related census rows bound the same surface: **T1-10**, 32 of 77 surfaces cannot be printed at all,
> and **S4** in the census sequencing proposal, which says the drill/print/export back-fill is **one** refactor and
> must precede the ~14 new report families or they will be born un-drillable.

| | |
|---|---|
| **What the customer experiences** | On Bills Receivable the operator sees an overdue bill and **cannot open it**. On the GST return screens they see a B2B total and **cannot see which invoices make it up** — which is exactly the check a filer performs before filing. Reconciling any figure means abandoning the report, going to the Day Book and filtering by hand, which is the work Tally's drill exists to abolish. |
| **What we invented** | `MainWindowViewModel.DrillSelectedRow()` (`src/Apex.Desktop/ViewModels/MainWindowViewModel.cs:2083-2100`) drills only `Screen.LedgerVouchers` and `Screen.Report`. Every other report is its own `Screen` the drill never handles — Outstandings, Cost reports, Budget Variance, Interest, Forex, Bank Reconciliation, CMP-08/GSTR-4/GSTR-9/GSTR-9C, Electronic Ledgers, ITC Set-Off/Reversal/Gate, GSTR-2B recon, QRMP, GST Amendments, e-Invoice/e-Way status, Challan Reconciliation, Form 26Q/27EQ/16/16A/27A/27D, PF ECR, ESI, PT Register, Gratuity, Bonus. Only two view models in the whole Desktop project contain any Drill member. **[code]** |
| **What Tally does** | **Every figure in every report drills.** Enter opens the next level down on a separate screen (Shift+Enter expands in place) and the chain continues all the way to the voucher. |
| **Citation** | **[web]** `help.tallysolutions.com/working-with-reports/` — drill-down with Enter / Shift+Enter as a general report capability. **[corpus]** GSTN extracted lines 2060-2068 (the three cost-centre reports), 2922 ("Press enter on B2B Invoices, you can drill down up to transaction details"), 2987 (B2C Small), 3085 (Exports Invoices). |
| **How it got in** | RQ-7 scoped drill to the accounting reports and the ledger book. Each later report family (Phase 7 TDS/TCS, Phase 8 payroll, Phase 9 GST) was built as its own `Screen` with its own view model and **inherited nothing from that contract**. |
| **Fix** | Lift the drill contract into a **shared report base** — a row exposing a drill key plus a handler the shell can call — so a newly added report screen gets Enter-drill by construction. Back-fill the highest-traffic surfaces first: Outstandings row → voucher, GST return section → invoice list → voucher, cost reports → ledger vouchers. |

---

### IV-20 · ~~Voucher entry mode: AsVoucher is the wrong default for Payment/Receipt/Contra~~, and the mode is never remembered
**MEDIUM** · Class **C** · Area **ENT** · `tally-fidelity-defects.md` D1 · *(merged: `iv-claims` #2 + #3)*
**† HALF (a) FIXED · half (b) STILL OPEN**

> **† 2026-08-15 — half (a) READ THE OPPOSITE OF THE CODE and is FIXED; half (b) stands verbatim.**
> **(a) FIXED by `f277318` ("Payment, Receipt and Contra open in Single Entry, as Tally ships them").** The quoted
> phrase *"AsVoucher, **the default** and the only mode on every non-Purchase/Sales type"* **no longer exists in
> the file.** The literal `_mode = VoucherEntryMode.AsVoucher;` moved `:96` → **`:100`** and is **no longer the
> opening mode**: its own doc at `:96-98` now says *"**This field initialiser is NOT the opening mode.** … The mode
> a screen actually OPENS in is seeded per voucher type — see `SeedOpeningMode`."* `SeedOpeningMode()` at
> **`:141-144`** is `if (CanBeSingleEntry) Mode = VoucherEntryMode.SingleEntry;`, called from the constructor at
> **`:1194`**. Its doc `:107-128` carries the GSTN citation this row asked for, **including the one apparent
> counter-example (GSTN line 330) recorded rather than buried** — which is the standard §5.3 asks for.
> **(b) STILL OPEN, and the exact wording below is still accurate.** `:93-94` *"the mode is transient screen state,
> **never persisted**"* is **unchanged**; `VoucherEntryMode` is declared in
> `src/Apex.Desktop/ViewModels/AccountingInvoiceLineViewModel.cs:21` and has **zero occurrences anywhere in
> `src/Apex.Ledger/`** — no company, voucher-type or settings field holds it, so `SeedOpeningMode` can only ever
> apply the hardcoded per-type rule, never a remembered one. The row's own analysis was right that these are two
> different concerns; only the first was built.
> **Citations corrected:** `:91` → the quoted text is **gone** · `:96` → **`:100`** · `:1176` `CanBeSingleEntry` →
> **`:1231`** · `:1184` `IsSingleEntry` → **`:1239`** · `:132` `ShowPlainDrCrGrid` → **`:180`**.
> `AccountingInvoiceLineViewModel.cs:12-13`, `:15` and `:23` are **unchanged and still uncited** — the three
> "(the default)" assertions this row objected to survive in the enum's own doc and should be reworded there.

| | |
|---|---|
| **What the customer experiences** | The **three highest-volume vouchers in the product open in the wrong layout every single time.** The operator presses Ctrl+H before every payment, receipt and contra, and on the grid they land on they must make two Dr/Cr side decisions Tally never asks for — where getting the side backwards **silently reverses** a cash or bank entry rather than failing. And the app forgets the choice the moment the screen closes, so on a 100-voucher day that is 100 extra keystrokes and 100 chances to start typing into the wrong grid. |
| **What we invented** | **(a)** `src/Apex.Desktop/ViewModels/VoucherEntryViewModel.cs:146` — "the classic Dr/Cr grid (…AsVoucher, **the default** and the only mode on every non-Purchase/Sales type)", enforced at `:96` by the unconditional literal `private VoucherEntryMode _mode = VoucherEntryMode.AsVoucher;`. Repeated uncited at `AccountingInvoiceLineViewModel.cs:15` and `:23`. Single Entry exists and works (`:1176` `CanBeSingleEntry`, `:1184` `IsSingleEntry`) but is reachable only by Ctrl+H. **(b)** `:93-94` — "the mode is transient screen state, **never persisted**", repeated at `AccountingInvoiceLineViewModel.cs:12-13`. `_mode` is an instance field on a per-voucher ViewModel with **no company/voucher-type backing store**. Neither claim carries a Tally citation. **[code]** |
| **What Tally does** | Records Payment/Receipt/Contra in **Single Entry** mode (one Account field plus a Particulars list, no Dr/Cr labels) unless the operator turns it off; double-entry is the opt-in. And it **remembers**: "when you switch a voucher to double-entry mode, this setting will be saved, and all future vouchers will open in double-entry mode by default". Ctrl+H is a preference change, not a per-voucher toggle. |
| **Citation** | **[corpus]** GSTN extracted lines 330/334 — the exercises instruct the reader to set "Use single entry mode for payment/receipt/contra vouchers? **NO**", which is only meaningful if the shipped state is Yes; BOOK pp.26-27, 29, 31-32 ("In Single Entry Mode Dr & Cr not Show"); SG p.76. **[web]** `help.tallysolutions.com/payments-and-receipts-tally/` — single entry as the mode for users not versed in Dr/Cr, plus the saved-setting sentence. |
| **How it got in** | Never questioned. "The default" was asserted in the enum's own XML doc and in the VM's doc, with a Tally reference attached to the **mechanism** (Ctrl+H Change Mode) but not to the **default** — which reads as sourced on a skim. On persistence, two different concerns were conflated: not persisting the mode *on the voucher* is correct (it is inferable from the posted legs at print/GSTR-1 time); not persisting it *as a preference* is the divergence. |
| **Fix** | Seed the mode per type instead of a single literal: `SingleEntry` when `CanBeSingleEntry` (Contra/Payment/Receipt), `AsVoucher` otherwise — `ShowPlainDrCrGrid` (`:132`) already stops the two grids co-rendering. Keep the mode off the posted voucher, but **persist the last-used mode as a per-company, per-base-type preference** and seed `_mode` from it. Reword `:91` and `:93-94` (and `AccountingInvoiceLineViewModel.cs:12-13,15,23`) with the GSTN and TallyHelp citations, distinguishing "never persisted on the voucher" from "remembered as a preference, as TallyPrime does". |

---

### IV-21 · ~~No Alt+H Multi-Masters — every ledger, group and stock item is created one form at a time~~ — **BUILT 2026-10-13, REMEDIATED 2026-10-16**
**MEDIUM** · Class **B** · Area **MST** · relates to `tally-fidelity-defects.md` D4

> 🔴 **2026-10-16 — THIS BANNER SAID "CLOSED IN CODE" WHILE THE ALTER VERB IT CLOSED ON CARRIED A
> DATA-INTEGRITY DEFECT. That was overstated closure and it is corrected here rather than quietly rewritten.**
> The wave-1 adversarial review of `claude/apex-bb-multimaster` found, and reproduced in three families, that a
> **REFUSED Multi Alter batch was not all-or-nothing**: the rows written before the refusing row stayed mutated
> in the live aggregate and **became durable on the next unrelated save**, so a ledger rename the operator was
> told had been refused reached disk — and a rename is resolved by id by every historical voucher. The class
> doc claimed all-or-nothing, which was true of the CREATE arm and false of the ALTER arm, and the catch block
> justified itself with "the in-memory aggregate is reloaded from disk by the caller's Escape/re-open", which
> was simply false (`CompanyStorage.Load` is reached only from company-open and company-unlock).
>
> **FIXED on the same branch**, by `Apex.Ledger.Services.MasterStateSnapshot`: both arms take a rollback point
> before the first write and restore it on any refusal, so a refused batch leaves the book exactly as it was —
> including `RecomputeNatureFor`'s nature cascade over descendants that were never rows of the batch. Proved by
> re-reading from SQLite after a later unrelated save, and by mutation: deleting the restore reddens five named
> tests in `MultiMasterAlterRollbackTests`. A pre-validation pass was rejected as the fix because it is
> *unsound* here — the cycle and same-category guards judge the state the book will be in once the OTHER rows
> of the batch are applied.
>
> ⚠️ **And the register's voice on this row is the "CLOSED IS NOT COMPLETE" paragraph below, not the green tick
> above it.** Three vendor-documented things are still absent (Employees / Employee Groups, Cost Categories,
> `Delete Multiple Unused Masters`), so **census row 2.12 stays PARTIAL**; the build closing IV-21's three-part
> verdict is not the same as the census cell being satisfied.

> 🟢 **BUILT 2026-10-13 (wave 1, track bb, branch `claude/apex-bb-multimaster`) — ALL THREE PARTS OF THE
> VERDICT, AND THE "Fix" ROW BELOW WAS FOLLOWED EXACTLY INCLUDING ITS OPENING-BALANCE COLUMN.** Measured at
> `origin/main` `bf9b1e6` BEFORE any code was written, because the † banner's own greps had gone stale twice:
> `MultiMasterKind` held **Ledger and AccountGroup only**; `grep -rniE "multi[- ]?alter" src/` returned **exactly
> one** hit and it was a grounding *comment* (`MultiMasterCreateViewModel.cs:104`); and the only `Key.H` arms in
> `MainWindow.axaml.cs` were the two `Ctrl+H` arms, so **Alt+H fell through and did nothing at all.**
>
> What now ships: **five families** (Ledger · Group · **Stock Item** · **Godown** · **Cost Centre**), **both
> vendor verbs** (Multi Create / Multi Alter), **Alt+H** bound on the Chart of Accounts, and the vendor's
> **Alt+B (Zero Opening Balance)** on the Multi Ledger Alteration screen. The Opening Balance column this row
> asked for had already shipped with PR #54 and now works on the ALTER verb too.
>
> 🔴 **THE CITATION IN THE TABLE BELOW IS INOPERATIVE AND IS KEPT ONLY TO SHOW WHAT IT WAS.** It reads
> **[corpus]** *SG p.66 / p.68 / p.69*, and ruling 14 (2026-09-04) struck the corpus — `tally/` is empty and was
> never git-tracked. **The verdict survived the source change rather than depending on it:** the vendor's own
> pages say the same thing and were opened BY CONTENT on 2026-10-13 —
> `help.tallysolutions.com/tally-prime/charts-of-accounts-tally/` for the chord, both verbs, the *"Under Group"*
> header defaulting to *"All Items"*, the *Name of Ledger / Under / Opening Balance* columns, the *Multi Ledger
> Alteration* screen and Alt+B; plus `stock-items-faq/`, `inventory-storage-using-godowns-locations-tally/` and
> `cost-centre-or-profit-centre-tally/` for the other three families. Each quote sits on `MultiMasterKind`.
>
> ⚠️ **CLOSED IS NOT COMPLETE, and the difference is written down rather than left to a reader.** Three things
> the vendor documents here are still absent: **Employees / Employee Groups** (attested, and **out of scope** by
> user rulings 29+30 — Area 7), **Cost Categories** (attested on the cost-centre page, left for a later slice
> rather than half-built), and 🔴 **`Delete Multiple Unused Masters` — a THIRD Multi Masters verb, found as a
> heading on the Chart of Accounts page during this slice, which has NO CENSUS ROW AT ALL and is owed one.**
> What this slice OWNS as divergences is filed as **`IV-85`…`IV-91` in §2G**, and `IV-85` is a finding against
> the census rather than against us: row 2.12's target of *"the vendor's **SIX** families"* has **no source**.

> **† 2026-08-15 — verdict STANDS; but the D4 cross-reference is now STALE.** "Alt+H", "MultiCreate",
> "Multi Create" and "Multi-Master" still return zero source hits, and `MainWindowViewModel.cs:1180` still emits
> one `Page` row per master. **However `tally-fidelity-defects.md` D4 (no Opening Balance field) was FIXED by
> `c8b44cf`** — `LedgerMasterViewModel.cs:1053-1054` now writes `OpeningBalance`/`OpeningIsDebit` from a real
> form control (`MainWindow.axaml:4379-4410`). **So the closing sentence "together with D4 … the initial setup is
> the worst-served workflow" now overstates by one row.** What survives of that pairing is the *bill-wise opening
> breakup* sub-screen (SG p.91 step 6), which is still absent.

| | |
|---|---|
| **What the customer experiences** | Opening a new set of books means keying a chart of accounts — **routinely 60–150 ledgers** — through 60–150 separate form screens, each with its own Under picker, instead of one grid. This is the very first thing a migrating accountant does, and it is the moment they decide whether the product is usable. Combined with the missing Opening Balance field (D4), **the initial setup is the worst-served workflow in the app**. |
| **What we invented** | "Alt+H", "MultiCreate", "Multi Create" and "Multi-Master" appear **zero times** anywhere in `src/`. Master creation is one screen per master (`BuildCreateColumn`, `src/Apex.Desktop/ViewModels/MainWindowViewModel.cs:1180-1256`); alteration is one row at a time from the Chart of Accounts. **[code]** |
| **What Tally does** | From Chart of Accounts → Ledgers (or Groups, or Stock Items), **Alt+H** opens Multi-Masters → Multi Create / Multi Alter: a grid where dozens of masters are keyed or edited in one pass, with a common "Under" group set once at the top. |
| **Citation** | **[corpus]** SG p.66 "Multiple Ledger Creation" — "Go To (Alt+G) → Chart of Accounts → Ledgers → Enter → Press Alt+H for Multi-Masters → Multi Create"; SG p.68 "Multiple Group Creation"; SG p.69 "Multiple Group Alteration", with the caveat "You cannot delete Groups and Ledgers from the Multiple Alteration screen". |
| **How it got in** | Never questioned — **no `plan.md` item covers multi-master entry**, and the single-master forms were built first and never revisited. |
| **Fix** | Add a Multi-Masters grid on Alt+H from the Chart of Accounts, initially for Ledgers and Groups (the two the corpus walks), with a header "Under" applying to all rows and a per-row override. The domain create paths already exist and are shared with the single forms — this is a **grid over them** — and it should carry the Opening Balance column D4 wants anyway. |

---

### IV-22 · Invoice round-off is hardcoded to nearest rupee with no method and no limit — and no production path ever switches it on
**MEDIUM** · Class **A** · Area **TAX** · FIX-F10

> **† 2026-08-15 — verdict STANDS, and the code now says so itself.** `GstService.cs:729`, `:226-233`, `:61` and
> `:610` are unchanged, and the only `applyInvoiceRoundOff: true` anywhere in the repo is in tests.
> `VoucherPrintProjector.cs:642-644` now states the defect outright: *"Zero for every voucher this app posts:
> nothing in `src/` ever posts a Round-Off leg."* Corroborated by `docs/full-clone-census.md:139`
> (*"No path posts a Round-Off leg at all"*). **Corrected:** `VoucherEntryViewModel.cs:3505` → **`:3664`** ·
> `:3638` → **`:3852`** · `:4070` → **`:4284`** · `VoucherPrintProjector.cs:344` (FIX-F10) → **`:338`**
> (also `:357`, `:567`, `:601`) · **`VoucherPrintProjector.cs:354` is no longer a call site at all** — the print
> path was moved onto the posted legs, so it no longer calls `ComputeInvoiceTax`. `PosBillingViewModel.cs:438`
> and `CreditDebitNoteService.cs:129` are unchanged and still omit the argument.

| | |
|---|---|
| **What the customer experiences** | A retailer who rounds every bill to the nearest ₹10 **cannot**. Taxable ₹1,235.60 + 18% = ₹1,458.01: TallyPrime with an Invoice Rounding ledger at Downward Rounding / limit 10 prints ₹1,450 and books ₹8.01 to Round Off; we print ₹1,458.01. Worse, **since no screen ever passes the flag we do not round at all** — a "Round Off" ledger appears in the customer's chart of accounts the day GST is enabled and never receives a single posting, which reads as a broken feature. |
| **What we invented** | `src/Apex.Ledger/Services/GstService.cs:729` `var rounded = Math.Round(grand, 0, MidpointRounding.AwayFromZero);` — Normal rounding, limit 1, not configurable. The "Round Off" ledger is auto-created under Indirect Expenses with **no ledger type and no rounding settings** (`:226-233`, name constant at `:61`). `applyInvoiceRoundOff` defaults to `false` (`:610`) with **no production call site passing `true`** — `VoucherPrintProjector.cs:354`, `PosBillingViewModel.cs:438`, `VoucherEntryViewModel.cs:3505`, `:3638`, `:4070` and `CreditDebitNoteService.cs:129` all omit the argument; `VoucherPrintProjector.cs:344` already records this as **FIX-F10**. **[code]** |
| **What Tally does** | Rounding is a property of a **ledger the operator adds to the invoice**: Type of Ledger = "Invoice Rounding", with a Rounding Method (Not Applicable / Downward / Normal / Upward) and a **Rounding Limit** that fixes the multiple — "if the invoice value is 125.60, the invoice value is rounded off to 125 (when the Rounding limit is set to 1)". |
| **Citation** | **[web]** `help.tallysolutions.com/round-off-invoice-and-ledger-values/` and `…/india-gst-expense-income-non-revenue-invoice-round-off-ledgers-tally/`. **[corpus]** the same three-way Downward/Normal/Upward vocabulary plus a Limit field appears for interest (BOOK p.118, lines 4280-4292) and for payroll pay heads (lines 11717-11720), confirming it is Tally's general rounding model. |
| **How it got in** | Half plan decision, half drift. `memory.md:392-395` records the judgment call "(b) Round-Off ledger auto-created under Indirect Expenses"; `memory.md:383` describes "optional invoice round-off nearest-rupee" — the nearest-rupee shape was chosen with **no Tally citation**, and the optional flag was then **never wired to a UI control**. |
| **Fix** | Model it as Tally does: add a `LedgerType` of `InvoiceRounding` with `RoundingMethod` and `RoundingLimit` on the Ledger master, and have `ComputeInvoiceTax` take the **resolved ledger** rather than a bool — rounding the grand total to the nearest multiple of the limit in the method's direction. Trigger it when such a ledger is on the voucher, which is Tally's gesture. This closes FIX-F10 at the same time. |

---

### IV-23 · Ageing buckets are ours, not Tally's, and there is no age-by-bill-date mode
**MEDIUM** · Class **C** · Area **RPT**

> **† 2026-08-15 — verdict STANDS.** `Outstandings.cs:85-92` (five hardcoded buckets, literals at `:87-91`),
> `:37-41` and `:50-52` are unchanged. **Corrected:** `AgeingOf` is declared at **`:213`**, not `:218` — `:218`
> is `var overdue = b.OverdueDays(asOf);`, which is the line that actually proves due-date-only ageing.

| | |
|---|---|
| **What the customer experiences** | An accountant who has always read a **four**-column ageing schedule gets **five** columns whose boundaries share nothing with Tally's — no column of ours maps onto any column of a Tally-shaped ageing statement, so the receivables note in the financials has to be rebuilt by hand. A bill dated 01-Apr with 30 credit days, viewed on 20-May, sits in Tally's 45-90 column under Ageing by Bill Date (49 days old) but in our "0-30 days" column (19 days overdue) — **two different provisioning bands for the same bill**. And a business that ages by bill date, the more common practice for provisioning, cannot do so at all. |
| **What we invented** | `src/Apex.Ledger/Reports/Outstandings.cs:85-92` fixes five buckets — "Not due", "0-30 days", "31-60 days", "61-90 days", "90+ days" — with **no configuration anywhere**. Bucketing is driven solely by `OverdueDays` (`:37-41`, `asOf − DueDate` floored at 0) via `AgeingOf` at `:218`, so **only due-date ageing exists**. **[code]** |
| **What Tally does** | The Ageing Analysis report ships default periods of **<45, 45-90, 90-180, >180** days, and the From/To values are operator-editable ("you can set the values to 0 to 15, 15 to 30, 30 to 45 and so on"). F6 Age-wise offers two **Methods of Ageing**: Ageing by Bill Date (the voucher entry date) and Ageing by Due Date. |
| **Citation** | **[web]** `help.tallysolutions.com/article/Tally.ERP9/Reports/MIS_Reports/Ageing_Analysis_Report.htm` (defaults and editable ranges); `help.tallysolutions.com/manage-receivables-outstanding-tally/` (the two Methods of Ageing). Corpus **silent**: 0 hits for "ageing"/"aging" as a receivables report. |
| **How it got in** | Never questioned. The field is even labelled honestly — the record's doc at `:50-52` calls them "simple ageing buckets" — but **no Tally default was looked up**, and the extra "Not due" bucket has no counterpart in Tally at all. |
| **Fix** | Make the bucket edges **data** on the report options (seeded to <45 / 45-90 / 90-180 / >180) and add an `AgeingMethod` of `ByBillDate | ByDueDate`, computing the age from `asOf − Date` or `asOf − DueDate` accordingly. Keep `OverdueDays` for the drill-down column. |

---

### IV-24 · Automatic numbering is `max+1` over the whole company: it leaves gaps (Tally's non-default option) and is not ordered by voucher date
**MEDIUM** · Class **C** · Area **ENT**

> **† 2026-08-15 — verdict STANDS; both primary citations were past or near the end of their files.**
> **Corrected:** `LedgerService.cs:171` → **`:153-160`** — *the file is only 162 lines, so `:171` never existed at
> HEAD* (`public int NextNumber(Guid voucherTypeId)` at `:154`, `return max + 1;` at `:160`) ·
> `InventoryPostingService.cs:127` → **`:148-155`** · `plan.md:624` → **`plan.md:690-691`**. Both `NextNumber`
> bodies are still duplicate implementations taking a plain max over `Number` with no date term.
>
> **†† 2026-08-17 (Phase 10.11 S4) — THE 2026-08-15 CORRECTION'S OWN LINE NUMBERS HAVE NOW MOVED, and the
> sentence above about the file's length is no longer true of HEAD.** S4 amended `LedgerService`'s doc comments —
> `Delete` documented itself as *"may leave a gap in numbering"*, which describes the mid-sequence case and
> silently missed the number-REUSE case this row is about — so the file grew from **162 to 177 lines**.
> **Consequences, recorded rather than left to drift:** `NextNumber` is now at `LedgerService.cs` **line 169**
> (`return max + 1;` at **line 175**), so this row's live citations below were re-pointed from `:153-160` to
> `:169-175`. And `:171` — quoted above only in order to be condemned as past-EOF — **now resolves**, to
> `var max = 0;` inside that same method; it is still the wrong citation for what the 2026-08-15 note was
> correcting, but it is no longer a DANGLING one, so its exemption in
> `DocumentCodeAgreementTests.HistoricalCitationAllowList` was deleted (that list may only shrink, and the test
> itself flagged the entry as stale). **The original claim is still quoted verbatim above and nothing was
> rewritten** — this note is the correction beside it.
>
> **The verdict is UNCHANGED and S4 did not close this row.** S4 built the guard that bounds the damage
> (`MasterDeletionRules` refuses Delete on a filed statutory document and offers Cancel), **not** the fix this row
> asks for. Both `NextNumber` bodies are still duplicate plain-max implementations with no date term, there is
> still no Renumber / Retain toggle, and gap-on-delete still stands. **What S4 DID settle, as an explicit user
> decision (D-3), is that deleting the highest-numbered NON-filed voucher REUSES its number, and that this is
> accepted behaviour rather than a defect** — pinned by
> `MasterDeletionRulesTests.Deleting_the_highest_NON_FILED_number_REUSES_it_which_is_accepted_behaviour_under_D3`.
> Building the numbering floor named in the Fix row is what would change it.

| | |
|---|---|
| **What the customer experiences** | The sales register develops **holes the operator cannot close**, and a GST officer or auditor reading a series that jumps 44, 45, 47 asks where invoice 46 went — every time, for the life of the book. Separately, an accountant who keys Friday's invoices on Monday and then a back-dated Thursday one gets **invoice 51 dated before invoice 50**; the sales register sorted by number is not in date order, which is exactly what a serial number is for. |
| **What we invented** | `LedgerService.NextNumber` (`src/Apex.Ledger/Services/LedgerService.cs:169-175`) — and its twin `InventoryPostingService.NextNumber` (`src/Apex.Ledger/Services/InventoryPostingService.cs:148-155`) — returns the maximum existing `Number` for the type plus one, scanning all vouchers with **no date scoping and no renumbering**. `plan.md:624` records the consequence as settled and unremarkable: "the Renumber / Retain delete-behaviour toggle (today's only behaviour — Cancel keeps the number, Delete leaves a gap — is retained)", **without noting that gap-on-delete is Tally's non-default choice**. **[code]** |
| **What Tally does** | Under Automatic, offers two sub-options and **defaults to Renumber Vouchers**: deleting voucher 2 from the sequence 1,2,3 results in 1,2. "Retain Original Voucher No." — which preserves the gap, leaving 1,3 — is the **opt-in** alternative. The same pair is offered under Multi-User Auto. |
| **Citation** | **[web]** `help.tallysolutions.com/use-voucher-numbering-methods/` — "Renumber Vouchers (default) … results in 1,2"; "Retain Original Voucher No. (preserves gaps) … leaves 1,3". The **date-ordering half is inferred** from the renumbering semantics, not separately quoted (§6 U-10). |
| **How it got in** | An orchestrator/plan ruling at `plan.md:624` that framed the existing implementation as a **deferral of a toggle** rather than as a choice between two Tally behaviours. Nobody recorded which side Tally defaults to, so the app's incidental behaviour became the shipped policy by omission. |
| **Fix** | Add the Renumber / Retain Original toggle to the voucher type with **Renumber as the default**, and make Automatic sequence by (voucher date, entry order) rather than by `max`. **Both engines must change together** — `LedgerService.cs:169-175` and `InventoryPostingService.cs:148-155` are duplicate implementations and have already been a source of drift. Lock it with a test that deletes a middle voucher and asserts contiguity, and one that back-dates an insert and asserts the numbers follow the dates. |

---

### IV-25 · Apex ships three of TallyPrime's five numbering methods — and D23's "unverified premise" is now verified
**MEDIUM** · Class **B** · Area **ENT** · `tally-gap-decisions.md` D23

> **† 2026-08-15 — verdict STANDS, and the Fix's FIRST action is still outstanding.** `NumberingMethod.cs` still
> declares exactly three members and `AutomaticManualOverride` appears nowhere in `src/`. **The Fix says "Record
> the verification in `memory.md` and close D23" — that has not happened:** `D23` still appears in exactly one
> file, `docs/tally-gap-decisions.md`, and `memory.md` has no D23 entry. **Corrected:** `NumberingMethod.cs:8` →
> **`:9`** (`:8` is the doc line; the members are `:9`, `:12`, `:15`) · `plan.md:625` → **`plan.md:689`** (cited
> twice in this row) · `LedgerService.cs:48` → **`:51`** · `InventoryPostingService.cs:53` → **`:91`**.
> `docs/tally-gap-decisions.md:562` and the `[UNCITED]` flag at `:563-564` are unchanged.

| | |
|---|---|
| **What the customer experiences** | The one mode a real billing desk asks for — **number my invoices automatically, but let me type over this one and carry on** — does not exist. Today the only escape is to switch the entire voucher type to Manual (itself unreachable, IV-13), so a single out-of-band number costs the whole series its automation. Multi-User Auto's absence matters only when Apex becomes multi-user. |
| **What we invented** | `src/Apex.Ledger/Domain/NumberingMethod.cs` declares exactly three members — Automatic, Manual, None. `plan.md:625` deferred "the **5-method** `NumberingMethod` extension" — asserting the number five with no citation. `docs/tally-gap-decisions.md:562` (D23, 2026-08-01) correctly refused that assertion, flagging it `[UNCITED]` and recommending option A: verify before deciding. **That verification has now been run, and the plan's uncited claim was right.** **[code]** |
| **What Tally does** | Five methods: **Automatic** (with Renumber / Retain sub-options), **Automatic (Manual Override)**, **Manual**, **Multi-User Auto** (displays "1\<Auto\>" per user and resolves on save), and **None**. Automatic (Manual Override) automates the number while letting you override a specific voucher, with the next number prefilling from the override. |
| **Citation** | **[web]** `help.tallysolutions.com/use-voucher-numbering-methods/` — all five enumerated with behaviour. **[corpus]** names only "Automatic" (SG line 6057; BOOK line 5455; TB2 lines 1885, 1894) and "Use advanced configuration: Yes" (SG line 6058) — consistent with, but not enumerating, the five. |
| **How it got in** | `plan.md:625` asserted the five-method fact from memory and deferred acting on it; the 2026-08-01 audit correctly downgraded it to an unverified premise. **The gap is not a wrong decision — it is a verification task that was queued (D23 option A) and never run.** |
| **Fix** | **Record the verification in `memory.md` and close D23 as "premise confirmed".** Then add `AutomaticManualOverride` to `NumberingMethod`, with the engine branch at `LedgerService.cs:48` / `InventoryPostingService.cs:53` treating it as Automatic unless the voucher already carries an operator-supplied number, and the next seed taken from `max+1` of the resulting numbers (what "prefills as 22" means). **Depends on IV-13** — schedule after it. Defer Multi-User Auto; it is meaningless single-user. |

---

### IV-26 · "Predefined groups cannot be renamed" is derived from a citation that only says they cannot be DELETED
**MEDIUM** · Class **C** · Area **MST**

> **† 2026-08-15 — verdict STANDS; every citation exact, zero drift.** `MasterAlterationRules.cs:211-213` (the
> citation-to-conclusion gap, verbatim), the rename throw `:221-223`, the re-parent block `:225-227` and
> `GroupService.cs:96` are all unchanged, and `AlterGroup` (`:89`) is still the only caller. The rename throw is
> still guarded only by `if (!group.IsPredefined) return;` at `:218`.

| | |
|---|---|
| **What the customer experiences** | A firm migrating from Tally that **renamed a reserved group** — "Sundry Debtors" → "Customers", "Sundry Creditors" → "Suppliers" is common practice — cannot reproduce its own chart of accounts here, and (because the same guard sits on the Alter path an import ultimately drives) cannot carry those books across without hand-editing every report heading it expected to see. |
| **What we invented** | `src/Apex.Ledger/Services/MasterAlterationRules.cs:211-213` — "Tally ships 28 reserved groups; **the catalogue states they cannot be deleted**, and re-parenting one would move a whole primary head … A predefined group may not be **renamed** or re-parented". **The cited fact (no deletion) does not support the rule implemented**, a hard block on rename at `:221-223` plus re-parenting at `:225-227`. `GroupService.AlterGroup` (`:96`) is the only caller, so the Alter screen refuses outright. **[code]** |
| **What Tally does** | Predefined group names **are alterable**; TallyPrime only advises against it: "You are recommended not to alter the predefined group names, as this may lead to incorrect ledger classification." **Deletion** is what it actually forbids. |
| **Citation** | **[web]** `help.tallysolutions.com/tally-prime/masters-tally/groups-in-tallyprime/` — the alteration recommendation and the deletion restriction. **[corpus]** corroborates deletion only: SG p.69 (line 2130) lists predefined groups among what cannot be deleted. The corpus is **silent on renaming**. |
| **How it got in** | **A citation-to-conclusion gap inside the comment itself**: a real, sourced fact about deletion was used to license a different, unsourced rule about renaming, and the sentence structure makes the second look sourced by the first. |
| **Fix** | Split the guard: **keep** the re-parent block (justified — it would move a Balance-Sheet head), **keep** any delete block, and **downgrade the rename block to a confirmation/warning** carrying TallyPrime's own wording. Correct the comment to cite deletion for deletion and the alteration recommendation for renaming. (Note the 28-group count itself is corpus-confirmed and correct — only the conclusion drawn from it is not.) |

---

### IV-27 · "Accept? Yes/No" exists on masters only — every voucher saves silently on Enter
**MEDIUM** · Class **C** · Area **ENT**

> **† 2026-08-15 — verdict STANDS; every one of the four our-side citations drifted.** The "~24 master screens,
> zero voucher screens" count was re-counted and is exactly right. **Corrected:** `IsMasterAcceptScreen`
> `:4873-4885` → **`:4882-4891`** · the prompt text `:4899` → **`:4908`** · the WI-11 arm
> `MainWindow.axaml.cs:808-811` → **`:892-895`** · the Enter fall-through `:815-818` → **`:899-902`** ·
> the status-bar overlay `MainWindow.axaml:16991-16995` → **`:16987`/`:16991`** ·
> `docs/voucher-entry-specification.md:96` → **`:93`**.

| | |
|---|---|
| **What the customer experiences** | The one screen where a Tally operator expects a last look before committing — **the voucher, which moves money** — commits silently on Enter, while the ledger master they barely care about stops and asks. The asymmetry teaches them to distrust Enter everywhere, which is corrosive in a product whose entire entry model is Enter-through-the-fields. |
| **What we invented** | `IsMasterAcceptScreen` (`src/Apex.Desktop/ViewModels/MainWindowViewModel.cs:4873-4885`) enumerates ~24 **master** screens; no voucher-entry screen is in the list. The WI-11 confirmation arm (`MainWindow.axaml.cs:808-811`) never fires on a voucher and Enter falls through to `ActivateSelected()` (`:815-818`), which saves outright. The prompt itself is also a letter-key question — "Accept Ledger? (Y/N)" (`:4899`) — painted over the status bar (`MainWindow.axaml:16991-16995`), not a Yes/No field on the form. **[code]** |
| **What Tally does** | The terminal **Accept** field is on vouchers as well as masters, and it is a two-option field defaulting to Yes, taken with Enter (or bypassed with Ctrl+A). Every corpus voucher walkthrough ends on it. |
| **Citation** | **[corpus]** SG p.77 step 4 (Contra) — "Accept the screen or press Ctrl+A to save the voucher" — with the identical closing step for Payment, Receipt, Journal, Purchase, Sales, Debit Note and Credit Note across SG pp.77-84 (extracted lines 2304, 2347, 2369, 2388, 2419, 2440, 2459, 2481, 2501, 2526, 2600). Master side for contrast: SG p.74. |
| **How it got in** | `docs/voucher-entry-specification.md:96` correctly recorded "No `Accept? Yes/No` confirmation prompt" as a gap; **WI-11 then implemented it for master screens only** and that spec line was never revisited, so the register still reads as if the gap were whole. |
| **Fix** | Extend the WI-11 prompt to the voucher-entry screens — the mechanism already yields correctly to Ctrl+A and to an open dropdown, so this is a **list change plus tests** — and render it as a Yes/No field at the foot of the form with Yes preselected, so Enter accepts and N/Escape returns to the screen. |

---

### IV-28 · Three TallyPrime report keys are squatted by unrelated screens, all bound app-wide
**MEDIUM** · Class **C** · Area **ENT** · *(Ctrl+B, the fourth, is IV-5 — **† now FIXED and unbound**)*

> **† 2026-08-15 — verdict STANDS; all three bindings intact, all three line numbers drifted.** Commit `6a28d15`
> did **not** touch these arms (its hunks are the accept-prompt block and `CanQuickJump`); the +41/+59 shift comes
> from that block plus the Ctrl+B reservation added by `f2abdbb`. All three are still `e.Handled = true; return;`
> with **no `CurrentScreen`/`IsReportContext` scoping** — the only gates are `GstEnabled` and `!IsTyping(e)`.
> `:426-432` in particular still fires Ctrl+F from **any** screen, which is the sub-claim this row calls "the
> subtle one". **Corrected:** Ctrl+R `:290-297` → **`:331-338`** · Alt+R `:356-362` → **`:415-421`** ·
> Ctrl+F `:367-373` → **`:426-432`**.

| | |
|---|---|
| **What the customer experiences** | An operator tidying a Trial Balance presses **Ctrl+R to hide a line and is thrown into a GST rate-maintenance screen**, losing their place in the report. Because the bindings are global and consume the key, **none of the TallyPrime meanings can ever be added later** without first unpicking these — so this is not only a today problem. |
| **What we invented** | `src/Apex.Desktop/Views/MainWindow.axaml.cs` binds, each with `e.Handled = true; return;`: **Ctrl+R** → GST Rate Setup (`:290-297`), **Alt+R** → Challan Reconciliation (`:356-362`), **Ctrl+F** → TDS Stat Payment (`:367-373`). **[code]** |
| **What Tally does** | **Ctrl+R** removes a line entry from a report; **Alt+R** retrieves the narration for the same party from the previous voucher entry; **Ctrl+F** filters data in a report — and opens Stat Payment **only on a Payment voucher**. |
| **Citation** | **[web]** `help.tallysolutions.com/keyboard-shortcuts-tally-prime/` — "Ctrl+R — To remove a line entry from a report"; "Alt+R — To retrieve Narration for the same party from the previous voucher entry"; "Ctrl+F — To filter data in a report — Right button". **[corpus]** BOOK pp.431-432 (Ctrl+R against "To remove an entry from a report"); SHORTKEY item 37 (corroboration only). |
| **How it got in** | Each accelerator was chosen slice-by-slice from **the first letter of its own feature** (Rate, Reconciliation, Filing) with no check against a TallyPrime key map. **Ctrl+F is the subtle one**: the key *is* right for Stat Payment, but TallyPrime scopes it to the Payment voucher and we fire it from anywhere. |
| **Fix** | Scope each binding to the screen it belongs to — Ctrl+F only on a Payment voucher; move Alt+R and Ctrl+R to unclaimed keys — and reserve Ctrl+B, Ctrl+R, Alt+R and Ctrl+F for their TallyPrime meanings. **A single key-map table checked against `help.tallysolutions.com` would prevent the next one**; build it as part of this fix. |

---

### IV-29 · The Gateway's sections and vocabulary are ours, not Tally's — and "Alter" is not on it
**MEDIUM** · Class **C** · Area **ENT**

> **†† 2026-08-17 — THE PRESCRIBED FIX WAS PARTLY APPLIED, AND EVERY CITATION IN THIS ENTRY WAS RE-ANCHORED.**
> W0-2b (the company profile screen) first added a **new "Company" section ABOVE Masters** carrying an "Alter
> Company" row — i.e. it grew one more section per phase, put it ahead of Masters, and put a company verb on a
> Gateway row: three moves in the direction this entry says is wrong, and it moved the Gateway's default
> keyboard highlight off Masters → Create for every entry into the screen. **That was corrected to this
> entry's own prescribed fix:** `BuildRootColumn` now reads Masters (Create, **Alter Company**, Chart of
> Accounts), the section list is back to five, and the opening highlight is back on Create.
> **What that does NOT close, and the row stays open for it:** the shipped row alters the **company**, whereas
> TallyPrime's Masters → **Alter** is a *master*-alteration submenu (SG p.67/69/73 — Alter → Ledger / Group /
> Voucher Type). The door to the alteration FORMS is still only "press Enter on a Chart of Accounts row". The
> rest of the Fix below — collapse the report groups behind "Display More Reports", move Banking to Utilities,
> reach F11 by the key — is untouched.
>
> **Citations re-anchored 2026-08-17** (the slice moved this method by ~135 lines and every line-number in this
> entry, including the 2026-08-15 block below, had drifted): `BuildRootColumn` **`:1047-1126`** *(was
> `:912-978`)* · F11 as a menu row **`:1074`** *(was `:926`)* · "Statements" / "Statements of Accounts"
> adjacent at **`:1091-1092`** *(was `:943-944`)* · the Reports section's 3 direct pages **`:1087-1089`** *(was
> `:939-941`)* and its 8 `▸` groups **`:1090-1095`**, **`:1101`**, **`:1112`** *(was `:942-947`, `:953`,
> `:964`)* · the "deliberate promotion" comment **`:1114-1118`** *(was `:966-970`)* · the `IsAltering`
> machinery **`:6013-6046`** *(was `:5846-5881`)*.
>
> **† 2026-08-15 — verdict STANDS; one count loose, two citations drifted.** *(Kept as the dated record it is;
> the line numbers in it are superseded by the block above.)* `BuildRootColumn` was unchanged and contained
> **no "Alter" row**; F11 was a menu row; "Statements" and "Statements of Accounts" sat adjacent.
> **Corrected:** *"Reports (ten sub-groups)"* → the Reports section carries **11 rows** — 3 direct pages plus
> **8** `▸` groups (the last two conditional) · the "deliberate promotion" comment `:6806-6812` → its
> 2026-08-15 value `:966-970` · the `IsAltering` machinery `:5804-5842` → its 2026-08-15 value `:5846-5881`.

| | |
|---|---|
| **What the customer experiences** | The first screen the operator ever sees is **not the one screen they know by heart**, so every printed instruction they own fails at the first step: "Gateway of Tally → Alter → Ledger" and "GOT → Display More Reports → Account Books → Sale Register" both dead-end because neither entry exists. Alteration in particular is only reachable by knowing to press Enter on a Chart of Accounts row — a route the corpus never teaches. |
| **What we invented** | `BuildRootColumn` (`src/Apex.Desktop/ViewModels/MainWindowViewModel.cs:1047-1126`) ships: Masters (Create, **Alter Company** — added 2026-08-17, see the †† block — Chart of Accounts) · **Statutory** (GST & Taxation F11, GST Rate Setup) · Transactions (Vouchers, Banking, Day Book) · Reports (11 rows) · **Data** (Backup/Restore) · "Quit — Change Company". The only "Alter" item is the **company** one; there is still no door to the MASTER alteration forms, which are reachable only by pressing Enter on a Chart of Accounts row. "Statements" and "Statements of Accounts" sit side by side as two different things; F11 Company Features is a Gateway **row** rather than a key. **[code]** |
| **What Tally does** | Gateway of Tally is Masters (Create, **Alter**, Chart of Accounts) · Transactions (Vouchers, Day Book) · Utilities (Banking) · Reports, where everything beyond the headline statements sits behind **one door, "Display More Reports"**. F11 opens Company Features from the top menu, not from a Gateway row. |
| **Citation** | **[corpus]** SG p.73 — "One can also go to Gateway of Tally → **Alter** → Voucher Type"; SG pp.67/69 — "Gateway of Tally → Alter → Ledger" / "→ Alter → Group". BOOK pp.28-33 route every register through "GOT > **Display More Reports** > Account Books > …" (extracted lines 1162, 1236, 1309, 1499, 1676, 1735). **[web]** "F11 — To open Company Features screen — Top menu". **Scope note:** the corpus proves "Display More Reports" is the single door; it does **not** prove the exact contents of TallyPrime's "Statements of Accounts" submenu (§6 U-16). |
| **How it got in** | The menu **grew a section per phase** rather than being laid out once from the reference product: Statutory arrived with Phase 4 GST, Data as the R-7 backup carve-out (the comment at `:1114-1118` explains the deliberate promotion), Statements with RQ-5. **W0-2b nearly added a seventh the same way** — a "Company" section above Masters — which is why this entry is now cited from the code that places the row (`MainWindowViewModel.cs:1047-1067`) and not only from the register. |
| **Fix** | Restore the reference shape: add **"Alter"** to Masters as the door to the alteration forms (the `IsAltering` machinery at `:6013-6046` already exists and only needs a picker in front of it) — **partly done 2026-08-17: a Masters row exists, but it alters the COMPANY, not a master, so the master-alteration door is still owed** — collapse the report groups behind a single **"Display More Reports"**, move Banking to a Utilities section, and reach F11 by the key rather than by a Gateway row. |

---

### IV-30 · The red bare-letter hotkeys are auto-assigned by row position, against the audit's own recommendation
**MEDIUM** · Class **C** · Area **ENT** · WI-9 / R7

> **† 2026-08-15 — verdict STANDS and, unusually, EVERY citation is still exact** (`GatewayColumn.cs:381`, `:379`,
> `:383`; `MainWindow.axaml:365`; `MainWindowViewModel.cs:784`; `docs/ca-audit-backlog.md:2425`, `:2216-2227`,
> `:2418-2423`). The walk at `GatewayColumn.cs:392-406` is still position-dependent. **One correction:** the row
> quotes *"Until answered, the fidelity target is an assumption"* as being at `ca-audit-backlog.md:2418`; that
> sentence is **not** on that line — `:2418` reads *"**For the CA / A14 (🟡 R7 — currently UNVERIFIED; needs a real
> TallyPrime build or official Tally help):**"*, with the three questions at `:2419-2422`. A mis-quotation, not a
> false claim about the code.

| | |
|---|---|
| **What the customer experiences** | **Muscle memory does not survive.** Because the letter depends on position, adding a menu row — or an F11 toggle that reveals one — silently re-letters every row below it, so the key that opened Balance Sheet last week opens something else this week. The greedy rule also produces letters no one would choose: the second row starting with a claimed letter gets an **interior** character highlighted, so the operator is asked to notice the "a" in "B**a**nking". For a keyboard-first accounting app, an unstable accelerator is worse than none. |
| **What we invented** | `GatewayColumn.AssignHotKeys` (`src/Apex.Desktop/ViewModels/GatewayColumn.cs:381`) walks `Items` **in order** and gives each row the first letter of its label not already claimed, seeded from `ReservedLetters = { 'O', 'Y' }` (`:379`); the chosen index is painted `#C62828` bold (`MainWindow.axaml:365`). The letters are a function of row **order**, recomputed on every column build (`MainWindowViewModel.cs:784`). `docs/ca-audit-backlog.md:2425` recommended the opposite: "**Authored letters** (stable, hand-picked — **recommended**) or auto-assigned (reshuffles when an F11 feature toggles)". **[code]** |
| **What Tally does** | **UNVERIFIED, and honestly so.** The official shortcuts page documents F-key, Alt and Ctrl combinations only and does not mention selecting a menu item by typing a bare letter. That is **silence, not a denial** — the corpus is exam material and the shortcut reference is not a menu-rendering spec. What remains unknown is the activation gesture, the colour, and above all whether Tally's designated letters are **stable per menu**. |
| **Citation** | **[web]** `help.tallysolutions.com/tally-prime/keyboard-shortcuts/keyboard-shortcuts-tally-prime/` — F/Alt/Ctrl only. **[corpus]** zero hits across all ten PDFs for red-letter / menu-letter terms, re-run at `docs/ca-audit-backlog.md:2216-2227`. **This row is scoped to what our own code proves without any Tally fact: the letters are order-dependent and therefore unstable.** |
| **How it got in** | A **user-specified** requirement (the CA reported it as a real gap) built **before the R7 verification it was conditioned on** — `docs/ca-audit-backlog.md:2418-2423` lists three open questions under "Until answered, the fidelity target is an assumption." Implementation question 7 (authored vs auto) was answered by the implementer in favour of auto, and **no record of that choice or its reasoning exists in `plan.md` or `memory.md`**. |
| **Fix** | Move the letters into an **authored table keyed by menu path**, so a row's accelerator is a property of the row and not of its neighbours; keep `AssignHotKeys` only as a fallback for uncovered rows. Then close the R7 questions by observing a real TallyPrime — bare vs Alt, the actual colour, the collision rule — and record the answer in `docs/tally-feature-catalog.md` §21. **Note the cross-point conflict already flagged:** WI-2/KB-3 wants a typed letter to *filter* a data-driven column, which is why `AssignHotKeys` returns early for `DataDriven` (`:383`). |

---

### IV-31 · The right button bar paints seven non-keys in the accelerator colour
**MEDIUM** · Class **C** · Area **ENT**

> **† 2026-08-15 — verdict STANDS; all seven badges survive, and every line number drifted.** They are now at
> `"Scn"` `:6795` · `"Outs"` `:6802` · `"BRS"` `:6803` · `"Imp"` `:6804` · `"Int"` `:6806` · `"SS"` `:6807` ·
> `"SMTP"` `:6817`. **Corrected:** `BuildButtonBar` `:6750-6772` → **`:6742-6827`** · the "Outs" comment
> `:6753-6755` → **`:6799-6801`** · the red-bold template `MainWindow.axaml:16956-16959` → **`:16953-16956`** ·
> `plan.md` NFR-2 `:94-95` → **`plan.md:115`**. **Uncredited improvement:** `f2abdbb` removed an **eighth**
> offender — `:6796-6798` now reads *"there is deliberately NO 'Ctrl+B' row here … leaving the badge would paint a
> red accelerator for a key that fires nothing, which is register defect IV-31."* So "seven" is correct at HEAD,
> but it was eight when this row was written.

| | |
|---|---|
| **What the customer experiences** | A keyboard-only operator — which is what a Tally operator is — reads **seven red badges as keys, presses them, and nothing happens**. Those seven features (Scenarios, Outstandings, Bank Recon, Import Statement, Interest, Stock Summary, SMTP) are **mouse-only** in a product whose whole premise is that the mouse is optional. |
| **What we invented** | `BuildButtonBar` (`src/Apex.Desktop/ViewModels/MainWindowViewModel.cs:6736-6758`) adds bar items whose `Key` is an invented badge rather than a keystroke — "Scn", "Outs", "BRS", "Imp", "Int", "SS", "SMTP" — and the template renders `Key` in bold AlertRed exactly like a real accelerator (`MainWindow.axaml:16956-16959`). The comment at `:6753-6755` says so outright: "Outs" is used "so the Outstandings quick-button uses a non-key mnemonic badge and is reached by click, never by a colliding 'O' keystroke". **[code]** |
| **What Tally does** | The right button bar **is a key legend**: every button carries the keystroke that fires it, and the red character is the key you press. There are no mouse-only buttons on it. |
| **Citation** | **[web]** `help.tallysolutions.com/keyboard-shortcuts-tally-prime/` tabulates every shortcut against where it appears ("Right button" / "Bottom bar" / "Top menu") — the bar is populated **by shortcuts**, not by labels. Our own `plan.md` NFR-2 (`:94-95`) requires "every catalogued action reachable by its documented shortcut without a mouse". |
| **How it got in** | A real collision (bare **O** was already Import on the Gateway) was resolved by **inventing a badge** rather than by choosing a free accelerator, and the pattern then spread to six more entries. |
| **Fix** | Give each of the seven a real, unclaimed accelerator and print that in the red slot; where genuinely no key is free, move the entry into the Gateway cascade rather than showing a red badge that is not a key. **Add a test that every `ButtonBarItem.Key` resolves to a handled keystroke.** |

---

### IV-32 · The report-line gestures a Tally user works a report with are all absent
**LOW** · Class **C** · Area **ENT**

> **† 2026-08-15 — verdict STANDS, absence re-confirmed by direct search.** Zero hits across all `*.cs`/`*.axaml`
> in `src/` for `Key.D2`, `Key.NumPad2`, `Alt+2`, `Key.U`, `Ctrl+U`, `Alt+U`, `Ctrl+N`; the only `Key.N` arms are
> `MainWindow.axaml.cs:322`, `:324` and `:367` (Alt+N Auto Columns), none of them Ctrl+N. No calculator UI exists.
> The Ctrl+R dependency still holds — it is claimed by `MainWindow.axaml.cs:331-338` (IV-28). **Corrected:** the
> index pointer `MainWindow.axaml.cs:875` is now `case Key.Enter …`; use **`:182`**, the head of the dispatcher —
> this was always a pointer into the key handler, not a positive citation.

| | |
|---|---|
| **What the customer experiences** | Keying a month of near-identical vouchers — the common case in a trading business — means typing each one from scratch, because **Alt+2 (duplicate the row you are standing on) does not exist**. Narrowing a cluttered report by removing lines, and getting them back, are habits that simply produce nothing here; so is reaching for the calculator without leaving the amount field. |
| **What we invented** | None of **Alt+2, Ctrl+U, Alt+U, Ctrl+N** appears anywhere in `src/`, and Ctrl+R is bound elsewhere (IV-28). The report screens therefore offer no way to duplicate a voucher from a row, remove a line from the view, restore removed lines, or open a calculator. **[code]** |
| **What Tally does** | On a report: **Alt+2** creates an entry by duplicating a voucher; **Ctrl+R** removes a line entry; **Ctrl+U** restores the last hidden line and **Alt+U** restores all of them; **Ctrl+N** opens the calculator panel (**Alt+C** opens it from an Amount field). |
| **Citation** | **[web]** `help.tallysolutions.com/keyboard-shortcuts-tally-prime/` — all four. **[corpus]** BOOK pp.431-432 shortcut table carries the same four; SHORTKEY items 36, 37, 49 (corroboration only). **Note** BOOK's extracted table is column-misaligned; each pairing was cross-checked against the web page before assertion, and ambiguous rows were dropped (§6 U-18). |
| **How it got in** | Never questioned; **no `plan.md` item covers report-line manipulation**, and the Day Book's Alt+A "Add Voucher" picker (WI-12) was built without its Alt+2 sibling. |
| **Fix** | Add these where the Day Book Alt+A picker already lives: **Alt+2** duplicating the highlighted voucher into a pre-filled entry screen, and **Ctrl+R / Ctrl+U / Alt+U** as a view-only removed-line stack on `ReportsViewModel`. The calculator (Ctrl+N, and Alt+C from an Amount field) is independent and small. Depends on IV-28 freeing Ctrl+R. |

---

### IV-33 · An Appropriate-by-Value additional-cost pool silently becomes a by-quantity spread when no destination line carries a rate
**LOW** · Class **A** · Area **VAL**

> **† 2026-08-15 — verdict STANDS, citations essentially exact.** `AdditionalCostApportionment.cs:217-221`,
> `:173-176` and `:66-77` are unchanged; `:220` still silently swaps the basis with nothing surfaced to the
> caller. **Corrected:** the uncited-rationale comment block runs **`:212-216`**, not `:213-217` (`:217` is the
> first code line).

| | |
|---|---|
| **What the customer experiences** | A stock journal moves 10 units of item A and 90 of item B with no rates on either destination line, carrying ₹1,000 of freight on a ledger set to **Appropriate by Value**. We load A with ₹100 and B with ₹900 — **a quantity spread** — while the ledger, the screen and the report all say the cost was apportioned by value. The customer's landed cost per unit is defensible arithmetic **under a method he did not choose**, and there is nothing on screen to tell him the method was swapped. |
| **What we invented** | `src/Apex.Ledger/Services/AdditionalCostApportionment.cs:217-221` — if every destination allocation is rateless, `valueBasis` is swapped to `qtyWeights`. The doc at `:173-176` names it a "Money-conservation guard" so the pool "falls back to a by-quantity spread rather than vanishing". The largest-remainder paisa distribution with an ascending-index tie-break (`:66-77`) is likewise ours. **[code]** |
| **What Tally does** | Exposes exactly **two** apportionment methods on the expense ledger's Method of Appropriation — by quantity and by value — and describes additional cost on a transfer as an accounting of the cost incurred in moving the goods. **No fallback between the two methods, and no paisa-allocation rule, is published.** |
| **Citation** | **[corpus]** BOOK extracted lines 2904-2905 — "Additional Cost/Expenses involved in the Transfer of goods: You can also account the additional cost incurred in connection of transfer of materials from one location to another" — states the feature but no apportionment arithmetic. Tally's behaviour when the by-value basis is zero: **UNVERIFIED** (§6 U-5). |
| **How it got in** | **An uncited engineering invariant (Σ shares == pool) elevated to a business rule.** The rationale is written into the code at `:213-217` with no source, and the same discipline visible in IV-14 is visible here: an internal conservation property was preferred over the published method. |
| **Fix** | **Do not swap the method.** Either surface the condition as a warning and leave the by-value pool unallocated (Tally's own model is post-entry correction), or require a rate on the destination line when a by-value additional cost is present. Whichever is chosen, **the report must never label a quantity spread as a value apportionment.** Confirm Tally's behaviour on a rateless-destination transfer before implementing. |

---

### IV-34 · Ctrl+F7 = Physical Stock is attributed to "TallyPrime's official keyboard-shortcut reference" with no locator
**LOW** · Class **C** · Area **ENT** · `tally-gap-decisions.md` X1 / GAP-4

> **† 2026-08-15 — verdict STANDS; the Fix has NOT been performed.** `SeedVoucherTypes.cs:33-34` still presents
> the quotation with a *description* rather than a locator — no URL, page or retrieval date anywhere in `:33-40` —
> and `MainWindowViewModel.cs:1071` is unchanged. **Corrected:** `MainWindow.axaml.cs:674` → **`:758`**
> (the Ctrl+F7 binding itself is at `:765`). **🔴 The SHORTKEY citation in this row must now be read under the
> outright rejection recorded in `docs/w0-2-company-screen-grounding.md:52-76`** — the file is no longer merely
> "internally shifted", it is ruled out as a source, and the measured shift is **two rows, not one**. This row is
> unaffected on the merits: it already discards SHORTKEY and rests the binding on the TallyHelp page.

| | |
|---|---|
| **What the customer experiences** | Small but real: the seeded voucher type advertises a shortcut on screen. If it is wrong, a Tally-trained operator presses the key they know, gets a different screen, and learns to distrust the hint row. **No money moves.** |
| **What we invented** | `src/Apex.Ledger/Seed/SeedVoucherTypes.cs:33-36` — "Physical Stock is Ctrl+F7 — **TallyPrime's official keyboard-shortcut reference gives** 'To open Physical Stock \| Ctrl+F7'", repeated at `src/Apex.Desktop/Views/MainWindow.axaml.cs:674` and `MainWindowViewModel.cs:1071`. **The quotation is presented verbatim but no URL, page or file is given**, so it cannot be re-checked — precisely the shape of the bill-reference failure this lens exists to catch. **[code]** |
| **What Tally does** | **Unresolved from the sources reached during the hunt.** The only shortcut list in the licensed corpus gives **Ctrl+F8** for Physical Stock — but that list is internally shifted by one across the whole voucher block (it prints F6 Contra / F7 Payment / Ctrl+F7 Journal where TallyPrime is F4 / F5 / F7), so **it is not usable as evidence either way**. A later fetch of the TallyPrime shortcuts page (for IV-32/IV-28) located Ctrl+F7 "To open Physical Stock" under "F10 > Inventory Vouchers", which **supports the binding** — but that reading was made for a different row and has not been pinned into the comment. |
| **Citation** | **[corpus, discarded]** SHORTKEY item 34 "Ctrl+F8 — Physical Stock" (with items 29-33 showing the one-key shift). **[web]** `help.tallysolutions.com/tally-prime/keyboard-shortcuts/keyboard-shortcuts-tally-prime/` — Ctrl+F7 at F10 > Inventory Vouchers. Note the adjacent claim Ctrl+H = Change Mode **is** confirmed (SHORTKEY item 65 plus the payments-and-receipts page) and is sound. |
| **How it got in** | An **uncited quotation**. A previous session corrected this row from "F10" and recorded the reasoning, but wrote the source as a *description* ("TallyPrime's official keyboard-shortcut reference") rather than a **locator**. |
| **Fix** | **Do not change the binding.** Pin the claim: put the URL and retrieval date in the comment, and note explicitly that the corpus shortcut PDF is **discarded as internally inconsistent** so nobody re-litigates it from that file. |

---

### IV-35 · "The Tally-faithful blank-at-zero" is uncited and governs 100 call sites including printed invoices
**LOW** · Class **C** · Area **RPT**

> **† 2026-08-15 — verdict STANDS, and the count was RE-MEASURED and is right.** `IndianFormat.Amount(` matches
> **100 lines across exactly 16 files** at HEAD — the five files the row names by hand are all in that set.
> (Pedantic caveat: raw *occurrences* are 103, because three lines carry two calls; "100 call sites" is defensible
> as a line count.) The claim is if anything stronger now: `6a0268a` added a class comment at `:14-18` re-affirming
> *"The blank-at-zero and Dr/Cr conventions below remain this class's own"* — **without adding a source.**
> **Corrected:** the "Tally-faithful" sentence `:37` → **`:30-31`** · `Amount(decimal)` `:30` → **`:22-23`** ·
> the `SignedAlways`/`AmountAlways` pair `:49-56` → **`:44-45`** and **`:54`** (the pair now spans `:44-57`).

| | |
|---|---|
| **What the customer experiences** | An accountant reconciling with their own books **cannot distinguish "this ledger settled to exactly zero" from "this cell has no data"** — on screen or on a printed report they hand to a client. |
| **What we invented** | `src/Apex.Desktop/Services/IndianFormat.cs:37` — "Exactly zero renders EMPTY — the **Tally-faithful** blank-at-zero of `Amount(decimal)`". `Amount(decimal)` at `:30` returns `string.Empty` for exactly zero, and it has **100 call sites across 16 files**, including `VoucherPrintProjector.cs` (printed vouchers/invoices), `ReportsViewModel.cs`, `OutstandingsViewModel.cs`, `ChartOfAccountsViewModel.cs` and `PrintPreviewViewModel.cs`. **The word "Tally-faithful" carries no page, section or URL.** The sibling `SignedAlways`/`AmountAlways` pair at `:49-56` exists precisely because some rows need the zero shown, which suggests the blank was a formatting choice, not a sourced one. **[code]** |
| **What Tally does** | **Partly supported, not established.** TallyPrime does leave value cells blank in places — the corpus's free-goods walkthrough tells the operator to leave Rate and Amount blank on a zero-valued line — but nothing was found stating that a genuine zero *balance* in a report column prints blank rather than 0.00, **and the two cases are not the same claim**. |
| **Citation** | **[corpus]** supports the zero-valued **invoice line** only (BOOK, free-goods / zero-valued-transactions walkthrough, pp.142-143 area). Nothing in the ten PDFs addresses zero **balances** in report columns. See §6 U-19 for what would settle it. |
| **How it got in** | Never questioned. **"Tally-faithful" was used as a justification adjective** in a formatting helper, where it reads as settled and is cheap to copy — the same class as the bill-reference comment, at lower stakes. |
| **Fix** | **Do not change the rendering on this evidence.** Either cite it (a Help page or corpus figure showing a nil balance printed blank) or **downgrade the comment to what is actually known**: "blank at zero, chosen for a Tally-like look; the zero-valued invoice line is corpus-supported, the zero *balance* case is not." If it later proves configurable in Tally, it belongs behind the report config, not in the formatter. |

---

## 2A. ADDED 2026-09-03 — THE EIGHT THINGS THE T0-4 GST RATE HIERARCHY INVENTED

**Why these are a separate block rather than folded into §2's tables.** §2's Index, its three-class table and the
per-area tables in §3 are all a **2026-08-06 snapshot** whose own header (top of this file) already declares its
arithmetic wrong as totals and its per-row detail authoritative. Re-cutting them for these eight would rewrite the
document's record of what it found on that date, which the header forbids. So the eight live here, each in the
same shape as a §2 row, and **§2's counts are NOT re-cut**: the register now holds **43 rows, of which 39 are
open** (31 open at HEAD before this block, plus these eight, none of which is fixed).

🔴 **READ THE SOURCE CLASS BEFORE ANY ROW BELOW.** These come out of a fix whose grounding is **VENDOR-attested
and CORPUS-SILENT** — the two order strings come from one `help.tallysolutions.com` page, and the corpus states no
GST-rate resolution order anywhere. Ruling 9 requires that distinction be written down rather than blurred, so
every row names its category: **(a)** *corpus silent, ours by design* · **(b)** *the corpus attests X and we
deliberately ship a narrower Y*. The two are different claims and neither substitutes for the other.

⚠️ **AND THE LIMIT ON THIS PASS, STATED ONCE AND APPLYING TO ALL EIGHT.** The git-ignored `tally/` corpus is
**EMPTY in this environment** — the ten PDFs are not on disk — so every corpus claim below is **RELAYED from the
T0-4 design pass of 2026-08-20**, which did have them, and is **not independently re-measured here**. The vendor
URLs were not re-fetched either. The next agent with the corpus mounted should re-run the `hierarch*` grep before
any of these rows is quoted as settled. The full record is `docs/full-clone-census.md` **§1.3 item 15**.

**Index of this block:**

| # | Sev | Class | Area | Ruling-9 category | Item |
|---|---|---|---|---|---|
| **IV-36** | HIGH | C | TAX | **(a)** | The Group and Stock Group rungs climb the PARENT CHAIN; nobody says they should |
| **IV-37** | LOW | C | TAX | **(a)** | The "Ledger" rung is the sales/purchase ledger, never the party's |
| **IV-38** | MEDIUM | C | TAX | **(a)** | A non-Taxable taxability at one rung short-circuits the whole walk |
| **IV-39** | LOW | C | TAX | **(a)** | The HSN and rate lookups walk independently past a partly-filled rung |
| **IV-40** | HIGH | A | TAX | **(b)** | Cess, reverse charge and ITC-eligibility do NOT walk the hierarchy — measured at ₹1,200.00. 🟡 **PARTLY CLOSED 2026-09-04 under labelled assumption A-QA**: cess now walks between the two DETAILED rungs, so the ₹1,200.00 → ₹0.00 move is gone. Reverse charge, ITC-eligibility and all three NARROW rungs are UNCHANGED and still need a schema widening. |
| **IV-41** | MEDIUM | B | TAX | **(b)** | The per-master source selector is not built: four values collapse into one nullable |
| **IV-42** | MEDIUM | B | TAX | **(b)** | No GST Classification master exists — one of the corpus's own five methods |
| **IV-43** | MEDIUM | B | TAX | **(b)** | No per-master dated rate history, and no GST Rate Setup report |

---

### IV-36 · The Accounting Group and Stock Group rungs climb the PARENT CHAIN to the nearest ancestor bearing a block — and no source says whether they should
**HIGH** · Class **C** · Area **TAX** · ruling-9 category **(a)** — corpus silent, ours by design

| | |
|---|---|
| **What the customer experiences** | A dealer types 12% once on a top-level Stock Group and creates three sub-groups under it with no rate of their own. **We charge 12% on every item in all three**, because the Stock Group rung climbs past the empty sub-group to the grandparent that declares a block. Under the other reading — immediate parent only — the sub-groups declare nothing, the walk falls through to the next rung, and the same items resolve off the Company default or hard-block as unresolved. **The two readings give DIFFERENT TAX on the same book, and nobody outside this repository has said which is right.** |
| **What we invented** | `src/Apex.Ledger/Services/MasterAncestry.cs` — `NearestGroupGst` and `NearestStockGroupGst`, a guarded nearest-ancestor-bearing-a-block walk over both parent chains, consumed by `GstService`'s two ancestry rungs and by nothing else. **The choice is pinned by named tests** (`tests/Apex.Ledger.Tests/GstHierarchyAncestryTests.cs`) precisely because it is a choice: a resolver whose behaviour here is whatever the code happened to do is the shape this project has already been bitten by. **[code]** |
| **What Tally does** | **UNKNOWN — and this is the point of the row.** The vendor's hierarchy page names *"Group"* and *"Stock Group"* as rungs and never says whether a rung means the master's immediate parent or its nearest declaring ancestor. The corpus does not reach the question at all. |
| **Citation** | **[web]** `help.tallysolutions.com`, "HSN/SAC & GST Rate Hierarchy in TallyPrime" — names the rungs, **silent on ancestry**. **Corpus: UNREACHED** (relayed; see the block header). Grounding is unreached in BOTH directions, which is why this is a divergence row and not a defect row. |
| **How it got in** | A design decision taken deliberately and recorded: both parent chains are real trees, and a rate typed on a grandparent group is an ordinary book setup that the immediate-parent reading would silently drop. **Recorded, not smuggled** — the reasoning is in `MasterAncestry`'s own class doc under a red flag naming it a ruling-9 divergence. |
| **Fix** | **Do not change it on this evidence.** Either find a source that settles immediate-parent versus nearest-ancestor, or leave it. ⚠️ **One thing that IS owed regardless:** the cycle guard. `MasterAncestry.Climb` records every id before following it, so a cyclic parent chain throws a named domain error in bounded time. The only comparable walk in the tree, `ReorderStatus.ResolveDefinition`, has **no guard at all**, and a cyclic chain can already arrive through canonical import, which does not pass through `InventoryService.EnsureStockGroupParentValid`. That is a live hazard on a different code path and is not closed by this row. |

---

### IV-37 · The "Ledger" rung is the sales/purchase ledger, and the Group rung is THAT ledger's ancestry — never the party's
**LOW** · Class **C** · Area **TAX** · ruling-9 category **(a)** — corpus silent, ours by design

| | |
|---|---|
| **What the customer experiences** | GST details typed on a **party** ledger are never consulted for the rate, on either order. A dealer who set a rate on a customer master — which the corpus shows being done — finds it inert. |
| **What we invented** | The two ledger-side rungs read `salesPurchaseLedger` only: the rate rung takes its `SalesPurchaseGst`, and the Accounting Group rung climbs **that** ledger's `GroupId`. No party ledger is reachable from `ResolveRate`'s signature at all. **[code]** |
| **What Tally does** | **Unresolved.** The vendor writes *"Ledger (sales/purchase)"* once and never addresses the party case. |
| **Citation** | **[web]** as above, one parenthetical. **[corpus]** sets GST details on party ledgers too (BOOK PDF pp.226 / 239 / 242) but never says they are read for the rate — relayed, see the block header. |
| **How it got in** | Chosen because `ResolveRate`'s signature already carried exactly the sales/purchase ledger, and because `GstReportSupport.ResolveValueLedger` **deliberately excludes** the party ledger under a documented rule that says the exclusion is load-bearing (a party carries no `SalesPurchaseGst`). Reading the party would have contradicted a rule already locked elsewhere in the tree. |
| **Fix** | Leave it unless a source resolves the party case. If one does, note that changing it means widening `ResolveRate`'s signature, which reaches every caller. |

---

### IV-38 · A non-Taxable taxability declared at ONE rung short-circuits the whole walk
**MEDIUM** · Class **C** · Area **TAX** · ruling-9 category **(a)** — corpus silent, ours by design

| | |
|---|---|
| **What the customer experiences** | An item marked **Exempt** makes the line non-taxable even when the sales ledger below it on the walk carries a live 18% rate — and, on a `LedgerFirst` book, an **Exempt sales ledger** does the same to a taxable item. The walk stops; it does not look for a rate further down. |
| **What we invented** | `ResolveBase` returns `RateResolution.NonTaxable(rung.Taxability)` the moment a rung reports `!IsTaxable`, before testing whether that rung supplies a rate. **[code]** |
| **What Tally does** | **UNKNOWN.** No source states whether a non-Taxable taxability at one level terminates the hierarchy or is merely one more empty rung. |
| **Citation** | **[web]** hierarchy page — states only *"stopping at the first master that carries the detail"*, which does not distinguish "carries a rate" from "carries a taxability". **Corpus: UNREACHED** (relayed). |
| **How it got in** | Preserved deliberately from the pre-T0-4 resolver, because the alternative would have quietly redefined the existing `Exempt_item_short_circuits_to_non_taxable` and `Non_taxable_lines_attract_no_tax` tests instead of changing behaviour honestly. 🔴 **Labelled in the resolver's own doc as OURS** — this is precisely the failure mode that produced the invented "most-granular-wins (DP-6)" comment IV-1 condemns, and it was labelled this time rather than asserted. |
| **Fix** | Leave it and keep the label. **Note the second-order consequence, which is the reason this is MEDIUM and not LOW:** it is this short-circuit that makes the document-title flip in `docs/full-clone-census.md` §1.3 item 15's second open R12 question reachable — an untaxed voucher's statutory title is re-resolved live and has no posted anchor. |

---

### IV-39 · The HSN and rate lookups walk INDEPENDENTLY, so a rung carrying an HSN but no rate does not stop the rate walk
**LOW** · Class **C** · Area **TAX** · ruling-9 category **(a)** — corpus silent, ours by design

| | |
|---|---|
| **What the customer experiences** | Nothing yet. **This divergence is not exercisable today** — the HSN half of the hierarchy is slice S5 and `SourceOfHsnSacDetails` still has no reader. It is recorded now because the decision has been taken and would otherwise be taken again, silently, by whoever writes S5. |
| **What we invented** | The rate walk falls **through** a rung whose block declares an HSN/SAC and a taxability but no `RateBasisPoints`, to the rung below it. Once S5 lands, the HSN lookup will walk its own order independently, so one line can take its HSN from one master and its rate from another. **[code / design]** |
| **What Tally does** | **Not stated.** Two separately-selectable F12 toggles (*Source of GST Rate Details in Transactions* and *Source of HSN/SAC Details in Transactions*) **imply** two independent walks, and CGST **Rule 46** treats **(g)** HSN and **(l)** rate of tax as distinct mandatory particulars, which is consistent with it. Neither says it. |
| **Citation** | **[web]** `help.tallysolutions.com`, "How to Set Up GST Rate and HSN/SAC Details in TallyPrime" — names both toggles and their F12 location. **[statute]** CGST Rule 46(g), (l). **Neither is a statement about walk independence.** |
| **How it got in** | Recorded as a design decision in the T0-4 design with its own "record now, test in S5" note. |
| **Fix** | Nothing to fix now. **S5 must implement it deliberately and pin it**, or the first HSN-bearing rate-less rung will settle the question by accident. |

---

### IV-40 · Cess, reverse charge and ITC-eligibility do NOT walk the hierarchy — a rate resolved above the Stock Item carries none of them
**HIGH** · Class **A** · Area **TAX** · ruling-9 category **(b)** — a deliberate NARROWING of an attested screen

| | |
|---|---|
| **What the customer experiences** | ~~**Measured, with literals.** An item declaring ad-valorem Compensation Cess at **1200 bp**, sold under a sales ledger declaring 18% and **no cess fields**, on a taxable value of **₹10,000.00**: cess is **₹1,200.00** on a pre-v51 book (`StockItemFirst` — the ledger is not the winning rung) and **₹0.00** on a v51+ book (`LedgerFirst` — the ledger wins the walk and its block has no cess to give). The rate is 1800 bp either way. **A statutory levy silently disappears on a book shape that is ordinary.**~~ 🟡 **THIS HALF IS CLOSED 2026-09-04 — assumption A-QA, and the struck figures are kept as the record of what it was.** The same fixture now yields **₹1,200.00 under BOTH orders** (`GstCessIndependentWalkTests.A_rung_silent_on_cess_does_not_suppress_a_lower_rungs_declared_cess`, and the inverted `LedgerFirst` row of `GstWinningBlockTests.The_source_order_no_longer_decides_which_master_supplies_the_cess`). 🔴 **WHAT IS UNCHANGED, AND IT IS THE LARGER HALF:** a rate resolved at the Accounting Group, Stock Group or Company rung **still can never carry cess and can never fire reverse charge at all**, because those three rungs are typed `MasterGstDetails`, which has no such fields; and **reverse charge and §17(5) ITC-eligibility do not walk at all**, because they are read off `ResolveDetailBlock`, which A-QA deliberately did not touch. |
| **What we invented** | `MasterGstDetails` carries four members (HSN/SAC, Taxability, Rate, Supply Type). `StockItemGstDetails` additionally carries `CessApplicable`, `CessValuationMode`, `CessRateBasisPoints`, `CessPerUnit`, `CessRspFactorMillis`, `RetailSalePrice`, `ReverseChargeApplicable`, `ItcEligibility` and `BlockedCreditCategory`. `ResolveDetailBlock` returns the **first rung declaring a block**, and yields `null` for the three rungs typed as the narrow record — so cess and reverse charge follow the rate's rung and get nothing when that rung is one of the three. **[code]** |
| **What Tally does** | The reference product does **not** narrow this way. Its **GST Classification** screen carries *Cess*, *"Is reverse charge applicable"* and *"Is ineligible for input credit"* alongside the rate. **This is the difference between category (a) and category (b), and it is why this row is class A and not class C: the corpus is NOT silent here, it attests the wider shape and we ship the narrower one.** |
| **Citation** | **[corpus]** BOOK PDF **p.234** (printed 230) — the GST Classification screen and its fields. *(Relayed; the corpus is not on disk this pass — see the block header.)* |
| **How it got in** | **Forced by an earlier ruling and recorded as a decision so it is not misread as an oversight.** Adding any of the nine fields to `MasterGstDetails` is a schema change, i.e. an escalation, not something a rate-resolution slice may take. The narrowing was the honest alternative to a silent nullable. 🔴 **What was NOT forced, and is the live half:** the ₹1,200 → ₹0.00 move above is a consequence of honouring `LedgerFirst`, and it is **pinned by test but not decided** — it is the first of the two **OPEN R12 questions** in `docs/full-clone-census.md` §1.3 item 15. |
| **Fix** | ~~**Needs a user ruling before any code moves.**~~ 🟡 **SHAPE (iii) IS BUILT, 2026-09-04, AS A LABELLED ASSUMPTION AND NOT AS A RULING** — the user directed the track to proceed without stopping, so the assumption ships one-line reversible at `GstService.CessWalksIndependentlyOfTheRate` and **the R12 question stays open**. Three shapes existed and they are not equivalent: (i) accept the narrowing and warn at capture time; (ii) let cess and reverse charge walk their **own** hierarchy, which means widening `MasterGstDetails` — a schema change, **NOT taken** (three sibling tracks share this v52 base) and therefore the reason the narrow-rung half above is still open; (iii) keep the rate on the winning rung but let cess fall through to the first rung that declares any. **(iii) is what shipped, and the invariant objection it used to carry is narrower than it read:** the RATE walk is still one walk with one winning block and is byte-identical (asserted in the same test), `ResolveDetailBlock` is untouched so reverse charge and ITC still follow the rate's rung, and what changed is only that a rung which says **nothing** about cess no longer terminates the cess question on the strength of having answered the rate question. ⚠️ **Do not "fix" the remainder by reverting the winning-block rule** — before that rule existed, a line could be RATED off the ledger while its cess and its RCM category were read off the item, which is a worse defect and is what the chain closed. ⚠️ **A FORCED LIMIT, not a choice:** `CessApplicable` is a non-nullable `bool`, so "cess does NOT apply here" is indistinguishable from silence and both let the walk continue. Separating them is the same schema escalation. |

---

### IV-41 · The per-master GST source selector is not built — TallyPrime's four values collapse into one nullable
**MEDIUM** · Class **B** · Area **TAX** · ruling-9 category **(b)**

| | |
|---|---|
| **What the customer experiences** | An operator cannot say, on a given master, *where* its GST details should come from. TallyPrime's per-master field takes four values — **Specify Details Here**, **As per Company/Group**, **Use GST Classification**, **Specify in Voucher**. We collapse the first three into "block present" versus "block absent" (`MasterGstDetails?`) and **cannot express the fourth at all**: there is no way to say *"ask me at voucher entry"*. |
| **What we invented** | A nullable block standing in for a four-valued enum. **[code]** |
| **What Tally does** | Offers the four-valued field on the master's GST Details screen. |
| **Citation** | **[web]** `help.tallysolutions.com`, "How to Set Up GST Rate and HSN/SAC Details in TallyPrime". |
| **How it got in** | Recorded as a design decision rather than left implicit in the nullable, because the collapse is invisible from the type. Building it is a schema change. |
| **Fix** | An escalation, not a slice: it needs a new persisted member on every master that carries GST details, and *Specify in Voucher* additionally needs a voucher-entry surface that does not exist. |

---

### IV-42 · No GST Classification master exists — one of the corpus's own five methods of applying GST
**MEDIUM** · Class **B** · Area **TAX** · ruling-9 category **(b)**

| | |
|---|---|
| **What the customer experiences** | A business that maintains its rates as reusable **classifications** and points masters at them cannot do so. Every master carries its own copy, so a rate revision must be re-typed everywhere it was typed. |
| **What we invented** | Nothing — this is an **absence**, which is why it is class B. What was invented is the *record*: until now its absence was not catalogued as a divergence anywhere. |
| **What Tally does** | Ships GST Classification as a master and as a **template applied INTO** another master — *"tax details disappear from the GST Details screen as the details are taken from the GST Classification"*. |
| **Citation** | **[web]** `help.tallysolutions.com` classifications page. **[corpus]** BOOK PDF pp.232-235; and the corpus's own five-methods list names it as method 5 (GSTN PDF p.121). *(Relayed.)* |
| **How it got in** | Never built. ✅ **Correctly left OUT of the five-level walk** — it is a template, not a rung, and the existing plan ruling on that point is right. **What was wrong was treating "correctly out of the walk" as "correctly absent from the product".** Those are different claims and only the first was ever argued. |
| **Fix** | A master, a screen and an application rule. Sequence it with the capture slices (S3/S4), since a classification that nothing can be pointed at is worth nothing. |

---

### IV-43 · No per-master dated rate history, and no GST Rate Setup report
**MEDIUM** · Class **B** · Area **TAX** · ruling-9 category **(b)**

| | |
|---|---|
| **What the customer experiences** | **Two absences with one cause.** (1) A master carries **one undated rate**. TallyPrime keeps a per-master *"GST Rate & Related Details (History)"* with an *"Applicable from"* date, so a rate revision is a new dated row and old vouchers keep resolving at the historic rate. We have a **company-level** `GstRateHistory` only, and it keys its override on a hard-coded item-first HSN pick that contradicts the walk it now sits on — census **T0-20**. (2) There is no **GST Rate Setup** report: the vendor's bulk-edit surface across Ledgers, Stock Items, Ledger Groups and Stock Groups, with its *"GST Rate Details Not Specified"* section that shows an operator which masters are still blank. With the hierarchy now live across five rungs, *"which masters declare a rate"* is exactly the question an operator cannot answer. |
| **What we invented** | A single undated `RateBasisPoints` per master, plus a company-level dated override that resolves its key off a different rule than the rate walk. **[code]** |
| **What Tally does** | Per-master dated history, and a report that lists and bulk-edits GST rate details across all four master kinds. |
| **Citation** | **[web]** `help.tallysolutions.com` — the GST Rate Setup page and the per-master history screen. |
| **How it got in** | The company-level history shipped in Phase 9 for a different purpose (the 22-Sep-2025 revisions) and was never reconciled with a per-master hierarchy that did not exist yet. The Rate Setup report was never scoped. |
| **Fix** | Two separable items. The **report** is buildable today and gets more valuable with every rung the walk gained. The **per-master history** is a schema change and should be sequenced with, not before, the fix for T0-20 — because shipping dated rows per master while the override still picks its HSN item-first would put two inconsistent dated resolutions in one book. |

---

## 2B. ADDED 2026-09-04 — THE TWELVE THINGS THE WAVE-2 VERIFICATION PASSES FOUND WE OWN

**Why these are a separate block, and why the block matters more than its size.** Three read-only A14 verification
passes ran on 2026-09-04 across all sixteen census areas. Their **verified** and **divergent** findings went into
`docs/full-clone-census.md` §1.3 items **16**, **17** and **18** and into the gap register. **What lands HERE is
the third bucket, and under ruling 9 it is the one that can never be undone: behaviour the admissible sources do
not settle, which therefore ships as a DOCUMENTED DIVERGENCE LABELLED AS OURS and can never join the compared
set.** §2's counts are **NOT re-cut**, for the reason §2A gives: the register now holds **55 rows, of which 51 are
open** (39 open at HEAD before this block, plus these twelve, none of which is fixed).

🔴 **READ THIS BEFORE ANY ROW, BECAUSE IT CHANGES WHAT SOME OF THESE ROWS MEAN AND ONE OF THEM IS A TRAP.**
`tally/` — the git-ignored corpus R7 names as the fidelity authority — **held ZERO PDFs on 2026-09-04**, measured
independently by three agents, in the base tree and in all seven worktrees. So there are **two different reasons a
row can be here**, and they are not interchangeable:

- **Category (a) — CORPUS SILENT, ours by design.** A reader opened the source and the source says nothing.
  **Permanent under ruling 9.** Only rows whose silence was established when the corpus was readable, or whose
  authority is a law or a vendor page that demonstrably does not cover the point, may carry this.
- **Category (b) — the source attests X and we deliberately ship a narrower Y.** Also permanent, but a different
  claim: the attestation exists and we departed from it.
- 🔴 **NEITHER — "UNREACHED".** *"The corpus might settle this and I could not look"* is **not silence**, and
  writing it as silence would manufacture a **permanent, unfalsifiable** verdict out of a **temporary** tooling
  failure. Those rows are **NOT in this block**; they are in `docs/full-clone-census.md` **§6a**, each with what
  would settle it, and they come back the moment the PDFs do.

**Index of this block:**

| # | Sev | Class | Area | Ruling-9 category | Item |
|---|---|---|---|---|---|
| **IV-44** | MEDIUM | B | TAX | **(a)** | The ESI contribution BASE is uncapped actual wages — and a secondary summary points the other way |
| **IV-45** | LOW | C | TAX | **(a)** | ESI rounding ceilings each side independently, on an in-code "Rule 51" citation that is currently an assertion |
| **IV-46** | MEDIUM | B | TAX | **(a)** | Statutory bonus — every figure, and a pro-rating rule the code labels as our own |
| **IV-47** | MEDIUM | B | TAX | **(a)** | Gratuity — every figure, and a provision that accrues BEFORE vesting |
| **IV-48** | HIGH | A | TAX | **(a)** | Five professional-tax state slab tables with no citation, under an "A14-verified" label |
| **IV-49** | LOW | C | TAX | **(a)** | The four EPFO conditions for the reduced 10% EPF rate are not encoded — a free config toggle |
| **IV-50** | LOW | C | VOUCHER | **(a)** | Attendance is deliberately not seeded while its enum ordinal is deliberately retained |
| **IV-51** | MEDIUM | B | UX | **(b)** | Our `F10` opens an "Other Vouchers" menu; the attested `F10` lists **all** vouchers or masters |
| **IV-52** | LOW | C | UX | **(a)** | Bare `E` opens the export panel — an unattested third binding beside two attested chords |
| **IV-53** | LOW | C | UX | **(a)** | Bare `P` opens print preview — no source attests a bare-`P` print |
| **IV-54** | LOW | C | UX | **(a)** | The SORT half of `Alt+F12` is ours; only the filter half is attested |
| **IV-55** | HIGH | A | BANKING | **(a)** | The whole of Banking — ten capabilities with no admissible source of any kind |

---

### IV-44 · The ESI contribution BASE is uncapped actual wages, and this is a MONEY question we could not settle
**MEDIUM** · Class **B** · Area **TAX** · ruling-9 category **(a)** — silent in every source reached

| | |
|---|---|
| **What the customer experiences** | For a member who starts a contribution period at ₹20,000 and rises to ₹25,000 mid-period, we charge 0.75% / 3.25% on **₹25,000**. |
| **What we invented** | `EsiContribution`'s doc asserts contribution is charged *"on the **actual** wages with **no ₹21,000 cap** on the base"*. |
| **What Tally does / what the law says** | **Unknown.** ESIC's `/contribution` and `/coverage` pages state the **coverage** ceiling and say **nothing** about the base once a covered member's wages rise mid-period. |
| **Citation** | **[web]** `esic.gov.in/contribution` and `/coverage`, both read 2026-09-04. |
| **How it got in** | Chosen when the ceiling was read as a coverage test rather than a base cap; never revisited. |
| **Fix** | 🔴 **DO NOT TREAT THIS ROW AS VERIFIED IN EITHER DIRECTION.** A secondary summary of **Rule 50** states that where wages exceed the limit after a period starts, contribution is paid *"on the wage limit prescribed"* — **which would contradict our rule**. That summary is **NOT recorded as a source** (aggregated, inadmissible under R7). **What settles it: the literal text of ESI (Central) Rules 1950, Rule 50 — see census §6a row U-B, which also records the two retrieval routes that failed and the one that would work.** |

---

### IV-45 · ESI rounding is a CEILING applied to each side independently, on an in-code citation that is currently an assertion
**LOW** · Class **C** · Area **TAX** · ruling-9 category **(a)**

| | |
|---|---|
| **What the customer experiences** | On ₹17,500 the two sides round to 132 + 569 = **701**, not 700. |
| **What we invented** | `CeilRupee`, and the deliberate refusal to compute 4% and then split it. |
| **What Tally does / what the law says** | **Unretrieved.** The code cites *"ESI Central Rules 1950, Rule 51"*. |
| **Citation** | **[in-code assertion]** — 🔴 **and that is the finding. Rule 51 could not be retrieved** (census §6a, U-B). The rule is *plausible* and the worked example is self-consistent, but **a citation nobody has opened is an assertion**, and this project has already had to strip such citations out of shipped code once. |
| **How it got in** | Written from the rule's reputation rather than its text. |
| **Fix** | Read Rule 51 and either confirm the citation or replace it. **OURS until then.** |

---

### IV-46 · Statutory bonus — every shipped figure, and a pro-rating rule the code itself labels as our own
**MEDIUM** · Class **B** · Area **TAX** · ruling-9 category **(a)**

| | |
|---|---|
| **What the customer experiences** | Bonus computed on §2(13)/§8 eligibility **₹21,000**, §8 **30 days**, the §12 calculation ceiling **₹7,000**, the §10–§11 band **8.33%–20%**, the §10 floor **₹100**, and a pro-rating rule. |
| **What we invented** | All of the above as shipped constants — **and the pro-rating rule explicitly, which the code annotates "(DP-4)", i.e. our own design decision rather than a statutory one.** |
| **What Tally does / what the law says** | **Unretrieved.** |
| **Citation** | **none** — the Payment of Bonus Act 1965 could not be reached: `labour.gov.in` 403s and **`indiacode.nic.in` was down** throughout (census §6a, U-C). |
| **How it got in** | Figures written from general knowledge of the Act at a time when the source was assumed reachable. |
| **Fix** | Retrieve the Act and compare figure by figure. **Until then all of it is OURS** — recorded so that nobody reads familiar-looking numbers as verified ones. |

---

### IV-47 · Gratuity — every shipped figure, and a provision that accrues BEFORE vesting
**MEDIUM** · Class **B** · Area **TAX** · ruling-9 category **(a)**

| | |
|---|---|
| **What the customer experiences** | Gratuity on §4(2) **15/26**, the **≥6-month round-up**, §4(1) **five-year** vesting and the §4(3) cap **₹20,00,000** — **and the provision accrues for all active members *before* vesting.** |
| **What we invented** | All the figures, **and the before-vesting accrual explicitly: the code labels it "(DP-4)", ours.** |
| **What Tally does / what the law says** | **Unretrieved** — same hosts, same failure as IV-46. |
| **Citation** | **none** (census §6a, U-C). |
| **How it got in** | As IV-46. |
| **Fix** | Retrieve the Payment of Gratuity Act 1972. **The before-vesting accrual is a genuine accounting choice and may well survive verification — but it must be recorded as a choice, not inherited as a fact.** |

---

### IV-48 · Five professional-tax state slab tables ship as a live monthly deduction with NO citation, under an "A14-verified" label
**HIGH** · Class **A** · Area **TAX** · ruling-9 category **(a)**

| | |
|---|---|
| **What the customer experiences** | A monthly salary deduction driven by five seeded slab tables — Maharashtra men, Maharashtra women (annotated *"(2023 amendment)"*), Karnataka, West Bengal — including a **February over-charge** and a ₹25,000 women's exemption. |
| **What we invented** | Every one of those tables, the February rule and the exemption. |
| **What Tally does / what the law says** | **Unknown from anything in the repo.** |
| **Citation** | 🔴 **NONE — and the file's doc comment says *"A14-verified FY 2025-26"*. A14 ran the 2026-09-04 verification pass and reports there is nothing here to verify against**: no URL, no Act section, no page, for any of the five tables. **The only sourced figure in the file is the ₹2,500 annual cap, correctly attributed to Article 276(2) of the Constitution.** |
| **How it got in** | Phase 8 slice 6, under a label that asserted verification instead of performing it. |
| **Fix** | **Remove the label or source the tables.** This is **the T0-6 pattern one step worse** — T0-6's rates at least cited something inadmissible; these cite nothing while carrying an agent's name as warrant. **Mitigations are real but partial:** the tables are per-company editable and the annual cap bounds even a mis-configured table, so exposure is **capped at ₹2,500 per employee per year, not unbounded.** Gap register **T0-25**. |

---

### IV-49 · The four EPFO conditions for the reduced 10% EPF rate are not encoded — the rate is a free config toggle
**LOW** · Class **C** · Area **TAX** · ruling-9 category **(a)**

| | |
|---|---|
| **What the customer experiences** | Any company can select the reduced 10% EPF rate. |
| **What we invented** | Accepting it as a configuration choice with **no eligibility rule at all**. |
| **What Tally does / what the law says** | EPFO's own contribution sheet lists **four** qualifying conditions (fewer than twenty employees; a BIFR sick company; accumulated losses ≥ net worth; jute / beedi / brick / coir / guar-gum). **It does not say what software must do about them.** |
| **Citation** | **[web]** EPFO *"PRESENT RATES OF CONTRIBUTION"*, read 2026-09-04 with `pdftotext -layout` **and** `-raw`, outputs compared and in agreement. |
| **How it got in** | A deliberate simplification. |
| **Fix** | Optional. **Recorded because it is a simplification, not a divergence** — it under-collects only if an operator sets it wrongly — but the distinction between *"we chose not to enforce"* and *"nobody noticed"* is exactly what this register exists to preserve. |

---

### IV-50 · Attendance is deliberately NOT seeded while its enum ordinal is deliberately RETAINED
**LOW** · Class **C** · Area **VOUCHER** · ruling-9 category **(a)**

| | |
|---|---|
| **What the customer experiences** | No predefined Attendance voucher type. |
| **What we invented** | Decision **D24 option B** — do not seed it — **while keeping the enum member**, because `voucher_types.base_type` persists the **ordinal** and removing it would renumber `Payroll` and silently reinterpret every stored Payroll type. |
| **What Tally does** | **Unknown.** The official shortcut page does not list Attendance. `docs/tally-feature-catalog-verification-report.md`'s claim about it is `[model-knowledge]`-adjacent, and on the Physical Stock evidence (census §1.3 item 16) **that report item is not reliable and must not be used as a source.** |
| **Citation** | **[web]** the vendor shortcut page, read 2026-09-04 — **the source is silent on whether a predefined Attendance type must exist.** |
| **How it got in** | An argued decision, documented in-code at the point of decision. |
| **Fix** | None owed. 🔴 **Recorded here specifically because the in-code comment is EXEMPLARY and must not be mistaken for a sourced claim** — the ordinal-safety reasoning is ours, and reasoning that good is exactly the kind a later reader promotes to fact. |

---

### IV-51 · Our `F10` opens an "Other Vouchers" menu; the attested `F10` lists ALL vouchers or masters
**MEDIUM** · Class **B** · Area **UX** · ruling-9 category **(b)** — attested, and we ship narrower

| | |
|---|---|
| **What the customer experiences** | `F10` offers a short "Other Vouchers" list. |
| **What we invented** | The narrowing. |
| **What Tally does** | `F10` = *"view list of all vouchers **or masters**"* — a far wider object. |
| **Citation** | **[web]** the vendor keyboard-shortcut page, read 2026-09-04, asked directly. |
| **How it got in** | Built to serve the voucher-type menu it was needed for. |
| **Fix** | Widen the object. **Category (b), not (a): the attestation exists and we departed from it** — which is a different and more actionable claim than silence. |

---

### IV-52 · Bare `E` opens the export panel — an unattested third binding beside two attested chords
**LOW** · Class **C** · Area **UX** · ruling-9 category **(a)**

| | |
|---|---|
| **What the customer experiences** | Pressing `E` on an exportable page opens the export panel. |
| **What we invented** | The bare-letter binding. Its own code comment states the intent: *"Accepts both the bare E and Alt+E (the header hint reads \"E: Export\"). No Ctrl."* |
| **What Tally does** | Attests **two** chords and neither is bare `E`: `Ctrl+E` (current object) and `Alt+E` (bulk menu). |
| **Citation** | **[web]** the vendor shortcut page and the Export-Data page, read 2026-09-04. |
| **How it got in** | The cascade's bare-letter convention, which is itself ours (**IV-30**). |
| **Fix** | Defensible under that convention and **may stay** — but it must be **logged as ours rather than counted as fidelity**, and it must not be confused with the real defect on the same handler: **`Ctrl+E` is INERT and `Alt+E` is doing `Ctrl+E`'s job**, which is gap-register **T2-17** and census row 13.5. |

---

### IV-53 · Bare `P` opens print preview — no source attests a bare-`P` print
**LOW** · Class **C** · Area **UX** · ruling-9 category **(a)**

| | |
|---|---|
| **What the customer experiences** | Pressing `P` on a printable page opens print preview. |
| **What we invented** | The bare-letter binding. |
| **What Tally does** | Attests `Ctrl+P` — *"To print the current voucher or report"* — **which we also ship correctly**, and which is one of the four AGREES rows in census §1.3 item 18. |
| **Citation** | **[web]** the vendor shortcut page, read 2026-09-04. |
| **How it got in** | As IV-52. |
| **Fix** | As IV-52 — log as ours, do not count as fidelity. *(There is a second bare-`P` arm, a menu quick-jump to Profit & Loss; the two do not collide because the print arm is checked first and requires a printable page.)* |

---

### IV-54 · The SORT half of `Alt+F12` is ours; only the filter half is attested
**LOW** · Class **C** · Area **UX** · ruling-9 category **(a)**

| | |
|---|---|
| **What the customer experiences** | `Alt+F12` opens a combined sort-and-filter panel. |
| **What we invented** | The **sort** half. |
| **What Tally does** | `Alt+F12` = *"To filter data in a report, with a selected range of conditions"* — **filter only**, on this page. |
| **Citation** | **[web]** the vendor shortcut page, read 2026-09-04. |
| **How it got in** | Two related report operations were merged onto one panel. |
| **Fix** | None urgent. **Recorded because the FILTER half is one of only four verified-AGREES rows in the whole reports/printing area, and a reader must not let the verified half launder the unverified one.** |

---

### IV-55 · The whole of Banking ships with no admissible source of any kind
**HIGH** · Class **A** · Area **BANKING** · ruling-9 category **(a)** — silent by necessity

| | |
|---|---|
| **What the customer experiences** | BRS mechanics, cheque layout, deposit slip, post-dated-cheque handling and the Banking menu's row set — census rows **8.1 – 8.10**, ten capabilities. |
| **What we invented** | **All of it**, in the sense that nothing in it has ever been compared to anything. |
| **What Tally does** | **Unknown and, today, unknowable from the sources this project admits.** |
| **Citation** | **none, and the reason is structural rather than an omission: nothing in Area 8 is law-shaped**, so unlike TDS/TCS/PF/ESI there is **no official-web substitute** for the corpus — and the corpus is empty. **Area 8 contributed ZERO verified rows to the 2026-09-04 passes and could not have contributed any.** |
| **How it got in** | Built to a reasonable reading of what a banking module does. |
| **Fix** | 🔴 **Nothing an agent can do. This row is here so that Area 8's absence from the verified set is never read as an oversight, and so that it is the FIRST place to look the day `tally/` is restored (U-0).** Ten capabilities in one row is the largest single block of unverified behaviour this register holds. |

---

## 2C. ADDED 2026-09-04 (LATER THE SAME DAY) — THE SIX THINGS THE **WAVE-3** VERIFICATION PASSES FOUND WE OWN

**Why this block is SMALL, and the smallness is the finding.** Five read-only A14 wave-3 passes ran on 2026-09-04
across census areas **1, 2, 3, 6 (GST), 9, 10, 11, 12 and 13** — 98 rows examined, **78 capabilities compared**
against cited sources. Their verified and divergent findings went into `docs/full-clone-census.md` §1.3 items
**19–23** and into the gap register (**2 new TIER 0, 8 new TIER 1, 16 new TIER 2, 3 new TIER 3**). **Only SIX
findings land here.**

🔴 **That ratio — 78 compared, 63 diverging, and only 6 vendor-silent — is the single most useful thing this block
says, and it says it about RULING 14 rather than about us.** Section 2B's twelve rows were written when the
question was *"is the corpus silent?"* and the corpus was gone. **Under ruling 14 the question is *"is the VENDOR
DOCUMENTATION silent?"*, and the vendor documentation turns out to be far less silent than the block above
assumed.** Most of what wave 2 could only call *ours by necessity* in areas 11–13, wave 3 was able to **compare
and find divergent** — which is a strictly better verdict, because a divergence is fixable and silence is not.
⚠️ **Do NOT read that as a licence to re-open section 2B's rows wholesale.** Areas 7 and 8 (payroll statute and
banking) are where 2B's silence rows actually live, and wave 3 did not touch either. **IV-55 in particular stands
exactly as written** — with its *"the day `tally/` is restored"* clause now dead under ruling 14, so the honest
reading of IV-55 is that **Area 8 has no admissible source at all, full stop, not that one is awaited.**

**Category discipline is unchanged and is repeated because it is the whole value of this file.** **(a)** = the
source was opened and says nothing — permanent. **(b)** = the source attests X and we deliberately ship a narrower
Y — also permanent, different claim. **NEITHER** = *"I could not reach a source"*, which is **§6a UNREACHED** and
**must never be written here**; wave 3 filed 4 new §6a rows rather than let a non-retrieval harden into silence.

| # | Sev | Class | Area | Ruling-9 category | Item |
|---|---|---|---|---|---|
| **IV-56** | LOW | C | UX | **(a)** | The two Cost Category allocation-field LABELS — the vendor attests the concept, never the strings |
| **IV-57** | LOW | C | UX | **(a)** | The PLACEMENT of our two BOM switches on the F11 page |
| **IV-58** | MEDIUM | B | UX | **(a)** | Six payroll-statutory switches as TOP-LEVEL F11 rows |
| **IV-59** | LOW | C | REPORT | **(a)** | The Forex Gain/Loss REPORT SURFACE — the vendor documents a Balance-Sheet head, not a report |
| **IV-60** | MEDIUM | B | PRINT | **(a)** | Whether an e-invoiced supply is RENDERING-ELIGIBLE without its IRN and signed QR |
| **IV-61** | LOW | C | DATA | **(a)** | Our backup archive naming and timestamp default — invented, and defensibly better |

---

### IV-56 · The two Cost Category allocation-field LABELS are ours; the vendor attests only the concept
**LOW** · Class **C** · Area **UX** · ruling-9 category **(a)** — silent in the source reached

| | |
|---|---|
| **What the customer experiences** | The Cost Category master offers `Allocate Revenue Items` and `Allocate Non-Revenue Items`. |
| **What we invented** | **The exact field strings.** |
| **What Tally does** | The vendor's cost-centre page attests the **concept** — revenue items are incomes and expenses; non-revenue items are assets and liabilities — and **does not quote the field labels**. |
| **Citation** | **[web]** `help.tallysolutions.com/cost-centre-or-profit-centre-tally/`, read 2026-09-04 (§1.3 item 19). |
| **How it got in** | The labels were derived from the attested concept, which is a defensible derivation and is exactly why it must be labelled rather than assumed correct. |
| **Fix** | None. **Recorded so a later reader does not "confirm" these labels off a page that never carried them** — the failure mode that put an unsourced field name into rows 2.2 and 3.7 for three weeks before wave 3 discharged them. |

---

### IV-57 · The PLACEMENT of our two BOM switches on the F11 page is ours
**LOW** · Class **C** · Area **UX** · ruling-9 category **(a)**

| | |
|---|---|
| **What the customer experiences** | `_setComponentsBom` and `_defineBomComponentType` appear as rows on the F11 Company Features page. |
| **What we invented** | **Where they live.** The switches themselves are not in question. |
| **What Tally does** | The vendor's **F11 Inventory list does not include a BOM toggle at all**, and the stock-item page puts *"Set Components List (Bill of Materials) in Stock Items"* on the **stock-item F12**. |
| **Citation** | **[web]** `…/company-features-f11-tally/` and `…/manage-stock-item-tally/`, read 2026-09-04 (§1.3 item 19). |
| **How it got in** | Every company-wide inventory switch was collected onto one page. |
| **Fix** | Low priority. ⚠️ **Stated with its exact honest limit, which the pass insisted on: this is NOT enough to call a divergence from the pages read — but it is NOT attested where we put it either.** That is precisely the state category (a) exists to record. |

---

### IV-58 · Six payroll-statutory switches ship as TOP-LEVEL F11 rows; the vendor names only two at that level
**MEDIUM** · Class **B** · Area **UX** · ruling-9 category **(a)**

| | |
|---|---|
| **What the customer experiences** | PF, ESI, Professional Tax, salary TDS, gratuity and bonus each have their own row directly on F11. |
| **What we invented** | **The flat, six-wide top level.** |
| **What Tally does** | The vendor's F11 page names only **`Maintain Payroll`** and **`Enable Payroll Statutory`** at the top level; everything else sits **below Payroll Statutory**. Separately, the same page places *Enable Job Order Processing* and *Enable Cost Tracking* behind **Show All Features** — **our F11 panel shows every row at once** (`MainWindow.axaml:9787-9805`), so the progressive-disclosure mechanism is absent generally. |
| **Citation** | **[web]** `…/company-features-f11-tally/`, read 2026-09-04 (§1.3 items 19 and 23). |
| **How it got in** | Each payroll statute was added as its own toggle as it shipped, with no parent to hang it under. |
| **Fix** | 🔴 **Graded MEDIUM rather than LOW deliberately: this is a genuine navigation-hierarchy divergence on the product's most-visited configuration screen, and it collides with the standing "professional UI hierarchy" preference — never a flat dump.** ⚠️ **Honest limit stated by the pass and kept: the PAYROLL pages themselves were not read.** If they attest a different structure this row becomes category (b), or falls away. **Do not upgrade or retire it without reading them.** |

---

### IV-59 · The Forex Gain/Loss REPORT SURFACE is ours; the vendor documents a Balance-Sheet head, not a report
**LOW** · Class **C** · Area **REPORT** · ruling-9 category **(a)**

| | |
|---|---|
| **What the customer experiences** | A dedicated Forex Gain/Loss report screen. |
| **What we invented** | **The report surface.** |
| **What Tally does** | The vendor's page describes forex gain/loss as an **unadjusted-difference head that appears on the Balance Sheet** and is journalised; it documents **no report screen** for it. ✅ **Our ACCOUNTING AGREES with the vendor** — that half is compared and is inside §1.3 item 21's count. |
| **Citation** | **[web]** `help.tallysolutions.com/account-for-forex-gain-or-loss/`, read 2026-09-04 (§1.3 item 21). |
| **How it got in** | Built alongside Interest Calculation and Budget Variance, which do have surfaces. |
| **Fix** | None. **Recorded because it is the ONE vendor-silent finding among fifteen comparisons in Area 11** — and because the pass could easily have called the whole row DIVERGES and did not. **The accounting is verified; the surface is ours. Keep the two apart.** |

---

### IV-60 · Whether an e-invoiced supply is RENDERING-ELIGIBLE without its IRN and signed QR
**MEDIUM** · Class **B** · Area **PRINT** · ruling-9 category **(a)**

| | |
|---|---|
| **What the customer experiences** | We render and hand over a printed invoice for an e-invoiced supply **without** the IRN and without the signed QR, because `PdfWriter` has no image primitive (**T0-9**, **T2-4**). |
| **What we invented** | **The decision to render it at all.** |
| **What Tally does** | **Unknown from the pages read.** The vendor documents *that* the IRN and QR are printed; it does **not** state what the product does when they cannot be. |
| **Citation** | **[web]** the print/export/share and print-invoices pages, read 2026-09-04 (§1.3 item 22). **This is the entire residual of census row 12.2** — every other question on that row is answered. |
| **How it got in** | The print path has no concept of a document being ineligible to render. |
| **Fix** | 🔴 **This is NOT the same question as T0-9, and conflating them is the trap.** T0-9 is *"we cannot draw the QR"* — a **capability** defect with a known fix (a raster primitive). **IV-60 is *"and therefore, should we refuse?"*** — a **policy** question the vendor does not answer, so it ships as ours either way. **A reader closing T0-9 must not assume IV-60 closed with it.** |

---

### IV-61 · Our backup archive naming and timestamp default are ours — and defensibly better
**LOW** · Class **C** · Area **DATA** · ruling-9 category **(b)** — the source attests a different shape and we departed from it on purpose

| | |
|---|---|
| **What the customer experiences** | Archives are named `Name[_yyyyMMdd-HHmm].apexbak`, with the timestamp **on** by default, so successive backups never collide. |
| **What we invented** | **The naming scheme and the timestamp default.** |
| **What Tally does** | Auto-names the backup `TBK1800_******.***` and raises an **overwrite-or-rename prompt** on conflict. |
| **Citation** | **[web]** `help.tallysolutions.com/backup-restore-company-data-tally/`, read 2026-09-04 (§1.3 item 22). |
| **How it got in** | Deliberate: a timestamped name makes accidental overwrite of the previous backup impossible. |
| **Fix** | 🔴 **None, and this row exists to say so explicitly: record it as INVENTED, not as a defect.** It is filed here rather than in the gap register because the wave-3 pass drew that line itself, and because **a register that files every departure as harm loses the ability to say which departures are harm.** ⚠️ **The rest of row 13.1 IS harm and is filed as T2-30** — no company picker, no multi-company backup, no persisted path. **Do not let this row launder that one.** |

---

### IV-62 · Our export File Format list carries an EIGHTH entry the vendor's does not: `CSV (.csv)` alongside `ASCII (.txt)`
**LOW** · Class **C** · Area **DATA** · ruling-9 category **(b)** — the source attests a different shape and we departed from it on purpose

| | |
|---|---|
| **What the customer experiences** | The export dialog offers **seven** formats. Six map one-for-one onto the vendor's list; the seventh, **`CSV (comma-separated)` writing `.csv`**, has no counterpart in the reference product, and a user who knows that product will look for *ASCII (Comma Delimited)* and find **both** it and a near-twin above it. |
| **What we invented** | **Keeping `Csv` as a format of its own after adding `Ascii`.** The vendor's *ASCII (Comma Delimited)* writes **`.txt`**; ours writes **`.txt`** correctly as `ExportFormat.Ascii`, and `ExportFormat.Csv` (`.csv`) is retained beside it. |
| **What Tally does** | Offers exactly seven File Format entries: *ASCII (Comma Delimited)* `.txt` · *Excel (Spreadsheet)* `.xlsx` · *HTML (Web-Publishing)* `.html` · *JPEG (Image)* `.jpg` · *JSON (Data Exchange)* `.json` · *PDF (Read-only Document)* `.pdf` · *XML (Data Interchange)* `.xml`. **There is no separate CSV entry.** |
| **Citation** | **[web]** two independent official vendor pages, agreeing, read 2026-09-04 in the wave-2 reports/printing pass and recorded verbatim in census row **13.6**. |
| **How it got in** | `Csv` predates the comparison and is depended on by the existing whole-company and master-list export paths. When `Ascii` was added 2026-09-05 (b5, PR #50) the honest options were to *rename* `Csv` — silently changing the extension every existing caller and every user's muscle memory expects — or to add `Ascii` beside it and say so. **The second was chosen and `ExportConfig.cs` states it in the enum's own doc comment**: "Our `Csv` (`.csv`) and `Ascii` (`.txt`) are the SAME vendor entry under two extensions." |
| **Fix** | 🔴 **None proposed; this row exists to LABEL it as ours (ruling 9), not to schedule a change.** If parity ever outweighs compatibility the fix is to drop `Csv` and re-point its callers at `Ascii` — but that is a breaking change to a shipped path and belongs to a user decision, not to a print slice. ⚠️ **Do not "fix" this by deleting the `.csv` extension; the census row it belongs to (13.6) is `PARTIAL` for a different reason entirely — JPEG.** |

---

### IV-63 · The print-configuration panel names NO function keys where the vendor names four — and we declined to invent them
**MEDIUM** · Class **C** · Area **PRINT** · ruling-9 category **(c)** — no admissible source speaks to what OUR keys should do, so nothing was bound

| | |
|---|---|
| **What the customer experiences** | The print-configuration panel offers its settings with **no keyboard accelerators named on them at all**. A user of the reference product reaches for `F8` to change print format, `F9` for paper, `F5` for copies and `F10` for page numbering, and **none of those keys does anything here**. On a keyboard-first product that is a real cost. |
| **What we invented** | 🔴 **Nothing — and that is the entry.** The captions previously *advertised* `F8`/`F9`/`F5`/`F10` while **nothing routed them**, which is worse than silence: it promises a gesture that does not exist. The b5 landing (PR #50) **removed the captions rather than binding the keys**, and added a lock shaped as a SUBSET rule (**advertised ⊆ routed**) so the panel can never again name a key it does not route. |
| **What Tally does** | Puts the print-configuration axes on four separate keys: `F8` **Print Format** (Dot Matrix Format / Neat Mode / Quick-Draft Format), `F9` **paper** (Plain ↔ Pre-Printed), `F5` **number of copies and Type of Copy**, `F10` **starting page number and page ranges**. |
| **Citation** | **[web]** the official vendor print-configuration page, as recorded in census row **12.4**, which corrected that row's own target list on 2026-09-04. |
| **How it got in** | **RULING 14: the `tally/` corpus is gone**, and `help.tallysolutions.com` was not consulted for the *binding* question during the b5 slice. Binding keys without a source would have been a fidelity guess dressed as a feature — and three TallyPrime report keys are **already** squatted by unrelated screens on this product (**IV-28**), so guessing a fourth set is exactly the move that created that entry. |
| **Fix** | 🔴 **A USER DECISION, not an implementation detail (R12).** Two admissible routes: **(1)** supply the vendor page and bind the four keys to the axes it names — but first check each against the app's existing app-wide bindings, because IV-28 records that this product has already lost three such keys; or **(2)** accept shipping **our own** bindings as a documented divergence labelled as ours under ruling 9. **Until one is chosen, silence is the correct state** — the subset lock permits the real work and blocks only the false advertisement. Census row **12.4** carries the same note. |

---

## 2D. ADDED 2026-09-06 — THE ONE THING WAVE 8 / TRACK F3 INVENTED (census row 14.10)

**Scope note.** Wave 8's F3 track built census row **14.10 "WhatsApp sharing of a document"**. Exactly **one**
divergence needed inventing, and it is a keystroke, not a figure. The row's *substance* — that we save the
document and hand over a prepared `wa.me` link instead of sending anything — is **not** in this register,
because it is not a case of building our own behaviour where the vendor publishes one: it is a case of the
vendor's behaviour being **unbuildable here on stated grounds**, declared on the panel's own face and locked by
`WhatsAppShareReachabilityTests.The_realised_notice_says_nothing_is_sent_and_the_file_is_not_attached`. See §6
if that reasoning is later disputed; it belongs with the open questions, not with the inventions.

**🔴 THE SOURCE FOR "UNBUILDABLE HERE", ADDED 2026-09-07 — it was asserted uncited, which is an R7 breach on the
single fact this row's whole scope decision rests on.** `help.tallysolutions.com/share-documents-using-whatsapp-for-business-faq/`
(read 2026-09-07) states: *"To be able to use WhatsApp on TallyPrime, you need to connect a valid mobile number
with Interakt that can receive an OTP and complete WhatsApp Business API registration first"*; that Interakt is
one of Meta's Business Solution Providers; and that *"Using a number that is already in use for an existing
WhatsApp Business Account (Business App) for WhatsApp Business API on-boarding is not allowed by Meta. A user
will have to de-register himself from the WhatsApp Business Account to start using the WhatsApp Business API
features."* A WABA through a commercial BSP is therefore **mandatory** and there is no account-free path — which
is the premise, and it checks out.

### IV-64 · `W` / the "WhatsApp" badge is OUR chord — the vendor puts WhatsApp *under* its Share access point, not on its own key

| | |
|---|---|
| **Severity** | **LOW** — a discoverability divergence, not a figures one. Nothing is mis-stated; a TallyPrime operator simply will not find this where their muscle memory expects it. |
| **What TallyPrime does** | WhatsApp is **not a sibling of E-Mail on its own accelerator**. Per `help.tallysolutions.com/configure-for-print-export-share/` (read 2026-09-06), WhatsApp is one **channel under the same Share access point** as Print / Export / E-mail, sharing one configuration layer (file format; company details; party details; document elements). |
| **What we ship** | A dedicated **`W` / Ctrl+W** chord on any printable page (report or drilled voucher/tax-invoice), opening `Screen.WhatsAppShare` as its own cascading Miller column beside the page — `MainWindow.axaml.cs` (the `Key.W` arm, immediately after the `Key.M` e-mail arm), `MainWindowViewModel.BuildButtonBar()` badge `W` / caption `WhatsApp`. |
| **How it got in** | 🔴 **CORRECTED 2026-09-07 — THE ORIGINAL REASON GIVEN HERE WAS FACTUALLY WRONG, AND IS STRUCK RATHER THAN DELETED so the correction is visible.** ~~"The vendor's own chord could not be reused: our `M` / Ctrl+M is already spent on the shipped e-mail compose column, so nesting WhatsApp under it would have displaced a shipped behaviour rather than added one."~~ **The vendor's chord is `Alt+M`, not `M`, and `Alt+M` IS FREE in this application.** Measured 2026-09-07: `grep -n "Key\.M\b" src/Apex.Desktop/Views/MainWindow.axaml.cs` returns **exactly one** arm, line 1160, and it reads `e.Key == Key.M && vm.IsPrintablePage && !e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !IsTyping(e)` — it **explicitly excludes Alt**. A repo-wide `grep -rn "Alt+M" src/` returns only the two comments that asserted the collision. So `Alt+M` was available and displaces nothing; `W` was taken to avoid a conflict **that does not exist**. What remains true: `W` itself was measured free (`grep -n "Key.W\b"` → zero hits) before it was taken. |
| **Fix** | 🔴 **A USER DECISION (R12), and the more faithful option is the one we did NOT take — at NO cost, which the original framing above concealed.** Route **(1)**, recommended: put the Share access point on the vendor's own **`Alt+M`** as a **channel picker** (E-mail / WhatsApp), matching the vendor's shape *and its keystroke* exactly, and retire `W`. This costs nothing — `Alt+M` is unclaimed, `M`/Ctrl+M keeps the e-mail compose column it has today, and no shipped behaviour moves. Route **(2)**: keep `W` as a documented divergence. The panel and its view model are already channel-shaped and would move under a picker without change; only the key arm and the button-bar entry would be retired. **The user should be told route (1) is free, not merely "more faithful".** |

---

### IV-65 · Security Control is a control over the KEYBOARD, not over the FILE — and its Password Policy settings are ours

| | |
|---|---|
| **Severity** | **MEDIUM** — no figure moves, but the row's NAME over-promises. "Security Control · present" reads as data protection, and what shipped is access control between colleagues at one machine. The divergence is recorded because a customer who believed otherwise would be relying on something that is not there. |
| **What TallyPrime does** | Two default security levels — vendor, verbatim: *"TallyPrime provides two default security levels: owner and data entry operator."* — reached at *"Press **Alt+K** (Company) > **Users and Passwords**"*, with the level captions *"Use Basic Facilities of"*, *"Days Allowed for Back Dated Vouchers"*, *"Cut-off date for Backdated vouchers"* and *"Disallow/Allow the following facilities"* over **Full Access · Create · Alter · Display · Print · Preview**; plus *"Press **Alt+K** (Company) > **Password Policy"***, which *"can enable supplementary choices for passwords, including enhancing password strength and setting password expiration intervals"* (`help.tallysolutions.com/manage-users-in-tallyprime/`, read 2026-09-07). Data-at-rest protection is a **separate** vendor feature (the company data vault, census 16.1), not part of this one. |
| **What we ship** | All of the above, cloned: the Alt+K route, both screens, the two level names verbatim, the six access types, the three level captions, the Disallow/Allow list, and the F12 *"Use User Access Control"* gate. Passwords are stored as **one-way PBKDF2-HMAC-SHA256 verifiers** (per-user 128-bit random salt, 600,000 iterations stored alongside, 256-bit key, `FixedTimeEquals` comparison) in `company_users.password_hash` at schema v56 — see `Apex.Ledger.Security.PasswordHash`. |
| **THE DIVERGENCE — limb (a): the architectural limit** | 🔴 **A local desktop application storing its users in its own SQLite file cannot enforce access control against anyone who can read that file.** Ours cannot, and neither can the reference product's — this is a property of the architecture, not a defect in either. It is stated **on the screen**, verbatim, in `SecurityControl.ArchitecturalLimitNotice`, and a realised-visual-tree test (`SecurityControlScreenTests`) requires it to be visible. The row that WOULD address file access is census 16.1, whose page-encryption half is blocked on a user decision. |
| **THE DIVERGENCE — limb (b): the Password Policy knobs are OURS** | The vendor names the screen and its two **capabilities** but publishes **no field captions and no defaults** for them. So the shipped **"Minimum length"** and **"Expire after (days)"** are this application's concretisation of "password strength" and "expiration intervals", not cloned captions. Both default OFF. The screen says so itself in `PasswordPolicyViewModel.SourceNoticeText`, pinned by a test — rather than presenting invented captions as attested ones. |
| **THE DIVERGENCE — limb (c): the rules are RECORDED, not yet ENFORCED** | 🔴 **Nothing in `src/` consults a security level before opening a screen, and there is no sign-in step.** `SecurityLevel.IsAllowed`, `SecurityLevel.AllowsVoucherDate` and `SecurityControl.Authenticate` all decide correctly and are tested, and **none of the three has a caller outside the security screens and the tests.** So an operator can create users, assign levels and write Disallow rules — and be blocked by none of them. That is stated **on the screen**, verbatim, in `SecurityControl.EnforcementNotice` and pinned by a test, because an operator who restricted a report and was not told would believe it was restricted, which is worse than having no screen at all. **This is why census 16.2 is graded PARTIAL and not COMPLETE.** |
| **THE PRODUCT CONSEQUENCE — say it plainly** | 🔴 **A forgotten Owner password locks the company irrecoverably.** There is no reset, no master key and no back door, because each would be the recoverable storage a password verifier exists to refuse. `SecurityControl` keeps at least one Owner user in EXISTENCE (the last one cannot be deleted **or demoted**), but nothing can recover that Owner's forgotten password. The reference product is in the same position and says so: if both the Admin and the user password are forgotten the only remedy is to *"restore earlier backup in which you have not mentioned the password"* (`help.tallysolutions.com/tally-prime/access-control-data-security/data-security-faq/`). The warning is on both screens, verbatim, in `SecurityControl.LockoutWarningNotice`. |
| **Fix** | Limb (a) is not fixable at this layer and is not a defect — it is closed by census **16.1** if and when the user rules on the native-encryption dependency. Limb (b) closes the moment a source attests the actual field captions; until then the honest smaller thing is shipped and labelled. |

---

### IV-66 · Split Company Data: the two new companies must be NAMED, because our store keys a book by its file name

| | |
|---|---|
| **Severity** | **LOW** — a naming divergence, not a figures one. The books themselves are the vendor's ranges exactly. |
| **What TallyPrime does** | Splitting produces new companies **without asking for names**: its company list is keyed by an opaque **company number**, with the display name a payload of the entry — <i>"TallyPrime will create a new company by assigning a new company number and retaining the existing company name"</i> (`help.tallysolutions.com/tallyvault-for-company-tally/` and `…/data-security-faq/`, read 2026-09-07). Both halves can therefore carry the original name. |
| **What we ship** | The Split Data panel asks for **one name per new book**, defaulted to `"<name> (to dd-MMM-yyyy)"` and `"<name> (from dd-MMM-yyyy)"`, and **refuses** two names that sanitise to one file, or a name that would land on the book being split. `CompanyStorage.PathForName` derives the `.db` file name from the company name (and is not injective), so two books cannot share a name here without one silently overwriting the other. |
| **How it got in** | Forced by the storage identity model, not chosen. The registry that would remove the constraint is the wave-13 design's **16.1-P** (companies stored as `<guid>.db` with a `registry.json`), which is not built. |
| **Fix** | 🔴 **None proposed. Record it as ours.** If 16.1-P ever lands, the defaults can become the vendor's shape (same name, distinct id) with no change to the engine — the naming lives entirely in `CompanySplitService`/`SplitCompanyViewModel`. |

---

### IV-66a · The Gateway row is labelled "Split Company Data", where the vendor's menu word is "Split"

| | |
|---|---|
| **Severity** | **LOW** — a label divergence on a menu that is ours in shape anyway (our Data "menu" is a Gateway section, not the vendor's Alt+Y popup). |
| **What TallyPrime does** | The menu word is **Split** (`Alt+Y (Data) > Split > Verify Data` / `> Split Data`). **Split Company Data** is the vendor's own name for the feature — the title of `help.tallysolutions.com/split-company-data-tally/`. |
| **What we ship** | The Gateway's Data section carries **"Split Company Data"**; the two pages under it keep the vendor's exact words, **"Verify Data"** and **"Split Data"**. |
| **How it got in** | **Measured, not preferred.** WI-9 computes this column's bare-letter accelerators. Labelled "Split", every letter (S·p·l·i·t) was already taken and the rehousing pass took **C away from "Create"** — the most-memorised key on the Gateway — which `DashboardReachabilityTests.The_root_Gateway_column_paints_exactly_these_accelerators` caught and `MenuHotKeyAndAcceptTests` confirmed. The longer label's free **'m'** costs no incumbent a letter. |
| **Fix** | None. If the root column's letters are ever re-designed, the shorter label becomes available again. |

---

### IV-67 · The split books keep the SOURCE company's id, and its whole audit log

| | |
|---|---|
| **Severity** | **LOW–MEDIUM** — invisible in every shipped screen today; it would matter to anything that ever keyed across company files. |
| **What TallyPrime does** | Assigns a **new company number** to each company a split creates (citation as IV-66). |
| **What we ship** | Two things, both stated rather than hidden: **(a)** each split book carries the **same `Company.Id`** as the source, because `Company.Id` is immutable by construction and the only way to change it would be to rebuild the aggregate field by field — a deep copy that would silently drop anything added to `Company` afterwards. Nothing in this application keys across company files (each `.db` holds one book, and `CompanyStorage.Load` reads the single stored row), so it is unobservable today. **(b)** the **voucher edit log is carried WHOLE into both books** rather than partitioned, because it is append-only by construction (`Company.RemoveLastVoucherEditLogEntryInternal` can only drop the entry just appended) and dropping older entries would be an audit deletion. The cost is that a split book's log can name a voucher that book does not contain. |
| **A third, smaller one, stated here rather than left to be found** | **Voucher NUMBERS are not re-sequenced.** The from-book keeps each voucher's original number, so its first Payment may be #4. Nothing retrieved says what the reference product does, and renumbering a book's vouchers is a change to primary records — so the split leaves them alone (R7 silence rule). |
| **How it got in** | Deliberate, in both halves: the alternative to (a) is a hand-written clone that goes stale on the next field added to `Company`; the alternative to (b) is deleting audit rows. |
| **Fix** | (a) becomes free the moment 16.1-P's registry exists. (b) is the smaller harm and should stay until there is a stated requirement. |

---

### IV-68 · A new book begins on the split date — the vendor's split pages do not say what the new company's period is

| | |
|---|---|
| **Severity** | **LOW** |
| **What TallyPrime does** | `help.tallysolutions.com/split-company-data-tally/` and `…/split-company-data-in-tallyprime-faq/` (read 2026-09-07) give the three options and their **date ranges**, and say <i>"After splitting your company, the original company will remain as it is"</i> — and are **silent** on the new company's Financial Year Start and Books Begin From. |
| **What we ship** | The from-book's **`FinancialYearStart` and `BooksBeginFrom` are both set to the split date**; the before-book keeps the original's. This is the smallest rule that is consistent with the vendor's own framing (its split is documented around financial-year boundaries, where the split date IS the year start). |
| **How it got in** | The R7 silence rule: no source speaks, so the smaller honest thing ships and is labelled here rather than asserted as fidelity. |
| **Fix** | None until a source speaks. If one does and it disagrees, the change is two lines in `CompanySplit.ShapeAsFromBook`. |

---

### IV-69 · Verify Data checks the OPEN company; the vendor lets you pick one

| | |
|---|---|
| **Severity** | **LOW** |
| **What TallyPrime does** | <i>"Press Alt+Y (Data) &gt; Split &gt; Verify Data, **select your company**, and resolve any identified errors before proceeding"</i> (`help.tallysolutions.com/split-company-data-tally/`, read 2026-09-07). |
| **What we ship** | Verify Data (and Split Data) act on the company that is **open**, whose file path is printed on the panel. |
| **How it got in** | This shell holds one company at a time (`MainWindowViewModel.Company` is a single nullable field — census 14.9 / 16.7's missing primitive). A picker here would be the multi-company shell by the back door. |
| **Fix** | Falls out of the loaded-set primitive when it is built; not worth inventing before then. ⚠️ Note the same constraint already governs backup/restore (T2-30). |

---

### IV-70 · A split is REFUSED where this build cannot carry a book's state forward faithfully

| | |
|---|---|
| **Severity** | **MEDIUM** — it is a capability limit, and an operator with a bill-wise book will meet it. |
| **What TallyPrime does** | Splits regardless, and carries bill-wise references, unreconciled bank transactions and unreconciled GST transactions into the new company: <i>"All the unreconciled bank transactions, except those recorded before 180 days or more, will get carried forward"</i>, <i>"All the unreconciled GST transactions will get carried forward"</i> (`…/split-company-data-in-tallyprime-faq/`, read 2026-09-07). |
| **What we ship** | `CompanySplit.Check` **refuses**, naming the reason, when the book carries: **bill-wise references still open at the split date** (a `Ledger` has an opening balance but no opening bill-wise breakdown, so the references have nowhere to go — and a book whose party balance says money is owed while Outstandings says nothing is owed is worse than no split); **payroll attendance entries** (each spans a date RANGE, so no partition is unambiguous); **voucher-linked statutory/e-document records** (TDS/TCS/GST challans and links, e-invoice and e-Way Bill records, credit/debit-note links, advance receipts, GSTR-2B snapshots and reconciliations, IMS actions, set-off lines, ITC reversals, DRC-03s), whose rows point at voucher ids the split would leave in the other book; and **opening stock whose carried unit rate would not be paisa-exact**. |
| **How it got in** | Deliberate, and it is the row's own instruction: *verify before splitting, and refuse with a clear reason rather than producing a half-written company.* |
| **Fix** | Each refusal has its own unblocker, and none of them is this row: opening bill-wise references need a `Ledger`-level opening breakdown **and a schema version**; the statutory records need a re-homing rule per record type (and the vendor's 180-day and unreconciled-GST rules above are the specification for two of them); attendance needs a stated rule for a range that straddles the date. **What is NOT deferred is honesty about it** — the operator is told which of these stopped the split. |
| **What matches the vendor by NOT being carried** | Two things this build also does not carry are the vendor's own behaviour, not our limit: <i>"you cannot carry forward the closing balance of the cost center from the previous year when splitting your data"</i>, and <i>"Sales and Purchase Orders … aren't carried forward during the split"</i> (same FAQ). |

---

### IV-71 · The Alt+P menu's **"Current"** row is OURS — the vendor's Print menu has three rows and that is not one of them

| | |
|---|---|
| **Severity** | **LOW** — an added row, not a wrong figure. It prints exactly what the vendor's `Ctrl+P` prints; the divergence is that a TallyPrime operator will find a fourth row where their product has three. |
| **What TallyPrime does** | `Alt+P` opens the print menu, whose rows — verbatim from `help.tallysolutions.com/tally-prime/reports-printing-tally/print-invoices-reports/` (re-opened **by content** 2026-09-24) — are **Configuration**, **Others** and **All Tiles**. The word *"Current"* appears on that same page, but as the **name of the `Ctrl+P` verb**, not as a menu row: *"Open the invoice or report you want to print and press **Ctrl+P** (Current)."* |
| **What we ship** | A **Current** row as the first item of `Screen.PrintMenu` (`ReportChordMenus.cs`, `ReportPrintMenu.CurrentVerb`), which runs the same `OpenPrintPreview()` that bare `P` / `Ctrl+P` runs. `Others` is cloned and reaches Multi-Account Printing; `Configuration` and `All Tiles` are **not built** and are disclosed on the menu face. |
| **How it got in** | Deliberate, and for a keyboard-reachability reason this project has a standing rule about: the menu is the door a new operator opens first, and a menu whose only live row is *Others* reads as though printing the thing in front of you is not available. The label is the vendor's own word for that verb, so the row is not inventing a concept — only a place to press it. **It was not disclosed as ours, which is the defect this row closes.** |
| **Fix** | 🔴 **A USER DECISION (R12), two ways, both cheap.** Route **(1)**: drop the row and let `Ctrl+P` be the only door to Current, matching the vendor's menu exactly — costs nothing, since `Ctrl+P` and bare `P` both already work on every printable page. Route **(2)**: keep it as a documented divergence, which is the state recorded here. Nothing depends on the choice; `ReportPrintMenu.BuildColumn` takes the row as a callback. |

---

### IV-72 · `Ctrl+S` for Save View is OUR chord, kept as a legacy alias beside the vendor's `Ctrl+L`

| | |
|---|---|
| **Severity** | **LOW** — an extra door, not a wrong one. The vendor's chord works; this one works as well. |
| **What TallyPrime does** | Save View is `Ctrl+L`, verbatim (`help.tallysolutions.com/use-save-view-feature-in-tallyprime/`, re-opened **by content** 2026-09-24): *"Press **Ctrl+L** (Save View) to save the report with the specific configurations."* **`Ctrl+S` does not appear on that page at all**, and the vendor's shortcut table does not bind it. |
| **What we ship** | **Both.** `Ctrl+L` is bound as the vendor's chord (the report-chord slice added it), and the pre-existing `Ctrl+S` arm in `MainWindow.axaml.cs` is **retained** and still opens `Screen.SaveView`. The Saved Views panel's own empty-state sentence was corrected to name `Ctrl+L`, so nothing user-visible advertises `Ctrl+S` any more. |
| **How it got in** | `Ctrl+S` was the original RQ-8 binding, chosen before the vendor page was read — the familiar desktop "save" chord, not a Tally fact. When `Ctrl+L` arrived it was added **beside** it rather than replacing it, on the standing rule that deleting a shipped door regresses an operator who uses it. |
| **Fix** | 🔴 **A USER DECISION (R12).** Route **(1)**, recommended: retire `Ctrl+S`, because unlike the `W` chord in IV-64 it has **no unique capability** — `Ctrl+L` reaches the identical panel, so nothing is lost but the muscle memory of operators of this build. Route **(2)**: keep it as a documented alias, which is the state recorded here. The same open question applies as to IV-64's `W`, and the two should be ruled together. |

---

### IV-73 · The Day Book's `F4` (Voucher Type) narrowing also applies to the three `Ctrl+J` exception registers — ours

| | |
|---|---|
| **Severity** | **LOW** — an added consistency, not a changed figure. The narrowing is declared in each register's own subtitle, so a narrowed register cannot be misread as a complete one. |
| **What TallyPrime does** | It attests `F4` on the **Day Book** and says nothing either way about the registers. Verbatim, opened **by content** 2026-10-09 (`help.tallysolutions.com/tally-prime/accounting-financial-reports/day-book-tally/`): *"**Day Book** > **F4** (Voucher Type), and select the **Debit Note** voucher type."* and *"Press **F4** (Voucher Type) > **Purchase**."* The same page reaches the registers from the Day Book — *"pressing **Ctrl+J** (Exception Reports)"* — and the vendor's generic report page says *"**F4** — This button name differs based on the report you are viewing"* (`help.tallysolutions.com/working-with-reports/`), which is permissive about per-report meaning but is **not** an attestation for these three. |
| **What we ship** | `ExceptionVouchers.Build` takes the same optional `voucherTypeId` and passes it to `DayBook.Build`, and `ReportsViewModel.SupportsVoucherTypeFilter` is gated on `IsDayBookFamily` — the Day Book plus `OptionalVouchersRegister`, `CancelledVouchersRegister`, `PostDatedVouchersRegister`. So `F4` is offered, and honoured, on all four. |
| **How it got in** | Deliberately, on this repository's own prior commitment rather than on a vendor sentence. `ExceptionVouchers`' class summary already binds these registers to being "the Day Book filtered by one flag … so a register built here cannot disagree with the Day Book the operator pressed `Ctrl+J` on", and the design note on the registers makes the shared arm load-bearing. |
| **🔴 CORRECTION 2026-10-09 (A12, wave 45)** | ~~*"A register that silently **dropped** a narrowing the operator could see in the book's subtitle would be exactly such a disagreement — so the inconsistent option was the riskier one."*~~ **The struck sentence argues for a consistency this entry does not actually deliver, and it is struck rather than deleted so the claim can be audited.** `MainWindowViewModel.OpenExceptionRegister` (`:6224`) builds a **fresh** `ReportsViewModel` carrying only the period, so **`Ctrl+J` from a narrowed Day Book opens the register UNNARROWED** — read first-hand, and the Ctrl+J picker carries the *period* across explicitly with a comment saying why, so only the new parameter was left out. What this divergence genuinely ships is **`F4` pressed *on* a register**, which is tested and real. **No wrong figure either way** — a register that holds no narrowing carries no clause in its subtitle. Whether `Ctrl+J` should carry the narrowing across is a product call, **filed, not decided**. |
| **Fix** | **None proposed.** If a user ruling says the registers must always list the whole flagged set regardless of `F4`, the change is one argument: stop passing `_voucherTypeFilterId` in `BuildExceptionRegister` and narrow `SupportsVoucherTypeFilter` to `Kind == DayBook`. `DayBookVoucherTypeFilterTests.An_exception_register_honours_the_voucher_type_narrowing` (both the engine and the Desktop copy) pins the current behaviour and would be the test to invert. |

---

## 2E. ADDED 2026-10-13 — PHASE 0 OF THE PLAN-TO-FINISH (wave 1): EIGHT ENTRIES, AND SEVERAL GO AGAINST US

**Scope note, and the reason this batch is unlike the others above.** These eight did not come out of building
anything. They came out of a **read-only vendor pass** run specifically to test whether a sizing pass's claim
that "45 clauses are already closed" survived contact with the vendor documentation. Every URL below was opened
**BY CONTENT** and every quoted sentence was read off the page, not inferred. 🔴 **Tally.ERP 9 pages were
DISCARDED, not quoted** — searches for units, currency, reorder levels and batches all surface `/docs/te9rel*/`
and `/article/Tally.ERP9/` results ABOVE the TallyPrime ones, R7 (ruling 14) makes only TallyPrime ground truth,
and a prior campaign fabrication quoted ERP 9.

🔴 **READ THE DIRECTION OF EACH ENTRY BEFORE READING ITS SEVERITY.** Three of the eight (`IV-74`, `IV-75`,
`IV-76`) are cases where **we are LESS capable or MORE restrictive than the vendor and had not recorded it** —
`IV-75` is outright **contradicted** by the vendor page. Two (`IV-77`, `IV-79`) say the opposite: a thing our own
backlog treated as a gap is **not owed at all**, so building it would be inventing. One (`IV-81`) is a
divergence label that was simply **false** — we match. **A register that only ever accumulates "ours is fine"
entries is not being audited, and that is why these are filed together.**

### IV-74 · The compound-unit **composition lock** on the Unit Alteration screen is OURS — the vendor's alteration screen excludes no field

| | |
|---|---|
| **Severity** | **MEDIUM** — no wrong figure, but a capability the vendor grants is refused, and a **test asserted the refusal with the word "must"**, which made our choice read as fidelity. That mislabel is the real finding. |
| **What TallyPrime does** | Gives **Compound Unit** its own subsection under *Alter Units for Stock Items* and states no restriction. Verbatim, `help.tallysolutions.com/manage-stock-item-tally/` (read 2026-10-13): *"Press Alt + G (Go To) > Alter Master > type or select Unit and press Enter."* … *"In the Unit Alteration screen, make the necessary changes, as per your requirement."* … *"Press Ctrl+A to save."* **No field is excluded and no restriction is stated.** |
| **What we ship** | `UnitMasterViewModel.IsCompositionReadOnly => IsAltering` — the alteration screen **hard-locks** base unit, conversion factor and alternate unit whenever it is altering. |
| **How it got in** | On a real engineering ground, stated in the view model: re-pointing a Dozen from 12 Nos to 10 Nos would **silently restate every posted quantity** denominated in it. That reasoning is sound. What was missing is that it was never checked against a source, and the census cell for row 3.5 had itself written the test — *"If the vendor permits it, that is a divergence and the row should stay `PARTIAL`"* — and then nobody ran it. |
| **🔴 The honest limit of the finding** | **The vendor does not explicitly PERMIT editing the conversion factor either** — the page never names that field. So this is vendor **silence on the factor** against a **blanket permission on the screen**. Recorded as silence, not as a vendor claim, because the difference decides whether a future slice is cloning or inventing. |
| **Consequence taken** | **Census row 3.5 was REFUSED promotion to `COMPLETE`** on 2026-10-13 — the one Phase-0 candidate A12 declined. `InventoryMasterPointerAlterTests` previously asserted *"The alteration screen must lock the composition."*; the assertion is **KEPT** (deleting it would let the shipped behaviour change unnoticed) and **relabelled as ours**, naming this entry. |
| **Fix** | **A USER DECISION (R12).** Route **(1)**: adopt the vendor's permissiveness and allow composition edits on alteration — this needs a restatement strategy for already-posted quantities, so it is **not free**. Route **(2)**: keep the lock as a labelled divergence and say so on the screen's own face, which is cheap and is what we effectively do today. **A12 recommends (2) until a user ruling says otherwise, because (1) silently rewrites history and no test in the tree would catch that.** |

---

### IV-75 · Refusing to alter the **base currency** is OURS, and the vendor page **CONTRADICTS** it

| | |
|---|---|
| **Severity** | **MEDIUM-HIGH for the register** — the refusal is not merely unsourced, it is **the opposite of what the vendor documents**, and the campaign record carried a false claim in its favour for weeks. No wrong figure is produced; a capability is withheld. |
| **What TallyPrime does** | Alters the base currency on an ordinary alteration screen. Verbatim, `help.tallysolutions.com/create-alter-or-delete-currencies/` (read 2026-10-13, **200** — this is the live slug that replaces the page which 404'd for two previous agents): *"**You can also alter the base currency. The screen for altering it is similar to the Currency Creation screen.**"* The **only** base-currency carve-out on the page is about the *rates*: *"Modify the **Rates of Exchange** , if required."* … *"**You will not see this option if you are altering the Base currency.**"* |
| **What we ship** | `CurrencyMasterViewModel.ForAlter` returns `null` for the base currency; `MainWindowViewModel`'s `Ctrl+Enter` arm now raises a lifecycle notice naming **Alter Company (F3)** and returns `true` so the chord cannot fall through. |
| **🔴 The false claim this corrects** | The campaign record held that *"the vendor separates base-currency alteration into a distinct procedure"*. **That is FALSE** — the page says the screen is *similar to the Currency Creation screen*. Only *Rates of Exchange* is withheld, which is a **sub-option**, not a procedure. |
| **What was genuinely fixed, and what was not** | `T1-37` closed the **silence** of the refusal — before it, `Ctrl+Enter` on the base currency did nothing at all, no message, no beep, and the operator could not tell a deliberate refusal from a dead keystroke. Mutation **M2a** reddens the notice test by name. **The refusal ITSELF was never sourced and is now known to be contradicted.** |
| **Fix** | **A USER DECISION (R12).** Route **(1)**, the faithful one: allow base-currency alteration on the currency master, withholding **only** the Rates of Exchange grid, exactly as the page describes. The cost is real but bounded — the company profile and the currency master must not desynchronise, which is the legitimate concern behind the original refusal. Route **(2)**: keep routing the operator to Alter Company (F3) as a labelled divergence; the notice already names the destination, so it is honest, just not faithful. **Also unimplemented and attested on the same page:** *"If you use the same symbol for two currencies, TallyPrime automatically prefixes the second currency symbol with letters from its formal name (e.g., "U$") to avoid confusion."* |

---

### IV-76 · Our master **GST block is a REDUCTION** of the vendor's design — four flat fields where the vendor offers a source-mode choice

| | |
|---|---|
| **Severity** | **MEDIUM** — it is a missing capability rather than a wrong figure, but it is the capability that decides **where a rate comes from**, so it shapes every downstream GST figure the operator cannot otherwise explain. |
| **What TallyPrime does** | For **both** HSN/SAC **and** GST Rate it offers a choice of source: *As per Company/Group* · *Specify Details Here* · *Use GST Classification* · *Specify in Voucher* — plus a **Description**, a **slab-based** tax rate, and an F12 *"Provide breakup of Tax Rate"*. Attested on `help.tallysolutions.com/india-gst-manage-hsn-code-sac-and-tax-rates-tally/` and `help.tallysolutions.com/set-up-gst-rate-hsn-sac-details/` (both read 2026-10-13): *"The steps to set up GST Rates and HSN/SAC Details remain the same in **all masters**."* and *"For any other masters: In the master creation or alteration screen, set GST applicability to **Applicable**."* |
| **What we ship** | Four flat fields on `MasterGstBlockEditor` (`TaxabilityChoices`, `SupplyTypeChoices` and their neighbours) and **none of the four source modes**: `grep` over `src/` returns **ZERO** hits for "As per Company/Group", "Specify Details Here", "Use GST Classification" and "Specify in Voucher". |
| **How it got in** | By building the storage first and the screen to match the storage. `MasterGstDetails` is a flat record, so the editor became flat too. Nobody compared the editor to a vendor page because the **hierarchy** was the thing under test. |
| **🔴 One thing this entry DISCHARGES rather than adds** | The census's long-standing caveat that the **accounting-Group** rung of the hierarchy was *"NOT independently sourced"* is **closed** — the page was found and it names *"**Ledger Group**"* and *"**Accounting Group**"* explicitly, in both resolver order strings, matching our two arrays. **That half was fidelity all along.** |
| **Fix** | Build the source-mode choice on the master GST block (census row 3.13 is the owner; row 6.4's capture clause depends on it). ⚠️ **Note that a GST Classification master already exists in the product (census 6.25) but is NOT offered as a *mode* here — so part of this is wiring, not new capability.** 🔴 **One field must NOT be assumed:** *"Type of Supply"* is attested on the Stock **Item** page, and no TallyPrime page was found naming it on a Stock **Group** screen — so the Stock-Group field list is **not** fully sourced on that field. |

---

### IV-77 · We ship a **standalone Batch / Lot master** the vendor does not appear to have — and that makes a "missing Alter verb" not a gap

| | |
|---|---|
| **Severity** | **LOW for the customer, HIGH for the backlog** — nothing is mis-stated on any document, but census row 3.8 carried *"No Alter"* as a gap for a master the vendor does not publish, so the gap was unbuildable by construction and would have been "fixed" by inventing a screen. |
| **What TallyPrime does** | Routes **every** batch operation through the **Stock Item** master and the voucher's item allocation. No TallyPrime page documenting a Batch master was found. Verbatim, `help.tallysolutions.com/tally-prime/inventory/manage-inventory-batch-wise-tally/` (read 2026-10-13): *"In the Stock Item Creation/Stock Item Alteration screen, set the option **Maintain in batches** to Yes."* and *"You can alter the details in the Stock Item Masters, by pressing **Alt + S** (Stock Alter)."* |
| **What we ship** | A standalone Batch/Lot master with its own menu row (gated on the F11 batch flag), Create and — since the W33 residual cluster — a guarded `Alt+D` Delete on the shared master-list arm. No Alter. |
| **🔴 Stated as an honest negative, deliberately** | *"We could not find the page"* and *"the page does not exist"* are different claims and **only the second licenses a divergence label.** This is filed as the second: every vendor batch route found runs through the item. If a TallyPrime batch-master page is later produced, **this entry is wrong and should be struck**, and that is the right way for it to fail. |
| **Fix** | **None proposed as clone work.** The withheld Alter verb is **not** a gap — there is no vendor batch-master alteration to clone, and the existing withholding (recorded by evidence in `MainWindowViewModel`) was the correct call for the right reason. **Whether this master should exist in this shape at all is a USER call**, not a wave: retiring it would move batch entry onto the Stock Item master and is a real migration. |

---

### IV-78 · Refusing to move **Applicable Upto** during an alteration is OURS — the vendor is permissive about the screen and silent on the field

| | |
|---|---|
| **Severity** | **LOW** — a withheld correction on an off-books voucher. Nothing posted to the books is affected, because a Reversing Journal is not posted to any book. |
| **What TallyPrime does** | Permits alteration from the register and says nothing about this field. Verbatim, `help.tallysolutions.com/tally-prime/accounting/accounting-entry-tally/` (read 2026-10-13): *"All vouchers are maintained in a Reversing Journal Register. These are not posted to any books of accounts and cannot be included in regular reports. **You can view or alter Reversing Journals from the register.**"* On the field itself, only: *"**Applicable Upto**: This is the date up to which the Reversing Journal is available for inclusion in a scenario report."* |
| **What we ship** | The field rehydrates and re-parses on alteration, but moving it is **refused by name** — pinned by `VoucherAlterForAlterTests.Constraint2_moving_applicable_upto_during_an_alteration_is_refused_by_name`. |
| **How it got in** | As a deliberate constraint when voucher alteration was built: moving the date changes which scenario reports the entry appears in, retrospectively. Reasonable, unsourced. |
| **Fix** | **None proposed.** Kept as a labelled divergence; census row 4.18 no longer counts it as a gap. If a user ruling adopts the vendor's permissiveness, the named test is the one to invert. |

---

### IV-79 · A **Dr/Cr split** on the Day Book would be OURS to invent — the vendor's Day Book page sets out **no column layout at all**

| | |
|---|---|
| **Severity** | **LOW for the customer, HIGH for scheduling** — census row 11.4 carried the single Amount column as gap **(a)**, i.e. as a fidelity debt. It is not one, and scheduling it as clone work would have spent a slice on an invention. |
| **What TallyPrime does** | Publishes **no column layout** for the Day Book. On `help.tallysolutions.com/tally-prime/accounting-financial-reports/day-book-tally/` (read 2026-10-13) the only column words on the page are in the F7 gross-profit context — *"press **F7** (Show Profit) to see the Gross Profit against the **Transaction Value** and **Cost**"* — a different feature. The page **does** attest the chords we already ship: *"Open Day Book and press **Ctrl+F** (Apply Filter)"*, *"you can also press **F6** (Multi-Filter) and **F7** (Advanced Filter)"*, *"Press **Alt+F5** (Detailed) for a detailed format of the report."* |
| **What we ship** | `src/Apex.Ledger/Reports/DayBook.cs` carries a single `Money Amount` on the row record. |
| **Fix** | **Do not schedule as clone work.** If the user wants a Dr/Cr split it ships as a **labelled divergence behind a user ruling** — it cannot be justified by R7, because R7's first source speaks on this page and says nothing about columns. **The gap shrinks from a fidelity debt to an unsourced wish.** |

---

### IV-80 · Adding the two godown fields **unconditionally** would itself be a divergence — both are **F12-gated** in the vendor

| | |
|---|---|
| **Severity** | **LOW, and it is a trap rather than a defect** — the fields are genuinely missing (census row 3.7 stays `PARTIAL`), but the obvious build is the wrong one and **no test in the tree would have caught it**. |
| **What TallyPrime does** | Hides both fields behind F12. Verbatim, `help.tallysolutions.com/inventory-storage-using-godowns-locations-tally/` (read 2026-10-13, **200** — the TallyPrime slug that replaces the **Tally.ERP 9** route census row 3.7's header still quotes, which R7 does not make ground truth): *"**Allow storage of materials** — By default, each godown can store materials. However, you can set a godown to not store any materials. To do so, setting this option to Yes to displays the Allow storage of materials option on the Godown Creation screen. Set that option to No."* · *"**Use address for Locations** — You can add the Locations address by enabling this option. The Locations address can be printed in your invoices by configuring invoice printing."* · and the page's own rule *"What you see on the screen can vary based on your choices. Press **F12** (Configure) to change the options."* |
| **What we ship** | 🟢 **CLOSED 2026-10-18 (census 3.7). 🔴 READ THE DATE: the 2026-10-16 claim on this row was FALSE and is corrected rather than deleted.** It read *"🟢 CLOSED 2026-10-16 BY SCHEMA v67 … Both fields ship, and each is behind its own F12 switch"*, which any reader would take as **reachable**. It was not: the two switches existed in the schema, in `Company`, in the store and in the godown master's gate — **29 occurrences across `src/`, and ZERO ASSIGNMENTS.** Nothing in the product could turn either on, so `ShowAllowStorageOfMaterials` / `ShowAddress` could only ever be `false` and **both fields were permanently invisible to every user** (BF-4). ~~Neither field, on a Godown Creation screen with no F12 configuration layer for them.~~ **As of 2026-10-18 both fields ship AND a user can reach them:** each is behind its own F12 switch — `companies.config_allow_storage_of_materials` / `config_use_address_for_locations`, surfaced as `GodownMasterViewModel.ShowAllowStorageOfMaterials` / `ShowAddress` — and **each switch is now a real CheckBox on the company Configuration screen** (`ConfigAllowStorageOfMaterialsCheck` / `ConfigUseAddressForLocationsCheck` in `MainWindow.axaml`, bound to `GstConfigViewModel`), beside the BOM F12 switches that already use that placement. **The gate decides whether the value is WRITTEN, not merely whether the control is drawn** (the `ShowJobCostCentre` contract): with a switch off, Create and Alter write the vendor default. `godowns.allow_storage_of_materials` is `DEFAULT 1`, which is the vendor's own *"By default, each godown can store materials"*. |
| **Fix** | **DONE — and the trap was real.** The warning was that "build two fields" would have been the wrong build; what shipped is two F12 switches plus two conditionally-shown fields. Mutation **M3** (let the gate draw the fields but not decide what is written) reddens `With_the_f12_switches_off_neither_godown_field_is_shown_and_the_vendor_defaults_are_written` by name, and mutation **M5** (flip the `DEFAULT 1` to `0`) reddens three schema tests including the `CreateV1` equivalence. 🔴 **AND THE BIGGER TRAP WAS THE ONE THE ROW ITSELF FELL INTO:** two F12 switches with no writer are not a build. Six tests in `GodownF12SwitchReachabilityTests` now drive the **shipped** `MainWindow`: mutation **M-BF4a** (delete both CheckBoxes — literally the state v67 shipped in) reddens **5 of 6** by name, *"the 'Allow storage of materials' F12 switch is not in the visual tree — census 3.7's field is unreachable again"*; mutation **M-BF4b** (let the switch draw but not reach the company) reddens **4 of 6**; mutation **M-BF7** (swap the two store read ordinals, which the reviewer showed reddened NOTHING before) now reddens `Flipping_the_realised_switches_persists_to_the_reloaded_book`, because that test writes the two switches to DIFFERENT values in both directions. ⚠️ **STILL OURS, and not closed:** the switches sit on the company Configuration screen rather than behind an F12 key on the Godown screen itself; the address is ONE free-text box, not the vendor's multi-line address block; *"The Locations address can be printed in your invoices"* is **not** built — no invoice prints it; and `AllowStorageOfMaterials = false` is an ELECTION only: it does not yet refuse a stock movement into the godown. **Census row 3.7 therefore still has open clauses and is NOT proposed for promotion.** |

---

### IV-81 · 🔴 A **MIS-LABELLED** divergence: bare **F10 → Other Vouchers** is what the vendor documents — **we MATCH**

| | |
|---|---|
| **Severity** | **LOW in direction, worth correcting in kind.** Nothing the customer sees is wrong. What was wrong is the **register**, and a register that claims we diverge where we match invites a later slice to "fix" a faithful behaviour. |
| **What TallyPrime does** | Documents exactly our route. Verbatim, `help.tallysolutions.com/tally-prime/accounting/accounting-entry-tally/` (read 2026-10-13): *"Press Alt + G (Go to) > Create Voucher > press **F10** (Other vouchers) > type or select **Reversing Journal**."* and *"Alternatively, Gateway of Tally > Vouchers > press **F10** (Other vouchers) > type or select Reversing Journals."* |
| **What we ship** | The same: `Key.F10` → `ShowOtherVouchersMenu()` in `src/Apex.Desktop/Views/MainWindow.axaml.cs`, with the page item dispatching to `OpenVoucher(VoucherBaseType.ReversingJournal)`, pressed through the real `MainWindow` tunnel by `VoucherTypeNavigationIdentityTests`. |
| **What was mis-stated** | `VoucherTypeNavigationIdentityTests` called bare F10 *"a deliberate, documented divergence — decision D7 option A / X6"*. **It is not a divergence; D7/X6 does not apply to it.** The claim is **struck in the test comment, not deleted**, so the mislabel can be audited. |
| **Consequence taken** | Census row **4.18's first clause** — *"no seeded shortcut, so it is menu-only"* — was carried as a **GAP** on the strength of this reading and is now **WITHDRAWN**: the vendor is menu-only too, under F10. **This is one of three gaps that vanished in Phase 0 without anything being built.** |
| **Fix** | **Done** — the label is corrected in the test and the gap is withdrawn on the row. No code change; none is owed. |

---

## 2F. ADDED 2026-10-13 — SCHEMA v66: VOUCHER-LEVEL GST REGISTRATION ATTRIBUTION AND THE PER-TYPE INSERTION BEHAVIOUR

**Scope note.** These three came out of **building** two capabilities (user ruling 30(3) and 30(4)) rather than
out of a read-only pass, so each one names a line this wave shipped. Every vendor sentence quoted below was
opened **BY CONTENT** on 2026-10-13 and read off the page. 🔴 **No Tally.ERP 9 page is quoted here** — R7
(ruling 14) makes only TallyPrime ground truth.

🔴 **READ WHAT THESE ARE NOT.** None of them is a wrong figure, and none of them is the capability itself: the
F3 registration selector and the Renumber-vs-Retain switch are both **CLONED and ATTESTED**, with the vendor
quotes on `VoucherEntryViewModel.SelectedGstRegistrationId` and `VoucherType.RetainOriginalVoucherNo`. These
three are the **edges those two capabilities stop at**, filed here so a later slice does not read our boundary
as the vendor's.

### IV-82 · The vendor's insertion/deletion switch names **deletion** too — we honour it on INSERT only

| | |
|---|---|
| **Severity** | **MEDIUM.** No figure is wrong today, but half an attested setting is unwired, and under the vendor's own default (*Renumber Vouchers*) our deletion behaviour **does not match**: a deletion leaves a gap in a statutory number series where the vendor closes it. |
| **What TallyPrime does** | Names BOTH verbs in one sentence. Verbatim, `help.tallysolutions.com/use-voucher-numbering-methods/` (opened BY CONTENT 2026-10-13, and the two examples below re-verified by a second targeted read of the same page): *"This setting ensures that when you **insert or delete** a voucher, the existing voucher numbers are adjusted automatically."* And for the other option: *"Set this option, if you do not want to change the existing voucher numbers on insertion of new vouchers **or deletion of existing vouchers**."* 🔴 **AND THE PAGE'S WORKED EXAMPLE FOR *EACH* OPTION IS A DELETION, NOT AN INSERTION** — *Renumber Vouchers*: *"If the sequence is 1, 2, 3 and voucher 2 is deleted, the remaining vouchers are renumbered as 1, 2."*; *Retain Original Voucher No.*: *"Deleting voucher 2 from the sequence 1, 2, 3 will result in a sequence of 1, 3."* So deletion is not an aside in the vendor's description of this setting — **it is the behaviour the vendor chose to illustrate it with.** |
| **What we ship** | `VoucherType.RetainOriginalVoucherNo` (schema v66, column `retain_original_voucher_no`) is read by **`VoucherInsertion.Plan` and by nothing else.** `LedgerService.Delete` renumbers nothing and never did — `NextNumber` is `max + 1` computed by scanning, with no stored counter, so deleting the highest-numbered voucher of a type even hands the same number out again (that method says so in its own remarks, and `MasterDeletionRules` bounds it). |
| **The consequence, stated both ways** | Under **Retain Original Voucher No.** our behaviour coincides with the vendor's **by accident**, not by implementation. Under **Renumber Vouchers** — the vendor's documented default and the only behaviour this build had before v66 — a deletion diverges: the vendor closes the gap, we leave it. |
| **Why it was not built with the insert half** | Renumbering on delete rewrites the document number of vouchers that have **already been issued**, and this build's insert path already refuses that outright when any voucher in the shift range carries a live IRN or e-Way bill (`VoucherInsertion.FiledDocumentRefusal`). Wiring the deletion half needs the same freeze applied at `LedgerService.Delete`, which is an engine change on the destructive verb and is **not** a corollary of adding a column. |
| **Fix** | **Its own slice.** Honour the flag in `LedgerService.Delete` behind the identical `MasterDeletionRules.IsFiledStatutoryDocument` freeze the insert path uses, so insert and delete cannot disagree about which documents are frozen. Until then the flag is honestly **half-scoped and labelled**, in `VoucherInsertion`'s own remarks, rather than advertised as the vendor's whole setting. |

### IV-83 · An ALTERATION cannot move a posted voucher between GST registrations — our refusal, not the vendor's

| | |
|---|---|
| **Severity** | **LOW-MEDIUM.** A capability the vendor neither grants nor withholds in print is refused, by name, on screen. The risk filed here is the **label**, not the behaviour: a later slice must not read this refusal as fidelity. |
| **What TallyPrime says** | Only this, and only about **creation**. Verbatim, `help.tallysolutions.com/tally-prime/gst-regular-sales/gst-sales-tally/` (read 2026-10-13): *"For TallyPrime 3.0 & later, if you have multiple registrations, press F3 (Company/Tax Registration) and select the registration under which you want to **create** the voucher."* 🔴 **Nothing sourceable was found about a POSTED voucher**, and this is recorded as vendor **SILENCE**, not as a vendor prohibition — the difference decides whether a future slice is cloning or inventing. |
| **What we ship** | `VoucherEntryViewModel.SelectGstRegistration` returns `RegistrationLockedOnAlterationRefusal` whenever `IsAltering`, `MainWindowViewModel.OpenVoucherRegistrationPicker` raises that same sentence on the notice bar rather than opening a picker whose every row would then be refused, and `RehydrateFrom` seeds the screen from the posted voucher so the alteration still **shows** which registration's return the document belongs to. |
| **The engineering ground** | Moving a posted voucher between registrations is not a field edit: it moves a document **out of one filed return and into another, under a different GSTIN**. That is the wrong-filed-document class this build refuses by construction elsewhere — `GstReportSupport.EnsureRegistrationScoped` throws rather than fold two GSTINs into one return. It is also the exact shape of `LedgerService.Replace` §7.4/§12.8, which refuses a replacement that moves the provisional-state vector for the same reason. |
| **Fix** | **A USER DECISION (R12)** if it is ever wanted. Route **(1)**, recommended and what we ship: keep the refusal, labelled as ours, with the named sentence that tells the operator what to do instead (*"Cancel or delete it and record it again under the other registration"*). Route **(2)**: permit the move — which needs a rule for what happens to a period already filed under the old GSTIN, and that is a returns-amendment question, not an entry-screen one. |

### IV-84 · F3 (Company/Tax Registration) is offered on the ACCOUNTING voucher screen only — the stock, order, payroll and POS screens stamp nothing

| | |
|---|---|
| **Severity** | **MEDIUM**, and it is a **narrowing of scope** rather than a wrong answer — but it is the kind that reads as complete from the outside. |
| **What TallyPrime does** | Does not scope its F3 sentence to a voucher family at all (citation as IV-83). |
| **What we ship** | `MainWindowViewModel.IsVoucherRegistrationSelectable` requires `CurrentScreen == Screen.VoucherEntry`, so the F3 → *Tax Regn* row appears on the **accounting** voucher-entry screen and nowhere else. The stock/order screens (`InventoryVoucherEntryViewModel`), the Manufacturing Journal, Material In/Out, the payroll screens and `PosBillingViewModel` are untouched: they post through other services into other collections, and none of them stamps a registration. |
| **Why it is the half that shipped first** | 🔴 **A caption over a key that stamps nothing is the dead-knob shape this project files as a defect** (an inert Alt+P, three reports that printed blank cells, a verb button that ran `Create()`), so the affordance is withheld where the stamp does not exist rather than painted everywhere. The accounting book is where every GST return is folded from — `GstReportSupport.PostedDirectionalVouchers` walks `Company.Vouchers` — which is why it is the half that closes the four findings behind `T2-121(i)`. |
| **The residual, measured** | On a multi-registration book a **POS bill** and a pure-**inventory** document still attribute to the primary registration with no way to say otherwise. For POS this is a real hole on a Sales document (`PosBillingViewModel` builds its own `Voucher`); for the pure-inventory collection it matters less, because those documents carry no GST legs and no return folds over them — but *less* is not *none*, and it is written here rather than left to be discovered. |
| **Fix** | **Its own slice**, and POS first: `PosBillingViewModel`'s two `new Voucher(...)` sites need the same stamp and the shell needs the F3 row enabled on `Screen.PosBilling`. ⚠️ Note the collision to resolve before building it: on `Screen.PosBilling` the vendor's **Alt+I** is already spent on the tender-mode toggle in this build (census row 5.5's own U-6 chord note), so the POS screen's chord budget is already contested and should be ruled, not assumed. |

---

## 2G. ADDED 2026-10-13 — WAVE 1 TRACK BB: WHAT THE **MULTI MASTERS** SLICE OWNS (census rows 2.12 / 3.3)

> 🔴 **RENUMBERED AT MERGE, 2026-10-16 (wave 46 wave-2, by A12).** This section was authored as **§2F** with
> entries **`IV-82`…`IV-88`**, and `claude/apex-ba-v66-attribution` independently authored a DIFFERENT **§2F**
> with **`IV-82`, `IV-83`, `IV-84`** for different divergences. `ba` landed first and owns those three numbers,
> so this section is **§2G** and its seven entries are **`IV-85`…`IV-91`**. **Nothing was dropped from either
> side — the conflict was resolved hunk by hunk and BOTH sets of register entries are kept.** The collision was
> predicted in `T2-138` and is the schema-version "two live tracks both take the next number" trap hitting the
> IV register; **decide up front which track owns the next IV number, exactly as we now do for schema versions.**

**Scope note.** These came out of *building* the thing `IV-21` asked for, so unlike §2E they are the divergences
a shipped screen now carries. Every vendor sentence quoted below was read off a page opened **BY CONTENT** on
2026-10-13; the four URLs are named per entry. 🔴 **No Tally.ERP 9 page is quoted.** Searches for multi-master
screens surface `/docs/te9rel*/` results (notably *Creating Multiple Stock Categories*) above the TallyPrime
ones; R7 (ruling 14) makes only TallyPrime ground truth and they were discarded.

🔴 **ONE OF THESE SIX GOES AGAINST THE CENSUS RATHER THAN AGAINST THE VENDOR, and it is listed first because it
changes what a future slice would build.** `IV-85` records that census row 2.12's own target — *"two of the
vendor's **SIX** families"* — has **no source behind the number six**. A register that only ever files
"the vendor is silent, so ours is fine" is not being audited.

### IV-85 · "Two of the vendor's **SIX** families" is an uncited count — the vendor page **refuses to close the list**

| | |
|---|---|
| **Severity** | **MEDIUM, and it is a MEASUREMENT defect rather than a product defect.** No customer is harmed. But the number was the stated target of a census row, so a slice built to it would have stopped at six families for no reason, and a reviewer checking "did they ship all six?" would be checking against nothing. |
| **What TallyPrime documents** | A list it explicitly leaves open. Verbatim, `help.tallysolutions.com/tally-prime/charts-of-accounts-tally/`: *"Similarly, you can create other masters such as stock items, groups, employees, **and so on**"*, and the matching *"Similarly, you can **alter** other masters such as stock items, groups, employees, and so on."* The page walks the feature in full **for Ledgers only** — its four headings are *View Chart of Accounts*, *Create Multiple Masters*, *Alter Multiple Masters*, *Delete Multiple Unused Masters* — and enumerates no fixed family set anywhere. |
| **What the families actually are, each on its own page** | **Ledgers**, **Groups**, **Stock Items**, **Employees** (Chart of Accounts page) · **Godowns** (`inventory-storage-using-godowns-locations-tally/`) · **Cost Centres** *and* **Cost Categories** (`cost-centre-or-profit-centre-tally/`) · **Stock Items** again, by screen name (`stock-items-faq/`). That is **at least seven named across pages, plus "and so on"** — not six. |
| **How it got in** | Row 2.12's evidence sentence has been corrected once already (§1.3 item 19 struck a `Multi Ledger`/`MultiLedger` grep that targeted a Tally.ERP 9 name). The "six" appears to have been written in the same pass and was never sourced. It is the same shape as row **2.5**, where the census measured us against `{Automatic, Manual, None}` while the vendor's set was four — *"the TARGET LIST was wrong, so the gap could not have been closed by building to it."* |
| **What was built instead** | Five families — Ledger, Group, **Stock Item**, **Godown**, **Cost Centre** — each with its own citation on `MultiMasterKind`, and **no test anywhere pins a family COUNT**. Pinning six would enshrine an uncited number as fidelity, which is precisely what cost row 3.5 its promotion (`IV-74`). |
| **🔴 Deliberately NOT built, and why** | **Employees** and **Employee Groups** are vendor-attested and are **out of scope by user rulings 29+30** (Area 7, payroll). **Cost Categories** are attested on the cost-centre page and were left for a later slice rather than half-built. **`Delete Multiple Unused Masters`** is a THIRD Multi Masters verb, discovered as a heading on the Chart of Accounts page during this slice — it has **no census row at all** and is owed one. |
| **Fix** | Correct row 2.12's cell to drop "of the vendor's six" and state the attested families with their URLs. **A12's call, not the build track's** — the build track proposes. |

---

### IV-86 · The **◦ Primary** option on the godown grid is ours — the vendor's wording implies a parent is always given

| | |
|---|---|
| **Severity** | **LOW.** It adds a capability rather than withholding one, and it matches what our own single Godown master already stores. |
| **What TallyPrime documents** | A prompt for a parent on every row. Verbatim, `help.tallysolutions.com/inventory-storage-using-godowns-locations-tally/`: *"If you select **Under Godown > All Items**, you will be prompted to select the parent godown for each godown name that you specify under the **Name** column."* The header name **Under Godown** and the column name **Name** are the vendor's and are cloned exactly. The page does not say what happens for a godown that has no parent. |
| **What we ship** | A `◦ Primary` sentinel in the per-row picker (`Guid.Empty`, mapped back to `null` by `ParentIdOrNull`). |
| **🔴 Why it is not optional for us** | **Without it the Multi Godown Alteration screen refused itself.** The first draft loaded every godown, found `Main Location.ParentId == null`, could represent it with no picker option, and refused the whole batch with *"Row 1 (Main Location): pick a parent godown"* — over a grid the operator had not touched. Main Location is the only godown most companies have. A multi screen that cannot express what the single screen stores cannot show the company's own data. |
| **Fix** | None proposed. Labelled and kept. |

---

### IV-87 · The **Multi Ledger Alteration** header acts as a **filter**, and reloading it discards uncommitted edits

| | |
|---|---|
| **Severity** | **LOW-MEDIUM.** The discard is a real surprise an operator can meet. |
| **What TallyPrime documents** | Only the verb. Verbatim, `help.tallysolutions.com/tally-prime/charts-of-accounts-tally/`: *"In **Chart of Accounts**, press **Alt+H** (Multi-Masters) > **Multi Alter** > press **Enter**. In the **Multi Ledger Alteration** screen, change the name of ledger, **Group**, and **Opening Balance** of the ledgers."* **The page never says what the header field does on the alteration screen** — on the CREATE screen it says the field "defaults to All Items" and sets the parent for every row. |
| **What we ship** | On Alter the header selects which masters LOAD (`All Items` loads them all), and changing it re-reads the grid from the company. The screen's own hint changes wording with the verb ("…to **load** only its ledgers" vs "…to **put** every row under it") so the two meanings are not silently interchangeable. |
| **🔴 The surprise, stated rather than hidden** | Changing the header after editing rows **discards those edits**, because the reload comes from the company. |
| **Fix** | If a user ruling asks for it: warn before a reload that would discard pending edits, or re-apply them by id. Not built on a guess. |

---

### IV-88 · What Multi **Alter** may change is narrower than the single-master screens — three exclusions, each preventing wrong money or a wrong quantity

| | |
|---|---|
| **Severity** | **LOW**, and the vendor records a limit of the same shape on its own side. |
| **What TallyPrime documents** | For ledgers, exactly what we allow: *"change the name of ledger, **Group**, and **Opening Balance**"* plus *"To remove the opening balances from all the ledgers, press **Alt+B** (Zero Opening Balance)"* (`charts-of-accounts-tally/`). For stock items it documents its OWN reduction: *"Currently, TallyPrime does not support viewing and editing all the details related to stock items in the **Multi Stock Item Alteration** screen"* (`stock-items-faq/`). It does **not** enumerate which fields its stock-item alteration screen does carry. |
| **What we ship** | Alter edits the **name** and the **parent**, plus the **Opening Balance + Dr/Cr** on the ledger grid. Three exclusions, each with an engineering reason: a stock item's **base unit** is never re-assigned (it would silently reinterpret every quantity already recorded against it — the same exclusion `StockItemMasterViewModel` makes); a stock item's **opening quantity** is never re-applied (it would ADD a second opening allocation on every accept and multiply opening stock, which is closing stock, which is the Balance Sheet); and a **primary** group is not loaded into the group grid at all (it has no parent to show and its Nature of Group is not alterable here). |
| **🔴 A fourth exclusion that is NOT a design choice but a consequence of our own data model** | A ledger under the reserved **Profit & Loss** head is excluded from the alteration grid. `Company.ProfitAndLossHead` is a `Group` deliberately **absent from `Company.Groups`** — which is why `FindGroupOrHeadByName` exists beside `FindGroupByName` — so no group picker in this application can offer it. The first draft loaded the seeded *Profit & Loss A/c* ledger anyway and refused the whole untouched batch with *"Row 4 (Profit & Loss A/c): pick a group"*. Excluding it is the conservative answer; the alternative, putting the reserved head in the picker, would newly permit moving **ordinary** ledgers under it, which no source asks for. |
| **⚠️ AND A LATENT DEFECT IN THE *SINGLE* LEDGER MASTER, FOUND HERE AND NOT PATCHED HERE** | `LedgerMasterViewModel.ForAlter` resolves its picker with `SelectedGroup = Groups.FirstOrDefault(g => g.Id == ledger.GroupId) ?? SelectedGroup`. For the P&L A/c ledger that lookup **MISSES** and falls back to whatever was already selected, so the screen shows a group the ledger is **not** under — and accepting would silently **RE-PARENT** it. Outside this slice; **owed a TIER register row.** |
| **Fix** | The three design exclusions: keep, labelled. The P&L exclusion: revisit only alongside the single-master defect above, because they share a root cause. |

---

### IV-89 · The stock-item grid's **column set**, and its read-only computed **Amount**, are ours

| | |
|---|---|
| **Severity** | **LOW.** |
| **What TallyPrime documents** | The screen **names**, and nothing about its columns. `help.tallysolutions.com/stock-items-faq/` gives *"Alt+H (Multi-Masters) to open the **Multi Stock Item Creation** or **Multi Stock Item Alteration** screens"* — both cloned verbatim as our titles. 🔴 **The column set could not be sourced.** Web-search summaries offer *"Name of Items, Units, Opening Qty, Rate, and Amount"*, but **no page this project opened by content carries those strings** — `charts-of-accounts-tally/`, `manage-stock-item-tally/`, `tally-prime/inventory/manage-stock-item-tally/` and `tally-prime/vat-masters/india-vat-stock-item-tally/` were each opened and each lacks them. **A search snippet is not a citation**, so the column set is recorded as OURS. |
| **What we ship** | `Name of Item · Under · Units · Opening Qty · Rate · Amount`, with **Amount read-only and computed** as Qty × Rate. |
| **🔴 Why Amount is not editable, which is a deliberate step AWAY from the reference product** | TallyPrime's grids generally let an operator key an Amount and back-solve the Rate. We do not: two editable boxes over one derived third are **three ways to disagree about an opening valuation**, and an opening valuation is Balance-Sheet money. The cell is blank whenever either input is blank or unparseable, so it never shows a figure the batch would refuse. |
| **Also ours on this family** | A **rate with no quantity** is refused rather than silently discarded; the cost grid's columns are `Name of Cost Centre · Category` with **no parent column**, so every centre it creates is top-level (a per-row parent picker would have to be re-scoped to each row's own category to keep the domain's *"a parent must be in the SAME category"* invariant, and a picker that silently offers an invalid parent is worse than no picker — re-parent from the single Cost Centre master). |
| **Fix** | If the column set is ever sourced, reconcile. Until then: labelled. |

---

### IV-90 · Multi Masters is reachable from the **Create cascade** as well as from Alt+H, and the Alt+H column names the family on every row

| | |
|---|---|
| **Severity** | **LOW** — additive. |
| **What TallyPrime documents** | One door, and the family taken from context. Verbatim, `help.tallysolutions.com/tally-prime/charts-of-accounts-tally/`: *"Press **Alt+G** (Go To) > type or select **Chart of Accounts** > **Ledgers** and press Enter"*, then *"Press **Alt+H** (Multi-Masters) > **Multi Create**"*. The menu offers two rows — Multi Create / Multi Alter — and the master **family** comes from whichever Chart of Accounts the operator is standing in. |
| **What we ship** | **Alt+H is now bound** (census row 2.12 recorded it as unbound and it was: the only `Key.H` arms in the shell were two `Ctrl+H` arms). Our Chart of Accounts is **one accounting tree holding groups and ledgers together**, so there is no single family to infer — the Alt+H column therefore names the family on every row, under a header per verb. The create grids are ALSO reachable through `Masters → Create → Multi Masters`, which is the route that shipped in PR #54 and whose tests still hold. |
| **Why** | The UI contract requires every capability to be reachable by the arrows-and-Enter cascade and **never only by a chord**. The chord ADDS the vendor's route rather than replacing ours. |
| **Ruling 25 honoured** | No **Display** row is offered on either verb, and a test asserts the column contains no row whose label mentions "Display". |
| **Fix** | None proposed. |

---

### IV-91 · 🔴 ADDED 2026-10-16 — **all-or-nothing commit** on both verbs is ours, and it was BROKEN on the Alter verb before it was true

| | |
|---|---|
| **Severity** | The divergence is **LOW** and additive. **The defect it is recorded alongside was BLOCKING**, and it is written here because §2F is the slice's own register and the slice shipped the claim before it shipped the behaviour. |
| **What TallyPrime documents** | **Nothing.** None of the four pages reached (`charts-of-accounts-tally/`, `stock-items-faq/`, `inventory-storage-using-godowns-locations-tally/`, `cost-centre-or-profit-centre-tally/`) says what happens to the other rows of a multi-row batch when one row is refused. Searched by content; no sentence speaks. **Ours, labelled (ruling 9).** |
| **What we ship** | One bad row refuses the WHOLE batch, naming the offending row, on Multi Create and Multi Alter alike. ⚠️ **Whether the operator's typing survives depends on WHICH refusal fired, and the earlier unqualified claim here that it always does was measured FALSE by the wave-2 review.** A *screen-level* refusal (empty name, in-batch duplicate, no parent, unparseable opening balance) returns before any write and leaves the grid exactly as typed, on both verbs — the bad row is corrected in place. An *engine* refusal on the **Alter** verb reloads the grid from the restored book (`LoadExistingRowsPreservingMessage` → `LoadExistingRows`), so **every edit in the batch is discarded and must be retyped**. Pinned by `MultiMasterAlterRollbackTests.After_a_refusal_the_grid_redisplays_the_ORIGINAL_values`; preserving the typing over an engine refusal is an **open decision**, not an oversight. |
| **Why** | A partial write leaves the operator guessing which of twenty names landed, and the engine's uniqueness guard structurally cannot see a name typed twice in the same batch (neither copy exists yet), so a batch-level pass is needed regardless. |
| 🔴 **What was wrong, and how it was found** | The ALTER arm pre-validated name / in-batch duplicate / parent / opening-balance and then wrote row by row. The refusals the **engine** owns fire inside that loop, so a batch refused on row 3 had already written rows 1–2 into the shell's **live** aggregate; the screen said "refused" and the **next unrelated save made it durable**. Reproduced in three families by the wave-1 adversarial review. Two statements in our own source were false: the class doc's all-or-nothing claim (true of Create, false of Alter) and the catch block's "the in-memory aggregate is reloaded from disk by the caller's Escape/re-open" — `CompanyStorage.Load` has exactly two call sites, company-open and company-unlock, and **neither is Escape**. |
| **Fix** | **Done 2026-10-16.** `Apex.Ledger.Services.MasterStateSnapshot` — a rollback point taken before the first write and restored on any refusal. It is built by **reflection over every writable property** of every master in the six covered collections, not from a hand-written field list, so a property added later is covered the day it is added; the completeness test writes a property no batch path touches and proves it comes back. It also undoes `RecomputeNatureFor`'s nature cascade over descendants that were never rows of the batch. A fuller pre-validation was rejected as **unsound**: the cycle and same-category guards judge the state the book will be in once the other rows are applied. Evidence is a re-read **from SQLite after a later unrelated save**, plus mutation — deleting the restore reddens five named tests. |

---

### IV-92 · 🔴 ADDED 2026-10-18 — a **MIS-CITED** divergence: the Sales-ledger hiding rule is TWO INDEPENDENT conditions, and on condition (1) **we MATCH**

| | |
|---|---|
| **Severity** | The mis-citation is **MEDIUM** — it sat in shipped source and in the view, and it described our behaviour as wrong in the **opposite direction** to the truth. The residual divergence is **LOW** and open. Census row **2.6**. |
| **What was claimed in our own source** | `VoucherEntryViewModel.VoucherClass.cs` stated the vendor's rule was *"CONDITIONAL on two things, not one: … a voucher class … **AND** if F12 > 'Select common ledger account for Item allocation' is set to **No**"*, and concluded that `ShowStockLedgerPicker` is *"a NARROWER rule than the vendor's"* — i.e. that we **over-hide** the field. `MainWindow.axaml` repeated it. |
| **What the vendor actually publishes** | **[web]** `help.tallysolutions.com/accounting-faq/`, re-fetched by content 2026-10-18. A lead-in, *"The field to select the Sales ledger is not available, if:"*, followed by a **numbered list of two items** — (1) *"You have selected a voucher class to automate the sales details."* (2) *"F12 (Configure) > Select common ledger account for Item allocation is set to No."* **There is no "and" and no "or" on the page.** Two numbered items under "not available if" are two independent sufficient conditions. |
| **What that makes true** | On condition (1) **we match exactly** — we are not narrower there and we do not over-hide. `ClassSuppliesValueLedgers` tests `LedgerAllocations.Count > 0`, which is the right reading of *"to automate the sales details"*: the vendor's own round-off class (`round-off-invoice-and-ledger-values/`) carries an Additional Accounting Entry and **no** Default Accounting Allocation, automates no sales detail, and must keep the field. Pinned by `A_round_off_only_class_automates_no_sales_detail_so_the_value_ledger_field_survives`. |
| **What remains ours** | Condition (2) is unmodelled: we never hide the field for the F12 flag alone. **Recorded as OURS, labelled, and deliberately NOT closed this wave** — see IV-93. |
| **Fix** | Mis-citation corrected in place in both files 2026-10-18, with the struck text kept visible. The residual gap is IV-93's. |

---

### IV-93 · 🔴 ADDED 2026-10-18 — **"Select common ledger account for Item allocation" is not a flag we may ship alone**: it needs per-item accounting allocation, which does not exist here

| | |
|---|---|
| **Severity** | **MEDIUM**, open, and deliberately left open. Census row **2.6**, third clause. |
| **What TallyPrime documents** | **[web]** `help.tallysolutions.com/accounting-faq/` names `F12 (Configure) > Select common ledger account for Item allocation` and states that setting it to **No** makes the common Sales-ledger field unavailable. The vendor's alternative is per-item ledger selection — the Accounting Details the item line then carries. |
| **What we ship** | Nothing for it. Every item invoice in this product resolves **exactly one** value ledger (`SelectedStockLedger`, or the class's `LedgerAllocations`). 🔴 **And the absence is STRUCTURAL, not just a missing screen:** `Apex.Ledger.Domain.VoucherInventoryLine` has **no ledger field of any kind** — its whole surface is `StockItemId`, `GodownId`, `Quantity`, `BilledQuantity`, `Rate`, `Direction`, `BatchLabel`, `UnitId`, `TrackingNumber`, `CostTrackingNumber`. There is nowhere for a per-item ledger to be stored. |
| 🔴 **Why the flag was NOT added** | Adding the switch alone would hide a **required** field and offer no substitute: the invoice would have no value leg and no field left to name one with. That is the unreachable-capability defect this project has shipped before, dressed as a closure. The honest state is an open divergence. |
| **Fix** | Build per-item accounting allocation first (its own row of work, and — because `VoucherInventoryLine` would gain a stored field — **it needs a schema migration**, so it cannot be a side-effect of any track that is forbidden one). Only then does the F12 switch become a two-line gate on top of it. Until then the field is always offered, which is the vendor's behaviour whenever condition (2) does not hold and is never wrong money. |

---

### IV-94 · 🔴 ADDED 2026-10-18 — a voucher class on an **accounting (service) invoice**: no TallyPrime source speaks, so the item-invoice gate is **ours**

| | |
|---|---|
| **Severity** | **LOW–MEDIUM**, open. Census row **2.6**, second clause. |
| **What we ship** | `ActiveVoucherClass => IsItemInvoice ? SelectedVoucherClass?.Class : null`. A class is therefore unreachable on an accounting invoice; `AcceptAccountingInvoice` is a separate path that never consults one. |
| **What TallyPrime documents** | **Nothing, either way — searched by content and stated as a finding.** `voucher-types-tally/` (the product's own Voucher Class page), `accounting-faq/`, `accounting-entry-tally/` and `round-off-invoice-and-ledger-values/` were each opened; none mentions a voucher class on an accounting / service invoice, and none restricts a class to item invoices. The round-off page says only to *"enter the sales details"*. |
| 🔴 **What must NOT be cited for it** | The pages that **do** document a class in accounting-invoice mode are **Tally.ERP 9** — `docs/te9rel60|63|64/Tax_India/Service_tax/Voucher_Class_for_Sales_Accounting_Invoice.htm` and `article/Tally.ERP9/…`. Under ruling 14 ERP-9 is not ground truth for this clone, and those pages must not be used to justify building the path. |
| **Fix** | None taken. Lifting the gate would let a class post money on a screen no TallyPrime page says it governs. Settle the vendor's behaviour by observation first; the gate is then either confirmed or a two-line change. |

---

### IV-95 · 🔴 ADDED 2026-10-18 — the voucher class's **"Remove if Zero"** is keyed, stored and displayed, and is **provably inert**: we always behave as if it were *Yes*

| | |
|---|---|
| **Severity** | **LOW** on money (it can only add or withhold a **nil** line), but **MEDIUM as a capability claim** — the operator sets a switch, sees it read back "Yes"/"No" on the class row, and it changes nothing. Census row **2.6**. |
| **What TallyPrime documents** | **[web]** `help.tallysolutions.com/round-off-invoice-and-ledger-values/`, **verbatim**: *"**Remove if Zero** – Set it to **Yes** to remove the ledger from the invoice if the ledger value is zero."* `/tally-prime/excise-for-importer/ei-configure-vch-class-customs-duty-tally/` carries the same field on an Additional Accounting Entry without explaining it. ⚠️ **Precision: only the *Yes* arm is quoted.** That *No* leaves the nil ledger on the invoice is the **implication** of a switch whose documented purpose is removal — it is not a sentence on the page, and it is marked as an implication here rather than dressed as a citation. |
| **What we ship** | The field is captured (`VoucherTypeMasterViewModel:400`, `:573`), stored (`SqliteCompanyStore:6958`), displayed (`:437`, as "Yes"/"No") — and read in **exactly one place in `src/`**, `VoucherClassPosting.cs:125`. That read is immediately followed by the same unconditional test: `if (amount == Money.Zero && entry.RemoveIfZero) continue;` then `if (amount == Money.Zero) continue;`. **Both arms `continue`, so the flag changes no control flow whatever.** The rounding pass (pass 2) never consults it at all. |
| **Why it is inert, and why that is not simply a bug to delete** | `EntryLine.Amount` is documented *"Magnitude, always > 0 (a zero line is invalid in Phase 1)"* — the ledger model **cannot represent a zero line**, so the *No* behaviour is unreachable by construction, not by oversight. We therefore always behave as *Yes*. |
| 🔴 **No test was written for it** | Pinning the current behaviour would enshrine **our** divergence as fidelity — the failure this project has already made four times. The honest record is this row. |
| **Fix** | Either (a) let `EntryLine` carry a zero-magnitude line so *No* can show the nil ledger, which is a change to the ledger core and far beyond this field, or (b) remove the switch from the master screen and say in the UI that a nil additional entry is never shown. **(b) is the smaller honest option and is a user decision, not ours.** Until one is taken, the switch should at minimum stop being offered as if it did something. |

---

## 2H. ADDED 2026-10-16 — SCHEMA v67: THE AREA-2/3 MASTER-FIELD STORAGE MIGRATION (census 2.4 / 2.7 / 2.9 / 2.11 / 3.7)

> 🔴 **RENUMBERED AT MERGE, 2026-10-18 (wave 46 wave-3, by A12), AND THE SECTION LETTER WITH IT.** This section was authored as **§2G** carrying **`IV-85`…`IV-91`** and then **`IV-92`…`IV-94`**, on a branch cut before `claude/apex-bb-multimaster` (PR #165) and `claude/apex-bk-voucher-class` (PR #167) landed. **BOTH of those had already taken those numbers for entirely different divergences** — `bb` owns §2G and `IV-85`…`IV-91`, `bk` owns `IV-92`…`IV-95`. This section is therefore **§2H** and its ten entries are **`IV-96`…`IV-105`**. **Nothing was dropped from either side; the conflict was resolved hunk by hunk and every register entry on both sides is kept**, and the three cross-references in `BudgetVariance.cs`, `CanonicalCostCategoryAliasRoundTripTests.cs` and `CostCentreBudgetVarianceTests.cs` were moved with them. ⚠️ **THIS IS THE SECOND WAVE RUNNING IN WHICH THE IV REGISTER HIT THIS TRAP** — see the identical note on §2G and `T2-138`. It is the schema-version *"two live tracks both take the next number"* hazard, on a register instead of a migration, and a conflict-free merge would have published duplicate headings rather than flagging it. **Decide up front which track owns the next IV number, exactly as we now do for schema versions.**

**Scope note.** These five came out of **building** the twenty-two master-field columns, so each one names a
line this wave shipped rather than a line a read-only pass observed. Every vendor sentence quoted below was
opened **BY CONTENT** on 2026-10-16 and read off the page. 🔴 **No Tally.ERP 9 page is quoted** — R7 (ruling
14) makes only TallyPrime ground truth. 🔴 **`IV-75` (the base-currency alteration refusal) IS DELIBERATELY
UNTOUCHED BY THIS WAVE.** The vendor contradicts our refusal, that is a **USER DECISION**, and this track's
brief said in terms: build the formatting options and leave the refusal alone. It did.

---

### IV-96 · 🔴 **DECLINED, NOT BUILT: census row 2.10's "no period" is NOT a vendor gap — the Scenario Creation screen has no period field**

| | |
|---|---|
| **Severity** | **NONE as a divergence — this is a CENSUS CORRECTION, and it is recorded here because the alternative was shipping an invention under a fidelity row.** |
| **What TallyPrime does** | `help.tallysolutions.com/tally-prime/financial-controlling/scenarios-tally/`, opened **BY CONTENT** 2026-10-16: the Scenario Creation screen's fields are **Name**, **Include actuals**, and the voucher types to **Include** / **Exclude**. **There is no period, no From and no To on the master.** The period is chosen on the REPORT the scenario is applied to. |
| **What we ship** | The same three. `scenarios` has exactly `id, company_id, name, include_actuals`. |
| **What was asked for** | The v67 brief named *"a scenario period from/to (2.10)"* as one of the six rows the migration carries, on the strength of census row 2.10's own cell (*"no period"*). |
| **What was done** | **Nothing — and that is the result.** No `scenarios.period_from` / `period_to` column was added. Building it would have been an INVENTION shipped under a fidelity row, and a round-trip test over it would have **pinned the wrong answer** — the failure this project has now hit three times. |
| **Fix** | **Census row 2.10's "no period" clause should be STRUCK by A14/A12**, not carried forward. The absence is pinned by `MasterFieldsV67SchemaTests.The_scenario_master_gains_no_period_because_the_vendor_screen_has_none`, which asserts the four columns exactly, so a later wave adding them has to come to this entry and argue against the page. ⚠️ The row's OTHER clauses (no Alter, no Delete, `Scenario.ExcludeType` with no Desktop caller) are untouched and still open. |

---

### IV-97 · One alias per master, where the vendor says **"multiple aliases"**

| | |
|---|---|
| **Severity** | **LOW.** Nothing is mis-stated on a document; an operator who wants a second alias simply cannot record one. |
| **What TallyPrime does** | `help.tallysolutions.com/cost-centre-or-profit-centre-tally/`, opened by content 2026-10-16, in the Cost **CATEGORY** section as well as the Cost Centre section: *"**Name &amp; alias**: As in other masters, you can specify multiple aliases."* |
| **What we ship** | **ONE** alias. v67 added `cost_categories.alias` (census 2.7 — the field the row was DEMOTED for on 2026-10-04), matching `cost_centres.alias`, `godowns.alias`, `stock_items.alias` and every other master in this product, all of which are single. |
| **Why** | Widening every master from a column to an alias collection is a change across the schema, the readers, the writers, the Io canonical formats and every master screen. It is **not smuggled in under row 2.7**, whose gap was the absence of ANY alias on the category. |
| **Fix** | Its own slice. Recorded so the next reader does not take the single alias for fidelity. |

---

### IV-98 · A cost-centre budget is **one measure per line**, where the vendor's Cost Centre Budget screen carries **three figures per centre**

| | |
|---|---|
| **Severity** | **LOW–MEDIUM. No posted figure moves, but the SHAPE of a cost-centre budget differs, so an operator coming from the reference product must enter it differently.** |
| **What TallyPrime does** | `help.tallysolutions.com/budgets-tally/`, opened by content 2026-10-16: the budget screen offers *"Set **Groups** to **Yes**"*, *"Set **Ledgers** to **Yes**"* and *"Set **Cost Centres** to **Yes**"*, and *"In the **Cost Centre Budget** screen, select the required **Cost Centre**, **Expenses**, **Income** and **Closing Balance**."* — i.e. **three figures against one centre**. |
| **What we ship** | v67 added `budget_lines.cost_centre_id` and `BudgetLine.ForCostCentre`, so the **target** is now faithful (the gap census row 2.9 names is closed). But a `BudgetLine` carries **one** `BudgetType` and **one** amount, so a three-figure cost-centre budget is expressed as up to **three LINES** against the same centre. |
| **Why** | `BudgetLine`'s one-measure shape is shared with the group and ledger targets and with `BudgetVarianceReport`, which emits one row per line. Giving the cost-centre target three columns would have forked the line model. |
| **Fix** | Recorded, not built. ⚠️ Note the related invariant that DID have to change: `BudgetMasterViewModel.SameTarget` now compares `CostCentreId`, because every cost-centre line has `GroupId` and `LedgerId` both null and the two-field test made all of them compare EQUAL — budgeting a second centre would have overwritten the first. Mutation **M2** reddens `Budgeting_a_second_cost_centre_adds_a_line_rather_than_overwriting_the_first`. |

---

### IV-99 · A cost centre has **no opening balance**, so *On Closing Balance* on a cost-centre budget means *cumulative allocations to date*

| | |
|---|---|
| **Severity** | **LOW, but it is an arithmetic reading and therefore worth naming.** |
| **What TallyPrime does** | Names a *Closing Balance* column on the Cost Centre Budget screen (`help.tallysolutions.com/budgets-tally/`, opened by content 2026-10-16) and does not define, on that page, what it is computed over. |
| **What we ship** | `BudgetVarianceReport.CostCentreActualSigned`: `OnClosingBalance` sums every **counted** allocation dated on or before the period end; `OnNettTransactions` bounds it below by the period start. A cost allocation exists only on a posted voucher line — **there is no opening-allocation master anywhere in this schema** — so the two measures differ only by the lower bound. Both measures **consolidate the centre's whole subtree** (BF-2, 2026-10-18 — see `IV-102`). 🔴 **CORRECTED 2026-10-18 (BF-3):** this row used to end *"The voucher filter is the SHARED `LedgerBalances.CountsAsOf`, so the budget's 'actual' agrees with the Cost Centre Summary for the same window rather than disagreeing with it."* **The second half of that was false and is struck.** The filter IS shared; the **sign rule is not**, and the two reports disagree by 8,000 on a measured three-voucher fixture. See `IV-101`. |
| **Why** | Any other reading would require an opening balance the model does not have. |
| **Fix** | Recorded. If a later slice gives cost centres opening allocations, this reading must be revisited. |

---

### IV-100 · The eleven new Voucher Type fields are an **ELECTION ONLY** — v67 stores them and nothing acts on them

| | |
|---|---|
| **Severity** | **MEDIUM as a RISK OF OVERSTATED CLOSURE, which is the failure this register exists to catch — three slices have shipped green holding 34, 42 and 17 defects. Nothing a customer sees is WRONG; what would be wrong is reading census row 2.4 as closed.** |
| **What TallyPrime does** | `help.tallysolutions.com/voucher-types-tally/`, opened by content 2026-10-16, carries all eleven on the Voucher Type screen and **acts on each**: effective dates add a voucher-entry field and drive ageing, *Optional by default* opens a new voucher unposted, the Printing block feeds the printed document, and the Invoice Sharing block really does share. |
| **What we ship** | v67 captures, stores, round-trips and **surfaces on the master** the operator's election on all eleven (`VoucherTypeMasterFields`). It does **NOT**: add the voucher-entry effective-date field or prefer it for ageing; open a new voucher as Optional; change any accounting allocation; send a WhatsApp message (this product's WhatsApp surface is an **offline** document/link builder, census 14.10 — **nothing is transmitted**); generate a payment link or QR code (**none exists anywhere in this product**); or change what the print path emits. |
| **Why** | Each is its own slice. Claiming otherwise is the "overstated closure" defect class. |
| **Fix** | **Census row 2.4 must stay `PARTIAL`.** The *fields* are no longer missing and are no longer zero-hit; the *behaviours* are. Said here, in the service record and on each property, so three independent readers meet it. |

---

### IV-101 · A cost-centre budget's *actual* **nets Dr − Cr**, while the Cost Centre Break-up **sums magnitudes** — the two disagree and **no vendor sentence picks a winner**

| | |
|---|---|
| **Severity** | **MEDIUM. Two of our own reachable reports put DIFFERENT figures against the same cost centre for the same window — 8,000 apart on a three-voucher fixture — and until 2026-10-18 the source comment beside the money asserted that they AGREED.** |
| **What TallyPrime does** | **Not known, and this is the honest answer.** `help.tallysolutions.com/budgets-tally/`, opened by content 2026-10-16 and re-opened 2026-10-18, shows a Cost Centre Budget screen carrying *"Cost Centre, Expenses, Income and Closing Balance"* — **three** figures, splitting debit and credit before any sign question arises. This product carries **one** measure per line (`IV-98`), so the vendor's shape does not map onto either convention and **neither rule can be attributed to the vendor**. The page does not define the Actuals column's arithmetic for a cost centre. |
| **What we ship** | `BudgetVarianceReport.CostCentreActualSigned` signs each allocation by its parent entry line's Dr/Cr side, sums, and the caller reports the magnitude of the **net**. `CostReports.BuildCostCentreBreakup` sums allocation **magnitudes** and never reads the line's side. A centre carrying 4,000 Dr expense and 5,000 Cr revenue in one window is therefore **9,000** on the Break-up and **1,000** on the Budget Variance. Same centre, same window, same `LedgerBalances.CountsAsOf` voucher filter. |
| **Why** | The netted reading falls out of sharing the group and ledger arms' "signed total, then magnitude" convention. It was never chosen against the magnitude reading, because nobody had noticed the two differed — the comment said they agreed. |
| **Fix** | **Recorded, NOT silently resolved.** 🔴 A test pins the disagreement rather than blessing it: `Apex.Ledger.Tests.CostCentreBudgetVarianceTests.A_mixed_sign_centre_nets_while_the_Break_up_sums_magnitudes` asserts the measured 8,000 gap and says in its own doc comment that it is **a divergence tripwire, not a fidelity assertion**. A later wave that rules on the convention must change that test deliberately. ⚠️ **Do not "fix" this by making the two agree until a source says which one is right** — guessing is how row 3.5 lost its promotion. |

---

### IV-102 · A cost-centre budget **consolidates the centre's whole subtree** — vendor-grounded, and it CLOSES a wrong figure rather than opening a divergence

| | |
|---|---|
| **Severity** | **This entry records a FIX, not a divergence. It is here because the behaviour it describes was wrong on the withheld v67 branch and a reader of `IV-98`/`IV-99` needs to know which way it now goes.** |
| **What TallyPrime does** | `help.tallysolutions.com/cost-centre-or-profit-centre-tally/`, opened by content 2026-10-18: *"Such Cost Centres can be created in a hierarchical structure to get a **consolidated** view of the allocation"*; *"You can create multiple Cost Centres (also known as Profit Centres) in a hierarchy to get a consolidated view of the allocations made to each business unit, employee, project, department, and so on"*; and, of the Sales Department worked example, *"Once the hierarchy is created whenever you allocate an expense to any of the employees, **it would also become part of the relevant department**."* |
| **What we ship** | **We now match.** `CostCentreActualSigned` walks `ClassificationRules.CostCentreIsUnder`, so a budget on a parent centre counts every allocation to it **or to any centre under it, at any depth** — the same rule the group arm of the same method uses for ledgers, and the same rule the product's own `CostCentreLine.RolledUpTotal` already used. |
| **Why it is recorded** | 🔴 **Before 2026-10-18 the arm matched `a.CentreId == centreId` with no descendant walk.** On a Delhi(6,000 Dr) + Delhi-North(3,000 Dr) book with a 9,000 budget on Delhi, the Budget Variance report said *actual 6,000, variance −3,000* — **a 3,000 under-spend that did not exist**, on a report a user can open. Nothing caught it because no test anywhere posted an allocation against a cost-centre budget, and the one test that existed asserted `Actual = 0` under a doc comment claiming it took "a real actual from a posted allocation". |
| **Fix** | **Done.** Seven tests in `Apex.Ledger.Tests.CostCentreBudgetVarianceTests` post real vouchers. Mutation **M-BF2** (restore `a.CentreId == centreId`) reddens three of them with the original wrong figure, *Expected 9000.00 / Actual 6000.00*; mutation **M-BF2b** (match any existing centre) reddens six, proving the walk is **directional** and not "every centre in the category". |

---

### IV-103 · The **Default bank** picker is scoped to **bank ledgers**, by OUR predicate — the vendor says "a bank" and nothing more

| | |
|---|---|
| **Severity** | **LOW. It narrows an election (`IV-100`) rather than moving a figure — but the previous behaviour let Sales, Capital or Purchase be a voucher type's "default bank", which is not a thing.** |
| **What TallyPrime does** | `help.tallysolutions.com/voucher-types-tally/`, opened by content 2026-10-18, under *Set up printing options*: *"Select a **bank** in Default bank to print its details on the vouchers."* and *"(Applicable to Sales voucher types)"*. 🔴 **The page says "a bank" and stops there** — it does not say which ledgers the list contains, nor name a group. |
| **What we ship** | The picker lists ledgers under the **Bank Accounts / Bank OD / Bank OCC** chain via `ClassificationRules.IsBankGroup`, plus the "◦ No default bank" row. **The PREDICATE is ours**, not a vendor clause; it is the one Bank Reconciliation, the Cheque Register and the Deposit Slip already share, so one screen cannot drift from another on what counts as a bank. ⚠️ We do **not** scope the field to Sales voucher types as the vendor's parenthesis does, and we do not print the bank's details on anything — the field remains an election (`IV-100`). |
| **Why** | Offering every ledger was the state v67 shipped (BF-5). Picking the existing shared predicate rather than inventing a new rule is the smallest honest narrowing. |
| **Fix** | Recorded. A **saved** non-bank id from a pre-filter book is still offered, captioned *"(not a bank — saved earlier)"*, so an unrelated alteration cannot silently clear it. Mutation **M-BF5** (drop the `Where`) reddens `The_default_bank_picker_offers_bank_ledgers_only` and `A_saved_non_bank_default_survives_being_opened_for_alteration`. |

---

### IV-104 · 🔴 **NOT A DIVERGENCE — A DEFECT, FOUND AND FIXED HERE: v67's Default bank made a book PERMANENTLY UNSAVABLE on the second save**

| | |
|---|---|
| **Severity** | 🔴 **BLOCKING, and it reached neither the builder's report nor the reviewer's finding list.** Set a Default bank on any voucher type; the first save succeeds; **every later save of that company fails and rolls back entirely** — every master, every voucher. The operator cannot save their book again by any route and is told only *"FOREIGN KEY constraint failed"*. |
| **What TallyPrime does** | Not applicable. This is our own storage defect, not a fidelity question. |
| **What went wrong** | `Save` is delete-all-then-reinsert. `DeleteCompanyRows` runs `DELETE FROM ledgers` roughly **25 lines BEFORE** `DELETE FROM voucher_types`, and v67 gave `voucher_types` a `default_bank_ledger_id REFERENCES ledgers(id)`. The first save is fine because the database holds no such row yet. The second finds the stored row pointing at the ledger being deleted. **This is EXACTLY the v62 voucher-class trap already documented twelve lines above the offending statement**, repeated by v67 for a new column. `budget_lines.cost_centre_id`, the other FK v67 added, is safe only by luck of ordering. |
| **Why nothing caught it** | Every v67 test saved such a book **exactly once**. Both new FK columns were put through `MasterDeletionForeignKeyCoverageTests`, which guards *deleting the master* — a different question from the store's delete ORDER during an ordinary save. A green suite proved nothing. |
| **Fix** | **DONE.** `UPDATE voucher_types SET default_bank_ledger_id = NULL WHERE company_id = $cid;` immediately before the ledgers delete — the same child-clear the POS and v47 numbering tables already use. The aggregate rewrites the column moments later, so nothing is lost. Three tests in `VoucherTypeDefaultBankResaveTests`; mutation **M-BF8** (drop the clear) reddens all three with the original `SQLite Error 19: 'FOREIGN KEY constraint failed'`. ⚠️ **Lesson for the next migration that adds an FK:** ask where BOTH tables sit in `DeleteCompanyRows`, and save the fixture TWICE. |

---

### IV-105 · **20 of the 22 v67 fields never reach the canonical transport** — Export → Import silently drops them

| | |
|---|---|
| **Severity** | **LOW-MEDIUM. Silent data loss on a user-reachable Export/Import pair.** It cannot crash and it is not a regression, but a book exported and re-imported comes back missing elections the operator made. **Filed here because it was NOT filed anywhere — that omission is the defect this register exists to catch.** |
| **What TallyPrime does** | Not the question. This is our own transport completeness, not a fidelity claim. |
| **What we ship** | Of v67's five rows, only the **cost-category alias** and the **cost-centre budget target** reach `CanonicalModel` / `CanonicalXml` / `ImportPlan` — the alias because row 2.7 is the row proposed for promotion, the budget target because leaving it out took the WHOLE import down (BF-1). **Dropped on export → import:** the eleven Voucher Type fields (`VoucherTypeDto`), the two godown fields (`GodownDto`), the five currency formatting options (`CurrencyDto`), **and the two company configuration flags `config_allow_storage_of_materials` and `config_use_address_for_locations`** — 11 + 2 + 5 + 2 = **20**. 🔴 **THE HEADLINE READ "18 of the 22" UNTIL A12 RE-COUNTED IT AT MERGE (2026-10-18), AND THE TWO COMPANY FLAGS WERE THE ONES MISSED** — in a register whose §7 is titled *"Coverage, counted rather than claimed"*, so the count is corrected rather than softened. ⚠️ **THE TRAP THAT PRODUCED THE WRONG FIGURE, RECORDED BECAUSE IT WILL BITE THE NEXT COUNTER: an unfiltered `grep -r <FieldName> src/Apex.Ledger.Io/` returns a hit for EVERY one of these names, because it matches the compiled `bin/Debug/net10.0/Apex.Ledger.dll`. Restrict to `--include=*.cs` — source-only, the answer is ZERO hits for all twenty.** The shape IV-105 describes is unchanged and is if anything stronger: **no company feature flag reaches the transport at all** (`EnableJobCosting`, `SetComponentsBom`, `MaintainBatchwiseDetails`, `EnableCostCentres` are all zero hits too), and `CanonicalXml.BuildGodown` carries only id/name/parentId/alias/thirdParty/isMainLocation — no address, no storage flag. |
| **Why** | This is the **established practice** on this codebase rather than a v67 slip: v66's own `RetainOriginalVoucherNo` is likewise absent from the canonical model (0 hits), and `GodownDto` already drops v58's `JobCostCentreId`. The wave that takes a migration has not been carrying its fields into Io. |
| **Fix** | **NOT DONE — recorded, owed, and deliberately not attempted in the same pass as BF-2/BF-4/BF-8.** ⚠️ Note the asymmetry that makes this safe-but-wrong rather than dangerous: a dropped NULLABLE field reads back as null, which is why none of these crash — unlike `BudgetLineDto`, whose missing target dereferenced a `Nullable` and aborted the entire import. **A later wave should sweep ALL of them together, including the pre-v67 arrears, rather than one field per migration.** |

## 2I. ADDED 2026-10-20 — ORDER RETIREMENT (census rows 4.11 / 4.12 / 9.8): THE ONE THING `OrderFulfilment` HAS BEEN ASKING TO HAVE WRITTEN DOWN SINCE WF-8

> 🔴 **NUMBER COLLISION WARNING, READ BEFORE MERGING.** This section is authored as **§2I** carrying **`IV-106`**,
> on a branch cut from `origin/main` **02a0a74**, at which point the highest number in the register is `IV-105`
> (§2H, itself renumbered at merge). **Three sibling tracks were building in parallel when this was written.** If
> any of them also took `IV-106`, renumber this one — the §2G and §2H headers both record this exact trap biting,
> and the instruction there is to decide the next IV number up front, as we now do for schema versions. **Nothing
> here depends on the number.**
>
> **Scope note.** This entry ships **no behaviour change**. It was written because `OrderFulfilment`'s own class
> doc has, since WF-8, said its attribution rule is *"A STATED ENGINEERING CHOICE, NOT A SOURCED TALLY BEHAVIOUR
> (R7)"* and that it is **owed** *"its own row in `docs/invented-vs-cloned.md`, and a user go/no-go on whether a
> derived match may retire an order at all."* That row did not exist. This is it. Both vendor pages were opened
> **BY CONTENT** on 2026-10-20 and every sentence below is read off the page. 🔴 **No Tally.ERP 9 page is quoted.**

---

### IV-106 · Order retirement is a FIFO guess over a `(party, item)` cohort — the vendor retires by the **Order No.** the operator selects per line, and that field exists nowhere in this product

| | |
|---|---|
| **Severity** | **HIGH. Class A. Area: INVENTORY.** It is wrong money on a report the operator reads today, not a missing feature — and the engine cannot tell you which way it is wrong, because which order gets retired depends on the order the book happened to be keyed in. |
| **What TallyPrime does — the ORDER link** | `help.tallysolutions.com/purchase-order-tally/`, Receipt Note steps: **"Select Order No(s) from the List of Orders, if a purchase order exists for that supplier."** · **"The stock items details in the purchase order appear in the receipt note."** · **"The Order No. is prefilled in the Stock Item Allocations screen."** · **"Set the Order No. to Not Applicable."** · on the invoice, **"Tracking No.: and Order No.: will be auto-filled by default based on the receipt note and order number reference."** `help.tallysolutions.com/sales-order-tally/`: **"The Order no. field appears in the Items Allocation screen. It does not appear on the main screen of the invoice."** · **"In the Order Details screen, select the order number. The details from the sales order appear in the sales voucher."** · and the closure rule in the vendor's own words — **"The Sales Order gets closed if completely delivered. Otherwise, it is partially closed, and you can view the details in the Sales Order Outstandings report."** and **"The Sales Order gets closed if completely billed."** **So an order is retired by an explicit, per-line, operator-chosen Order No. — selected from the open orders of that party, and declinable ("Not Applicable").** |
| **🔴 The Tracking No. is a DIFFERENT field and does NOT retire an order** | Stated here because the opposite was assumed at the start of this track, and because census row 9.8's correction text compresses the two into *"the note's Tracking No. / Order No."* as though they were one mechanism. They are not, and the sales page says so in terms (the Order No. is per-order; the Tracking No. identifies the delivery or invoice). The Tracking No.'s attested job is the **note ↔ bill** link: **"Enter a Tracking No. By default, the invoice number appears."** · **"You can select the tracking number of the receipt note to track the received goods in the purchase invoice."** · **"A receipt note is closed if billed completely."** · **"appears as Bills made but goods not received in the Purchase Bill Pending report."** **That is exactly, and only, what `src/Apex.Ledger/Reports/BillsPending.cs` already consumes it for — correctly.** Re-pointing `tracking_number` at order retirement would give one persisted operator datum two incompatible meanings: a **new** invention, not a de-invention. |
| **What we ship** | `src/Apex.Ledger/Reports/OrderFulfilment.cs`, member `Accumulate`. Order lines are bucketed by `(PartyId, StockItemId)`; every fulfilling movement, oldest first, retires the **earliest still-open line** in its own cohort, spilling into the next. `grep -c TrackingNumber` over that file returns **0**, and `grep -c OrderNo` returns **0** — it is a FIFO machine end to end. It feeds `InventoryRegisters.BuildOrders` (the Order Register) and `ReorderStatus` (Purc Orders Pending / Sales Orders Due → Nett Available → Shortfall). **It does NOT feed `BillsPending`** — measured, and recorded because the opposite was asserted when this track was briefed. |
| **What the customer experiences — MEASURED, not reasoned** | One party (*Acme Traders*), one item. **SO-1** 05-Apr, 100 Nos **@ ₹47.33**. **SO-2** 10-Apr, 100 Nos **@ ₹90.00**. A Delivery Note on 15-Apr for 100 Nos, which the operator raised against **SO-2** — the vendor's gesture is to pick Order No. SO-2 in the Items Allocation screen, and this product has nowhere to record that. **Shipped answer:** SO-1 fulfilled 100 / outstanding **0** / value **₹0.00**; SO-2 fulfilled 0 / outstanding **100** / value **₹9,000.00**. **Vendor answer:** SO-1 outstanding 100 = **₹4,733.00**; SO-2 outstanding **0**. **The two rows are exactly INVERTED, and the Sales Order Outstandings value is overstated by ₹4,267.00 — 90.2% high on a ₹4,733 truth.** 🔴 **And note precisely what is NOT wrong in this shape:** the item-level quantity (100 Nos) is identical either way, so `ReorderStatus`'s Nett Available and Shortfall are **unaffected here**. The error is confined to the per-ORDER rows and the money on them — which is the column an operator chases a supplier or a customer with. The class doc's own analysis says the item total *does* move when the **cohort** or the **date ordering** misattributes; this fixture isolates the per-row half. Probe output: `C:/Users/dkpho/OneDrive/Desktop/Apex-Review-Artifacts/bp-order-retirement-measurement.txt`. |
| **Why it is not fixed here — 🔴 THE FIX IS SCHEMA-BLOCKED, AND THE BLOCK IS NAMED RATHER THAN WORKED AROUND** | **There is no order-reference datum anywhere in this product to retire by.** Searched: `src/Apex.Persistence.Sqlite/Schema.cs` (both the fresh-create and the migration bodies), `src/Apex.Ledger/Domain/` and `src/Apex.Ledger.Io/`, source only, `bin`/`obj` excluded. `order_lines` is `id, inventory_voucher_id, line_order, stock_item_id, godown_id, quantity_micro, rate_paisa` — **no order number**. `inventory_allocations` and `voucher_inventory_lines` each carry `tracking_number` and `cost_tracking_number` (v58) and **nothing order-shaped**. The `InventoryVoucher` header carries `Id, TypeId, Number, Date, Narration, PartyId, Cancelled, PostDated, JobWorkOrder` — **no order reference**. The only `order_no` columns in the schema are on **one** job-work table — `job_work_orders`, declared twice (fresh-create `Schema.cs:2055` and the v24 migration body `:3239`); `job_work_order_lines` and `material_order_links` carry none. Its FK (`material_order_links.job_work_order_id REFERENCES job_work_orders(id)`) rejects a purchase or sales order outright. **Carrying the operator's selection therefore needs a new column on BOTH movement-line tables, i.e. a migration.** At `02a0a74` `Schema.CurrentVersion` is **67**. 🔴 **CORRECTED AT REVIEW 2026-10-22 — THIS CELL SAID *"v68 is reserved for `claude/apex-bn-gstr3b-rcm`"* AND THAT WAS FALSE.** Measured first-hand: that branch does **not** touch `Schema.cs` (empty `git diff origin/main...` on that path) and reads `CurrentVersion = 67`, and a sweep of **every** remote branch found **no claimant for v68 anywhere**. **v68 is FREE.** The block on this track is therefore the **SIZE** of the change — two movement-line tables, an Order No. picker, the engine arm and the canonical transport — **not a version collision**; the track **stopped at that boundary and built the non-schema half**, which remains the right call for the stated reason and the wrong one for the reason originally given. |
| **Fix — the whole of it, so the next wave does not have to re-derive it** | (1) **Schema vNN:** `order_voucher_id TEXT NULL` + `order_line_index INTEGER NULL` on `inventory_allocations` **and** `voucher_inventory_lines` — an identity link rather than the vendor's display string, so the retirement cannot be broken by renumbering; the vendor's rendered *Order No.* stays a presentation of the linked order. (2) **UI:** an Order No. picker on the Items Allocation row listing that party's open orders (the vendor's *"List of Orders"*), prefilling the order's item/quantity lines, with **"Not Applicable"** as an explicit choice. (3) **Engine:** `OrderFulfilment.Accumulate` retires the **linked** line and nothing else; an unlinked movement retires **nothing** — which is the pre-WF-8 figure for that order, i.e. a bounded and explainable gap rather than an unbounded invisible misattribution. (4) **Carry both columns into `CanonicalModel`/`CanonicalXml`/`ImportPlan` in the same pass** — see `IV-105` for what happens when a migration does not. (5) **Then, and only then,** the three residuals the class doc enumerates (the cancelled-order cohort exclusion, the duplicate-document per-order spill, the un-netted Rejection In) collapse, because each of them is the FIFO walk guessing. |
| **🔴 USER GO/NO-GO — this is the one `OrderFulfilment.cs` has been asking for** | Its class doc asks for *"a user go/no-go on whether a derived match may retire an order at all"*. Put plainly, with the figure above attached: **until the Order No. link is built, do we keep retiring orders on a guess (today: per-order rows can be exactly inverted and the outstanding value 90% wrong, item totals usually right), or do we stop retiring derived matches and go back to reporting every order fully outstanding (always wrong, but wrong in one known direction and never inverted)?** This register's standing view is that a bounded, explainable error beats an unbounded invisible one — but **this is the user's call, not ours**, and it has been open since WF-8. |

### IV-107 · The shared report surface folds its five GST reports over the **primary registration only**, and no vendor page says the reference product does that

| | |
|---|---|
| **Severity** | **MEDIUM. Area: RPT.** It is a NARROWING, disclosed on the face of the report — not a wrong figure. It replaces something strictly worse: on a multi-registration book the same five reports were previously **unreachable** (two refused, three threw an unhandled `InvalidOperationException` out of `ReportsViewModel`'s constructor and took the shell down). |
| **What we ship** | `src/Apex.Desktop/ViewModels/ReportsViewModel.cs`, member `GstScopedRegistrationId` — `_company.Gst?.PrimaryRegistration?.Id ?? GstRegistration.PrimaryId`, passed to Tax Analysis, GSTR-1, GSTR-3B, GSTR-9 and GSTR-9C. The narrowing is disclosed by `GstRegistrationScopeNote`: a first grid row on the three `Rows`-based reports, a footnote on the two matrix annual returns, naming the GSTIN folded and pointing at **GST Offline Returns** for another registration's return. |
| **What is vendor-attested, and exactly how far it goes** | That a multi-registration taxpayer **selects** the registration: *"If you have multiple registrations, select the required GST Registration"* — `help.tallysolutions.com/upload-gstr-1/`, opened by content and quoted in `GstOfflineReturnsViewModel.BuildJson`. **That is the whole of it.** 🔴 **NO claim is made here that any vendor page describes a report surface defaulting to the primary registration, and none was found.** What was searched is named rather than left implicit: the GSTR-1, GSTR-3B, GSTR-9, GSTR-9C and keyboard-shortcut pages already cited elsewhere in this repository. **This is NOT a universal negative** — it is a statement about those pages. |
| **Why ours and not the vendor's** | This surface has **no F3 registration control**, and adding one is a shell change rather than a report change (the refusal note on `ReportKind.ItcSetOffProjection`'s block says the same of GST Amendments / ITC Reversal / the ITC Gate, and that note is still true). Defaulting to the primary is the repository's own established default for every screen that *does* have a picker — `GstAmendmentsReportViewModel`, `GstOfflineReturnsViewModel`, `ItcGateReportViewModel`, `ItcReversalReportViewModel` and `PostItcReversalViewModel` are each `_selectedRegistration?.Id ?? GstRegistration.PrimaryId`. |
| **What is NOT given up** | `GstReportSupport.EnsureRegistrationScoped` is **untouched**, so a silent fold over every registration — the one outcome that would be a wrong filed figure rather than a narrower true one — remains impossible. Re-asserted directly, not assumed: `GstReportSurfaceRegistrationScopeTests.The_engines_own_refusal_still_stands_for_a_caller_that_names_nothing`. |
| **ER-13** | A single-registration book is byte-identical and that is structural, not hoped for: `GstConfig.FindRegistration` normalises `null` and `GstRegistration.PrimaryId` to the same registration, and `GstReportSupport.RegistrationOf` reads a voucher's `null` registration as `PrimaryId` — so naming the primary and naming nothing select the same voucher set and resolve the same GSTIN. No disclosure row appears on such a book. |
| **The fix that retires this entry** | An F3 registration picker on the shared report surface, carried in `ReportOptions` so a saved view remembers which registration it was taken under. Until then the primary-only scope and its disclosure stand, and **the scope belongs to the operator's choice, not to us** — so whether the surface should instead keep refusing is a **USER call** this track did not take. |

> 🔴 **RENUMBERED AT MERGE BY A12, 2026-10-22 (wave 5) — `IV-107` → `IV-117`, AND THE REASON IS A COLLISION
> THAT ACTUALLY HAPPENED, NOT A PRECAUTION.** This section was authored as **`IV-107`** on a branch cut from
> `origin/main` **9ddeec5**, where the highest number in the register is **`IV-106`**, so `IV-107` was
> genuinely the next free number *as this tree could see it*. **Three sibling tracks of the same wave each
> reached that same conclusion independently** and all three took `IV-107` —
> `claude/apex-bs-gstr1-tables` (registration scoping) and `claude/apex-bq-comparative` (`IV-107` **and**
> `IV-108`) besides this one. The wave's pre-assigned disjoint blocks are **bs 107–116, bt 117–126, bu
> 127–136, bq 137–146**, so this section takes the first number of **its own** block and `bs` keeps `107`.
> **Nothing on `main` is touched or dropped**, and the three citing sites — the register heading, the
> `OpenVoucher` reader comment and the `PrintAfterSavingTests` class doc — were moved together, so the
> citation still resolves by content. ⚠️ **This is the THIRD wave running in which the same trap has bitten,
> and the pattern is now mechanical rather than unlucky: a branch measures "the highest IV on main" correctly
> and is still wrong, because its siblings are measuring the same thing at the same moment.**

### IV-117 · `Print voucher after saving` opens the printing screen on ONE save path — the accounting voucher-entry screen. The alteration, duplicate, inventory-entry and POS save paths print nothing

> 🔴 **SUPERSEDED IN PART 2026-10-26 (wave 7, track `dv`) — THE DUPLICATE, INVENTORY AND POS DOORS ARE NOW WIRED;
> see IV-195.** Only the ALTERATION door remains unwired, for the reason given below, and that half of this
> entry stands. The measurement in *What we ship* (four doors print nothing) is kept as the record of what
> was true on `main` before wave 7, not as a current statement.

| | |
|---|---|
| **Severity** | **LOW. Class C. Area: ENT.** A deliberate narrowing of a flag that, before this wave, did nothing at all on any path (census 5.11). Nothing is mis-stated and no money moves; the operator who alters a voucher simply presses Ctrl+P themselves, which is the route the detail column has always offered. |
| **What TallyPrime does — the ATTESTED part, which we DO clone** | `help.tallysolutions.com/voucher-types-tally/`, opened and verified BY CONTENT 2026-10-22: **"Enable Print voucher after saving to automatically open the Voucher Printing screen for the voucher, once it is saved."** The same page lists the option under the voucher type's *Set up invoice sharing options* group beside *WhatsApp voucher after saving* and *Generate Payment link/QR code after saving voucher*. 🔴 **CORRECTED BY REVIEW 2026-10-22 — A SCOPING QUOTE THAT WAS CITED HERE DOES NOT EXIST.** This row, the reader's comment in `MainWindowViewModel` and `PrintAfterSavingTests` all quoted the page as scoping the option to *"vouchers/invoices created using that particular voucher type"*, and gave that quote as the GROUND for wiring creation only. **The substring `created using` does not occur on that page** — measured 2026-10-22 by three separate content fetches of `help.tallysolutions.com/voucher-types-tally/` plus a web search for the exact phrase, which returned nothing on any vendor host. What the page actually shows is the opposite emphasis: of the three options in that group, only *Generate Payment link/QR code* carries a voucher-kind restriction (Sales, Debit Note, Delivery Note, Journal, Point of Sales, Sales Order); **`Print voucher after saving` carries no stated restriction of any kind.** The narrowing below is therefore OURS, labelled as ours, and is not vendor-attested. |
| **🔴 What no source we found settles** | **Whether re-saving an ALTERED voucher of that type re-opens the printing screen.** The sentence *"once it is saved"* is unqualified and would cover an alteration. ~~the scoping phrase *"created using that particular voucher type"* reads the other way~~ — **struck: that phrase is not on the page.** We searched the voucher-types page, the keyboard-shortcuts reference, the Day Book page and the sales-of-goods guide; **none of them addresses the alteration re-save**, and we are not asserting a universal negative beyond those four pages. |
| **What we ship** | `MainWindowViewModel.OpenVoucher(VoucherType, …)` wraps the caller's `onSaved` and calls `OpenVoucherPrintingAfterSave` when `type.PrintAfterSaving` is set. 🔴 **THAT IS THE ONLY READER IN THE PRODUCT** — `grep -rn "PrintAfterSaving" src/` (bin/obj excluded) returns exactly one site that changes behaviour — the `if (type.PrintAfterSaving && …)` inside `MainWindowViewModel.OpenVoucher(VoucherType, DateOnly?, Action?)`'s wrapped `onSaved` (cited by member, not by line: T1-63). **Four other save paths post a voucher and print nothing**, and the checkbox is offered on every voucher type with no base-type gate — it sits in the Voucher Type page's unconditional `WrapPanel` in `MainWindow.axaml`, the `CheckBox` captioned *"Print voucher after saving"*, beside *"Activate this Voucher Type"* — so an operator can tick it on any of them: (1) `ShowVoucherAlteration` — the alteration door, deliberately not wired, reasons below; (2) **`ShowVoucherDuplicate` (Alt+2, "Duplicate Vch")** — whose own column is titled *"Accounting Voucher Creation — … (Duplicate)"* and which posts a genuinely NEW voucher of that type, so this one is a creation door and its omission is a plain gap, not the alteration judgement call; (3) **`OpenInventoryVoucher(VoucherType, …)`** — the structurally identical inventory sibling 80 lines further down the same file, covering Delivery Note / Receipt Note / Stock Journal / Physical Stock / the orders / Rejection In-Out; wiring it needs more than a copied line, because an inventory voucher resolves through `FindInventoryVoucher` and `InventoryVoucherDetailViewModel`, not the `VoucherDetailViewModel.BuildPrintPreview` this reader uses; (4) `PosBillingViewModel` (a POS bill's own save path). **Measured at runtime, not inferred:** a review probe ticked the flag, posted through the wired door (preview opened), then duplicated that voucher through the real Alt+2 route and accepted — a second voucher of the same type was committed and `PrintPreview` came back null; the same probe ticked the flag on a Delivery Note type, posted through `OpenInventoryVoucher`, and `PrintPreview` came back null. |
| **Why we chose the narrower half — OURS, on OUR reasoning, with no vendor wording behind it** | One reason, about documents that leave the building: an alteration re-save under the SAME live voucher number would push a SECOND document for one number out of the automatic door, and this register's own `VoucherDetailViewModel.Refresh` entry records what re-issuing a superseded document under a live number already cost this product once. Where the readings disagree we take the one that prints fewer documents without being asked — a missing print is a keystroke away, an unwanted issued document is not. **A second reason used to stand here — "the narrower reading is the vendor's own words rather than our convenience" — and it is STRUCK, because the words it rested on are not on the page (see the corrected attestation row above).** The judgement survives on its own merits; the attestation does not. **It does NOT extend to the duplicate and inventory creation doors**, which are an unclosed half of the row rather than a decision. |
| **How to de-invent it** | One line: call the same `OpenVoucherPrintingAfterSave(entry.SavedVoucherId)` from `ShowVoucherAlteration`'s `onSaved` behind the same `type.PrintAfterSaving` test. `SavedVoucherId` is already written on the alteration exit (`VoucherEntryViewModel`, the `replacement.Id` site), precisely so this needs no new plumbing. Do it if a vendor page is found that shows the printing screen opening after an alteration, or on a user ruling. |
| **Tests** | `tests/Apex.Desktop.Tests/PrintAfterSavingTests.cs` — four tests, with a CONTROL first so "the preview opened" cannot pass by opening on every save. The creation arm is pinned; the alteration arm is **not** pinned either way, deliberately, so de-inventing it does not have to fight a test that asserts the narrowing is correct. |

## 2J. Wave 46 wave-4 — the comparative engine (census 11.14 / 11.17, cluster C3)

> 🔴 **THIS SECTION'S NUMBERS COLLIDED **TWICE**, AND THE SECOND COLLISION IS THE ONE THAT MATTERED. RENUMBERED
> AT MERGE BY A12, 2026-10-23: section **`2I` → `2J`**, and **`IV-107` → `IV-137`, `IV-108` → `IV-138`.** The
> history below is kept rather than rewritten, because the *sequence* is the lesson.
>
> **First collision, recorded by the branch itself.** The entry was authored on `claude/apex-bq-comparative`,
> cut from `origin/main` `02a0a74`, and took **`IV-106`** as "the next free number *as this branch sees main*" —
> the exact state §2G and §2H were each in when they took numbers another branch had already claimed. The
> order-retirement branch landed first, `origin/main` `9ddeec5` took `IV-106`, and this branch moved itself to
> **`IV-107`** having correctly measured that 106 was then the highest.
>
> **Second collision, found by A12 before any of the four wave-5 branches merged.** `IV-107` was ALSO taken, by
> `claude/apex-bs-gstr1-tables`, and `IV-108` would have been free only by luck. **Three sibling tracks each
> measured "the highest `IV-` on main is 106" correctly and independently, and all three were still wrong,
> because they measured at the same moment.** The wave's pre-assigned disjoint blocks are **bs 107–116,
> bt 117–126, bu 127–136, bq 137–146**; `bs` keeps `107`, `bt` already moved to `117`, `bu` allocated none, and
> this section — the last of the four to land — takes the first two numbers of **its own** block.
>
> **Nothing on `main` is touched or dropped**, and that is verified rather than asserted: at this merge the
> register's lines 1–2418 and everything from `## 3. Grouped by area` onward are **byte-for-byte identical to
> `origin/main`**, and this section is carried over **byte-for-byte** from the branch with only the four
> citations renumbered. Those citations move together — this heading, the two `### IV-` headings, and
> `ComparativeReport`'s `PeriodicColumns` doc-comment — so each still resolves **by content**.
>
> ⚠️ **This is the FOURTH wave running in which the same trap has bitten, and the pattern is mechanical rather
> than unlucky: a number read off a `main` that four branches are racing is a GUESS until the last of them
> merges. The pre-assigned block is the fix; what failed was that three branches did not use theirs.**

> ⚠️ **RESTATED HERE SO IT IS NOT LOST — THE Alt+N / Alt+O CHORD CONFLICT IS STILL UNRESOLVED, AND THIS
> SECTION WIDENED EXACTLY THAT FEATURE.** Census row 11.17 records it as a constraint on whoever takes the row:
> `help.tallysolutions.com/tally-prime/keyboard-shortcuts/keyboard-shortcuts-tally-prime/` gives **`Alt+N`** for
> auto-repeat, while `help.tallysolutions.com/working-with-reports/` gives **`Alt+O`** — *"To display reports
> details by repeating columns based on the selected periodicity"* — and lists **`Alt+A`** as *"To alter the
> parameters in the newly added column"*. **Two vendor pages, two chords**, and the row says *"resolve against a
> third page before binding either"*. **That third page was NOT opened by this section and the conflict is NOT
> resolved by it.** We ship `Alt+N`, which matches the shortcut reference — the better-scoped of the two pages,
> and the chord that was already shipped before this wave, so binding it to two more report kinds widened an
> existing choice rather than making a new one. **`Alt+A` does not exist in this product at all.** Neither is a
> divergence this section is entitled to close; both are owed to row 11.17, which stays `PARTIAL` over them.

### IV-137 · **Auto-column bucket anchoring where no vendor page states one** — Alt+N daily / weekly / fortnightly / yearly

| | |
|---|---|
| **Severity** | **LOW. A presentation choice on a new, additive axis, labelled rather than hidden.** No figure is wrong under any anchor — the buckets partition the chosen period exactly, so the column values always sum back to the single-column report. What an anchor changes is *where the boundaries fall*, and therefore which column a given voucher lands in. |
| **What TallyPrime does** | **Partly attested, partly silent — and the silence is the divergence.** Both vendor pages, opened by content 2026-10-20, state the *list* of periodicities but not the *anchor*: `help.tallysolutions.com/funds-flow-report-tally/` gives *"add periodic columns like monthly, quarterly, weekly, and so on for a comparative view of the funds flow across periods"*, and `help.tallysolutions.com/cash-flow-and-projection-report-tally/` gives *"you can configure the columns to appear quarterly, weekly, daily, fortnightly, and so on"*. ⚠️ **Neither page says where a week starts, and no page we have opened does** — stated as a bounded claim, not a universal negative: we searched the two report pages and the shortcut reference, not the whole site. `Yearly` is not in either list; both lists end in *"and so on"*, so it is an extension rather than a contradiction. |
| **What we ship** | **Months and quarters are anchored to the CALENDAR; days, weeks, fortnights and years are fixed-length blocks measured from the chosen period's own first day.** The split is not arbitrary: where the calendar itself defines the unit we borrow it, and where it does not — a "week" has no vendor-stated start day, and a financial year is not a calendar year — we anchor to the window the operator actually chose rather than invent a convention. 🟢 **The calendar-quarter choice is invisible for the standard Indian financial year:** for a 1-April start the four calendar quarters (Apr–Jun, Jul–Sep, Oct–Dec, Jan–Mar) and the four FY quarters coincide exactly. That is *why* it was chosen, and it is pinned by a test that asserts the quarter boundaries for FY 2024-25. |
| **🔴 The CAPTION is ours too, and it was NOT recorded here until the review said so** | **On a product whose financial year starts 1 April, the FIRST quarter of the year is captioned `"Q2 2024"`** — and `ComparativeFlowKindsTests` pins `Assert.Equal("Q2 2024", quarters[0].Label)`. Verified here rather than taken on report: `CalendarQuarterBlocks` computes `firstMonthOfQuarter = ((period.From.Month - 1) / 3) * 3 + 1`, which is **4** for an April start, and labels `Q{(cursor.Month - 1) / 3 + 1}` = **Q2**. So FY 2024-25 reads `Q2 2024 · Q3 2024 · Q4 2024 · Q1 2025`. **No figure is wrong** and the caption is exactly consistent with the calendar anchor this entry documents — but this entry documented the ANCHOR and said nothing about the CAPTION, and an Indian accountant reading a financial-year comparative expects `Q1..Q4`. **RECORDED RATHER THAN RELABELLED, deliberately:** relabelling to Q1..Q4 of the chosen window would make the caption disagree with the anchor the buckets are actually computed from, which is a second divergence rather than a de-invention, and no vendor page we have opened states either convention. The two options are the reviewer's own; this is the conservative one. |
| **Why** | The alternative was to pick an anchor silently. Three of the four unanchored periodicities had no shipped behaviour at all before this wave (only Monthly and a by-scenario axis existed), so there was no precedent to follow and nothing to regress. |
| **Fix** | **None owed unless a vendor page is found that states an anchor.** If one is, the change is confined to the four private block helpers in `ComparativeReport` (`FixedBlocks`, `YearBlocks`, and the two calendar ones) and to the two bucket-count tests — `PeriodicColumns` is the single axis every caller goes through, so no call site moves. The partition invariant (no gap, no overlap, first bucket opens the window, last closes it) is asserted for **every** periodicity and is anchor-independent, so it would survive the change and catch an error in it. |

### IV-138 · **Printing a report too wide for any sheet by splitting its COLUMNS across sheets** — the stub column repeated, the slice named in the sub-title

| | |
|---|---|
| **Severity** | **LOW-MEDIUM. Class: PRESENTATION, on the cure for a wrong-money defect.** No figure is wrong under it — it exists precisely because without it the figures were wrong. What is OURS is the *shape of the answer*: how many sheets, which columns land on which sheet, that the Particulars column repeats, and the wording that names the slice. |
| **What TallyPrime does** | ⚠️ **NOT RESOLVED AGAINST A TALLYPRIME PAGE, AND I AM NOT CITING ONE. Here is exactly what I searched, 2026-10-22.** `help.tallysolutions.com/print-invoices-reports/` — the current TallyPrime printing page — was opened by content and carries **nothing** about a line that exceeds the page width; so did the TDL `developer-reference/procedural-capabilities/what-are-print-related-functions-in-tdl/` page. A site search surfaced the claim *"In case the entire printable line does not fit the specified page width, it is split into parts... Each part is identified with an alphabet and associated to the respective page numbers, such as 1A and 1B"*, **but every page that carries it is Tally.ERP 9 documentation** (`article/Tally.ERP9/Reports/Printing_Reports/Multi_Part_Printing.htm`, which banners *"Tally.ERP 9 Release 6"*, and the `docs/te9rel49` / `te9rel54` / `te9rel65` trees). 🔴 **Tally.ERP 9 is not ground truth on this project, and a search engine's summary is not a citation** — it asserted that "the TallyPrime reference repeats the core point" and I could **not** reproduce that by content on any TallyPrime page. So the resemblance is recorded as a LEAD for whoever can open a TallyPrime printing-configuration page, and **not** as attestation. This is a bounded statement about four pages I actually opened plus one site search, not a claim about the whole site. |
| **What we ship** | `ReportPdf.SplitWideColumns`. When a document's own floors — each figure column's full requirement plus each prose column's requirement capped at the prose floor — exceed the **widest** sheet the configuration could choose, the columns are dealt into consecutive groups, **column 0 repeated on every group**, and each group becomes one document of the existing multi-document job (so page numbering runs across the whole thing and the preview pane shows the same sheets the paper carries). The stub is budgeted **one third of the sheet** — derived from the page, not guessed — rather than its 60pt minimum, so the labels stay readable on every sheet instead of buying one fewer sheet with every row's legibility. Each sheet's sub-title gains `"columns 2-7 of 14"`, 1-based over the whole document: **a sheet of a split document that does not say which slice it is cannot be collated, and an operator holding sheet 2 would have no way to know sheet 1 exists.** Ours too is the ORDER (all of part 1's row-pages, then all of part 2's) and the absence of Tally.ERP 9's `1A / 1B` part-letter numbering — our footer numbers sheets straight through. |
| **🔴 Where it deliberately does NOTHING** | **Pre-printed stationery is never split**, for the same reason `FitOrientation` never turns it: the sheet already carries a letterhead and a ruled column grid the operator aligned the tray to, and dealing the columns onto two of those sheets puts every figure under the wrong printed rule. **A caller that pinned the page with `AutoFitOrientation = false` is never split either** — `PageConfigWithOrientationTests.Pinning_the_orientation_keeps_portrait_even_when_the_figures_will_cut` asserts the clip there as *"the honest consequence of pinning the page"*, and adding sheets behind that caller's back would be this change quietly re-answering a question another slice already answered. Both residuals are the ones census 12.1 is PARTIAL over, and they are **not cured** here. 🔴 **CORRECTED BY THE W5 REVIEW, 2026-10-22 — the sentence that stood here also said they are "not widened", and that is measurably FALSE.** Before this change the comparative grid never reached the print projector at all (both projectors read `vm.Rows`, the single-column rows), so no configuration could produce a fourteen- or fifty-five-column document and neither residual was reachable from a comparative report. It now is, by **one click**: `PrintPreviewViewModel.BuildConfig` sets `AutoFitOrientation = false` as soon as the operator *touches* the preview's Landscape box in **either** direction, so both of its states disable the split. Measured on the reviewer's own fixture (A4, Cash Flow, FY2023-24, three long-named counterparties, seven-figure sums), reading the `Tj` operands of the real PDF: **ticked Landscape** — Monthly 49 of 63 figures not drawn whole (money drawn `11,71,354....`), Weekly every body cell drawn as `...`; **unticked (pinned portrait)** — Monthly 62 of 63 lost, Weekly every figure drawn as a **bare single digit with no ellipsis** (a cell holding ₹91,83,472.19 drawn as `9`); **pre-printed** — Monthly 62 of 63 lost. The damage is preview-visible (the pane splits through this same method, so paper and preview agree) and the three head-less PDF paths — Export → PDF, the e-mail attachment and the WhatsApp share — all build a default `PageConfig` and therefore do split correctly. **What is owed, and is NOT decided here:** the pinning justification above is an argument about PORTRAIT only, and that is all `Pinning_the_orientation_keeps_portrait_even_when_the_figures_will_cut` asserts. Splitting changes the number of sheets, never their shape, so a caller that pinned **Landscape** would have its choice honoured exactly by a split — there is no shipped assertion against it and no argument offered for it. Resolving that is a design call for the next wave, not a correction a reviewer may make inside another slice's contract. |
| **Why** | A comparative column multiplies every figure a report shows, and Alt+N monthly over a financial year is fourteen print columns of which thirteen must each hold a rupee figure. No allocation of A4 landscape's 769.89pt fits that, so the renderer took its own documented "not even the floors fit" branch and the printed page came out unreadable — every Particulars cell drawn as `"..."`, every figure as `"37,000...."` **with the In/Out suffix clipped off, so an outflow printed identically to an inflow**; weekly drew single characters and daily produced a 1142-byte sheet. **The answer to "the figures do not fit across the page" is more page, not smaller figures.** The alternative — refusing to print a wide comparative at all — would have been a divergence too, and a worse one. |
| **Fix** | **None owed on the mechanism.** What IS owed, and is the reason this entry exists rather than a silent commit: if a TallyPrime page is found that states the part-letter numbering (`1A`, `1B`) and the part-at-a-time print order, our straight-through sheet numbering and our group order both become divergences from an attested behaviour, and `PageConfig`'s F10 page range would need to accept part-qualified entries. That is a self-contained change at `ReportPdf.SliceColumns` and the footer, plus `PageConfig.IncludesPage`. |

### IV-139 · **The restore target is asked for as a COMPANY NAME; the vendor asks for a PATH** — "Restore into", not "Restore Data Path"

| | |
|---|---|
| **Severity** | **LOW-MEDIUM. Class: INPUT SHAPE on a destructive action.** It is the field through which an operator aims a restore that overwrites a whole book, so the shape of the question is worth recording rather than assuming. 🔴 **CORRECTED 2026-10-25 (A12 review w6, F1) — this cell used to say "no figure is wrong and nothing is lost under it", and that was FALSE.** A restore is a file-level swap that keeps the company row inside the archive, and every later save derives its file from that row's NAME. Restoring "Alpha Co"'s archive into the name "Alpha Co Restored Copy" therefore wrote a file holding a company called "Alpha Co"; the shell opened it, and the next save replaced the ORIGINAL "Alpha Co" book — measured: 4 vouchers came back as 1. **Now refused:** `RestoreCompanyViewModel.Apply` refuses, before anything is touched, a target that does not land on the archive's own book file, and re-checks the loaded company row after the swap (undoing the restore if they disagree). Pinned by `RestoreOnFreshInstallTests.Restoring_under_a_different_name_is_refused_and_the_original_book_keeps_every_voucher`. 🔴 **And the redirect that remains (open book → archive's own book) moved the DISPLAYED book without moving the save target** (A12 re-review w6, N1): the shell kept the previous book's `OpenEntry`, so Data Vault on the restored company vaulted the other book and the next save wrote into that vault. Fixed in `d930b00` with the vault-session half (N2); pinned by `RestoreOpenBookSessionTests`. |
| **What TallyPrime does** | **Attested, opened by content 2026-10-23.** `help.tallysolutions.com/restore-company-data/` reaches the screen as *"Press **Alt+Y** (Data) > **Backup & Restore** > **Restore**"* and asks the destination as a **path**: *"This is the location where your company data will be restored"*, which the operator may change. The same page handles a name collision at the destination with a two-way choice — *"If a file with the same name already exists in the destination, you will see options to **Skip** or **Replace**"*, where *"Select **Replace** to overwrite the existing folder with the backup"* and *"Select **Skip** to cancel the restore for the company"*. |
| **What we ship** | A **"Restore into"** free-text box bound to `RestoreCompanyViewModel.TargetCompanyName`, from which the path is **derived** (`_storage.PathForName`) and shown read-only beneath it. So the operator names the book; we choose the file. A `KnownCompanies` list sits under the box — empty on a fresh install, which is why the box is free text rather than a pick-list. **The name must be the archive's own company** (or one that lands on the same file — a difference of case or of a character the file system cannot hold): the panel says so before confirmation, and Apply refuses any other. The redirect the box offers is therefore away from the OPEN book onto the archive's book, not a rename. **Restoring an archive as a differently-named copy is NOT offered** — it would mean renaming the restored company, which the vendor page does not describe and which is a product decision not taken here. |
| **Why** | Our books are not folders. The vendor's data path addresses a company **directory**; ours is one SQLite file per company inside a single companies directory, and every write derives its file from the company's name. Asking for a raw path would let an operator restore a book to a file its own name does not resolve to — the F1 shape above, by another door. Asking for the *name* keeps the one identifier the rest of the app addresses books by. (An earlier version of this cell said a path would leave a restored book unlisted "with no way to open it again", which `RegisterPlain` prevents. That was overstated: `CompanyRegistry.Load` adopts any unregistered plain `.db` in the companies directory on its own, so such a book would be listed under its file name; `RegisterPlain` only sets the display name — A12 review w6, F5.) |
| **Fix** | **None owed unless the storage model changes.** If per-company directories are ever adopted, this box becomes the vendor's path field directly and `PathForName` disappears. Confined to the one `TextBox` in `MainWindow.axaml`, `TargetPath` and `TargetCompanyName`. |

### IV-140 · **Restore is reachable from Company Select, a route no vendor page we opened describes**

| | |
|---|---|
| **Severity** | **LOW. Class: REACHABILITY, additive.** It removes no route and changes no behaviour; it adds a second door to a screen the attested door also still opens. |
| **What TallyPrime does** | **One route is attested and we ship it:** *"Press **Alt+Y** (Data) > **Backup & Restore** > **Restore**"* (`help.tallysolutions.com/restore-company-data/`, opened by content 2026-10-23). ⚠️ **Whether the vendor ALSO offers Restore from its company-selection screen is something I did not establish, and I am not claiming either way.** I opened that one page plus the three print pages this wave needed; I did not search the company-selection or data-path pages. **This is a bounded statement about what I read, not a universal negative** — it is recorded here as ours because it is unattested *to me*, not because the vendor is known to lack it. |
| **What we ship** | A **"Restore Company"** row on Company Select, in addition to the attested Data-menu route, and `BuildDataColumn` now offers Restore with **no company open** (Backup still requires one, because Backup copies the open book). |
| **Why** | Census 13.2 recorded two independent locks that together made Restore unreachable on a machine with zero companies — `ShowDataMenu` bounced to Company Select, and `OpenRestoreCompany` returned early with no company. Removing both is what closes the row, and **Company Select is the screen a machine that has just lost its only company actually lands on**: leaving the only door on a menu the operator has to know to go looking for would have closed the row on paper while leaving the disaster-recovery case awkward in practice. The user ruling that reopened this row gave the reason — *a filing product that cannot restore a company book loses the entire accounting history*. |
| **Fix** | **None owed on the Data-menu route, which is attested.** If a vendor page is found that enumerates Company Select's rows and this one is absent, delete the row — it is a single entry in the Company Select builder and one test; the attested route is untouched by its removal. |

### IV-141 · **A confirmation tick and a CREATE/REPLACE notice in place of the vendor's Skip / Replace choice**

| | |
|---|---|
| **Severity** | **MEDIUM. Class: DESTRUCTIVE-ACTION GUARD.** Both designs stop an accidental overwrite; they stop it with different gestures, and a guard is exactly the kind of thing that should not drift from the source silently. |
| **What TallyPrime does** | **Attested** (`help.tallysolutions.com/restore-company-data/`, opened by content 2026-10-23): the collision is resolved by an explicit two-way choice *at the moment of collision* — *"you will see options to **Skip** or **Replace**"*, Replace being *"overwrite the existing folder with the backup"* and Skip *"cancel the restore for the company"*. |
| **What we ship** | The question is asked **before** the operator commits rather than at the moment of collision: `TargetExists` drives a one-line `TargetEffectNote` reading either *"'X' already exists on this machine and will be REPLACED. This cannot be undone."* or *"'X' does not exist on this machine and will be CREATED from the backup."*, and Apply refuses until `Confirmed` is ticked. **Re-pointing the target disarms the tick** — the tick means "I accept that *this* book is replaced", and carrying it across a change of target would let an operator who confirmed over one book press Restore and destroy another he never confirmed. There is no Skip, because with one target there is nothing to skip *to*: cancelling is leaving the screen. |
| **Why** | The vendor's Skip exists because its Restore can process **several** companies in one action, so "skip this one, continue with the rest" is a meaningful answer. Ours restores exactly one target (census 13.1 records the same single-company narrowing on the Backup side, as T2-30), so a Skip button would be a second spelling of Cancel. The tick is placed before Apply rather than after, because our restore stages beside the target and swaps — by the time a collision were detected the work would already be done. |
| **Fix** | **Owed if and when multi-company restore is built** (the natural partner of T2-30's multi-company backup): at that point Skip becomes meaningful per company and this entry's justification expires. Confined to `RestoreCompanyViewModel`'s `Confirmed` / `TargetEffectNote` pair and the panel's markup. |

### IV-142 · **The batch's print ORDER, its cancelled-voucher marking and its refusal of an inverted range** — three answers the vendor pages state the question for but not the answer

| | |
|---|---|
| **Severity** | **LOW. Class: PRESENTATION and INPUT HANDLING.** No figure is wrong under any of the three: the same vouchers print with the same amounts. 🔴 **CORRECTED 2026-10-25 (A12 review w6, F2).** This cell used to add that "each voucher's document is projected by the single-voucher projection cell for cell, so a voucher cannot print one way alone and another way in a batch". That was **FALSE** when written: the batch built its own three-column Dr/Cr document and mirrored only the plain-voucher branch, so an item Sales invoice — the document the cited vendor page uses this screen for — printed alone with its item, HSN and GSTINs and in the batch with none of them. It is now TRUE and pinned on bytes: each voucher is drawn by the renderer that prints it alone (`VoucherSetPdf` over `InvoicePdf.RenderInto` / `VoucherPdf.RenderInto`), and `MultiVoucherPrintTests.An_item_invoice_prints_in_the_batch_exactly_as_it_prints_alone` finds every sheet of the single print verbatim in the batch. The job-level choices that change brought with it are recorded as **IV-143**. |
| **What TallyPrime does** | **The three SELECTION AXES are attested and are not ours** — voucher type: *"Press **Alt+P** (Print) > **Others** > select **Multi-Voucher** > press Enter"* (`help.tallysolutions.com/faq-e-way-bill-tally/`) and *"Press **C** (Configure) > type or select **Voucher Type** and press Enter."* (`help.tallysolutions.com/gcc-sales-and-print-fta-tally/`, which also gives the screen its name, *"Type or select **Multi-Voucher Printing** > and press Enter."*); party and period: *"You can also print, export, or e-mail multi-voucher reports for a specific party and period."* (`help.tallysolutions.com/tally-prime/release-notes-tally-prime/release-notes-tallyprime-2-1/`). All four quotations re-opened by content 2026-10-23. ⚠️ **None of those three pages states the print ORDER, what a CANCELLED voucher does in a batch, or what happens when the period is typed backwards.** Bounded claim: three pages, opened this wave. |
| **What we ship** | **Order:** date, then voucher number, then id as a final tie-break, so the job is deterministic and two runs of the same range collate identically. **Cancelled vouchers print, marked** rather than being dropped silently or printed as though live — a batch that silently omitted them would make the paper disagree with the on-screen match list, and the list shows them. **An inverted range is refused, not swapped**: the panel sets a status naming both dates and leaves the match list EMPTY, so Print can never arm over it. Swapping would print a batch the operator did not ask for while telling him he got what he typed. |
| **Why** | Each is a question the operator's input forces an answer to and no opened page answers. The conservative answer was taken in each case: deterministic order over insertion order, visible over silent, refuse over guess. |
| **Fix** | **None owed unless a vendor page states one of the three.** Order lives entirely in the comparator in `MultiVoucherPrintProjector.Select`; the cancelled marking is the voucher's own CANCELLED over-print (the same one its single print carries) plus `MultiVoucherRowViewModel.NumberText` in the match list — which, until A12 review w6 F7, the list did not show at all, so the "the list shows them" reason above was half true; the inversion refusal is one branch in `MultiVoucherPrintViewModel.Refresh` mirrored in `BuildJob`. The batch no longer uses `PrintKind.ReportSet` at all (it is `PrintKind.VoucherSet`), so nothing here can reach the egress-band invariant that `MatrixSecondBandEgressTests` pins. |

### IV-143 · **The multi-voucher JOB: a party matched on its posting lines, each voucher numbering its own sheets, and a cheque-drawn payment printing its voucher** — job semantics no opened vendor page states

| | |
|---|---|
| **Severity** | **LOW. Class: SELECTION and JOB LAYOUT.** No figure is wrong under any of them; each decides WHICH vouchers a party's job holds or HOW the job's sheets are laid out. |
| **What TallyPrime does** | The party axis is attested — *"You can also print, export, or e-mail multi-voucher reports for a specific party and period."* (`help.tallysolutions.com/tally-prime/release-notes-tally-prime/release-notes-tallyprime-2-1/`, re-opened by content 2026-10-23). ⚠️ **None of the pages cited on IV-142 says how a voucher is judged to be "for" a party, how a batch's sheets are numbered, or whether a cheque-drawn payment prints its cheque in a batch.** Bounded claim: those pages, nothing wider. |
| **What we ship** | **Party:** a voucher is the party's when its recorded party is that ledger OR any posting line is on it (`MultiVoucherPrintProjector.InvolvesParty`) — the plain entry grid never records a party except as a posting line, so matching the recorded party alone found none of a party's receipts (A12 review w6, F3). **Numbering:** each voucher numbers its own sheets "Page 1 of N", exactly as it prints alone; the F10 range selects the job's sheets, F5 repeats the whole job, and the F10 start number is not applied (renumbering a voucher would print a sheet it never prints alone). **Cheques:** a payment drawn by cheque prints its VOUCHER in a batch, not the cheque leaf its single print routes to. |
| **Why** | Party: the alternative silently drops what an operator keyed. Numbering: the same voucher must not print two different sheets — that is the F2 defect this job was rebuilt to remove. Cheques: a range print of mixed vouchers onto cheque stationery is not a coherent job, and the cheque path has its own register and its own (user-held, T2-117) open decisions that this job must not touch. |
| **Fix** | **None owed unless a vendor page states one of them.** Party: one predicate. Numbering: `VoucherSetPdf.Render`. Cheques: the routing in `MultiVoucherPrintProjector.Project`, which does not consult `ChequePrintProjector`. |

### IV-144 · **Multi-Voucher Printing is reached from Reports → Statements of Accounts, not from Alt+P > Others** — the vendor's documented door is not this panel's

| | |
|---|---|
| **Severity** | **LOW. Class: NAVIGATION.** The panel and all three axes are reachable by the ordinary arrows-and-Enter cascade; the key path the vendor documents does not lead to it. Recorded by the A12 re-review of w6 (2026-10-25): the divergence was stated only in a code comment (`MainWindowViewModel.BuildReportsColumn`), never in this ledger. |
| **What TallyPrime does** | *"Press **Alt+P** (Print) > **Others** > select **Multi-Voucher** > press Enter"* (`help.tallysolutions.com/faq-e-way-bill-tally/`, quoted by content on IV-142). Bounded claim: that page. |
| **What we ship** | Gateway → Reports → Statements of Accounts → **Multi-Voucher Printing**. Our **Alt+P > Others** row runs the multi-ACCOUNT panel directly (`ReportPrintMenu`, pinned by `ReportChordFidelityTests`, which asserts it lands on `Screen.MultiAccountPrint`), so there is no Others LIST to offer Multi-Voucher from. |
| **Why** | Giving Others a list is a re-cut of a shared column that row 13.5's fidelity test pins, and was not the w6 slice's to make. |
| **Fix** | Build the vendor's Others list (Multi-Account, Multi-Voucher, …) behind Alt+P; this panel then gains that door and does not move. |

### IV-159 · **The DELIVERY CHALLAN's layout, title and acknowledgement line** — the document is attested, its shape is ours

| | |
|---|---|
| **Severity** | **LOW-MEDIUM. Class: PRESENTATION on a document handed to a third party.** No figure on it is ours: Quantity, Rate and Amount come from the voucher's own allocations with the same base-unit normalisation the drilled pane performs, and the two sites are locked together by a test rather than written alike. What is ours is everything a reader would call "the form". |
| **What TallyPrime does** | **The DOCUMENT is attested; the LAYOUT is not, and the second half of that sentence is the entry.** Opened by content 2026-10-23: `help.tallysolutions.com/tally-prime/sales-process/faq-sales/` — *"A delivery note is an inventory document/challan sent with the goods to be delivered to the customer"*, and *"In such a case the sales invoice is issued on a later date referring the delivery note/challan issued"*. `help.tallysolutions.com/tally-prime/sales-process/sales-order-tally/` names the fields the voucher captures — *Party A/c name*, *Tracking No.*, *Order No.*, *Quantity*, *Rate*, *Godown* — and states *"A Delivery Note with Tracking No. marked as Not Applicable is an inventory document affecting only the inventory values"* / *"This will not affect the accounts."* `help.tallysolutions.com/keyboard-shortcuts-tally-prime/` gives **Alt+F8** *"To open Delivery Note"* under *"F10 > Inventory Vouchers"* and **Ctrl+P** *"To print the current voucher or report"*. ⚠️ **None of them states a printed layout.** `help.tallysolutions.com/inventory-vouchers-tallyprime/` mentions the delivery note once and links away; `help.tallysolutions.com/configure-for-print-export-share/` lists print options (*Show Dispatch Details*, *Show Consignee details*, *Show godown name*, …) **for invoices and never names a delivery note**, so those option names are a LEAD and are deliberately **not** cited as the challan's field list. 🔴 **This is a bounded statement about four pages actually opened, not a claim that no such page exists.** Tally.ERP 9 pages that describe printing a job-work material-out challan were found and are **not ground truth on this project**. |
| **What we ship** | `DeliveryChallanPrintProjector` renders through `ReportPdf` — the same renderer as this row's reminder letter and confirmation of accounts, so all three of census 12.7's documents share one pipeline. **OURS:** the title string `"Delivery Challan"`; the six columns *Description of Goods · Godown · Tracking No. · Quantity · Rate · Amount* and their order; the subtitle `"<company>  -  No. N dated DD-MM-YYYY"`; the addressee line `"To: <party>"`; the sentence *"The goods described below have been despatched to you. This challan is not a tax invoice and demands no payment."*; the total row; and the acknowledgement *"Received the above goods in good order and condition."* with the ruled *"Received by ____ Date ____"*. **Also ours and worth naming separately:** the **Amount** column at all — the vendor states Quantity and Rate, and Quantity × Rate is our derivation — and the **absence of an Order No. column**, which the vendor's recording steps DO name; our allocation does not carry one (orders link through `InventoryVoucher.OrderLinks`), so the column is omitted rather than filled with a guess. |
| **🔴 A RESIDUAL ON THE FIGURES, pinned rather than hidden — and it is INHERITED, not introduced** | ✅ **CURED in wave 7 track dr — see IV-205. The pane and the challan now print the line in its ENTERED unit, with the unit, through one shared helper, and the test named below was rewritten to assert the multiplying-out document. The paragraph is kept as the record of what shipped before; its figures (`0.42`, ₹10.08) were also wrong — the shipped cell read `0.83`.** ~~On a **compound-unit** line whose per-base rate does not land on a round paisa, the printed **Quantity × printed Rate does not equal the printed Amount**. 2 Doz @ ₹10.00/Doz is ₹20.00; normalised to the base unit that is 24 Nos at ₹0.41666…/Nos, and a two-decimal Rate cell can only show `0.42` — so the challan prints `24 · 0.42 · 20.00` and a consignee multiplying the two visible figures gets ₹10.08. **The AMOUNT is right** (computed from the unrounded per-base rate and rounded once, so it equals the ₹20.00 the books hold); only the Rate cell is a rounded view of a derived intermediate. `InventoryVoucherDetailViewModel` has shown exactly these three figures since it shipped and the challan is deliberately LOCKED to that pane, so curing it here alone would make the printed document disagree with the screen the operator printed it from — a worse defect than the one it fixes. **The cure is to print the line in the unit it was STATED in** (`2 · Doz · 120.00 · 240.00`), which is a change to the pane as well and belongs to the pane's own census row. Pinned in both directions by `DeliveryChallanDocumentTests.A_compound_line_with_a_non_round_per_base_rate_prints_a_rate_that_does_not_multiply_out`.~~ |
| **🔴 Where the layout is known to read oddly** | `ReportPdf` draws its column-caption band at the top of every page, **above** the first body row — so the goods table's captions print above the `"To: <party>"` line rather than below it. That is inherited from the two letters this row already ships (both put their addressee in a body row) and is **recorded, not cured**: moving the band is a renderer change that would move the bytes of every report in the product, which is not this slice's to make. |
| **Why** | The alternative was to invent a layout and present it as fidelity. The Day Book Dr/Cr split was killed in an earlier wave for exactly that reason — the vendor page set out no column layout, so building one would have been inventing. Here the DOCUMENT is attested and only its shape is not, so the document ships and the shape is labelled. |
| **Fix** | **None owed unless a TallyPrime page is found that states the printed layout.** If one is, the change is confined to the single `Project` method: the columns, the prose rows and the title are all built in one place and nothing downstream reads their shape. |

### IV-160 · **`PrintRow.FullWidth`, and the already-shipped letters whose bytes it moves** — prose was being clipped to a column

| | |
|---|---|
| **Severity** | **MEDIUM. Class: a document that did not say what it was written to say — on paper sent to a counterparty.** Not a figure error: the figure columns were correct throughout. |
| **The defect, measured** | The three documents of census 12.7 are LETTERS rendered through the **tabular** `ReportPdf`, so their addressee and their sentences were carried in **cell 0** of a four-column grid whose first column is *Reference*. `ReportPdf.DrawRowCells` clips every cell to its column's inner width through `PdfWriter.FitToWidth`, which appends an ellipsis. So a reminder letter to *Bharat Heavy Electricals & Components Private Limited* was drawn **`To: Bharat Heavy Electricals & Comp...`**, and the sentence *"Our records show the following amounts still outstanding as at 31-03-2026."* was cut mid-word — on the letter posted to that counterparty. The same held for the confirmation of accounts. Pinned on the emitted bytes by `DeliveryChallanDocumentTests.The_reminder_letter_and_the_confirmation_name_their_addressee_in_full_too`. |
| **What we ship** | A new `PrintRow.FullWidth` flag (`PrintRow.FullWidthText` / `FullWidthHeader`). A flagged row draws cell 0 across the whole content width, left-aligned, and **contributes no width requirement to column 0** in `ReportPdf.MeasureRequirements` — because letting a sentence bid for column width is precisely how a figure column gets starved and `99,99,999.00` comes out as `99,99,9...`. `ReportPdf.SliceColumns` carries the flag so a column-split document does not re-clip the addressee into its repeated stub. |
| **🔴 It MOVES BYTES, deliberately, and ER-13 is not being waived quietly** | **Default `false`, so every document that does not set it is byte-identical.** Three documents DO set it and their bytes move: the reminder letter, the confirmation of accounts and the new challan. That is the fix, not a side effect — the previous bytes were the defect. **Nothing else in the product sets the flag**, so no report, voucher, invoice, payslip or certificate moves. |
| **What is OURS here** | The full-width behaviour itself: left alignment regardless of column 0's alignment, and clipping at the **full** content width rather than wrapping to a second line. **We do not wrap.** A line longer than the sheet still ends in an ellipsis; wrapping would change the row count and therefore pagination for every document that adopts the flag, which is a larger change than this slice is entitled to make. No vendor page we opened says anything about either. |
| **Fix** | If wrapping is wanted, the seam is the single `row.FullWidth` arm in `DrawRowCells` plus `Paginate`'s height accounting — both in one file. |

### IV-161 · **Refusing to print any pure-stock voucher that is not a Delivery Note** — and the wrong document that refusal replaced

| | |
|---|---|
| **Severity** | **The REFUSAL is LOW and ours. What it replaced was HIGH and is a confidentiality defect, recorded here because the cure is a divergence even though the defect was not.** |
| **The defect, measured** | `MainWindowViewModel.OpenPrintPreview` had **no arm for `Screen.InventoryVoucherDetail`**. That screen is a drill column raised FROM a register, so `Reports` stays live beneath it, and `IsReportContext` — which excludes `Screen.VoucherDetail` and `Screen.LedgerVouchers` but **not** this one — stayed TRUE. **Ctrl+P on a drilled stock voucher therefore previewed the whole register**: every other party's goods movements, on a sheet the operator raised from one voucher and would hand to one consignee. Same class as the Day Book this product once *shared to a third party* in place of one invoice. Asserted on the emitted bytes by `DeliveryChallanRouteTests`. |
| **What TallyPrime does** | ⚠️ **Not resolved.** No TallyPrime page we opened states what Ctrl+P does on a drilled Stock Journal, Physical Stock, order or rejection voucher. The vendor's Ctrl+P row says only *"To print the current voucher or report"* (`help.tallysolutions.com/keyboard-shortcuts-tally-prime/`) — which says the CURRENT voucher, and is the ground for not printing the register, but says nothing about what a voucher with no document should do. |
| **What we ship** | A Delivery Note prints its challan. **Every other pure-stock kind raises a notice** — *"This voucher has no printed document. Only a Delivery Note prints a delivery challan."* — and opens no preview. The notice wording is ours. The narrowness is deliberate: Tally.ERP 9 pages describe printing a challan from a *Material Out / Material Transfer Out* voucher, and Tally.ERP 9 is not ground truth here, so those kinds are left refusing rather than given a document on a lead. |
| **🔴 The TWIN of this defect is STILL LIVE on the SHARE and EXPORT paths, and is NOT fixed here** | ✅ **CLOSED in wave 7 track dr (T2-159) — see IV-206 and IV-207.** `IsReportContext` is TRUE on `Screen.InventoryVoucherDetail` for `IsExportablePage` and the share menu as well, so **Alt+E / e-mail / WhatsApp raised from a drilled stock voucher still act on the register beneath it.** That is the same confidentiality class, it belongs to the export and share rows rather than to 12.7, and deciding what a share from a stock pane *should* attach is a design call this slice is not entitled to make. **Recorded loudly rather than silently widened.** |
| **Fix** | When a vendor page settles what the other kinds print, the change is one predicate — `DeliveryChallanPrintProjector.PrintsAChallan` — and the one call site beneath it. |

### IV-162 · **The multi-account EXPORT writes ONE FILE PER ACCOUNT** — the route is the vendor's, the file shape is ours

| | |
|---|---|
| **Severity** | **LOW, and chosen deliberately against the cheaper alternative.** It is recorded because the cheaper alternative is the one a reader would assume we shipped. |
| **What TallyPrime attests** | `help.tallysolutions.com/printing-multi-account-reports` ("Configure for Print, Export, E-mail & WhatsApp"), opened BY CONTENT 2026-10-23, under *Configure multi-account reports*: *"For Export: **Alt+E** (Export) > **Others** > select a report from the List of Reports."* The same page's opening sentence names the document class: *"Before printing, exporting, or sharing documents, like your invoices, financial reports, payment reminder letters,"*. **The ROUTE and the fact that a reminder letter is an exportable document are therefore CLONED, not invented.** |
| **What the vendor does NOT state** | ⚠️ **Nothing on that page, or on `help.tallysolutions.com/export-data-in-tally/`, says whether a multi-account export produces ONE file holding every selected account or one file per account, nor what any of them is named.** This is a genuine silence and it is reported as one. **It is NOT spent as a licence**: "no page I opened says so" is not evidence that no page says so, and a hedge converted into a justification is the exact move a reviewer caught on another branch last wave. |
| **What we ship, and why** | **One PDF per selected account**, named `<document title> - <account>[_timestamp].pdf`, written by the same `ReportPdf.Render` the print arm uses so an exported letter and a printed one are the same document. The reason is confidentiality, not taste: the PRINT arm's single collated job is right for print — an operator takes the stack off the tray and posts one sheet to each counterparty — but an **exported** file is a thing that gets attached to a mail, and one file holding every selected party's balances is one careless attachment away from telling Acme what Bharat owes us. **This application has already shared a whole register to a third party once when a single voucher was meant** (see IV-161's own twin, still live on the share path). Pinned on the emitted bytes of every file by `MultiAccountExportTests.Each_exported_file_carries_its_OWN_party_and_no_other_partys_figures`. |
| **⚠️ One step more than the vendor's sentence, stated rather than glossed** | The vendor reads *"Alt+E (Export) > Others > select a report"* — three steps to the export. Ours is **Alt+E → Others → the Multi-Account Printing panel → Export**, because `Others` opens the one panel that is both the report list and the account picker, and the output verb is chosen there. **So the chord and the row are the vendor's and the step count is not.** The panel carries both buttons, Print and Export, and nothing marks which verb the operator arrived by. Low cost, but it is a divergence and is not left for a reader to discover by counting. |
| **Fix** | If a vendor page is later found stating a combined-file shape, the change is confined to `MultiAccountExportViewModel.Apply`'s loop. **Do not make that change without also deciding what protects the operator from the attachment above** — the shape is load-bearing, not cosmetic. The step count is fixed by giving the panel an arrival intent, which is only worth doing alongside IV-164's re-model. |

### IV-163 · **The multi-account export offers PDF only** — the vendor's export screen offers a File Format list

| | |
|---|---|
| **Severity** | **LOW.** A real shortfall against the vendor, structural rather than lazy, and disclosed on the panel itself. |
| **What TallyPrime does** | `help.tallysolutions.com/export-data-in-tally/` offers a File Format choice on the export screen; `…/printing-multi-account-reports` adds *"In the E-mail or WhatsApp screen, press **F8** (File Format)."* ⚠️ **Neither page was found stating the format list for a multi-account EXPORT specifically**, so the shortfall is stated against the general export screen and not against a page that speaks to this job. |
| **What we ship** | PDF only, with the reason on screen: *"PDF only - a letter is not a table, so no CSV/XLSX for this job"*. Every other format in this application serialises a `TabularExport`, and these three documents are not tables — a reminder letter is a prose addressee line, a bill grid, a sentence asking for settlement and a signatory line. There is no `PrintReport`→`TabularExport` projection in this build, and inventing one would flatten the prose rows away, so a CSV "reminder letter" would be a bill list that no longer asks for anything. **A format row that produced that would hide the gap; the disclosure shows it.** |
| **Fix** | A `PrintReport`→`TabularExport` projection that carries full-width prose rows as single-cell rows, then the existing six writers come free. Belongs to census 13.6 (the format list), not to 12.7. |

### IV-164 · **Reminder Letter and Confirmation of Accounts are modelled as per-ACCOUNT document kinds; TallyPrime models them as a REPORT TYPE set on a chosen report**

| | |
|---|---|
| **Severity** | **MEDIUM — a SHAPE divergence on a route, not a missing document.** Both documents exist and both now print and export. Recorded because the census has twice described this row's shape and both descriptions are narrower than what the vendor pages actually say. |
| **What TallyPrime does** | Opened BY CONTENT 2026-10-23. `help.tallysolutions.com/print-invoices-reports/`: the *Multi Account Reports* list is reached by *"Press **Alt+P** (Print) > **Others**"* and the page names **All Ledger Accounts** and **Group of Accounts** in it. **Reminder Letter is not a member of that list** — it is a **Report Type** set on a report: *"Set Report Type as Reminder Letter"*, reached from Bills Receivable. **Confirmation of Accounts is likewise a Report Type**: *"Set Report Type as Confirmation of Accounts and save"*, under Group of Accounts. `…/printing-multi-account-reports` gives the two applicability lists directly: *"You can configure reminder letters for Bills Receivable, All Ledger Outstandings, Ledger Outstandings, Group of Account Outstandings, and Group Outstandings"* and *"You can configure Confirmation of Accounts for Cash Book, Bank Book, All Ledger Accounts, One Ledger Account, and Group of Accounts."* |
| **What we ship** | A single **Multi-Account Printing** panel that lists ACCOUNTS with three radio-selected document kinds (Ledger Account / Reminder Letter / Confirmation of Accounts), with the eligible account set narrowed per kind by `MultiAccountPrintProjector.MayProduce`. So our axis is *pick accounts, then pick a document*; the vendor's is *pick a report, then set its Report Type*. The documents produced are the same two; the way an operator asks for them is not. |
| **🔴 What this corrects in the census** | Row 12.7's 2026-09-04 note described the two letters as *"Print Multi-Account Reports → … Print Confirmation of Accounts; Export Reminder Letters, Export Confirmation of Accounts"* — menu names in that form appear on **Tally.ERP 9** pages, **which are not ground truth** (R7, ruling 14). The TallyPrime pages above do not carry them. **The documents named by that note are real and now ship; the MENU SHAPE it described does not match the current product**, and a later reader should build to the Report-Type model above rather than to those four strings. |
| **Fix** | Not a bug fix — a re-model, and a sizeable one: it needs a Report Type knob on the print/export configuration of five named outstandings reports and five named account reports, which is census rows 11.9 and 12.3 territory as much as 12.7's. **Deliberately not attempted in the pass that closed 12.7's export arm**, because re-routing two already-shipped documents to close a shape question is exactly the silent scope expansion R12 forbids. |

## 2K. ADDED 2026-10-23 — WAVE 5 TRACK `cb`: THE BILL-SIDE TRACKING-NUMBER SELECTION AND THE BILLS PENDING DRILL (census rows 4.13 / 4.14 / 9.8)

> **Block discipline, stated first because this register has now had an `IV-` collision in four consecutive
> waves.** This track's pre-assigned block is **IV-149..158** and it takes **IV-149** and **IV-150**. The
> highest `### IV-` on `origin/main` `8eea0c6` was **IV-138**; the gap from 139 to 148 is **track `ca`'s block,
> not free space**, and is deliberately left empty here. No number was read off `main` and guessed at.

> 🔴 **THE CENSUS'S OWN NAME FOR THIS GAP IS NOT THE VENDOR'S, AND THAT IS RECORDED BEFORE THE ENTRIES RATHER
> THAN INSIDE ONE.** Census rows 4.13, 4.14 and 9.8 all name the missing feature a ***"List of Tracking
> Numbers"* picker**. Both vendor pages were opened BY CONTENT on 2026-10-23 and searched for that exact
> phrase: **neither carries it.** The vendor names *"List of Orders"* for the ORDER picker
> (`help.tallysolutions.com/purchase-order-tally/`: *"Select Order No(s) from the **List of Orders**, if a
> purchase order exists for that supplier."*) and never names the tracking list at all. **The behaviour is
> attested; the name is the census's.** So no caption in this product says "List of Tracking Numbers", and a
> later reader must not treat the census phrase as a quotation — it is exactly the shape of thing that became
> this project's twelfth caught mis-citation (*a design justified by a quotation nobody re-opened*).

### IV-149 · **The bill-side tracking-number picker's SHAPE** — what it offers, how each row reads, and the three things it deliberately does not do

| | |
|---|---|
| **Severity** | **LOW. Class: PRESENTATION AND SCOPE, on a feature whose existence is attested.** No figure is wrong under it. What is ours is the *shape* of an attested selection, not whether the selection exists. |
| **What TallyPrime does** | **ATTESTED, opened BY CONTENT 2026-10-23.** `help.tallysolutions.com/purchase-order-tally/`: *"You can select the tracking number of the receipt note to track the received goods in the purchase invoice."* and *"Select **New Number** for the Tracking No."* · `help.tallysolutions.com/sales-order-tally/`: *"You can select the tracking number of the delivery note to track the delivery of goods in the sales invoice."* So **the selection and the New Number entry are the vendor's.** ⚠️ **What the pages do NOT do is describe the list** — no caption, no columns, no ordering, and no statement of which notes are eligible. That silence is this entry. |
| **What we ship** | A `ComboBox` beside the existing Tracking No. box on each item line of a Purchase/Sales invoice, offering every **still-unbilled** note as at the bill's own date, **oldest first**, each row reading `"<number> — <date> · <party> · <items>"`, followed by the vendor's **New Number** entry which clears the box for the operator to key one. **Eligibility is DERIVED from `BillsPending`'s own `GoodsNotBilled` section** rather than from a second walk of the book — so the picker and the Purchase/Sales Bills Pending report answer the same question by construction and cannot drift, which is the discipline `ReportColumnBands` imposed on the print and export projectors after they *had* drifted. ⚠️ **Added by the wave-6 review (2026-10-25): the list is NOT filtered by the bill's party.** A bill for one supplier is offered every other supplier's open notes too, each labelled with its party. The vendor's attested flow is party-FIRST (*"After selecting the party, a sub-screen opens. Select the receipt note reference."*, `/purchase-order-tally/`), so offering cross-party notes is OURS and lets a mis-pick link one supplier's bill to another supplier's goods. No figure is wrong unless the operator mis-picks; the fix, if wanted, is a `PartyId` filter in `VoucherEntryViewModel.RefreshTrackingNumberChoices`, and it belongs with IV-151's party-level sub-screen. |
| **🔴 The three things it deliberately does NOT do** | **(1) It does not auto-fill quantity or rate.** The vendor states that only for a sales ORDER number — *"The stock item, quantity, and rate appear automatically after selecting the sales order number"* — and for the tracking number says merely *"Change the stock item's Quantity and Rate on the Stock Item Allocations screen, if required."* Populating a bill line on a tracking pick would be inventing a figure-bearing behaviour from a page that does not state it. **(2) It offers no *"Not Applicable"* entry.** That option IS attested, but on the **note** (*"A Receipt Note with Tracking No. marked as Not Applicable is an inventory document affecting only the inventory values"*) — searched for on the bill's Tracking No. field and **not found there**. A blank box already means untracked on our bill, so nothing is lost; a named option would be ours. **(3) It is not offered on the NOTE side at all** — a note is routinely keyed before the bill that will quote it, so there is nothing to pick, and the vendor's rule there is a DEFAULT (*"By default, the invoice number appears"*), already shipped. |
| **🔴 What it refuses to offer, and why that is the load-bearing half** | A number in the **`BilledNotReceived`** section — goods a bill has already over-claimed — is **not** offered. Nothing on either vendor page says so. The reason is ours: offering it invites a second bill against one movement, which is the double-billing hazard `VoucherEntryViewModel.ShowItemTrackingNumber` already states in its own words when it withholds the column from Credit/Debit Notes. **If a vendor page is found that offers the over-billed side, this is the behaviour to change.** |
| **Why** | The alternative was to ship the attested selection with an unlabelled list shape, which is how a presentation choice becomes an undocumented behaviour. |
| **Fix** | **None owed unless a vendor page describes the list.** If one is found, the change is confined to `BillsPending.OpenTrackingNumbers` (eligibility and order) and to the label built in `VoucherEntryViewModel.RefreshTrackingNumberChoices` — one producer, one consumer, no call site moves. |

### IV-150 · **Which voucher a Bills Pending row drills to** — the EARLIEST document on the row's own side, and exactly one of them

| | |
|---|---|
| **Severity** | **LOW. Class: NAVIGATION.** No figure is wrong under it. It decides where `Enter` lands from a pending row, which before this change was nowhere. |
| **What TallyPrime does** | ~~⚠️ **NOT ATTESTED, AND I AM NOT CITING A PAGE.** `help.tallysolutions.com/purchase-order-tally/` and `/sales-order-tally/` were opened by content 2026-10-23; both describe the **Purchase/Sales Bills Pending report** and its two sections, and **neither states a drill-down from a pending row, nor which voucher one would reach.** That is a bounded statement about the two pages this track opened — **it is not a claim that no vendor page describes it**, and it is deliberately NOT spent as a justification. The census names the gap (*"no drill from a pending row to its voucher"*), so the *existence* of a drill is this project's own requirement; the *target* is the choice recorded here.~~ 🔴 **THE STRUCK PARAGRAPH IS WRONG AND IS STRUCK RATHER THAN DELETED, BECAUSE THE WAY IT WENT WRONG IS THE POINT.** Re-measured the SAME DAY, on the SAME two pages, by fetching each page's text and searching it for `drill` rather than searching near the tracking-number prose: **the drill-down IS attested, on BOTH pages, word for word.** `help.tallysolutions.com/purchase-order-tally/`, inside *"Know your Purchase Bills Pending"*: *"To drill down to the voucher level, place the cursor on the voucher detail line and press Enter."* — and the identical sentence inside *"Know your Sales Bills Pending"* on `help.tallysolutions.com/sales-order-tally/`. **So the drill's EXISTENCE and its KEY (`Enter`) are the vendor's, and this product matches both.** ⚠️ **What is still unattested is the TARGET**: *"the voucher detail line"* does not say WHICH voucher a row reaches when several carry one tracking number, and neither page says more. That narrower silence is what the rest of this entry records. 🔴 **THE LESSON, STATED PLAINLY BECAUSE THIS PROJECT HAS PAID FOR IT BEFORE: a hedge is not a finding.** The struck text was honest, bounded and careful — and it was still false, because *"I searched and found nothing"* was written up as a property of the pages instead of as a property of the search. The sentence was always there; it sits in the report section rather than beside the tracking-number prose. |
| **What we ship** | A pending row drills to the document that **made it pending**, and to the **earliest** such document when several share the number: a *Goods Recd. but Bills not Recd.* row reaches its **note** (an `InventoryVoucher`), a *Bills Recd. but Goods not Recd.* row reaches its **bill** (an accounting `Voucher`). Earliest, not latest, so the row's displayed **date and its drill target are provably the same document** — the row is aged from the earliest voucher on its own side, and landing the operator on a document whose date is not the one they just read would be a navigation that lies. |
| **🔴 Exactly ONE drill slot is populated per row, and that is correctness rather than tidiness** | `ReportRow` carries both `DrillVoucherId` and `DrillInventoryVoucherId`, and `MainWindowViewModel:9299` tests the **inventory** slot first and returns on it. A row that filled both would answer `Alt+X` by offering to cancel the **note** while the operator is standing on a row about the **bill** — a destructive verb aimed at the wrong voucher, in the one place the two aggregates must never be confused (census 4.9). |
| **Why** | The alternative — drilling to the *latest* document, or listing all of them — would either contradict the row's own date or require a second screen the census does not ask for. |
| **Fix** | **None owed.** If a vendor page is later found stating a different target, the change is two assignments in `ReportsViewModel.AddBillsPendingSection` and two fields on `BillsPendingRow`. |

### IV-151 · **The note-reference sub-screen on the bill is ATTESTED AND NOT BUILT** — our selection is per item line and carries only the number across

| | |
|---|---|
| **Severity** | **MEDIUM. Class: MISSING ATTESTED SURFACE, plus a figure-bearing carry-across we do not perform.** 🔴 **This entry OPENS a clause rather than closing one, and it is being written by the same track that built the picker, in the same wave.** It was found by re-reading the two pages end to end instead of around the sentences already quoted. |
| **What TallyPrime does** | **ATTESTED, opened BY CONTENT 2026-10-23.** `help.tallysolutions.com/purchase-order-tally/`, *Purchase Against Receipt Note*: *"Select the party ledger in the Party A/c name."* → *"After selecting the party, a sub-screen opens. Select the receipt note reference."* → *"The details from the receipt note reflect will reflect in the purchase voucher."* [sic] → *"If you have generated the receipt note against a purchase order, the purchase order details also get prefilled."* → *"Change the stock item's Quantity and Rate on the Stock Item Allocations screen, if required."* → *"Tracking No.: and Order No.: will be auto-filled by default based on the receipt note and order number reference."* The sales twin on `/sales-order-tally/`, *Record Sales Against Delivery Note*: *"Select the Delivery Note reference. The details from the Delivery Note reflect in the Sales Voucher."* with an explicit escape — *"If you want to generate the bill against the Sales Order without selecting the delivery note tracking number, you can select End of List and press Ctrl+A to return to the sales invoice."* The sub-screen is gated by F12: *"set the option Provide Dispatch, Order, and Export details to Yes"* (sales) / *"Provide Receipt, Order, and Import details to Yes"* (purchase). |
| **What we ship** | The selection, **on the item line**, as a combo box beside the Tracking No. box (IV-149). Picking a note writes **the tracking string and nothing else**. There is **no party-level Receipt/Dispatch Details sub-screen**, no *End of List* entry in one, no prefill of the note's items, quantities or rates onto the bill, and no Order No. carried across — `VoucherInventoryLine` **has no order-number field at all** (`grep -n OrderNumber src/Apex.Ledger/Domain/VoucherInventoryLine.cs` returns nothing, re-run 2026-10-23). |
| **🔴 Why this is recorded as an open clause and not as a variant** | Two of the differences are cosmetic — which screen the selection lives on, and whether the escape is a named *End of List* row or simply leaving the box alone. **The third is not:** the vendor's flow carries the note's details INTO the bill, so the operator who selects a reference gets quantities and rates they then *"change … if required"*. Ours leaves the bill blank and the operator re-keys every figure. **A re-keyed figure is a figure that can differ from the note's**, and the whole point of the tracking link is that the two documents describe one consignment. **Calling that a presentation choice would be the grade inflation this project has already refused once** (`T2-128`(iii)). |
| **🔴 What it does NOT change about IV-149** | IV-149's point (1) — *we do not auto-fill quantity or rate on a **tracking-number** pick* — **still stands and is still right.** The vendor's carry-across hangs off selecting a **receipt/delivery note reference** in the sub-screen, of which the Tracking No. is an *output* (*"will be auto-filled … based on the receipt note"*). On the one flow where the vendor has the operator pick a tracking number directly, it tells them to key the figures themselves: *"Select New Number for the Tracking No. Enter the New Number. Enter the Quantity and Rate."* (`/sales-order-tally/`). **The two flows are different and are not merged here.** |
| **Why** | Shipping the item-line picker was still worth doing: before it, a bill could be linked to a note only by typing the number by hand, and a typo produced a Bills Pending row that never clears. **But the gap it closes is narrower than "the vendor's bill-side tracking selection", and saying so is the only way the next reader does not treat rows 4.13 / 4.14 / 9.8 as one clause lighter than they are.** |
| **Fix** | Owed, and **it is not small**: a party-level Receipt/Dispatch Details sub-screen behind the F12 gate, a reference list with *End of List*, a carry-across that populates item lines from the chosen note, and — for the Order No. half — the **same migration on both movement-line tables that IV-106 already blocks behind a user go/no-go.** It should be designed with IV-106, not before it. |

### IV-152 · ~~**The two SALES Bills Pending section captions are OURS**~~ — 🔴 **RETRACTED 2026-10-25 (wave-6 review): ALL FOUR CAPTIONS ARE NOW THE VENDOR'S, VERBATIM**

> 🔴 **RETRACTED, AND THE ENTRY BELOW IS KEPT RATHER THAN DELETED SO THE MISTAKE STAYS AUDITABLE.** The entry
> said the sales page gives no derivable caption pair. **It does.** `help.tallysolutions.com/sales-order-tally/`,
> re-opened BY CONTENT 2026-10-25 by the wave-6 review, carries in the *Sales Bills Pending* **F12 (Configure)
> table**: *"Display the Goods Delivered but Bills not Made section with transaction details."* and *"Display the
> Bills Made but Goods not Delivered section with transaction details."* — the word *section* is the page's own.
> The "three conflicting phrasings" reading below came from the two PROSE sentences; the configuration rows settle
> it, and the loose *"Sales bills to make"* is the only outlier. `ReportsViewModel.AddBillsPendingSection` now
> ships *"Goods Delivered but Bills not Made"* / *"Bills Made but Goods not Delivered"*, and
> `TrackingNumberPickerTests.Both_section_captions_are_the_vendors_on_screen_and_in_the_export` pins all four
> captions on the exported CSV bytes (reverting either sales literal to "Raised" reddens it by name). **The
> `What we ship` and `What is NOT claimed here` rows below describe the shipped state BEFORE the correction and are
> no longer true of the code.** This was never counted as a clause, so no census integer moves.

| | |
|---|---|
| **Severity** | **LOW. Class: CAPTION.** No figure and no navigation changes under it. Recorded because it was measured, and because it goes **against us**. |
| **What TallyPrime does** | **PURCHASE — attested and we MATCH, by content 2026-10-23.** `help.tallysolutions.com/purchase-order-tally/`: *"This report lists transactions of **Goods Recd. but Bills not Recd.:** and **Bills Recd. but Goods not Recd.:**"* — colons and all, which is what makes those read as on-screen captions rather than prose. **SALES — the page gives two DIFFERENT phrasings and neither is ours.** `/sales-order-tally/`: *"This report lists transactions of **Goods Delivered but bills not Made** and **Sales bills to make**."* and, earlier on the same page, *"appears as **Bills made but goods not delivered** in the Sales Bill Pending report"*. **Three candidate wordings across two sentences, no colons, and the actual screen is shown only as an image this project cannot read.** |
| **What we ship** | `ReportsViewModel.cs:3609,3611` — purchase: *"Goods Recd. but Bills not Recd."* / *"Bills Recd. but Goods not Recd."* (**exact vendor match**); sales: *"Goods Delivered but Bills not Raised"* / *"Bills Raised but Goods not Delivered"* (**ours** — symmetrical with the purchase pair, and matching none of the three vendor phrasings; *"Raised"* vs the vendor's *"Made"*). |
| **🔴 What is NOT claimed here** | **That our sales captions are wrong.** The page's own wording is self-inconsistent, so no single caption can be derived from it, and *"I could not derive it"* is **not** evidence that the vendor's screen says what we say. **This entry exists precisely so the sales pair is not read as attested merely because the purchase pair beside it is.** |
| **Why** | Symmetry with the attested purchase pair is readable and was evidently the intent. The alternative — copying *"Sales bills to make"*, which does not describe the section's contents in our wording of it — would trade a labelled divergence for a confusing caption. |
| **Fix** | **Two string literals** at `src/Apex.Desktop/ViewModels/ReportsViewModel.cs:3609` and `:3611`, the moment a page or screenshot settles the sales captions. Nothing else moves: `ReportColumnBands.cs:222` declares the column band for both kinds and does not depend on the section text. |

## 2L. ADDED 2026-10-25 — WAVE 6 TRACK `cd`: THE INVENTORY-MASTERS SLICE (census rows 3.6 / 3.11 / 3.12)

### IV-169 · **The ROUTE to the Reorder Level Alteration screen is ours** — arrows + Ctrl+Enter on the existing-definitions list, and a commit button the vendor does not render

| | |
|---|---|
| **Severity** | **LOW. Class: NAVIGATION.** No figure changes under it. What is ours is only how the operator *reaches* an alteration screen whose existence, fields and accept chord are all attested. |
| **What TallyPrime does** | **ATTESTED, opened BY CONTENT 2026-10-23** at `help.tallysolutions.com/tally-prime/inventory/reorder-stock-items-reorder-status-and-reorder-quantity/`: *"Press Alt+G (Go To) > Alter Master > type or select Reorder Level (Stock Item) and press Enter."*, then *"Select the stock item."* The same page attests the field set — *"Period: Select the consumption for various periods – Days, Weeks, Months, or Years."*, *"Minimum Order Quantity: Enter the minimum quantity you want to order."* — and puts the two Advanced toggles on that screen as *"Press Alt+S (Adv Reorder)."* and *"Press Alt+V (Adv Min Qty)."*, which is what this screen already binds. ⚠️ **CITATION CORRECTED 2026-10-23 BEFORE COMMIT, and the correction is recorded rather than quietly applied.** An earlier draft of this entry claimed the page attests *"a Criteria of **Higher** or **Lower**"*, and census row 3.12 quotes it harder still as *"**Criteria**: You can select **Higher** or **Lower** based on the consumption"*. **Neither sentence is on the page.** Re-opened BY CONTENT 2026-10-23, the Criteria field description reads, in both of its two occurrences, exactly *"Select the criteria."* — four words, no options named. The words "higher" and "lower" do appear, four times, but only lowercase and only in the consumption prose: *"If you want to reorder quantity, when the consumption is higher than that in the specified period."* and its three siblings. 🔴 **So the CAPABILITY is attested and our Higher/Lower criterion is NOT ungrounded** — the page plainly describes a higher-than and a lower-than consumption branch for both Reorder Quantity and Minimum Order Quantity. **What was wrong was the quotation, not the feature.** The census row's quoted sentence is owed the same correction. 🔴 **This retires the repeated in-repo claim that the reorder page 404s**: the page was MOVED, not withdrawn, and the dead slug is `…/tally-prime/inventory-masters/reorder-level-tally/`. The old claim is struck in `MainWindowViewModel` (three places) and in `MasterVerbsW33ResidualAlterTests` rather than deleted, so a reader can see what changed. |
| **What we ship** | The vendor reaches the screen through a **Go To → Alter Master → type-or-select** flow; neither the Alt+G menu nor a type-ahead master picker is built in this product. So the route is this codebase's own shared master-list shape: the existing-definitions list on the Create screen, Up/Down to highlight a definition, **Ctrl+Enter** to open it for alteration, **Ctrl+A** to accept. Identical to every other arm of `MainWindowViewModel.AlterHighlightedMasterListRow` (godown, unit, stock category, cost category, cost centre, price level, price list, currency, budget, scenario). An on-screen **"Save (Ctrl+A)"** button is rendered too; TallyPrime is keyboard-driven and documents no commit button on this screen. |
| **Why** | Building Alt+G and a master type-ahead is a separate capability (it is its own census row); withholding the reorder alter until then would have left a **data loss** standing — see IV-170's neighbour below and `ReorderLevelsViewModel.ForAlter`'s own remarks: the create screen showed blank boxes over an existing definition and a blank box means *unset*, so raising one figure wiped the other figure, the period and the criterion. Reusing the shipped route was the smaller divergence. |
| **Fix** | None owed on the semantics. When the Alt+G / Alter Master flow is built, this arm becomes a second route to the same act rather than the only one; the view-model factory (`ForAlter`) and the engine (`ReorderLevelsService.Alter`) are route-agnostic and would not move. |

### IV-170 · **Withdrawing a WHOLE price list (every dated version for a level + item) is ours** — the verb, the Alt+Shift+D chord and the button

| | |
|---|---|
| **Severity** | **MEDIUM. Class: DESTRUCTIVE VERB with a money consequence on the next invoice**, which is why it is registered rather than shipped quietly. Nothing already posted is re-priced — `PriceResolver` reads a price list at ENTRY time and the resolved rate is stored on the voucher line — but after the withdrawal the (level, item) pair is priced by the stock item's own rate from then on. |
| **What TallyPrime does** | ⚠️ **NOT ATTESTED, AND NO SENTENCE IS CLAIMED. Here is exactly what was searched, 2026-10-23.** `help.tallysolutions.com/tally-prime/sales-purchase-voucher-entry/selling-buying-prices/` was opened BY CONTENT. It documents **creating** a price list, **revising** one — *"Press Alt+G (Go To) > Alter Master > Price List (Stock Group or Stock Category) > press Alt+R (Revise Price)."* — and **altering** one — *"You can alter a price list by overwriting the details entered in the Price List screen."* It never mentions deleting a price list, deleting price-list entries, or Alt+D on that screen; the nearest passage is about a price during a revision (*"if you want to change the price that is auto-populated or remove it completely"*). 🔴 **That silence is recorded as silence.** It is NOT read as permission and NOT as prohibition, and this is a bounded statement about one page opened by content — not a claim about the whole site. |
| **What we ship** | `PriceListService.DeleteAllListsFor(levelId, itemId)` — all-or-nothing, returning the count, refusing an unknown level, an unknown item and a pair with no list by name. Reached by **Alt+Shift+D** on the Price List master and by a **"Delete price list (Alt+Shift+D)"** button, both through the one `MainWindowViewModel.RequestDeleteWholePriceList` and the single existing Y/N confirmation channel, which names the pair and the version count and says in words that the pair will then be priced by the item's own rate. |
| **🔴 Why a SECOND chord rather than widening Alt+D** | Alt+D on this screen already means something precise and tested — withdraw the ONE highlighted dated version (itself ours, on the same footing). Overloading it would make one key mean "remove one price" or "remove every price" depending on state the operator cannot see, with a live invoice rate on the other side of the difference. Alt+Shift+D is free **by construction, not by hope**: the window's Alt+D arm matches `e.KeyModifiers == KeyModifiers.Alt` EXACTLY (not `HasFlag`) and its own comment already names Alt+Shift+D as a chord it deliberately excludes. `Plain_Alt_D_still_withdraws_only_the_highlighted_version` pins that the existing meaning is untouched. |
| **Why the verb at all** | Census 3.11's own first gap sentence — *"no route deletes a list or a version"* — was only half closed. A (level, item) pair with ANY surviving version is priced, so removing a re-priced list one row at a time **falls the pair back onto the OLDEST surviving rate**, live again on every later invoice; `Withdrawing_versions_one_at_a_time_falls_back_onto_the_oldest_price` demonstrates exactly that with ₹100 resurfacing on a November date after the ₹110 and ₹120 versions are withdrawn. There was no single act meaning *"this level does not price this item"*. All-or-nothing is what makes no intermediate price reachable by accident. |
| **Fix** | If a vendor page is found that describes removing a price list, both the chord and the confirmation wording become candidates for de-invention; the engine method is the shape any route would call and would not move. If a page is found that FORBIDS it, the verb is withdrawn — the arm, the chord, the button and the engine method are one `Screen` case, one key arm, one handler and one method. |

### IV-171 · **Refusing an Alternate Unit that would give one item TWO conversions is ours** — the vendor is silent on a compound alternate of the item's own base unit

| | |
|---|---|
| **Severity** | **MEDIUM-HIGH as a defect; the REFUSAL itself is LOW-risk.** Class: WRONG QUANTITY, with money downstream through valuation. The state being refused produced two reachable, disagreeing conversions for one (item, unit) pair, both of which print as quantities. |
| **What TallyPrime does** | **The feature and the field are ATTESTED — but NOT on the page this project has been citing; see IV-173.** The sentence is on `help.tallysolutions.com/units-of-measurement/`, opened BY CONTENT 2026-10-23: *"where: Provide the conversion factor between the simple or compound unit and the alternate unit."* ⚠️ **The page does not say what happens when the chosen alternate unit is a COMPOUND unit that reduces to the item's own base unit and whose own factor differs from the one typed.** Three pages were opened by content for this question — `units-of-measurement/`, `manage-stock-item-tally/` and `tally-prime/inventory/manage-stock-item-tally/` — and none addresses it. Stated as a bounded claim about those three pages, not a universal negative. |
| **What we ship** | A fifth refusal in `InventoryService.SetAlternateUnit`, beside the four half-state refusals already there: when the alternate unit **is compound** AND its `BaseMeasureUnitId` equals the item's base unit AND its own factor differs from the one typed, the save is refused by name, printing BOTH factors so the operator can retype the right one. An **agreeing** factor is accepted; a compound unit reducing to some other measure is untouched; a simple alternate unit is untouched. |
| **🔴 The defect it closes, and why row 3.6's own claim was too strong** | Row 3.6 records its design as *"the base unit is stored and the alternate is ALWAYS derived … so no stock table gained a quantity column, no second quantity exists, and 'a report and an invoice disagree' is impossible **by construction** rather than by test."* That is sound about **storage** and silent about **conversions** — and there was a second conversion. A compound unit carries its own exact factor (`Unit.QuantityInBaseMeasure`), and `InventoryVoucherLineViewModel.RefreshUnitOptions` offers every compound unit whose `BaseMeasureUnitId` is the item's base unit as a LINE unit. So an item based in Nos whose Alternate Unit was set to the compound `Box-Nos` (= 20 Nos) with a factor of **10** had both live at once: a voucher line keyed *"2 Box-Nos"* posted **40 Nos** (the UNIT's factor) while every alternate display of those 40 Nos read *"4 Box-Nos"* (the ITEM's). **It was reachable from the UI, not only from the service:** `StockItemMasterViewModel.RefreshPickers` fills the Alternate Units picker from `_company.Units` with no filter at all, compounds included — one ordinary save. |
| **Why a refusal and not a reconciliation** | Silently preferring one factor would make the other screen wrong without saying so, and both numbers look like quantities. Refusing at the engine choke point is where the other four half-state refusals already live, so both the Create and the Alter route inherit it with no second copy of the rule. **Deliberately narrow:** refusing every compound alternate unit would have been the easy fix and would have removed a capability the vendor's own sentence names. |
| **Fix** | None owed unless a vendor page states the precedence (which factor wins). If one is found, the change is confined to that single `if` in `SetAlternateUnit` plus `AlternateUnitTwoConversionsTests`. |

### IV-172 · **An ALTER that would move a reorder definition onto a (scope, target) another definition owns is REFUSED, where CREATE upserts over it**

| | |
|---|---|
| **Severity** | **LOW-MEDIUM. Class: DESTRUCTIVE SIDE EFFECT prevented.** No figure is wrong under the refusal; without it, one save would have silently deleted a second definition the operator never named. |
| **What TallyPrime does** | ⚠️ **SILENT, and no sentence is claimed.** The reorder page (opened BY CONTENT 2026-10-23, slug as in IV-169) describes setting a reorder level per stock item through Alter Master and says nothing about what happens when an alteration is re-pointed at a different item that already has a definition of its own. |
| **What we ship** | `ReorderLevelsService.CreateOrUpdate` **upserts** — one definition per (scope, target), RQ-32, so creating over an existing pair replaces it, which is the shipped and attested-enough create behaviour. `ReorderLevelsService.Alter` does **not**: re-pointing the definition being altered onto a pair that ANOTHER definition owns throws *"Another reorder definition already covers this {scope}. Alter or delete that one instead."* Re-accepting over its OWN pair is of course allowed. |
| **Why the two verbs differ** | A create acts on the pair the operator just picked, and replacing that pair's definition is the whole meaning of an upsert. An alteration acts on **a record the operator opened**, and letting it consume a different, unrelated record as a side effect is the opposite of a correction — the operator would lose a definition they were not looking at, from a screen whose caption says *Alteration*. Making Alter route through the upsert would also have minted a new `Guid`, which is the defect class this area has been demoted for three times. |
| **Fix** | None owed. If a vendor page is found that describes an alteration absorbing another definition, the change is one `if` in `ReorderLevelsService.Alter` and one test. |
| **🔴 Superseded in part 2026-10-25 (wave 7, track dm) — see IV-187** | ~~`ReorderLevelsService.CreateOrUpdate` **upserts** … which is the shipped and attested-enough create behaviour.~~ The CREATE screen no longer upserts: it calls `ReorderLevelsService.Create`, which refuses an occupied (scope, target) by name, and the screen loads the saved definition for alteration. `CreateOrUpdate` survives only for seeding and tests. The Alter refusal described above is unchanged. |

### IV-173 · 🔴 **MIS-CITED VENDOR PAGE IN `src/`, FOUND AND FIXED — the alternate-unit conversion sentence is NOT on `manage-stock-item-tally/`**

| | |
|---|---|
| **Severity** | **MEDIUM as a process defect; ZERO as a behaviour defect.** No figure moves and no capability was invented. This is registered because it is **the thirteenth** instance of this project's recorded pattern — *a design justified by a quotation nobody re-opened* — and because it had reached **five files in `src/`** plus two test files and the census. |
| **What was claimed** | Five `src/` sites and two test files cited `help.tallysolutions.com/manage-stock-item-tally/` as attesting, verbatim, *"The **Alternate units** field appears"* and that the operator *"provide[s] the conversion factor between the simple or compound units and alternative units"*. Census row 3.6 carries the same page as its vendor citation. |
| **What the page actually says** | **Re-opened BY CONTENT twice on 2026-10-23.** `…/manage-stock-item-tally/` contains **neither sentence**. Its entire treatment of the feature is one clause in step 6 of *Create Stock Items*: *"You can also provide alternate units, if applicable in your business."* No conversion factor, no field-appears sentence, nothing about transactions. The sibling page `…/tally-prime/inventory/manage-stock-item-tally/` was opened too and carries even less. |
| **Where the sentence really lives** | `help.tallysolutions.com/units-of-measurement/`, opened BY CONTENT: *"where: Provide the conversion factor between the simple or compound unit and the alternate unit."* The same page adds the sentence that actually grounds census 3.6's open voucher clause — *"The alternate unit gets saved for the stock item that you can use in transactions."* — and one this product currently diverges from: *"Once you have set the alternate unit, you cannot alter it."* |
| **🔴 Note the wording drift, which is the tell** | The repo's version reads *"between the simple or compound **units** and **alternative units**"*; the page reads *"between the simple or compound **unit** and the **alternate** unit"*. A quotation that has been retyped rather than re-opened drifts exactly like this. **The capability was never in doubt — it is genuinely attested. Only the page reference and the wording were wrong.** |
| **Fix** | **DONE this wave** in all five `src/` sites (`AlternateUnitConversion.cs`, `StockItem.cs`, `InventoryService.cs`, `StockItemMasterViewModel.cs`, `Schema.cs`), each pointing at `units-of-measurement/` with the verbatim sentence and **striking rather than deleting** the old reference so a reader sees what changed. **Also fixed this wave:** the two test files that carried it, `AlternateUnitTwoConversionsTests.cs` and `GroupBehaviourAndAlternateUnitTests.cs`. ⚠️ **STILL OWED:** census row 3.6's own citation line, flagged in that cell for A12 to amend in place rather than rewritten under A12's grade. ⚠️ **NOT TOUCHED AND NOT CHECKED:** `docs/full-clone-census.md:343` and `:403` cite the same page for a *different* claim (*Alter Units for Stock Items* / compound-unit alteration). That claim was **not** verified this wave and is **not** asserted to be wrong — it simply was not looked at. |

### IV-174 · 🔴 **CENSUS 3.6's VOUCHER CLAUSE IS NOT THE SMALL SEAM-FOLLOW IT LOOKS LIKE — 46 read-back sites would report a wrong quantity. NOT BUILT, AND THIS IS WHY.**

| | |
|---|---|
| **Severity** | **This entry prevents a HIGH-severity wrong-quantity defect rather than recording one.** Nothing is shipped under it. It exists so the next track does not do the obvious thing. |
| **The clause** | Row 3.6 is PARTIAL on exactly one clause: *"a line cannot yet be keyed in the alternate unit"*, and the cell names the seam — *"`InventoryVoucherLineViewModel.UnitOptions` / `ParsedQuantityInBaseUnit`, which already does exactly this for compound units; the only new work is that an alternate unit's factor lives on the ITEM, not the Unit."* The wave brief repeated that framing: *"The seam is named in the cell and already does this for compound units — follow it."* |
| **🔴 Why following it naively ships a wrong quantity** | **Because that last half-sentence is the whole problem, not a detail.** A line's unit is persisted as `InventoryAllocation.UnitId` / `VoucherInventoryLine.UnitId`, and **every** consumer re-derives the base quantity by asking the **UNIT** for its factor: `company.FindUnit(unitId).QuantityInBaseMeasure(qty)`. And `Unit.QuantityInBaseMeasure` opens with **`if (!IsCompound) return quantity;`** — measured, `src/Apex.Ledger/Domain/Unit.cs:147`. A simple alternate unit is **not** compound, so it carries no factor of its own and the item's factor is never consulted. Stamp "Box" on a line of an item whose factor is 1 Box = 10 Nos and the book stores `Quantity=2, UnitId=Box`; every report then reads it back as **2 Nos, not 20** — a silent 10× understatement of quantity, flowing into on-hand, valuation and COGS. `RateInBaseMeasure` has the identical `!IsCompound` short-circuit. |
| **The measurement** | **46 call sites across 23 files** use `QuantityInBaseMeasure` / `RateInBaseMeasure` outside `Unit.cs` itself. Nineteen files are in `Apex.Ledger` (`InventoryRegisters`, `InventoryMovements`, `BillsPending`, `ItemCostAnalysis`, `JobWorkReports`, `NegativeStock`, `AdditionalCostApportionment`, `BatchStockService`, `InventoryLedger`, `InventoryPostingService`, `ItemInvoiceStock`, `JobWorkService`, `MarketValuationService`, `StockValuationService`, `UqcResolver`, `VoucherValidator`, …), four in `Apex.Desktop`. **Each takes a `Company` and a `UnitId` and has no `StockItem` in hand**, which is precisely why the item-held factor cannot reach them without a signature change at every one. |
| **The two honest routes, neither of them small** | **(a)** Thread the `StockItem` into all 46 sites so the item's factor can be applied — a change across the valuation core, which is the area this project has already taken three demotions and *"three DIFFERENT unbounded Balance-Sheet errors"* in. **(b)** Convert at ENTRY so the stored line is always in base units with `UnitId` left null — far smaller and it matches row 3.6's own stated design (*"the base unit is stored and the alternate is ALWAYS derived… there is no second stored number to drift"*), **but** it breaks round-tripping: `InventoryVoucherLineViewModel.RehydrateUnitId` and the two `if (UnitId != posted.UnitId)` arms exist to reopen a voucher in the unit it was keyed in, and the rate is *per the unit the line is stated in* (WI-10 slice C), so the rate would need dividing too and the voucher would reopen reading "20 Nos" where the operator typed "2 Box". |
| **🔴 The decision, and who owns it** | **NOT BUILT THIS WAVE. Row 3.6 stays `PARTIAL` with its one clause open.** Shipping half of route (a) would have put a 10× quantity error into the reporting surface behind a green suite — this repo's single most-repeated failure mode. The clause is now *sourced* (`units-of-measurement/`: *"The alternate unit gets saved for the stock item that you can use in transactions."*), so it is buildable; it is **not** a seam-follow and should be scoped as its own slice with the route decided up front. |
| **Fix** | Pick (a) or (b) deliberately. If (b), decide first what a reopened voucher shows and what happens to the rate — both are operator-visible. Either way the proof demanded by the brief stands: the posted line must read back off the **reloaded** book in both units, and a later conversion-factor change must not restate posted quantities. **(b) satisfies that second property for free; (a) does not, and would need it pinned.** |

### IV-185 · **Showing "Alter Components (BOM)" only while the company's BOM feature is on is ours**

| | |
|---|---|
| **Severity** | **LOW. Class: VISIBILITY GATE.** No figure can be wrong under it. |
| **What TallyPrime does** | **The option is ATTESTED.** `help.tallysolutions.com/tally-prime/inventory-in-manufacturing/manage-inventory-in-manufacturing-tally/`, opened BY CONTENT 2026-10-25: *"In the Stock Item Alteration screen, enable the option Alter Components (BOM)"*. ⚠️ **The page does not tie that option to an F11 or F12 switch.** The only visibility condition it states is on the CREATION-side option: *"The Set Components (BOM) option will not displayed in Stock Item master"* when the unit of measure is not selected. Bounded to that one page. |
| **What we ship** | `StockItemMasterViewModel.ShowAlterComponentsBom => IsAltering && ShowBomSwitch`, i.e. the tick is realised only on the **Alteration** screen and only while `Company.SetComponentsBom` is on — the same gate the product already applies to the item's *Set Components (BOM)* switch, the BOM master and the Manufacturing Journal. `SaveMaster` also re-checks the gate before honouring a tick, so a tick left over from before the feature was switched off opens nothing. |
| **Why** | Every BOM surface in this product is hidden while the feature is off; an option that opened a hidden screen would be a dead end. The gate is ours and is labelled ours. |
| **Fix** | None owed. If a vendor page shows the option independent of any feature switch, drop `&& ShowBomSwitch` and the re-check, and update the gate test. |

### IV-186 · **"Alter Components (BOM)" opens the item's FIRST BOM by name directly — the vendor's BOM-name list step is ours to skip**

| | |
|---|---|
| **Severity** | ~~**LOW-MEDIUM. Class: NAVIGATION SHAPE.** An item with several BOMs reaches its other BOMs by a different route than the vendor's.~~ 🔴 **RE-CLASSED 2026-10-26 by A12 (wave 7 census, reviewer F5): MEDIUM. Class: MISSING CAPABILITY, not a navigation shape.** No route reaches an item's second and later BOMs, so they cannot be altered anywhere, and the vendor's add-a-BOM purpose of the tick cannot be met for an item that already has one. A divergence label cannot cover a missing capability. Census 3.9 stays `PARTIAL` on it until the M-BOM list below is built. |
| **What TallyPrime does** | Same page, same date: after enabling the option the vendor shows a BOM-name list first — *"In the Stock Item Multi Components (M BOM) screen, enter the name of the new BOM and press Enter."* — and only then the components screen (*"Stock Item Components (BOM) screen"*). The page does **not** say whether existing components are shown when an existing BOM's name is picked; its worked example is ADDING a BOM. |
| **What we ship** | `MainWindowViewModel.ShowComponentsBomForItem` opens `BomMasterViewModel.ForAlter` over the item's **first BOM by name (case-insensitive)**, every line pre-filled; saving goes through `BomService.AlterBom`, which keeps the BOM's id and swaps it at its own index. An item with **no** BOM gets the BOM creation screen with the item already chosen as the finished good. **There is no M-BOM list screen**, so a second or third BOM of the same item cannot be reached from this option. |
| **Why** | The defect this row was demoted for three times is an "alter" that is really create-and-append; the in-place alter of the item's BOM is the load-bearing part and is what ships. A BOM-name picker is a separate screen with no vendor sentence describing its alter behaviour. |
| **Fix** | Build the M-BOM name list between the tick and the components screen: pick an existing name → `ForAlter` over that BOM; type a new name → creation with the item preset. Report owed: this is recorded as NOT DONE in the track report. 🟢 **BUILT 2026-10-26 (wave 8, track `eb`) — PROPOSED FOR CLOSURE, A12 GRADES.** The tick now opens `BomNameListViewModel` (*Stock Item Multi Components (M BOM)*); see §2Q, IV-225..IV-227, and `BomNameListTests`. The "What we ship" cell above describes the wave-7 shape and is kept as history. |

### IV-187 · **CREATE over an occupied reorder (scope, target) refuses by name and loads the saved definition — nothing is merged or saved — is ours**

| | |
|---|---|
| **Severity** | **MEDIUM (the defect it replaces). Class: DATA LOSS prevented.** |
| **What TallyPrime does** | ⚠️ **SILENT on this case, and no sentence is claimed.** `help.tallysolutions.com/tally-prime/inventory/reorder-stock-items-reorder-status-and-reorder-quantity/`, re-opened BY CONTENT 2026-10-25, reaches the reorder level through *"Press Alt+G (Go To) > Alter Master > type or select Reorder Level (Stock Item) and press Enter."* and *"Press Ctrl+A to save."*; it contains no sentence about an item that already has a reorder level. Bounded to that page. |
| **What we ship** | `ReorderLevelsViewModel.Create` checks the picked (scope, target) first. If a definition exists it **saves nothing**, says *"A reorder level already exists for item 'X' — nothing was saved. Its saved figures are loaded for alteration; correct them and press Ctrl+A to save in place."*, and loads every saved figure through the same `LoadForAlteration` path `ForAlter` uses. The next Ctrl+A (or click) runs `Alter`, which keeps the id. Moving the scope or target away from the loaded definition returns the screen to Creation with blank figures, so the routed alteration can never silently RE-POINT the loaded definition at another target. The engine half is `ReorderLevelsService.Create`, which refuses the same case by name. **The figures keyed before the refusal are discarded, not merged.** |
| **Why** | The old upsert minted a new id and wiped every figure not re-keyed (reviewer probe P1c: 100 / 25 → Create, key 150, Ctrl+A → new id, minimum NULL, notice "saved"). Merging the half-typed form over the stored figures would silently combine values nobody chose together; showing the stored figures and requiring a second accept is the smaller invention. |
| **Fix** | None owed. If a vendor page describes creating over an existing level, align the message and the merge rule to it. |

### IV-188 · **The standalone "Bill of Materials" master on the Create menu is ours**

| | |
|---|---|
| **Severity** | **LOW. Class: EXTRA ROUTE.** It reaches the same BOM records the item-side route does. |
| **What TallyPrime does** | On the one page opened (`…/manage-inventory-in-manufacturing-tally/`, BY CONTENT 2026-10-25) BOMs are defined from the stock item — *"In the Stock Item Creation screen, set the option Set Components (BOM) to Yes and press Enter."* — and altered from it (IV-186). That page describes no separate BOM master. This is a bounded statement about one page, recorded as silence, not as a prohibition — the same treatment IV-77 gives batches. |
| **What we ship** | Masters → Create → Bill of Materials (`BomMasterViewModel`, create + Alt+D delete). It stays **create-only**: Ctrl+Enter on its existing-list has no alter arm, and `MasterVerbsW33ResidualAlterTests.The_masters_without_a_vendor_documented_alter_are_delete_only` still pins `IsAltering == false` for it. Altering goes only through the item-side tick. |
| **Why** | It shipped in Phase 6 and is the only place a BOM's carve-out lines were enterable before the item-side route existed. Removing it is a scope decision for the user. |
| **Fix** | User decision: keep as a labelled extra route, or fold BOM creation into the Stock Item Creation screen's *Set Components (BOM)* flow and remove the menu entry. |

## 2M. ADDED 2026-10-25 — WAVE 7 TRACK `dg`: GSTR-2B RECONCILIATION OUTPUT AND THE RE-HOMED GST YEAR WINDOW (census rows 6.16 / 6.19)

> Vendor page for every entry below, opened BY CONTENT on 2026-10-25:
> `help.tallysolutions.com/india-gst-status-gstr-2b-reconciliation-tally-2/`. Each sentence quoted is on that page.

### IV-175 · **The GSTR-2B reconciliation is scoped to the SELECTED STATEMENT'S OWN registration — the vendor consolidates by default and narrows with F3**

| | |
|---|---|
| **What TallyPrime does** | On the reconciliation page: *"If you have multiple GST registrations, the report shows consolidated data for all registrations by default."* The operator then narrows it with **F3 (Company/Tax Registration)**. |
| **What we do** | `Gstr2bReconReportViewModel.Rebuild` passes the selected statement's `Gstr2bSnapshot.OwningRegistrationId` to `Gstr2bReconciler.Reconcile`, so the books side is exactly the registration the portal statement was issued to. On a multi-registration book the subtitle and the export name that registration. There is no consolidated view and no F3 on this page. |
| **Why** | Before this change the page reconciled UNSCOPED and the engine's census-6.23 refusal (`GstReportSupport.EnsureRegistrationScoped`) replaced the whole page — and so any print or export of it — with refusal text on every book holding a second registration. A consolidated reconciliation needs N statements matched against N registrations' books at once, which the engine does not build. Scoping to the statement's owner is the narrowest honest answer: each imported statement is anchored to the one registration it was imported for (schema v66), and the vendor's own import screen asks for that registration. (The CGST rule 60(7) reading in `GstAdvancedReportOptions.cs` was not re-verified against cbic-gst.gov.in by this track and is not relied on here.) |
| **Proof** | `Gstr2bReconOutputTests.On_a_two_registration_book_the_export_carries_the_statements_own_registration_only` (mutation: drop the registration argument ⇒ red). |
| **Fix** | Build the vendor's consolidated default plus an F3 registration picker on this page if the user wants parity; until then this entry is the divergence. |

### IV-176 · **The LAYOUT of the exported / printed reconciliation is ours; the vendor's old-GSTR-2-format Excel option is NOT built**

| | |
|---|---|
| **What TallyPrime does** | The page attests the export ROUTE — *"Press Alt+E (Export) > Current > F8 (File Format)."* — and one option on it: *"you can export the GSTR-2B report to Excel as per the old GSTR-2 format."* It does not describe the exported document's layout, and it says nothing about printing this report. |
| **What we do** | Ctrl+P, Ctrl+E, bare E and Alt+E > Current all reach the page through `IMasterListExportSource`. The document leads with the statement period, its recipient GSTIN, the registration (multi-registration books only) and the window; then every bucket as a heading with its count — **empty buckets included as "(0)"** — and under it one row per document: `GSTIN  doc no`, date, taxable value, tax, and the partial-mismatch variances as two numeric columns of their own. The print path is the shared `ExportViewModel.TabularToPrint`, so Print and Export → PDF are one document. |
| **Why** | No vendor sentence describes the layout, so it is labelled ours. The identity cell is the widest printed column because the supplier GSTIN is what an auditor matches on; the variances get numeric columns so a spreadsheet can sum them and the printed page cannot clip them out of a sentence. |
| **Not built** | The *"old GSTR-2 format"* Excel option. Our XLSX is the generic tabular export. |

### IV-177 · **T2-22's *"Excluded, but available on Portal"* bucket is NOT built — the vendor page does not support mapping our automatic RCM set-aside into it**

| | |
|---|---|
| **What TallyPrime does** | *"Excluded, but available on Portal"* appears on the page only as a Reconciliation Statistics heading, among nine. **The page does not define it.** The only route into excluded portal transactions it describes is the operator's own act: *"If a transaction on the portal is not relevant for your books"*, after which *"The transaction moves to the Excluded Portal Transactions section."* |
| **What we do** | Our reconciler excludes reverse-charge portal lines **automatically** (symmetrically with the books register) and they land in no bucket. That is unchanged by this track. |
| **Why not built** | Putting an AUTOMATIC set-aside under a heading the vendor populates by a USER exclusion would be an inference from a heading's wording — the exact pattern this project has withdrawn twelve times. The optional T2-22 work in the wave plan was conditional on the vendor naming the bucket BY CONTENT for that case, and it does not. |
| **Fix** | Build the vendor's user-driven exclude / restore verbs first (they are attested above); the RCM question can then be answered against real behaviour. |

### IV-178 · **The re-homed ITC Set-Off, QRMP / IFF and Electronic Ledgers reports offer the financial year of the default as-of in addition to the page's own three**

| | |
|---|---|
| **What TallyPrime does** | F2 changes the period of a report freely (keyboard-shortcuts page, already cited in `GstAdvancedReportOptions.cs`). No vendor page we have opened describes a bounded year list on these three reports. |
| **What we do** | `ReportsViewModel.OfferTheDefaultAsOfYear` adds the financial year containing the surface's default as-of (the last voucher's date) to the page's `[FYStart.Year−2 .. FYStart.Year]` list before the lookup. A period outside the widened list is still refused by name. |
| **Why** | **T2-151(1):** on an aged book (FY start 01-04-2024, last voucher 09-09-2025) all three reports opened EMPTY by default. The bounded list itself is ours and pre-dates this track; this entry records that the bound now has one more member, and why. |
| **Proof** | `RehomedReportSurfaceBj2Tests.An_aged_book_opens_each_rehomed_report_on_its_default_year_with_figures` (three kinds; mutation: delete the call ⇒ all three red). |

## 2N. ADDED 2026-10-26 — WAVE 7 TRACK `dr`: DRILLED-VOUCHER EGRESS AND THE CHALLAN LINE LAYOUT (T2-159, census 12.7, IV-205..IV-214)

### IV-205 · **The delivery challan's LINE LAYOUT, revised: the description on its own full-width rows, the quantity in its entered unit WITH the unit** (wave 7, track dr; T2-160)

| | |
|---|---|
| **Severity** | **MEDIUM. Class: a document handed to a third party that did not say what it was written to say.** Three blockers on census 12.7, measured on emitted bytes: **F2** the Quantity cell carried **no unit** (12,345.678 MT printed `12,345.678`; 2 Doz printed `24`); **F8** printed Quantity x printed Rate did not equal the printed Amount on a compound-unit line (`24 · 0.83 · 20.00`); **F1** a long Description of Goods was **clipped with an ellipsis** inside cell 0. |
| **What TallyPrime does** | The entry screen records the **Quantity** and the **Rate** the operator types (`help.tallysolutions.com/tally-prime/sales-process/sales-order-tally/`, "Record a Delivery Note for Goods Dispatched"). **No TallyPrime page we opened states a printed layout for a delivery note** (IV-159's four pages). So printing the figures AS ENTERED is the faithful reading of the vendor's fields; the row geometry below is ours. |
| **What we ship** | `DeliveryChallanPrintProjector.StatedLine`: the quantity in the unit the line was stated in, followed by that unit's symbol (the item's base unit when the line has none), the rate per that unit, and Amount = Quantity x Rate rounded once — so `2 Doz · 10.00 · 20.00` multiplies out for every unit. `InventoryVoucherDetailViewModel` renders its rows through the same helper, so pane and document are locked by construction. **OURS:** each goods line is drawn as one or more FULL-WIDTH prose rows `"<n>. <description>"` above a figure row whose first cell is empty, wrapped by the new `PdfWriter.WrapToWidth` (the SAME measure `FitToWidth` clips with) at a fixed 500pt — under the narrowest content width the print panel can produce (A4 portrait, 36pt margins). The line number prefix is ours. This revises IV-160's "We do not wrap" for this one document only: the WRAP happens in the producer, as several ordinary full-width rows, so `ReportPdf`'s pagination and every other document are untouched. |
| **Tests** | `DeliveryChallanDocumentTests.A_compound_line_prints_in_its_entered_unit_so_quantity_times_rate_is_the_amount_on_the_page` (REWRITTEN from the test that pinned the non-multiplying document), `A_quantity_prints_with_its_unit_including_a_base_unit_line_with_decimals`, `A_long_goods_description_is_drawn_whole_and_never_ellipsised` — all on the emitted Tj operands. |
| **🔴 Carried, not argued away** | IV-164 (the reminder letter / confirmation of accounts are shaped per Report-Type rather than per-account letter) remains a legitimate reading for holding census 12.7 PARTIAL. This entry does not touch it. |
| **Fix** | None owed unless a vendor page states the challan layout; the geometry lives in the one `Project` method. |

### IV-206 · **Ctrl+E / Alt+E > Current on a drilled pure-stock voucher exports THAT voucher — and the file shape is ours** (wave 7, track dr; T2-159)

| | |
|---|---|
| **Severity** | **What it replaced was HIGH, a confidentiality defect: the export wrote the WHOLE Day Book.** Measured on main (93beb40) through the real key handler on a two-consignee book: Ctrl+E on a drilled Delivery Note opened Export titled `Day Book`, and the CSV contained the OTHER consignee's row (`... Delivery Note No. 2  Himalayan Textiles Cooperative`). Cause: `MainWindowViewModel.IsReportContext` excluded `LedgerVouchers` and `VoucherDetail` by screen id but not `InventoryVoucherDetail`, while the register stays bound beneath the pane. |
| **What TallyPrime does** | `help.tallysolutions.com/tally-prime/keyboard-shortcuts/keyboard-shortcuts-tally-prime/` (opened by content 2026-10-25): **Ctrl+E** *"To export the current voucher or report"*; **Alt+E** *"To open the export menu for exporting masters, transactions, or reports"*. The CURRENT voucher — the ground for exporting the pane and never the register. |
| **What we ship** | `InventoryVoucherDetailViewModel.BuildExportPanel`: CSV/XLSX/HTML/XML/JSON/ASCII carry the pane's own lines (Particulars · Direction · Quantity · Rate · Value) under a heading row naming the voucher type, number, date and party; **PDF is the delivery challan** when the voucher prints one (so Export > PDF and Print are one document), otherwise the same lines through `ExportViewModel.TabularToPrint`. **OURS:** the column set and the heading row. The vendor does not state an export layout for a stock voucher. |
| **Tests** | `DrilledVoucherEgressTests.Ctrl_E_on_a_drilled_delivery_note_writes_that_voucher_and_no_other_consignee`, `Alt_E_then_Current_on_a_drilled_delivery_note_exports_that_voucher`, `A_drilled_stock_journal_refuses_share_by_name_and_exports_only_its_own_lines` — asserted on the written file's bytes. |

### IV-207 · **Share (Alt+M > E-Mail / WhatsApp, Ctrl+M, M, W) on a drilled pure-stock voucher attaches its CHALLAN — or is refused by name** (wave 7, track dr; T2-159)

| | |
|---|---|
| **Severity** | **What it replaced was HIGH: the draft attached `Day Book.pdf`** — every consignee's movements, to whichever address the operator typed. Measured on main the same way as IV-206. |
| **What TallyPrime does** | Same page: **Ctrl+M** *"To e-mail the current voucher or report"*; **Alt+M** *"To open the Share menu for sharing transactions or reports through e-mail or WhatsApp"*. |
| **What we ship** | Both channels attach the exact bytes Print renders for the challan. **OURS:** a pure-stock voucher with no printed document (every kind but a Delivery Note with a party — IV-161) is **refused** on the window-level notice bar with the challan projector's own reason (`"M: E-Mail — This voucher has no printed document. ..."`), rather than attaching a generic grid of the lines. Reason: Share sends a DOCUMENT to a third party, and a document Print refuses to produce should not be produced by another door. The Alt+M menu still opens on such a pane so the refusal is reachable and said. |
| **Tests** | `DrilledVoucherEgressTests.Alt_M_then_E_Mail_on_a_drilled_delivery_note_attaches_its_challan_and_no_other_consignee`, `Ctrl_M_and_W_on_a_drilled_delivery_note_share_its_challan_and_no_other_consignee` (on the saved `.eml`, every base64 MIME part decoded, and the WhatsApp document), and the stock-journal refusal (realised in the visual tree). |

### IV-208 · **The SAME leak through a second door: report verbs on the voucher-ALTERATION screens drilled from the Day Book** (wave 7, track dr)

| | |
|---|---|
| **Severity** | **HIGH (same confidentiality class), found while counting the drilled views for T2-159.** `OpenDrillColumn` has nine call sites; two raise a report, seven raise non-report screens — `LedgerVouchers`, `VoucherDetail`, `InventoryVoucherDetail`, `InventoryVoucherEntry` (Ctrl+Enter alteration of a stock voucher), `VoucherEntry` (Ctrl+Enter alteration AND Alt+2 duplicate) and `PosBilling` (POS bill alteration). Only two were excluded from `IsReportContext`. Measured by probe on this branch: Ctrl+Enter on a Day Book Delivery Note opened its alteration screen with focus on no text field, and **Ctrl+E then opened Export for "Day Book"**; the same held on the accounting alteration and the Alt+2 duplicate. Report-parameter keys (F2, F12, Alt+F1/F2/F12, Ctrl+S, Alt+C on a comparative report) reached the hidden register in the same way. |
| **What TallyPrime does** | Not separately stated — this is the same "current voucher or report" ground as IV-206. Not a divergence in itself; recorded because it is a fix outside the row's literal scope. |
| **What we ship** | All three voucher-entry drill screens are excluded from `IsReportContext`, so the list equals the set of non-report screens `OpenDrillColumn` can raise. Ctrl+E / Alt+E / Alt+M / Ctrl+M / W on an alteration screen are now inert rather than acting on the register. **⚠️ Not built:** exporting or sharing the voucher being ALTERED (the vendor's Ctrl+E would export it) — that is an export of unsaved entry state and is reported as owed. The POS-bill alteration door is held by its own key-driven case (a bill posted through the real POS screen, then Ctrl+Enter from the Day Book). |
| **Tests** | `DrilledVoucherEgressTests.Egress_keys_on_an_alteration_drilled_from_the_day_book_never_build_the_register` (four doors: `inventory-alter`, `accounting-alter`, `accounting-duplicate`, `pos-alter`). Removing `PosBilling` alone from the exclusion fails exactly the `pos-alter` case. |

### IV-209 · **The same leak through a THIRD door: a column stacked OVER a drill page** (wave 7, track dr, found and fixed by the adversarial review)

| | |
|---|---|
| **Severity** | **HIGH (same confidentiality class).** Excluding the drill screens' own ids was not enough. Print Preview, Export, E-Mail and WhatsApp columns are appended ON TOP of a drilled pane and carry their own screen ids, while the Day Book stays bound beneath. Measured on the track head before the fix, through the real key handler on a two-consignee book: a drilled Delivery Note, then P (its challan preview), then Ctrl+E, Ctrl+M, Alt+M > E-Mail or W wrote or attached the **whole Day Book** with the other consignee; Ctrl+E then M did the same; and so did a drilled accounting voucher's preview (that half was already live on main). |
| **What TallyPrime does** | Same ground as IV-206/IV-207: "the current voucher or report". Not a divergence in itself. |
| **What we ship** | `MainWindowViewModel.IsReportContext` walks the cascade from the top; when a drilled voucher, ledger-vouchers or voucher-entry page is met before the report page, the report is not the context and its verbs stay inert. **OURS / owed:** the verbs on such a stacked column are silently inert rather than acting on the voucher beneath or refusing by name. |
| **Tests** | `StackedColumnOverDrillEgressTests.Probe` (seven routes, on the written CSV, the decoded `.eml` and the WhatsApp PDF) and the positive control `A_report_preview_still_e_mails_the_report`. Deleting the new clause reddens all seven routes; the control stays green. **Independently checked (wave 7 verifier):** a second positive control, `A_report_stacked_above_a_drill_page_keeps_its_own_export_and_share` (Day Book > Ledger Vouchers > F6 Monthly Summary, then Ctrl+E to a written CSV / Ctrl+M), was added because the first control has no drill page in the cascade at all: changing the walk's `return false` on meeting the report to `continue` (so any drill page ANYWHERE kills the report's verbs) left the entire Desktop suite green while the Monthly Summary lost Ctrl+E, Alt+M, P then W, F12 and Ctrl+H. The new control reddens on that mutation by name. Dropping `InventoryVoucherDetailViewModel` from the walk's type list reddens exactly the five delivery-note routes of `Probe`. |

## 2O. ADDED 2026-10-26 — WAVE 7 TRACK `dv`: VOUCHER-TYPE FLAGS, SCHEMA v68 (census row 5.11)

> **Renamed `2M` → `2O` by A12 at merge:** tracks `dg` (2M) and `dr` (2N) landed first and took those letters.

> **This track's pre-assigned block is IV-195..IV-204.** It takes **IV-195 … IV-200** and leaves IV-201..204
> unused. The section letter `2M` is this branch's guess at the next free letter; a sibling track may take the
> same letter this wave, and A12 renames the section at merge if so — the entry NUMBERS are the stable handle.
>
> **Vendor ground for the whole section** — `help.tallysolutions.com/voucher-types-tally/`, opened BY CONTENT on
> 2026-10-26 with a fresh fetch:
> - *Set up invoice sharing options*: **"Enable Print voucher after saving to automatically open the Voucher
>   Printing screen for the voucher, once it is saved."**
> - *Set up transaction options*: **"Enable Provide narration for each ledger in voucher to add narration for
>   individual ledgers"** — the sentence continues that this applies by voucher mode, such as Accounting/Item
>   Invoice or As Voucher, and that it does not apply to Delivery Note, Receipt Note, Sales Order, Purchase
>   Order, Physical Stock, Stock Journal, Rejection In and Rejection Out.
> - **The page does NOT say a ledger narration prints, nor where it sits on screen, nor what happens to it on an
>   alteration.** Those halves below are ours. The struck *"created using"* phrase (T2-155, IV-117) is NOT used
>   anywhere in this section.

### IV-195 · `Print voucher after saving` now fires on the Alt+2 duplicate, inventory and POS creation doors — WHICH document each opens is ours

| | |
|---|---|
| **Severity** | **LOW. Class C. Area: ENT.** Closes the gap IV-117 recorded as *"an unclosed half of census 5.11 rather than a decision"*. No figure moves. |
| **What TallyPrime does — attested** | The *Print voucher after saving* sentence quoted in the section head: the Voucher Printing screen opens **for the voucher**, once it is saved. No base-type restriction is stated. |
| **What we ship** | Each door opens the printing column for **the voucher that door just committed**, read off the screen's own `SavedVoucherId`, and only when the voucher TYPE has the flag on. (1) **Alt+2 duplicate** (`ShowVoucherDuplicate`): the same `OpenVoucherPrintingAfterSave` as `OpenVoucher`, on the NEW voucher's id, never the source's. (2) **Inventory vouchers** (`OpenInventoryVoucher`): `OpenInventoryVoucherPrintingAfterSave`, which reuses the drilled voucher's own Ctrl+P projection (`InventoryVoucherDetailViewModel.BuildPrintPreview`) — so a **Delivery Note opens its delivery challan**; (3) **POS bill**: the type flag now ALSO triggers the retail-receipt preview that the POS configuration's own *print after save* already opened. |
| **What is OURS** | (a) **Which document is "the Voucher Printing screen" on a stock voucher and on a POS bill.** We open the document this product prints for that voucher on Ctrl+P — the challan for a Delivery Note (IV-159's layout), the retail receipt for a POS bill. (b) **Every other stock kind (Receipt Note, Rejection In/Out, Purchase/Sales Order, Stock Journal, Physical Stock) has no printed document in this product** (IV-161), so with the flag on the save raises that arm's own NAMED notice instead of opening nothing silently. (c) **Creation only** — the alteration door stays unwired, for IV-117's reason. |
| **Tests** | `PrintAfterSavingDoorsTests` — a with-flag and a without-flag test per door; the opened preview's `SourceVoucherId` is asserted to be the saved voucher's id, and a null preview fails. Mutation log: `Apex-Review-Artifacts/dv-mut-pas.txt` (P1–P6 each redden named tests) and `w7-dv-mut.txt` (P7: dropping the duplicate door's flag test). |

### IV-196 · Per-ledger narration is offered on the Dr/Cr, Single Entry and Accounting Invoice grids — NOT on Item Invoice entry

| | |
|---|---|
| **Severity** | **MEDIUM. Class B (attested, partly built). Area: ENT.** |
| **What TallyPrime does — attested** | The *Provide narration for each ledger in voucher* sentence in the section head, naming the Accounting/Item Invoice and As Voucher modes. |
| **What we ship** | With the flag on, a narration field sits under each Dr/Cr line (As Voucher), under each particular (Single Entry, the layout Payment/Receipt/Contra open in) and under each particulars line of an **Accounting Invoice**; it is next in Tab order after that line's Amount. It persists on `entry_lines.narration` (schema v68), reloads on alteration and on Alt+2 duplicate, and round-trips canonical JSON/XML. With the flag off the field is realised and hidden. |
| **🔴 NOT BUILT — the gap** | ✅ **SUPERSEDED in wave 8 (track `ec`) — see IV-235; the row below is the wave-7 record.** **Item Invoice ENTRY.** The item screen's ledger legs (party, stock/value ledger, additional costs) have no narration field, so a narration cannot be KEYED there. What IS built for item invoices is the no-loss half: an alteration CARRIES a narration an import put on the party, value or additional-cost leg (IV-199). The vendor's own exclusion list (Delivery Note … Rejection Out) needs no work: those screens have no ledger lines in this product. |
| **What is OURS** | The field's placement (a full-width row under the line), its caption and its Tab position. The page says nothing about layout. ALSO ours: a line that was POSTED carrying a narration keeps its field visible on alteration even after the type's flag is switched off, so text the operator cannot see is never silently kept or dropped. |
| **Tests** | `LineNarrationEntryTests` (Dr/Cr and Single Entry through the real Tab/typing/Ctrl+A, reload, alteration, export→import), `LineNarrationInvoiceModesTests` (Accounting Invoice through the real keys, read off the reloaded book; the flag-off control). |

### IV-197 · A line narration PRINTS under its line on the voucher document — the vendor page is silent on printing

| | |
|---|---|
| **Severity** | **LOW. Class C. Area: PRN.** |
| **What TallyPrime does** | **SILENT on the page above.** No sentence on `voucher-types-tally/` says a ledger narration prints. Bounded to that page; no universal negative is claimed. |
| **What we ship** | `VoucherPdf` prints the narration indented under its posting line, wrapped to the particulars column, on the SAME F12 *Show Narration* toggle as the voucher narration; the on-screen preview mirrors it. |
| **🔴 NOT BUILT** | ✅ **SUPERSEDED in wave 8 (track `ec`) — see IV-237; the row below is the wave-7 record.** The GST **invoice** documents (`InvoicePdf` — the item and service tax invoices) do not print line narrations. A narration keyed on an Accounting Invoice (IV-196) is stored and exported but does not appear on its printed tax invoice. |
| **Tests** | `LineNarrationEntryTests.The_line_narration_prints_on_the_voucher_pdf` (emitted PDF bytes of the reloaded voucher, and the preview mirror). |

### IV-198 · Line-narration normalisation and its canonical encoding are ours

| | |
|---|---|
| **Severity** | **LOW. Class C. Area: IO.** |
| **What we ship** | `EntryLine` trims the narration and stores blank/whitespace as `null`, so an unnarrated line is byte-identical to a pre-v68 line (ER-13). Canonical JSON omits the `narration` key when null; canonical XML writes a `narration` attribute on `<line>` only when set. The v67→v68 migration adds the nullable column and backfills nothing; the v68 downgrade drops it with every child row and index preserved. |
| **Why** | The canonical formats are this product's own, and "absent means none" keeps every existing export byte-stable. |
| **Tests** | `CanonicalLineNarrationRoundTripTests`, `LineNarrationV68SchemaTests` (a real v67 database climbs to v68; migration DDL equals `CreateV1`; downgrade; fresh-handle read-back). |

### IV-199 · No alteration may silently drop a line narration the operator never saw — refused BY NAME; item-invoice legs CARRY it

| | |
|---|---|
| **Severity** | **This entry PREVENTS a data loss rather than recording one.** Class C (ours). Area: ENT. |
| **The loss it stops** | A narration can sit on a line the altering screen does not show as an editable field: a re-derived GST/TCS leg on an item invoice, a TDS-Payable leg, every line of a POS bill. Each of those screens REBUILDS its lines on accept, so before this the narration vanished under "altered.". A canonical import is all it takes to put one there. |
| **What we ship** | (1) `VoucherAlterationDerivedLegs.DroppedLineNarrationRefusal`: every posted narration must survive onto the replacement or have been loaded into an editable field (so a deliberate clear on the Dr/Cr grid stays legal); otherwise the accept is refused naming the ledger and the words. ⚠️ *A12 review, wave 7:* the editable fields' CURRENT texts are taken out of the rebuilt pool before a derived leg's narration is matched, so an editable line and a derived leg carrying the SAME words can no longer share one surviving copy (that shape dropped the TDS-Payable leg's narration under "altered."); and the below-threshold TDS deductee row now re-opens WITH its narration (`Untagged` had dropped it, which made every alteration of such a voucher refuse with a false "no field" sentence). Run at the top of `VoucherEntryViewModel.CommitAlteration` (both the grid and the item-invoice paths) and before `Replace` in the POS bill alteration. (2) The item-invoice rebuild CARRIES a narration on the party and value legs while their ledger is unmoved, and on an additional-cost leg matched by ledger alone (a narration moves no figure, so an amended amount keeps it). |
| **What is OURS** | The whole rule: the vendor documents no alteration behaviour for ledger narrations. Refusing rather than dropping follows this register's standing practice for every other child an alteration cannot show (T1-22, T1-23). |
| **Tests** | `LineNarrationInvoiceModesTests.An_item_invoice_re_accept_keeps_the_narrations_an_import_put_on_its_party_and_value_legs`, `…A_narration_on_a_re_derived_tax_leg_is_refused_by_name_and_left_on_the_book`, `…An_additional_cost_leg_keeps_its_narration_when_its_amount_is_amended`, `…A_pos_bill_alteration_that_would_drop_a_line_narration_is_refused_by_name`; the grid's excuse path (an edited narration is NOT refused) is pinned by `LineNarrationEntryTests.The_line_narration_reloads_on_alteration_and_an_edit_to_it_persists`. Each reddens under its named mutation (`Apex-Review-Artifacts/w7-dv-mut.txt`, N4–N9). |

### IV-200 · The More Details footnote still withholds "Ledger Narration" — its REASON changed, the row did not move

| | |
|---|---|
| **Severity** | **LOW. Class C. Area: ENT (census 14.4, not 5.11).** |
| **What changed** | The footnote used to say *"this book stores narration on the voucher, not on the line"*. After v68 that is false, so the reason now reads that an item invoice does not offer it and the Dr/Cr and service grids take it when the voucher type allows. The entry stays in the withheld list: the More Details panel itself still has no Ledger Narration row. Promoting it is census 14.4's work. |
| **Tests** | `MoreDetailsTests.Per_line_narration_is_stored_but_the_footnote_still_names_what_this_panel_cannot_offer` (renamed from `Per_line_narration_genuinely_has_nowhere_to_be_stored`, which reddened on v68 as it was written to). |

## 2P. ADDED 2026-10-26 — WAVE 8 TRACK `ed`: OVERDUE RECEIVABLES / OVERDUE PAYABLES (census row 11.13, IV-245..IV-254)

> **This track's pre-assigned block is IV-245..IV-254.** It takes **IV-245 … IV-247** and leaves IV-248..254
> unused. The section letter `2P` is this branch's guess at the next free letter; A12 renames it at merge if a
> sibling track took it — the entry NUMBERS are the stable handle.
>
> **Vendor ground for the whole section** — `help.tallysolutions.com/manage-receivables-outstanding-tally/`
> (TallyPrime; page title *"How to Manage Outstanding Receivables in TallyPrime"*), opened BY CONTENT on
> 2026-10-26:
> - **"Alternatively, you can use Alt+G (Go To) > Overdue Receivables."** — and the same sentence for
>   **Overdue Payables** in the Payables section.
> - **"To view only overdue bills, use Basis of Values to select Overdue Bills in Type of Bills."**
> - **"Review the outstanding bills, party names, pending amounts, due dates, overdue days, and other details."**
> - **"Select any outstanding line and press Enter to show/hide the transaction details."**
>
> The page does NOT mention Exception Reports, F2, an as-on date, or how the due date itself is treated. The
> Tally.ERP 9 help pages that do describe an "Overdue by days" column were NOT used: Tally.ERP 9 is not ground
> truth for this project.

### IV-245 · **A bill due EXACTLY on the as-of date is not overdue** (wave 8, track ed)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (ours). Area: RPT.** It decides whether a bill appears on the report at all on one day in its life. |
| **What TallyPrime does** | The page lists "overdue days" as a column and says nothing about the due day itself. No vendor or statutory source found speaks to it. |
| **What we ship** | `OutstandingBill.IsOverdue(asOf)` = `OverdueDays(asOf) > 0`, i.e. due date strictly before the as-of date. A bill due ON the as-of date is "due" (`IsDueBy`, the existing "due till today" figure) but not listed as overdue; the next day it appears with **1 day overdue**. **OURS:** the boundary. It matches the boundary the existing ageing buckets already draw ("Not due" holds zero overdue days), so Bills Receivable's ageing and this report cannot disagree about the same bill. |
| **Tests** | Mutating `IsOverdue` to `IsDueBy(asOf)` (measured 2026-10-26) reddens six by name: `OverdueBillsTests.A_bill_due_exactly_on_the_as_of_date_is_not_overdue_until_the_next_day`, `…An_earlier_as_of_date_lists_nothing_and_a_settled_bill_is_never_overdue`, `…Overdue_receivables_list_only_bills_past_due_with_odd_paisa_pending_and_the_opening_voucher`; `OverdueExceptionReportsTests.Overdue_receivables_figures_and_due_date_boundary_off_the_reloaded_book`, `…Overdue_receivables_export_csv_and_print_pdf_carry_the_figures_and_omit_the_boundary_bill`, `…A_period_ending_on_the_first_due_date_lists_nothing_and_says_so`. |

### IV-246 · **Enter drills to the voucher (bill row) or the ledger (party row) in a NEW column, instead of showing/hiding details in place** (wave 8, track ed)

> 🟢 **SUPERSEDED 2026-12-08 (wave 16, track `lc`, T2-199).** A bill row's Enter now shows / hides its transaction details in place, and Enter on a detail opens the voucher in alteration: see **IV-479..IV-481**. The party-row drill described below still stands. The test named below was renamed to `Enter_on_a_bill_row_shows_its_transactions_and_on_a_party_row_opens_the_ledger`.

| | |
|---|---|
| **Severity** | **LOW. Class B (shape divergence). Area: RPT.** |
| **What TallyPrime does** | "Select any outstanding line and press Enter to show/hide the transaction details." Pressing Enter on those details then opens the voucher. |
| **What we ship** | Party heading row → that party's ledger vouchers over the report's window; bill row → the voucher whose New-Ref/Advance allocation raised the bill (`OutstandingBill.OpeningVoucherId`). Each opens as a cascade column; Esc returns. The bill drill opens the read-only voucher DETAIL, where the vendor page opens the voucher in alteration mode. **OURS:** no in-place show/hide level — the accounting report grid has no expand/collapse row model, so the operator reaches the same voucher one level sooner. |
| **Tests** | `OverdueExceptionReportsTests.Enter_on_a_bill_row_opens_its_voucher_and_on_a_party_row_opens_the_ledger` (real Enter on a shown window), `Enter_on_the_overdue_total_row_is_a_safe_no_op`. |

### IV-247 · **The two views are ALSO menu rows under Gateway > Exception Reports, and they are separate reports rather than a Type-of-Bills filter on Bills Receivable / Payable** (wave 8, track ed)

| | |
|---|---|
| **Severity** | **LOW. Class B. Area: RPT / NAV.** |
| **What TallyPrime does** | Reaches them by **Alt+G (Go To) > Overdue Receivables / Overdue Payables**, or by **Basis of Values > Type of Bills > Overdue Bills** on the Receivables / Payables report. |
| **What we ship** | Two report kinds, `OverdueReceivables` / `OverduePayables`, listed under **Gateway > Exception Reports** (where census row 11.13 counts them). Go To's index is walked from the menu, so the same two rows are what make **Alt+G > Overdue Receivables / Overdue Payables** work — the vendor's route. Each carries the as-of (F2) and period (Alt+F2, as of the period's end) of the shared report surface, and prints / exports through the accounting report path (label = reference · overdue days, then due date · bill date; amount = pending). **OURS:** the Exception Reports menu placement and the row layout. **⚠️ NOT BUILT:** the *Basis of Values > Type of Bills > Overdue Bills* filter on Bills Receivable / Bills Payable, and an ageing (F6) basis switch on these views. 🟢 **Both built in wave 9 (track fd) — see §2W, IV-285..IV-289.** |
| **Tests** | `OverdueExceptionReportsTests.Alt_G_Go_To_opens_the_overdue_view_by_name` and `The_exception_reports_menu_reaches_the_overdue_view_by_keyboard` (both through the real key handlers, both kinds). Deleting either menu row reddens that kind's two cases by name. |

## 2Q. ADDED 2026-10-26 — WAVE 8 TRACK `eb`: THE M BOM NAME LIST (census row 3.9, IV-225..IV-227)

> Vendor page, opened BY CONTENT on 2026-10-26:
> `help.tallysolutions.com/tally-prime/inventory-in-manufacturing/manage-inventory-in-manufacturing-tally/`.
> The sentences this section rests on, each read on that page: *"In the Stock Item Alteration screen, enable the
> option Alter Components (BOM) to add a new BOM"*; *"In the Stock Item Multi Components (M BOM) screen, enter the
> name of the new BOM and press Enter."*; and, on creation, *"If you want to add one more BOM for this item, enter
> the new BOM name under the Standard BoM and press Enter."* So the M BOM screen shows the item's existing names
> with the new name typed beneath them, and Enter goes on to the components screen. **That much is CLONED.**
> The page's worked example is only ever ADDING a BOM; what it does not say is recorded below as ours.
> ⚠️ **NOT BUILT, AND NOT COVERED BY ANY LABEL HERE:** the same page documents *Ctrl+C (Copy BoM)* on the
> Stock Item Components (BOM) screen. We have no Copy BoM. That is a missing capability, reported as such in the
> track report, not a divergence.

### IV-225 · **Opening an EXISTING name on the M BOM list for an in-place alteration is ours**

| | |
|---|---|
| **Severity** | **LOW. Class: WIDENED ROUTE.** It is the only route to an item's second and later BOMs. |
| **What TallyPrime does** | The page documents the M BOM screen only for adding a name. It does not say what Enter on an already-listed name does. |
| **What we ship** | `BomNameListViewModel` lists the item's BOMs in stored order with the first highlighted; Up/Down move the highlight (wrapping) through `MainWindowViewModel.StepActive`; Enter (or Ctrl+A) runs `OpenBomFromNameList`, which opens `BomMasterViewModel.ForAlter` over the highlighted BOM. Ctrl+A there saves through `BomService.AlterBom`, which keeps the id and swaps the BOM at its own index, so the item's other BOMs and any `job_work_orders.fill_components_bom_id` are untouched. Locked by `BomNameListTests.The_second_BOM_of_an_item_is_reached_by_arrow_and_Enter_and_altered_in_place`. **Wave-8 review F1 (fixed in the same wave):** the screen opens with the caret in the new-name box, per the page's *"enter the name of the new BOM and press Enter"*, so typed letters land there and Enter creates the typed BOM. Before the fix nothing held focus, so the letters went nowhere and Enter opened the highlighted BOM for alteration. Up/Down still move the highlight while the caret is in that box, through an arm in `MainWindow.OnKeyDown` scoped to that box by name. Locked by `…The_list_opens_with_the_caret_in_the_new_name_box_so_typing_then_Enter_creates_the_typed_BOM` and `…Arrows_walk_the_names_while_the_caret_is_in_the_new_name_box`. |
| **Why** | Without it, an item's second and later BOMs could not be corrected anywhere. That was the open clause of census 3.9. |
| **Fix** | None proposed. Re-open only if a vendor page describes Enter on a listed name differently. |

### IV-226 · **Typing a name the item already has opens THAT BOM for alteration, not a refused create**

| | |
|---|---|
| **Severity** | **LOW. Class: INPUT SHAPE.** |
| **What TallyPrime does** | The page says only that a NEW name is typed and Enter pressed. It is silent on typing a name that already exists. |
| **What we ship** | The match is case-insensitive, the per-item uniqueness rule the schema's `UNIQUE (stock_item_id, name COLLATE NOCASE)` index enforces. A typed existing name opens that BOM exactly as arrow + Enter would. A typed new name opens `BomMasterViewModel.ForNewBomOfItem`: a creation screen captioned *Stock Item Components (BOM) Creation*, with the name filled in and the finished good fixed to the item. A typed name wins over the highlight. With nothing typed and no BOM listed, Enter refuses with *"Enter the name of the new BOM."* Locked by `BomNameListTests.Typing_an_existing_name_opens_that_BOM_for_alteration_not_a_duplicate_create` and `…Typing_a_new_name_and_Enter_creates_a_further_BOM…`. |
| **Why** | A create under a name the item already has can only be refused by the uniqueness rule. Opening the BOM the operator named is the useful reading. |
| **Fix** | None proposed. |

### IV-227 · **Leaving the components screen returns to the menu, not to the M BOM list**

| | |
|---|---|
| **Severity** | **LOW. Class: NAVIGATION SHAPE.** |
| **What TallyPrime does** | Not stated on the page. |
| **What we ship** | The M BOM list and the components screen are each a page column. `OpenPageColumn` REPLACES the page, so Escape on the components screen goes back to the menu column. To reach another BOM of the same item, the operator re-opens Stock Item Alteration and ticks the option again. The same holds after a create from the list (wave-8 review F3): the screen stays a creation screen with the item fixed, and there is no route back to the list short of re-navigating. No data is at risk. Escape on the M BOM list writes nothing (`BomNameListTests.Escape_on_the_name_list_leaves_it_and_writes_nothing`). |
| **Why** | The shell keeps at most one page column; stacking the components screen over the list would need a new column shape. |
| **Fix** | Optional: stack the components screen beside the list (as the batch-allocation sub-screen does), so Escape returns to the list. |
| **Status** | 🟢 **BUILT 2026-10-29 (wave 9, track `fb`) — PROPOSED FOR CLOSURE, A12 GRADES.** The fix above is the one taken: the components screen is stacked beside the list, and Escape after a create or an alteration returns to the M BOM list, re-read from the book and with the caret back in the new-name box. See §2U and `BomCopyAndReturnTests`. The "What we ship" cell above describes the wave-8 shape and is kept as history. |

## 2R. ADDED 2026-10-26 — WAVE 8 TRACK `ec`: THE REST OF THE VOUCHER-TYPE FLAGS (census rows 5.11 and 5.6(b))

> **This track's pre-assigned block is IV-235..IV-244.** It takes **IV-235 … IV-239** and leaves IV-240..244
> unused. The section letter `2P` was this branch's guess (renamed `2R` at merge by A12, 2026-10-29: `ed` took `2P` and `eb` `2Q`) at the next free letter; a sibling track may take the
> same letter this wave, and A12 renames the section at merge if so — the entry NUMBERS are the stable handle.
>
> **Vendor ground, opened BY CONTENT on 2026-10-26 with a fresh fetch:**
> - `help.tallysolutions.com/voucher-types-tally/`: **"Enable Print voucher after saving to automatically open the
>   Voucher Printing screen for the voucher, once it is saved."** — the page states no voucher-type restriction for
>   it. And **"Enable Provide narration for each ledger in voucher to add narration for individual ledgers based on
>   the voucher mode, such as Accounting/Item Invoice or As Voucher."**, with the exclusion list (Delivery Note,
>   Receipt Note, Sales Order, Purchase Order, Physical Stock, Stock Journal, Rejection In, Rejection Out). The page
>   says nothing about where the field sits, about printing a ledger narration, or about alteration.
> - `help.tallysolutions.com/accounting-entry-tally/` and `…/tally-prime/accounting/accounting-faq/` for the
>   activation prompt (quoted in IV-239; the census row 5.6 records both pages).
> - `help.tallysolutions.com/principal-manufacturer/` and `…/job-worker/` were opened by content for IV-238 and
>   **mention no printing at all** for Job Work orders or Material In/Out. That is a statement about two pages,
>   not a universal negative, and it is not used as a ground for anything below — it is why IV-238 stays a
>   divergence.

### IV-235 · Item Invoice ledger narration: the party, the value ledger and each additional-cost row take one — WHERE the fields sit is ours

| | |
|---|---|
| **Severity** | **MEDIUM → closes the IV-196 gap.** Class B (attested, now built). Area: ENT. |
| **What TallyPrime does — attested** | The *Provide narration for each ledger in voucher* sentence in the section head, naming Item Invoice. |
| **What we ship** | With the flag on, the invoice header grows a narration row under its pickers: the **party** ledger's field (both invoice modes — so the Accounting Invoice's party leg, which IV-196 left without one, now has it too) and the **value (Sales/Purchases) ledger**'s field (item invoice only, and only while that picker is shown). Each **additional-cost** row grows a field under it, next in Tab order after the row's amount. The fields post on the legs they name (`entry_lines.narration`, v68 — no schema change here), reload INTO THOSE FIELDS on alteration and on Alt+2 duplicate, and round-trip canonical JSON/XML. The fields are the one source on accept, so an untouched posted narration survives, an edit persists and a **deliberate clear is honoured** — the dropped-narration guard (IV-199) excuses exactly what was loaded into a field. Engine-derived legs (GST, TCS) still take none, and a narration an import put on one is still REFUSED by name. |
| **What is OURS** | (a) The placement: one header row (party, then value ledger) below the header pickers, so Tab reaches it from the value-ledger picker; and a full-width row under each cost row. (b) A cost row carrying ONLY a narration is refused as incomplete rather than its words dropped. (c) A value-ledger narration typed before a voucher class that pre-maps ledgers is chosen is refused by name (the class splits the value leg, so the words have no single leg to ride). (d) IV-196's visibility rule extends here: a posted narration keeps its field visible even if the type's flag is later switched off. |
| **Tests** | `LineNarrationItemInvoiceEntryTests` — the flag-off control, the real Tab/typing/Ctrl+A path read off a reloaded book, the cost row through the real Tab, the narration-only cost row refusal, the alteration (reload, edit, clear), canonical export→import, and the Accounting Invoice party leg. Mutation log `Apex-Review-Artifacts/w8-ec-mut.txt` M1–M9, M12. |
| **AMENDED 2026-10-27 (w8 fix, review ec LOW-2)** | A header narration typed in Item Invoice mode and left behind by Ctrl+H is refused by name instead of dropped: Accounting Invoice has no single value leg for the value-ledger narration, and As Voucher reads neither the party nor the value narration. `VoucherEntryViewModel.Accept` now refuses (`HeaderNarrationOrphanedByModeError`) and names the way out (Ctrl+H back to Item Invoice). Wording OURS. Test: `LineNarrationInvoiceModesTests.A_value_narration_left_behind_by_a_mode_switch_is_refused_by_name_not_dropped`. Mutation L2. The As-Voucher arm is covered by the same code path but is not separately pinned. |

### IV-236 · POS bill ledger narration: the Sales ledger and each tender ledger take one

| | |
|---|---|
| **Severity** | **MEDIUM → closes the POS half of the census 5.11 entry gap.** Class B. Area: ENT. |
| **What TallyPrime does — attested** | The same sentence. A POS bill is a Sales voucher in invoice mode in this product. |
| **What we ship** | With the POS type's flag on, a field sits under the **Sales ledger** picker and under every **tender** row (Cash in single mode; Gift, Card, Cheque and Cash in multi mode). Each posts on its own leg; the tender lines are `PosTenderService.BuildTenderDebitLines`' lines re-stamped, so a bill without narrations posts byte-identically. On alteration each posted narration is loaded back into its field (the tender line is matched to its tender by ledger and amount), an edit or a clear is honoured, and a narration on a re-derived GST leg is still refused by name. |
| **What is OURS** | The placement and caption of the fields; the matching rule above. ⚠️ The pre-wave-8 test `LineNarrationInvoiceModesTests.A_pos_bill_alteration_that_would_drop_a_line_narration_is_refused_by_name` stamped its narration on the SALES leg, which now has a field and is carried; it was moved to a GST leg (where the refusal still applies) rather than deleted. |
| **Tests** | `LineNarrationPosBillTests` — flag-off control, the real Tab/typing/Ctrl+A path (Sales and cash), alteration (reload, edit, clear), canonical export→import. Mutations P1–P6. |
| **AMENDED 2026-10-27 (w8 fix, review ec MEDIUM-2 / MEDIUM-3)** | **(a) No tender narration is dropped silently.** A narration typed under a tender that posts no leg (an unused Gift/Card/Cheque row; the Cash row when the non-cash tenders pay the whole bill; any non-cash row after Alt+I back to Single tender) is now REFUSED by name in `PosBillingViewModel.BuildPosBill` (`UnpostedTenderNarrationError`) and nothing posts; the message names the row and the way out. The wording is OURS; the rule is the one the cost rows already keep. **(b) Every tender leg, not just cash, is now pinned:** a Card + Cash bill with distinct narrations typed through the realised boxes posts each on its own leg of the reloaded book, and a multi-tender alteration re-keys each into its own row. Tests: `LineNarrationPosBillTests.A_multi_tender_bill_posts_each_tenders_own_narration_on_its_own_leg`, `…A_multi_tender_alteration_reloads_each_tenders_narration_into_its_own_row`, `…A_narration_under_a_tender_that_posts_no_leg_is_refused_by_name_not_dropped` (gift / cash / single). Mutations M2, M3 (the reviewer's R1), M4. |

### IV-237 · Ledger narrations print on the TAX INVOICE and on the POS RECEIPT — the vendor page is silent on printing

| | |
|---|---|
| **Severity** | **LOW. Class C. Area: PRN.** Closes IV-197's "NOT BUILT" row. |
| **What TallyPrime does** | **SILENT** on `voucher-types-tally/`, bounded to that page as in IV-197. |
| **What we ship** | `InvoicePrintData.LedgerNarrations` / `PosReceiptData.LedgerNarrations`, filled from the POSTED voucher by `VoucherPrintProjector.LedgerNarrationsOf` (posting order, each named by its ledger, ASCII-folded). The tax invoice prints them as `<ledger>: <words>` lines under the remarks, on the same F12 *Show Narration* toggle and measured by the same closing-block arithmetic; the POS receipt prints a **Ledger Narrations** block under the payment lines. Both on-screen mirrors show the same. A document with no ledger narration is byte-identical (ER-13). The item, service and §34-note projections all carry the list. |
| **What is OURS** | The whole layout. **Not measured:** the service (Accounting) invoice and the §34 note carry the list through the same projector call, but no test prints one of them with a ledger narration — the claim is the code path, not an emitted byte. |
| **Tests** | `LineNarrationItemInvoiceEntryTests.The_item_invoice_ledger_narrations_print_on_its_tax_invoice` (+ its control), `LineNarrationPosBillTests.The_pos_receipt_prints_the_ledger_narrations` (+ its control). Mutations M10, M11, M13, P7–P9. |

### IV-238 · `Print voucher after saving` on the Job Work order and Material In / Out doors — read, but there is NO document to open, so the door SAYS so

| | |
|---|---|
| **Severity** | **LOW. Class C (divergence, labelled as ours). Area: ENT/PRN.** |
| **What TallyPrime does — attested** | The *Print voucher after saving* sentence: the Voucher Printing screen opens **for the voucher**, no base-type restriction stated. **What a Job Work order or a Material In/Out voucher PRINTS is not stated** on any TallyPrime page we opened (section head). |
| **What we ship** | Both creation doors (`OpenJobWorkOrder`, `OpenMaterialMovement`) now wrap their save the way `OpenInventoryVoucher` does: navigate first, then — only when the type's flag is on — route the voucher THIS screen saved (its new `SavedVoucherId`) through `OpenInventoryVoucherPrintingAfterSave`. This product prints no document for those kinds (IV-161, deliberately narrow: Tally.ERP 9 pages describe a Material Out challan and Tally.ERP 9 is not ground truth), so the door raises its NAMED notice — *"This voucher has no printed document. …"* — instead of the flag being silently ignored. |
| **🔴 NOT BUILT, stated rather than implied** | **No Voucher Printing screen opens for these vouchers.** The census cell asked for the preview of THAT voucher; there is no document to preview, and inventing one (a Material Out challan) on a Tally.ERP 9 lead is what IV-161 refuses to do. When a TallyPrime page settles it, the change is `DeliveryChallanPrintProjector.PrintsAChallan` (one predicate) and both doors light up without further wiring. **The Payroll voucher door is OUT of scope by ruling 30 and was not touched.** |
| **Tests** | `PrintAfterSavingJobWorkDoorsTests` — Job Work Out Order (flag on: the screen's saved id is the order on the reloaded book and the notice is raised; flag off: nothing), Material Out (flag on/off theory), Material In. Every save goes through the real Ctrl+A. Mutations J1–J6. |
| **🔴 AMENDED 2026-10-27 (w8 fix, review ec MEDIUM-1) — MATERIAL OUT IS NOT "NO DOCUMENT"** | The "no source speaks" premise above is **false for Material Out**. The vendor pages are silent, but the R7 order's SECOND source speaks: **CBIC Circular No. 38/12/2018, dated 26 March 2018** (`cbic-gst.gov.in/pdf/circularno-38-cgst.pdf`, opened BY CONTENT 2026-10-27), para 8.2: *"Rule 45 of the CGST Rules provides that the inputs, semi-finished goods or capital goods being sent for job work … shall be sent under the cover of a challan issued by the principal, containing the details specified in rule 55"*; para 8.4(i): *"The principal shall prepare in triplicate, the challan in terms of rules 45 and 55 of the CGST Rules, for sending the goods to a job worker."* A Material Out is exactly that dispatch. **What now ships:** `DeliveryChallanPrintProjector.Project` refuses a Material Out with `JobWorkChallanNotBuilt` — *"A Material Out sends goods to a job worker under a job-work delivery challan (CGST Rules 45 and 55). This product does not print that challan yet, so prepare it outside the product."* — on the print-after-saving door, Ctrl+P and Share alike; it never says "no printed document". **🔴 OPEN GAP, NOT BUILT:** the Rule 45/55 job-work challan itself. The Delivery-Note challan was NOT reused in its place: its layout carries none of the Rule 55 particulars (consignor/consignee GSTIN, HSN, taxable value, tax rate and amount, place of supply), so handing it to a job worker would be a document the rule does not describe. Job Work In/Out **orders** and Material In are not the principal's dispatch documents and keep the generic notice. Grade consequence: **5.11(b) is PARTIAL** — the flag is read on these doors but Material Out does not print. Tests: `DeliveryChallanDocumentTests.A_material_out_refusal_names_the_job_work_challan_rather_than_denying_a_document` (Material Out + three controls), `PrintAfterSavingJobWorkDoorsTests.Material_out_reads_the_flag` (realised notice in the window). Mutation M1. |
| **🟢 AMENDED 2026-10-29 (wave 9, track `fc`): THE OPEN GAP ABOVE IS BUILT** | **A Material Out now PRINTS the Rule 45/55 job-work delivery challan** (`JobWorkChallanPrintProjector`, IV-275..IV-277) on the print-after-saving door, on Ctrl+P from the drilled voucher, and on the share channels (Alt+M / Ctrl+M / W), because `DeliveryChallanPrintProjector.Project` routes the Material Out there. The `JobWorkChallanNotBuilt` notice is **deleted**: its sentence ("This product does not print that challan yet") would now be false. A Material Out that names no job worker raises `JobWorkChallanPrintProjector.NoJobWorker` instead, and still never says "no printed document". Job Work In/Out **orders** and Material In keep the generic notice, unchanged. The test named in the row above was rewritten as `DeliveryChallanDocumentTests.A_material_out_prints_the_job_work_challan_and_the_other_job_work_kinds_do_not`. Tests: `JobWorkChallanRouteTests` (four tests: the real Ctrl+A, then a book REOPENED from disk, drilled with Enter, Ctrl+P and W, with every Rule 55 particular on a Tj operand), that theory, and `PrintAfterSavingJobWorkDoorsTests.Material_out_reads_the_flag`. Mutations M1 to M5. **Grade proposal only (A12 grades):** the Material Out clause of 5.11 is satisfied. |

### IV-239 · Alt+A from the Day Book offers INACTIVE voucher types and asks to activate — the prompt's shape and wording are ours

| | |
|---|---|
| **Severity** | **MEDIUM → closes census 5.6 clause (b).** Class B. Area: ENT. |
| **What TallyPrime does — attested** | `help.tallysolutions.com/accounting-entry-tally/`: *"In case the voucher is inactive, you will be prompted to activate the Memorandum voucher type"*; `…/tally-prime/accounting/accounting-faq/`: *"TallyPrime prompts you to activate the voucher types"*. (Both pages are quoted in census 5.6's own cell; this branch re-used them and did not re-derive them.) |
| **What we ship** | The Alt+A picker lists inactive types AFTER the active ones, each marked **"(Inactive)"**. Choosing one turns the picker column, in place, into a prompt — *"'X' is inactive. Activate it?"* — with **Yes - activate and enter** (activates through `VoucherTypeService.SetActive`, SAVES, rolls the flag back with a named notice if the save fails, then opens that type's entry exactly as an active row would) and **No** (restores the list; the type stays inactive). Esc closes the picker as before. An inactive type whose own screen is feature-gated — Job Work In/Out Order and Material In/Out while job-order processing is off, Payroll while payroll is off — is NOT offered, because activating it would open nothing. |
| **What is OURS** | The suffix, the prompt wording, the in-column Yes/No shape and the feature-gate exclusion. ⚠️ **A divergence in the key:** the accounting-entry page adds that you *"select Yes or press Y to proceed"* (re-opened by content 2026-10-26). Here **Yes is the default highlight, so Enter alone accepts**, but a bare **Y is not wired** to accept — in this data-driven column a bare letter type-ahead-filters rather than activating (the same column rule the Alt+A picker has always had). ⚠️ **Scope:** only the Day Book's Alt+A picker; the F10 / Other Vouchers routes the vendor pages describe still filter inactive types out and are untouched here. |
| **Tests** | `AddVoucherInactiveTypeTests` (list, Yes, No — real Alt+A / arrows / Enter, activation read off a reloaded book); `DayBookAddVoucherKeyboardTests.AltA_picker_lists_all_active_types_including_credit_and_debit_note` still pins the default book's list (no feature-gated inactive type leaks in). Mutations A1–A7, A6b. |
| **AMENDED 2026-10-27 (w8 fix, review ec LOW-1)** | *Yes - activate and enter* on a type whose identity means a dedicated screen (Job Work In/Out Order, Material In/Out, POS, Manufacturing Journal) now opens **that type**: `PickAddVoucherType` hands the chosen `VoucherType` to `OpenJobWorkOrder` / `OpenMaterialMovement` / `OpenPosBilling` / `OpenManufacturingJournal`, which use it when it is active and of the right base and otherwise resolve as before. Before, a second series (e.g. *Material Out - Site B*) was activated and then the seeded series opened, with Site B's numbering and flags ignored. Test: `AddVoucherInactiveTypeTests.Yes_on_an_inactive_second_material_out_series_opens_that_series`. Mutation L1. Only the Material Out door is pinned by a test; the other three take the same one-line hand-off. |

## 2S. ADDED 2026-10-26 — WAVE 8 TRACK `ea`: GSTR-9 TABLE 18 AND THE GSTR-9C BOOKS ANCHORS (census row 6.12)

> **This track's pre-assigned block is IV-215..IV-224.** It takes **IV-215 … IV-217** and leaves IV-218..224
> unused. The section letter was drafted as `2P`; A12 renamed it to `2S` at merge because tracks ed/eb/ec took 2P/2Q/2R.
>
> **Ground for the section, opened BY CONTENT on 2026-10-26:**
> - Vendor, `help.tallysolutions.com/tally-prime/gst-reports/gst-annual-computation-tally/`: the GST Annual
>   Computation report shows an HSN/SAC Summary of inward supplies "for the whole year"; F5 switches between
>   Summary View and Registration Period View; drill-down from a section reaches the monthly summary, register and
>   vouchers. **None of the last three is built by this track** (see the census row).
> - GST portal, `tutorial.gst.gov.in/userguide/returns/Manual_gstr9.htm`, Table 18 "HSN wise summary of Inward
>   Supplies": the cells are HSN, UQC, Total Quantity, Total Taxable Value, Rate, Central / Integrated / State-UT
>   tax and Cess. **cbic-gst.gov.in was searched and did not return the form text for Table 18**; the GSTN portal
>   manual is the official source actually opened.

### IV-215 · GSTR-9 Table 18 NETS a purchase return, including a §34-linked one

| | |
|---|---|
| **Severity** | **MEDIUM. Class C. Area: GST (census 6.12).** A filed annual-return table. |
| **What the sources say** | The portal manual names Table 18's cells; neither it nor the vendor page says how a purchase-return debit note is treated in the inward HSN summary. |
| **What we ship** | **OURS.** `Gstr1.InwardHsnSummary` signs each inward document with `GstReportSupport.SignOf`: a purchase adds, a Debit Note (linked or not) SUBTRACTS its value, tax and quantity from its HSN row, and a note belonging to the outward side contributes nothing. Unlike the GSTR-3B sweep a §34-linked note is not excluded, because Table 18 has no separate document table to project it into. Chosen because it is the only reading under which Table 18's tax equals the Input tax ledgers' net movement, which the tests assert against the books. **Known limit:** a Credit Note recorded against a PURCHASE is outward-direction and is not swept, so it does not reduce Table 18. **W8 fix pass (review F1):** a voucher that posts an ordinary (non-RCM) OUTPUT tax leg is an outward document whatever its base type, and is skipped — a §34 Debit Note to a customer against a CONSOLIDATED reference (no linked original, so `SignOf` cannot see its side) or an unlinked Debit Note to a customer used to file a NEGATIVE inward row (measured: `998311 −2,000.00 / −360.00` against a true empty table). |
| **Tests** | `Gstr9Table18InwardHsnReloadTests` (reloaded book; JSON bytes). Forcing the sign to +1 reddens `Table_18_lists_each_inward_hsn_…`, `Table_18_tax_equals_the_input_tax_ledgers_net_movement` and `The_emitted_gstr9_json_carries_table_18_in_paisa`. Removing the outward-document skip reddens `A_consolidated_outward_debit_note_files_no_inward_row_on_the_reloaded_book` and `An_unlinked_debit_note_to_a_customer_files_no_inward_row_on_the_reloaded_book`; dropping its RCM exemption reddens `A_reverse_charge_inward_service_files_its_tax_once`. |
| **⚠️ RE-WORDED 2026-10-29 (wave 9, track `fc`, census T2-163 / w8 verifier V1(a))** | The W8 fix-pass sentence above says the outward-document skip closes "a §34 Debit Note to a customer against a CONSOLIDATED reference". **That held only for an ENGINE / IMPORT-BUILT Output-legged note**, which is the shape `A_consolidated_outward_debit_note_files_no_inward_row_on_the_reloaded_book` actually builds (its tax comes from `CreditDebitNoteService.BuildCreditDebitNote`). The same note keyed through voucher entry (Alt+F5, Ctrl+H, the customer, §34 on, "Consolidated…") posted **Input** legs on main `0fbf8e2`, so the skip never fired and Table 18 filed `847130 −600.00 / −54.00 / −54.00` (T2-163). The skip is a correct defence for the shape it targets; the claim that it closed the user-reachable shape was not. **Since wave 9 voucher entry posts the Output legs** (IV-278), so the user-reachable shape reaches the skip too. Pinned through the real keys on a reloaded book by `Apex.Desktop.Tests.Section34OutwardDebitNoteTests.A_section_34_debit_note_to_a_customer_posts_output_tax_and_files_no_inward_row` (Table 18 and its `tbl18_hsn` JSON carry no row). The test's own doc comment is re-worded to match. |

### IV-216 · Table 18 reads the RCM Input legs and drops the RCM LIABILITY legs; it applies no 10% threshold

| | |
|---|---|
| **Severity** | **MEDIUM. Class C. Area: GST (census 6.12).** |
| **What we ship** | **OURS.** A reverse-charge purchase posts both the recipient's Input (ITC) pair and the §49(4) RCM Output liability pair, each with GST metadata; Table 18 counts the former only, so the supply's tax is filed once. Every inward HSN is listed: the historical "10% of inward value" relaxation (a 2018 GST Council recommendation, not verified as enacted for GSTR-9) is NOT applied, and Table 18's optional status for small filers is not modelled — a filer may leave the table out. ITC-ineligible tax booked to an expense ledger is not a GST leg and reads as zero tax on its HSN row. |
| **Tests** | `Gstr9Table18InwardHsnReloadTests.A_reverse_charge_inward_service_files_its_tax_once`; disabling the liability-leg filter reddens it by name (₹3,600 filed against ₹1,800). |

### IV-217 · GSTR-9C books anchors subtract return-note legs; Table 18 shares the GSTR-9 report's HSN band

| | |
|---|---|
| **Severity** | **MEDIUM (9C) / LOW (layout). Class C. Area: GST (census 6.12).** |
| **What we ship** | **OURS (9C).** Tax per books (Table 9) and ITC per books (Table 12A) remain FY accrual sums, now LESS the opposite-side legs a Credit Note / Debit Note posted on the same tax ledger. Set-off journals and cash-discharge payments stay excluded. Before this, a reconciled book with an unlinked sales return and purchase return filed Table 11 −₹1,399.86 and 12F +₹399.96; both now read ₹0.00. The rule is ours because the 9C instructions name the reconciliation, not the ledger mechanics. **OURS (layout).** The vendor shows the inward HSN summary inside its GST Annual Computation report; here it is printed and exported under Table 17, in the GSTR-9 report's second band, retitled "Part VI Tables 17 and 18 — Outward and Inward HSN Summary": a sub-heading row `18  HSN-wise summary of inward supplies`, then one row per HSN with the BARE code in the HSN / SAC cell (as Table 17's rows), then `18  Total`. (W8 review F3: the rows first shipped as `18  <HSN>` inside the HSN cell, so the exported column was not uniformly an HSN.) |
| **Known residual (W8 review F5 — NOT fixed, pre-existing root)** | A §34 note LINKED to a PURCHASE original (the picker offers Purchase originals for both note types) is walked by `Gstr3b.ReadCdn`, which folds the note's INPUT legs into OUTWARD 3.1(a) (signed by note type) and never into ITC; `ReadSide` excludes it as a linked note. Measured on this branch (purchase ₹10,000 @ 18%, note ₹2,000 ⇒ ₹360): purchase-linked **Credit Note** ⇒ 3.1(a) CGST/SGST −180/−180, ITC 900/900 (gross), 9C Table 11 −360, 12A 1,440, 12E 1,800, **12F −360**; purchase-linked **Debit Note** (an ordinary linked purchase return) ⇒ 3.1(a) +180/+180, ITC gross, Table 11 +360, **12F −360**. The new 12A anchor is the correct books figure; it is GSTR-3B's routing that is wrong, and GSTR-1 Table 9B also lists such a note as an outward CDN. The fix spans `ReadCdn`/`ReadSide`, GSTR-1 Table 9B and GSTR-9 Tables 4/6 together (the portal cross-checks 3B against GSTR-1), so it is filed rather than half-fixed here. **The T2-114 closure ("Table 11 / 12F = 0 on a reconciled book") holds for unlinked notes and SALES-linked / consolidated notes only.** |
| **Tests** | `Gstr9cReturnNoteBooksAnchorReloadTests` (reloaded; JSON bytes): reverting the fix reddens five of seven, including the W8 `Table_11_nets_a_linked_section_34_credit_note_on_the_reloaded_book`; signing every return-note leg by base type instead of posted side reddens `Table_11_adds_a_linked_section_34_debit_note_on_the_reloaded_book`; subtracting EVERY opposite-side leg reddens `Set_off_and_cash_discharge_legs_still_do_not_drain_the_books_anchors`. `Gstr9Table18SurfaceTests` (reopened book, arrow-reached, CSV bytes and print rows) reddens when the band drops the Table 18 rows, when the `18  ` prefix is put back into the HSN cell, or when the sub-heading row is dropped. |

## 2T. ADDED 2026-10-29 — WAVE 9 TRACK `fa`: THE HSN/SAC SOURCE WALK, THE TWO SOURCE PICKERS, AND PURCHASE-LINKED §34 NOTES (census rows 6.4 and 6.12 / `T2-162`)

> **This track's pre-assigned block is IV-250..IV-254 and it takes all five.** (The computed task text also named
> IV-255..IV-264; the wave plan assigns those to tracks fb and fc, so the plan's block is the one used.)
>
> **Ground for the section, opened BY CONTENT on 2026-10-29:**
> - Vendor, `help.tallysolutions.com/india-gst-manage-hsn-code-sac-and-tax-rates-tally/` ("HSN/SAC & GST Rate
>   Hierarchy in TallyPrime", last updated 23-Feb-2026): the product "enables you to specify where to look for the
>   details by setting up the tax rate hierarchy and HSN/SAC hierarchy in the Company"; the two orders are
>   `Ledger → Group → Stock Item → Stock Group → Company` and `Stock Item → Stock Group → Ledger → Group → Company`;
>   "The Ledger hierarchy is the default option. You can change it from: F11 (Company Features) > Set/Alter Company
>   GST Rate and other details > Additional Configurations, select the source of GST Rate & HSN/SAC"; the worked
>   example sets "Source of GST Rates in transactions as Stock Item"; "The same explanation is true for even
>   HSN/SAC details."
> - Statute, `taxinformation.cbic.gov.in` CGST Act §34 (section34_v1.00): subsections (1) and (3) address the note
>   to "the registered person, who has supplied such goods or services or both".

### IV-250 · The HSN walk treats a cyclic group chain at a reached rung as "declares nothing", and trims the code

| | |
|---|---|
| **Severity** | **LOW. Class C. Area: GST (census 6.4).** Corrupt-data behaviour only. |
| **What the sources say** | The vendor page gives the two orders and the stop-at-first-hit rule; it says nothing about corrupt masters, whitespace or the legacy item field. |
| **What we ship** | **OURS.** `GstService.ResolveDocumentHsnSac` walks the order `SourceOfHsnSacDetails` names and returns the first rung that declares a non-blank HSN/SAC, trimmed. A rung whose group or stock-group ancestry is cyclic is treated as declaring nothing and the walk continues, so a printed invoice or a return never throws on a chart the posting path tolerated. The Stock Item rung reads the item's GST block over the legacy Phase-3 code (`GstReportSupport.ItemRungHsnSacOf`, drift lock D7); the group rungs climb ancestry exactly as the rate walk does. |
| **Tests** | `HsnSourceWalkDocumentTests` (reloaded book; GSTR-1, GSTR-9 Tables 17 and 18, INV-01 and EWB-01 JSON bytes, invoice PDF `Tj` operands). Making the resolver read the item rung alone reddens 5 of 6 document cases and both Table 18 cases; ignoring the option (always ledger-first) reddens `When_both_the_item_and_the_ledger_declare_an_hsn_the_source_order_decides(StockItemFirst)`; dropping the value ledger at any one consumer (GSTR-1, INV-01, EWB-01, print) reddens 5 of 6 by name. A consumer calling `ItemRungHsnSacOf` directly reddens `OneRuleDriftLockTests.TheItemRungHsnIsReadOnlyByTheHierarchyWalk`. The cycle arm itself has no test. |

### IV-251 · The dated rate override is still keyed by the HSN found under the RATE order, not the HSN order

| | |
|---|---|
| **Severity** | **LOW. Class C. Area: GST (census 6.4).** Only a book with dated rate rows AND different rate and HSN orders can see it. |
| **What the sources say** | The vendor page describes the two orders and says the HSN explanation is the same; it does not say which HSN a dated rate change is matched on. |
| **What we ship** | **OURS.** `GstService.ResolveHsnSac` (the key for `GstConfig.RateHistory`) walks under `SourceOfGstRate`, as T0-20 made it, because that lookup answers a RATE question. The HSN a document files walks under `SourceOfHsnSacDetails`. On a book that sets the two orders differently, the HSN filed for a line and the HSN its dated rate was matched on can differ. Not changed this wave: it moves posted money, and no source decides it. |
| **Tests** | None specific; recorded so the next reader does not take the two walks for one. |

### IV-252 · Two separate source pickers on the F11 GST block, one label ours, rather than a separate Additional Configurations screen

| | |
|---|---|
| **Severity** | **LOW. Class B. Area: GST (census 6.4).** |
| **What the sources say** | The vendor places the choice at F11 > Set/Alter Company GST Rate and other details > Additional Configurations, and names one field "Source of GST Rates in transactions", values "Ledger" (the default) and "Stock Item". Its sentence "select the source of GST Rate & HSN/SAC" does not settle whether that is one field or two; its opening paragraph speaks of a "tax rate hierarchy and HSN/SAC hierarchy". |
| **What we ship** | **OURS.** An `ADDITIONAL CONFIGURATIONS` block inside the F11 GST section (there is no separate Set/Alter Company GST Rate sub-screen here) with two pickers: `Source of GST Rates in transactions` (the vendor's label) and `Source of HSN/SAC details in transactions` (our label), each offering `Ledger` / `Stock Item`, default `Ledger`. Two pickers because the storage has carried two columns since v51 (plan.md orchestrator ruling 2). Ctrl+A applies them with the rest of the block, a failed save puts both back, and re-entry shows them. |
| **Tests** | `GstSourceOrderCaptureTests` (F11 keystroke; Enter, arrow and Enter on the picker; Ctrl+A; fresh `CompanyStorage` reload). Dropping the HSN write from `Apply` reddens `Arrow_down_and_Ctrl_A_save_the_hsn_order_and_leave_the_rate_order_alone`; dropping the re-entry load reddens all three capture tests; hiding the HSN picker in XAML reddens two; dropping the two restore lines reddens `A_failed_save_leaves_both_orders_the_way_the_book_holds_them`. |

### IV-253 · A §34 note linked to a PURCHASE reduces ITC (both note types) and is not a GSTR-1 row

| | |
|---|---|
| **Severity** | **MEDIUM. Class C. Area: GST (census 6.12, `T2-162`).** Filed returns. |
| **What the sources say** | CGST Act §34(1)/(3) address the note to the supplier, so a note on a purchase is the supplier's document; GSTR-1 states outward supplies. Neither says how the recipient's books must record a note raised against its own purchase. |
| **What we ship** | **OURS.** `GstReportSupport.IsInwardLinkedCreditDebitNote` is true when the note's link names an original whose base type is inward (a Purchase). Such a note is skipped by `Gstr3b.ReadCdn` and by `Gstr1.BuildTable9B`, and counted once in the GSTR-3B 4(A)(5) sweep as a REDUCTION: a Debit Note through the inward sweep signed by `SignOf` (−1), a Credit Note by a second pass over the outward funnel that subtracts its tax legs. 🔴 **Amended by the wave-9 review (fa, reviewer's fix, pending an independent verifier):** the predicate is also false when the note posted any tax on an OUTPUT ledger, and `Gstr1Amendments.BuildTable9C` (CDNRA) makes the same skip as Table 9B. Voucher entry gives a Credit Note Output legs whatever it is linked to, so a credit note keyed against a purchase on the item-invoice screen books Output CGST/SGST; the first cut re-read it as an ITC reduction and filed 9C 12F +₹36.00 and Table 11 +₹36.00 on a book that had reconciled (`PurchaseLinkedCreditNoteEntryReloadTests`). Such a note keeps its outward routing (3.1(a) and a GSTR-1 `cdnr` row naming the supplier), which is the `T2-163` posting class and is NOT cured here. Measured before the fix (purchase ₹10,000 @ 18%, note ₹2,000): 3.1(a) ±₹180 per head, 4(A)(5) gross, 9C Table 11 ±₹360, **12F −₹360**. After: 3.1(a) unchanged, 4(A)(5) ₹720 per head, Table 11 and 12F ₹0.00. **Residuals, not fixed:** a note with a CONSOLIDATED (null) original keeps its base-type routing (that shape is `T2-163`, another track's); a purchase-linked CREDIT note does not appear in GSTR-9 Table 18 (the inward HSN sweep reads inward base types only); `TaxAnalysis` and the ITC gate were not re-checked for this shape. |
| **Tests** | `Gstr9cPurchaseLinkedNoteReloadTests` (reloaded book; 9C, 3B and GSTR-1 JSON bytes). Removing the `ReadCdn` skip reddens 6 of 9; removing the inward-sweep exception reddens the 3 Debit cases; removing the credit-note pass reddens the 3 Credit cases; removing the Table 9B skip reddens both `cdnr` cases; widening the predicate to every linked note reddens `A_sales_linked_credit_note_still_reduces_outward_tax_and_is_still_a_cdnr_row` and two `Gstr9cReturnNoteBooksAnchorReloadTests`. |
| **🟡 AMENDED 2026-11-19 (wave 11, track `hb`, IV-320 / IV-322)** | The screen no longer offers a Purchase original to a CREDIT note (`T2-164`): the supplier's credit note is keyed as a Debit Note, the vendor's purchase-return shape. The Output-leg clause above now matters only for notes posted before wave 11, and such a note is refused on alteration by name. `T2-168` is resolved by the same change, not by the census's suggested positive test, which would file a zero-tax purchase return in GSTR-1 (IV-322). `PurchaseLinkedCreditNoteEntryReloadTests` now builds that legacy shape by re-pointing the link rather than through the picker. |

### IV-254 · A service (ledger) leg's SAC still comes from that ledger only

| | |
|---|---|
| **Severity** | **LOW. Class C. Area: GST (census 6.4).** |
| **What the sources say** | The vendor hierarchy applies to "HSN/SAC details" generally. |
| **What we ship** | ~~**OURS, and a known gap.** The walk covers every STOCK line on GSTR-1 Table 12, GSTR-9 Tables 17/18, the printed invoice, INV-01 and EWB-01. An accounting (service) invoice's SAC is still read by `Gstr1.ServiceSacOf` off the service ledger's own block, so a service ledger that declares no SAC does not inherit its group's or the company's. Routing it would change which vouchers classify as service invoices (`IsServiceAccountingInvoice` keys on a SAC-bearing leg), which is wider than this track.~~ 🔴 ~~**CLOSED in wave 10 (track `ga`, §2X, IV-295).**~~ 🟡 **HALF CLOSED in wave 10 (track `ga`, §2X, IV-295) — corrected by the wave-10 `ga` reviewer: the half for a ledger that HAS a GST block but no SAC is closed; the NO-BLOCK half is still open (see IV-295, "Still open").** `Gstr1.ServiceSacOf(company, ledger)` now walks `GstReportSupport.HsnSacOf(company, null, ledger)` under `SourceOfHsnSacDetails`, and every service-leg consumer reads it (GSTR-1 Table 12 and so GSTR-9 Table 17, INV-01 `HsnCd` on both the taxed and the exempt leg, the INV-01 T1-81 refusal, the printed invoice). **The classification worry struck above was wrong:** `Gstr1.ServiceLegs` keys on the ledger HAVING a `SalesPurchaseGst` block (`Gstr1.cs`, "not a service-income / SAC-bearing ledger" guard), not on the SAC string, so no voucher changes class. |
| **Tests** | ~~None; filed so the row is not read as covering service legs.~~ See IV-295. |

## 2V. ADDED 2026-10-29 — WAVE 9 TRACK `fc`: THE JOB-WORK DELIVERY CHALLAN AND THE OUTWARD §34 DEBIT NOTE (census rows 5.11 / T2-163, IV-275..IV-279)

> **Numbering.** The wave plan pre-assigned this track IV-260..IV-264. The run's own brief re-assigned the block to
> **IV-275..IV-284** and said to use no other numbers, so this section takes **IV-275..IV-279** (IV-280..284 are
> unused). The letter `2V` is the plan's.
>
> **Sources opened BY CONTENT this wave (R7, ruling 14).** No TallyPrime page we opened says what a Material Out
> prints (IV-161, IV-238), so the order falls to the second source, the statute:
> - `cbic-gst.gov.in/pdf/circularno-38-cgst.pdf`: CBIC Circular No. 38/12/2018, dated 26 March 2018 (text extracted
>   with `pdftotext -raw`). Para 8.2: goods sent for job work go "under the cover of a challan issued by the
>   principal, containing the details specified in rule 55". Para 8.2 also says section 143 lets the principal send
>   them "without payment of tax". Para 8.4(i): the principal "shall prepare in triplicate, the challan in terms of
>   rules 45 and 55".
> - `cbic-gst.gov.in/gst-invoice-rules.html`: the CBIC page of the Invoice Rules, rule "Transportation of goods
>   without issue of invoice" (numbered **Rule 8** on that page; the circular cites the notified text as **rule 55**).
>   It lists the delivery challan's particulars: (a) date and number; (b) name, address and GSTIN of the consigner,
>   if registered; (c) name, address and GSTIN or UIN of the consignee, if registered; (d) HSN code and description;
>   (e) quantity; (f) taxable value; (g) tax rate and tax amount (central, State, integrated, UT tax or cess) "where
>   the transportation is for supply to the consignee"; (h) place of supply, in case of inter-State movement; and
>   (i) signature. It also gives three copies marked ORIGINAL FOR CONSIGNEE / DUPLICATE FOR TRANSPORTER / TRIPLICATE
>   FOR CONSIGNER "for supply of goods". ⚠️ **That page is the Invoice Rules page on the CBIC GST portal, not a dated
>   consolidated CGST Rules PDF.** Its particulars match rule 55 as the circular describes it, but no consolidated
>   rule-55 text was opened this wave.

### IV-275 · The job-work delivery challan's LAYOUT is ours

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (divergence, labelled as ours). Area: PRN / job work (census 5.11).** A statutory document handed to a job worker. |
| **What the sources say** | The rule lists particulars (a)-(i) but prescribes no form. The circular says the challan is prepared in triplicate. No vendor page states a layout. |
| **What we ship** | `JobWorkChallanPrintProjector`, titled **"Delivery Challan for Job Work"**. Top to bottom: a header line `Challan No. <n>   Date <dd-MM-yyyy>`; a **Consigner (Principal)** block (company Mailing Name, else Name; postal address lines; `GSTIN:`; `State:`); a **Consignee (Job Worker)** block (Mailing Name, else Name; mailing address; `GSTIN/UIN:`; `State:`); `Place of Supply:`; for each goods line, a full-width wrapped description row, then a row of **HSN · Quantity · Taxable Value · GST Rate · Tax Amount**; a Total row; the tax-head foot (IV-276); the sentence *"Goods sent for job work under section 143 of the CGST Act, without payment of tax."*; and `For <company>` with a ruled *Signature of the principal* line. A GSTIN that was never captured prints as `Unregistered`. **This is deliberately NOT the Delivery-Note layout**: there are no Godown or Tracking No. columns and no consignee acknowledgement, because that layout carries none of the rule's GST particulars. |
| **What is OURS** | All of the wording, order and captions above. **NOT BUILT:** the triplicate copies and any copy marking. One copy is printed, and the operator prints it three times. The rule states its ORIGINAL/DUPLICATE/TRIPLICATE legends "for supply of goods", and job work is not a supply. |
| **Tests** | `JobWorkChallanRouteTests`: every particular is asserted as a Tj operand on a book REOPENED from disk, through Ctrl+P and through the W share document, and the Delivery-Note captions are asserted ABSENT. Mutation M1 (route reverted) turns three route tests and the projector theory red. Mutation M2 (consignee GSTIN dropped) turns two red. |

### IV-276 · The challan's TAX figures: the rate resolver, the house split, a foot of heads, and a tax that is not charged

| | |
|---|---|
| **Severity** | **MEDIUM. Class C. Area: PRN / GST.** Figures on a statutory document. |
| **What the sources say** | Rule 55(f)/(g): taxable value, tax rate and tax amount by head; the (g) clause is stated "where the transportation is for supply to the consignee". Circular para 8.2: under section 143 the goods go "without payment of tax". |
| **What we ship** | The goods are the movement's OUTWARD (source) lines. Quantity, unit and taxable value are those lines AS STATED (`DeliveryChallanPrintProjector.StatedLine`); for a Material Out transfer that is the live issue rate `JobWorkService.BuildMaterialOutTransfer` stamped. The rate is `GstService.ResolveRate(item, ledger: null, voucherDate)`: the invoice resolver, as of the voucher date, with no value ledger because a Material Out has none. The line tax is `GstService.ComputeLineTax`: the total is computed once, then CGST = round(total/2) and SGST = the remainder, or the whole total is IGST across States (routed by `GstReportSupport.RoutingOf`). The foot states `Central tax: … State tax: …` or `Integrated tax: …`, summed from that split. A line with no rate prints a blank value and tax. An unresolvable or non-taxable item prints a blank rate and tax. **The rate is re-resolved from LIVE masters at every print** (there are no posted GST legs to read: a Material Out posts no accounting voucher). Passing the voucher date means a dated `RateHistory` row keeps a reprint at the historic rate, but a master rate changed WITHOUT a dated row re-rates a reprinted challan. That is the twelfth `ResolveRate` call site, recorded in `OneRuleDriftLockTests.ResolveRateHasExactlyTheTwelveKnownCallSites`. |
| **What is OURS** | We print a tax amount on a document whose goods move WITHOUT payment of tax. We do so, alongside the section-143 sentence, because (g) is the only clause that names the figure and the e-way bill needs the value. The foot and the blank-on-unresolved rule are also ours. **NOT BUILT:** Compensation Cess (an item with `CessApplicable` prints no cess figure). The Place of Supply line is printed whenever the job worker's State is known, not only on an inter-State movement as (h) asks, and is marked `(inter-State)` when the routing says so. |
| **Tests** | `JobWorkChallanRouteTests.Material_out_with_print_after_saving_opens_the_job_work_challan` (intra-State, worked by hand: 20 × 33.33 = 666.60; 18% gives 119.99; CGST 60.00, SGST 59.99). `An_inter_state_material_out_states_its_place_of_supply_and_integrated_tax` (Integrated 119.99, `Karnataka (29)  (inter-State)`). Mutation M3 (interState forced true) turns the intra-State tests red. Mutation M5 (interState forced false) turns the inter-State test red. **The first M5 run SURVIVED**, because the foot printed the line total rather than the IGST split; the foot was then changed to read the IGST split, and the re-run went red. |

### IV-277 · Who the challan is addressed to, and when it refuses

| | |
|---|---|
| **Severity** | **LOW. Class C. Area: PRN / job work.** |
| **What we ship** | The consignee is the Material Out's own party; failing that, the party of the first linked Job Work Out Order that names one. If neither names a party, the challan is REFUSED with `JobWorkChallanPrintProjector.NoJobWorker` (*"This Material Out names no job worker, so there is nobody to address the job-work delivery challan to. …"*). If the movement has no outward line, it is refused with `NoGoods`. The consignee's address is the ledger's Mailing Details, **not** the third-party godown's `Address`, even though that godown is where the goods physically go. The consigner's address is the company's postal address, with the country printed only when an address was captured, as on the invoice. |
| **What is OURS** | The fallback order, both refusals and their wording, and the choice of the ledger's address over the godown's. |
| **Tests** | `JobWorkChallanRouteTests.A_material_out_naming_no_job_worker_is_refused_by_name` (real Ctrl+A; notice asserted; no preview). `PrintAfterSavingJobWorkDoorsTests.Material_out_reads_the_flag` (notice realised in the window). Mutation M4 (refusal replaced by a fallback ledger) turns it red. |

### IV-278 · A §34 debit note to a CUSTOMER posts Output tax, and how "to a customer" is decided (T2-163)

| | |
|---|---|
| **Severity** | **HIGH before the fix (wrong money on a filed return). Class C for the counterparty rule. Area: ENT / GST (census 4.7/4.8, 6.12).** |
| **What the sources say** | Our own engine, `CreditDebitNoteService.BuildCreditDebitNote`, posts a `CdnType.Debit` note's tax as OUTPUT, on the Credit (increasing) side. No vendor or statutory page opened this wave says how an entry screen decides that a debit note is the supplier's own §34(3) note rather than a purchase return. |
| **What we ship** | `VoucherEntryViewModel.GstDirection` is Output, and `ReverseTaxSides` is false, when `IsOutwardSection34DebitNote` holds. That requires the §34 details to be on, the note to be a Debit Note, and EITHER the picked original invoice to be a SALES voucher OR, with no linked original ("Consolidated / unregistered"), the party ledger to sit under **Sundry Debtors**. Every other debit note (purchase-linked, or to a supplier) keeps the Input head on the reversed side, unchanged. The derived-legs preview reads the same `GstDirection`. Toggling §34, or changing the original, re-runs the item-invoice recalculation. |
| **What is OURS** | The counterparty test (Sales original / Sundry Debtors party). **NOT CHANGED, stated:** the value-ledger caption and default on a Debit Note still name the PURCHASE family ("Purchase Returns"). ~~so an operator keying an outward note picks the sales ledger themselves.~~ 🔴 **STRUCK BY THE W9 REVIEW (fc): FALSE. The operator CANNOT pick a sales ledger.** The Debit Note's value-ledger picker offers only Purchase Accounts / Stock-in-Hand ledgers (`VoucherEntryViewModel.IsStockLegLedger`, measured: "Purchase Returns, Purchases"), and the engine's item-invoice pairing (`VoucherValidator.IsStockLegLedger`, purchase side) refuses any other family. So the outward note's VALUE posts to a purchase ledger (measured on a reloaded book: `Purchase Returns Cr 600`), and **GSTR-9C Table 5R reads −600** (5A books turnover 0, 5Q return turnover 600). The same −600 was measured on `origin/main` `0fbf8e2` with the T1 mutation, so it is PRE-EXISTING and this fix neither causes nor closes it: the TAX legs are now right (and 9C Tables 11 / 12F go from 108 / −108 to 0 / 0), the VALUE leg is not. **OPEN RESIDUAL of T2-163, filed for A12.** A NON-§34 debit note to a customer still posts Input: the §34 toggle is opt-in and is the only signal used. **Not measured:** altering a §34 debit note to a customer that was POSTED BEFORE this fix, with Input legs. Its re-derivation now yields Output legs, so the tax-drift guard may refuse the alteration. |
| **Tests** | `Section34OutwardDebitNoteTests` (Alt+F5, Ctrl+H and Ctrl+A through the real window). The note is read off a book RELOADED through a fresh `CompanyStorage`: Output CGST/SGST Cr 54/54, no Input leg, customer Dr 708, the consolidated `CdnType.Debit` link, GSTR-9 Table 18 empty and its `tbl18_hsn` JSON empty. The CONTROL keys the same note with the supplier as party (Input Cr 54, no Output leg). Mutation T1 (origin/main `VoucherEntryViewModel.cs` restored) turns the customer test red at the Output CGST leg. Mutation T2 (counterparty test short-circuited) turns the supplier control red. **W9 review additions:** both tests now also read the REALISED derived-legs line before Ctrl+A (review mutations M8, the s34 handlers' recalculation dropped, and M9, the preview head reverted to `IsPurchaseSideInvoice`, each turn the customer test red; both had survived every note test). `A_section_34_debit_note_linked_to_a_sale_posts_output_tax` covers the SALES-LINKED limb, which no test reached: forcing that limb false (M10b) passed all 48 note tests before it and reddens it now. **W9 verifier addition:** M8 reddens only when BOTH handler calls are dropped; dropping the §34 toggle's call alone (V-M8a) survived every note test, because each test picks the original after ticking. `Re_ticking_section_34_alone_moves_the_derived_legs_to_output` (tick, Consolidated, untick, key the line, re-tick) reddens on V-M8a. Dropping the original-invoice handler's call alone (V-M8b) still survives: the originals are not filtered by party, so only a mismatched party/original pair can move the head through that picker alone. |
| **🟡 AMENDED 2026-11-19 (wave 11, track `hb`, IV-321)** | **The OPEN RESIDUAL above (`T2-165`, value on Purchase Returns, 9C 5R −value) is fixed on this branch:** an outward note's value-ledger picker offers Sales Accounts and is captioned "Sales" (vendor: "Select the Sales ledger.", `help.tallysolutions.com/increase-in-sale-value/`), and the engine's item pairing accepts a Debit Note backed by either family. 9C 5R reads 0 on a reloaded book. The existing tests here still pick Purchase Returns before ticking §34; the family refresh then selects the first Sales ledger, so they keep passing on the tax legs they assert. |

### IV-279 · The job-work challan reads the item's HSN only, not the HSN hierarchy walk

| | |
|---|---|
| **Severity** | **LOW. Class C. Area: PRN / GST.** |
| **What we ship** | ~~The HSN column is `GstReportSupport.HsnSacOf(item)`: the stock item's own HSN. Track `fa` is building the census 6.4 hierarchy walk (`SourceOfHsnSacDetails`) this wave and owns `GstReportSupport.cs`; this track did not touch it. When that walk lands, this call site should move to it along with the other HSN consumers. Until then, an item with no HSN of its own prints a blank HSN even if its group carries one.~~ 🔴 **STALE — corrected in wave 10 (track `ga`, §2X, IV-299).** The merge already moved this call site: `JobWorkChallanPrintProjector.cs:175` reads `GstReportSupport.HsnSacOf(company, item, null)`, the hierarchy walk under `SourceOfHsnSacDetails` (item, stock group, company rungs; no value ledger, because a job-work challan posts none). An item with no HSN of its own under a stock group or company that declares one prints that code. |
| **Tests** | The HSN Tj is asserted for an item that carries its own HSN. ~~The inherited case is not tested here.~~ 🟡 **STALE (wave 12, track `ha`, IV-318):** the stock-group rung is pinned by IV-299 and the company rung by `JobWorkChallanCompanyHsnTests`. |

## 2U. ADDED 2026-10-29 — WAVE 9 TRACK `fb`: Ctrl+C COPY BoM AND ESCAPE BACK TO THE M BOM LIST (census row 3.9, IV-265..IV-268)

> **This track's block is IV-265..IV-274.** That is the range in the track's computed task header. The wave plan's
> table lists `fb` as IV-255..259 and `fd` as IV-265..269, so A12 may need to renumber at merge. The track takes
> **IV-265 … IV-268** and leaves IV-269..274 unused.
>
> **Ground for the section, opened BY CONTENT on 2026-10-29:**
> `help.tallysolutions.com/tally-prime/inventory-in-manufacturing/manage-inventory-in-manufacturing-tally/`, section
> *Copy components of BOM*. Each entry rests on sentences read on that page: *"In the Stock Item Components
> (BOM) screen, press Ctrl+C (Copy BoM)."*; *"In the Copy BoM Details screen, select the stock item and component of
> BoM."*; *"Stock Item: Select the Stock Item from which the BOM is to be copied, You can select a different stock
> item from the list of Items, in which BOM is defined."*; *"Component of BOM: Select the BOM from which the
> components are to be copied for the selected Item."*; *"The components of Standard BoM will get copied to Customer
> B BoM."*; *"Copy BOM option copies only the components of one BOM to another. Users have to define the Unit of
> Manufacture and Quantity of inputs (components)."* The page's screenshots were also read.
> `copy-of-bom-selecting-another-bom-tally.gif` shows a *Copy From* panel, with Stock Item pre-set to the item being
> edited and a *List of BoM* beside it. `copy-of-bom-bom-screen-tally.gif` shows the result: every line has Godown,
> Type of Item and Quantity filled in, and the *Unit of manufacture* field is EMPTY with the cursor on it.
> **CLONED:** Ctrl+C on the components screen; the two fields and their lists; the copied lines carrying item, godown,
> type, quantity and carve-out rate or percent; the unit of manufacture left for the operator, with the caret on it
> (added by the review, W9-fb F2); Ctrl+A to save. On an
> alteration the save is in place (`BomService.AlterBom`, id kept). Locked by `BomCopyAndReturnTests`.
> **IV-188 evidence only (no change to that entry):** the standalone *Bill of Materials* creation master is the same
> `Screen.BomMaster`, so Ctrl+C also reaches Copy BoM from there. It is still create-only; no alter arm was added.

### IV-265 · **Ctrl+C on the components screen fires from inside its text boxes, so it is not the clipboard copy there**

| | |
|---|---|
| **Severity** | **LOW. Class: KEY SHADOWING, one screen.** |
| **What TallyPrime does** | The page says only *"In the Stock Item Components (BOM) screen, press Ctrl+C (Copy BoM)."* It does not say what happens to a text selection. |
| **What we ship** | The arm in `MainWindow.OnKeyDown` matches `Ctrl+C` exactly, only on `Screen.BomMaster`, and yields to an open dropdown. It fires whatever holds focus, including the quantity and rate boxes, so a selected value on this screen cannot be copied to the clipboard with Ctrl+C. The chord was checked free before it was taken: every other `Key.C` arm carries Alt or is an exact bare C, and `ShellChordTable` has no C chord. Locked by `BomCopyAndReturnTests.CtrlC_is_scoped_to_the_components_screen_and_fires_from_its_text_boxes`, which also shows that Ctrl+C on the M BOM list does nothing. |
| **Why** | Almost every focusable control on the screen is a text box or a picker. A guard that yielded while typing would leave the vendor's chord unreachable in practice. |
| **Fix** | None proposed. |

### IV-266 · **Copy BoM Details is walked with Up/Down and Enter, not with pop-up lists**

| | |
|---|---|
| **Severity** | **LOW. Class: INPUT SHAPE.** |
| **What TallyPrime does** | The screenshots show the active field with its list (*List of Stock Items*, *List of BoM*) beside the panel. |
| **What we ship** | `CopyBomDetailsViewModel` keeps one field active at a time and shows that field's list beside the two fields. Up/Down change the active field's value (wrapping). Enter on Stock Item moves to Component of BOM, and Enter there copies and returns to the components screen. Ctrl+A copies from either field, and Escape copies nothing. Neither list has type-to-filter. The screen takes focus when it opens, so the arrows and Enter reach the shell's ordinary `StepActive` / `ActivateSelected` arms rather than a box on the screen beneath. Stock Item lists only items that have a BOM other than the one being altered, and that BOM is never offered as a source for itself. |
| **Why** | It is the shape the M BOM list already uses (IV-225), and it keeps the screen keyboard-only. |
| **Fix** | Optional: add prefix type-to-filter on both lists (the keyboard-first contract asks for it on dropdowns generally). |

### IV-267 · **On an alteration that already has lines, Copy BoM REPLACES them**

| | |
|---|---|
| **Severity** | **LOW. Class: SEMANTICS NOT STATED.** |
| **What TallyPrime does** | The worked example copies into a NEW, empty BOM (*"Customer B"*). The page does not say whether a copy into a BOM that already has lines replaces or appends. |
| **What we ship** | `BomMasterViewModel.CopyComponentsFrom` clears the grid and writes the source's lines. Nothing is saved until Ctrl+A, so leaving the components screen without saving keeps the stored BOM as it was. Locked by `BomCopyAndReturnTests.CtrlC_on_an_alteration_replaces_its_lines_and_saves_IN_PLACE_keeping_the_id_and_the_siblings`. |
| **Why** | Appending could duplicate a component already on the BOM. Replacing matches the page's statement that the source's components "get copied to" the target. |
| **Fix** | Re-open if a vendor page describes the alter case. |

### IV-268 · **A copied carve-out keeps its type and rate even when the F12 "Define type of component" switch is off**

| | |
|---|---|
| **Severity** | **LOW. Class: EDGE CASE.** |
| **What TallyPrime does** | Not stated. |
| **What we ship** | When the source carries By-Product, Co-Product or Scrap lines and the company's type switch is off, the components screen shows the type picker for this edit, so the copied types and their rate or percent land unchanged. `ForAlter` already follows this rule for a BOM with saved carve-outs (wave-7 reviewer F2). Without it the type list holds only "Component", and a copied Scrap line would be saved as a consumed Component with its rate dropped. Locked by `BomCopyAndReturnTests.CtrlC_from_another_items_BOM_keeps_its_By_Product_type_and_percent_even_with_the_type_switch_off`. |
| **Why** | Silently rewriting a carve-out as a component changes the manufacturing cost. |
| **Fix** | None proposed. |

## 2W. ADDED 2026-10-29 — WAVE 9 TRACK `fd`: F6 AGEING METHOD AND BASIS OF VALUES > TYPE OF BILLS (census row 11.13, advancing 11.9 / T2-24, IV-285..IV-294)

> **This track's block is IV-285..IV-294.** It takes **IV-285 … IV-289** and leaves IV-290..294 unused. The
> section letter `2W` is the wave plan's pre-assignment; the entry NUMBERS are the stable handle.
>
> **Vendor ground for the whole section** (TallyPrime), both opened BY CONTENT on 2026-10-29:
> - `help.tallysolutions.com/manage-receivables-outstanding-tally/` — **"To view only overdue bills, use Basis of
>   Values to select Overdue Bills in Type of Bills."** (Receivables and Payables sections) and **"Press F6 (Ageing
>   Method) to configure the report view as per ageing by bill dates or by due dates and set the ageing windows."**
> - `help.tallysolutions.com/tally-prime/analysis-verification/outstandings-tally/` — **"Select the appropriate
>   Ageing Methods from Ageing by Bill Date or Ageing by Due Date and press Enter."**, **"Specify the required ageing
>   criteria and press Enter."** and **"Press Ctrl+B (Basis of Values) > Type of Bills > select Range of Bills Type."**
>
> **What is built.** `Outstandings.Build(company, asOf, scenario, AgeingMethod, TypeOfBills)` is the ONE engine:
> the ageing basis picks the bucket windows, and `TypeOfBills.OverdueBills` applies the one overdue predicate
> (`OutstandingBill.IsOverdue`, IV-245). `OverdueBills.Build` no longer filters on its own — it calls the same
> `Build` with `TypeOfBills.OverdueBills`, so Overdue Receivables and Bills Receivable under Type of Bills = Overdue
> Bills list the same bills at the same pending amounts by construction. **F6** on Bills Receivable / Payable and
> Overdue Receivables / Payables opens the *Ageing Method* picker (rows *Ageing by Bill Date* / *Ageing by Due
> Date*); **Ctrl+B** on Bills Receivable / Payable now opens Basis of Values with *Type of Bills* (*All Bills* /
> *Overdue Bills*). This supersedes the "NOT BUILT" sentence of IV-247.

### IV-285 · **F6 is a two-row picker that applies on Enter; there is no ageing-criteria step, and the basis is not saved with a view** (wave 9, track fd)

| | |
|---|---|
| **Severity** | **LOW. Class B (shape). Area: RPT / NAV.** |
| **What TallyPrime does** | F6 (Ageing Method), then choose *Ageing by Bill Date* or *Ageing by Due Date* and press Enter, then *"Specify the required ageing criteria and press Enter."* |
| **What we ship** | F6 opens a menu column (`Screen.AgeingMethodPicker`) with the two vendor-worded rows; the highlight lands on the basis in force; Enter re-projects the report on the chosen basis and pops the column; Esc leaves the basis unchanged. **OURS:** no criteria step (the windows are fixed, IV-286). The basis lives on the report viewer, resets to by-due-date when the viewer switches to a kind without F6, and is **not** captured by Alt+K saved views. |
| **Tests** | `AgeingMethodAndTypeOfBillsTests.F6_opens_the_ageing_method_picker_and_Enter_on_bill_date_re_ages_the_report` (four kinds, real F6 / arrows / Enter), `…Escape_on_the_F6_picker_leaves_the_basis_unchanged`, `…F6_stays_the_receipt_voucher_off_the_outstandings_views`. Replacing the F6 button-bar row with the Receipt row (M4) reddens the first two by name (five cases). |

### IV-286 · **The ageing windows are fixed per basis, and by-bill-date has no "Not due" window** (wave 9, track fd)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (ours) plus an unbuilt vendor half. Area: RPT.** |
| **What TallyPrime does** | *"…and set the ageing windows."* — the operator sets the periods. No vendor page found gives default edges. |
| **What we ship** | By due date: `Not due` (0 or fewer days past due), `0-30`, `31-60`, `61-90`, `90+` (unchanged). By bill date: `0-30` (0..30 days since the bill date), `31-60`, `61-90`, `90+` (`Outstandings.BillDateBuckets`). **OURS:** the edges, and dropping *Not due* on the bill-date basis because "not due" is a due-date fact. **NOT BUILT:** operator-set windows. The engine already takes a window list through `BucketIndex(days, buckets)`, so the residual is the capture UI, not the engine. |
| **Tests** | `AgeingMethodTests.Bill_date_window_edges` (nine edges), `…By_bill_date_buckets_from_each_bills_own_date_over_the_same_pending_amounts`; mutation M2 (bill-date ageing returns due-date days) reddens eleven tests by name across both projects. |

### IV-287 · **Type of Bills offers only All Bills and Overdue Bills; on Bills Receivable / Payable the Ctrl+B panel carries no Scale Factor** (wave 9, track fd)

| | |
|---|---|
| **Severity** | **LOW. Class B / partial. Area: RPT.** |
| **What TallyPrime does** | *"Press Ctrl+B (Basis of Values) > Type of Bills > select Range of Bills Type."* and *"Similarly, you can select different Type of Bills."* — more bill types than one, not enumerated on the pages read. |
| **What we ship** | *All Bills* (default) and *Overdue Bills*. *Overdue Bills* keeps the bills past their due date as of the report date (IV-245: due ON the date is not overdue); the totals, the per-bill rows and the ageing summary are all taken over the kept bills; the subtitle gains "— Overdue Bills", and the total row reads *Total Overdue Receivables* / *Total Overdue Payables* (the Overdue views' own label — added by the wave 9 review, because the CSV carries no subtitle and a bare "Total Receivable" there read as the whole receivable; pinned by `…Type_of_bills_overdue_total_row_names_the_overdue_total_on_screen_and_in_the_csv`). **OURS:** the *All Bills* label for the unfiltered list, and that total label. **NOT BUILT:** the vendor's other bill types, and the Scale Factor on these two reports (census 14.5 scope is unchanged). |
| **Tests** | `AgeingMethodAndTypeOfBillsTests.Type_of_bills_overdue_filters_bills_receivable_through_the_overdue_engine_off_the_reloaded_book`, `…Ctrl_B_type_of_bills_overdue_bills_by_keyboard_filters_the_report` (real Ctrl+B, Tab, Enter / Down / Enter on the realised `TypeOfBillsCombo`, Ctrl+A), `…Ctrl_B_on_the_trial_balance_still_offers_only_the_scale_factor`. M1 (delete the filter line) reddens 16 tests by name including every pre-existing `OverdueBillsTests` case named in the run — the proof the overdue report now runs through this one filter. M5 (Ctrl+B gate back to `SupportsScaleFactor`) and M6 (Apply skips `SetTypeOfBills`) each redden both Ctrl+B cases. |

### IV-288 · **On the overdue views F6 moves only the ageing windows; membership and "days overdue" stay due-date facts, and an ageing band follows the total** (wave 9, track fd)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: RPT.** |
| **What TallyPrime does** | The pages say F6 applies to the outstanding / ageing views; they do not say what bill-date ageing does to an "overdue" list. |
| **What we ship** | A bill is on Overdue Receivables / Payables if and only if it is past its DUE date, under either basis; its row still reads "N days overdue". F6 changes the window named at the end of each bill row's secondary text and the summary band appended under the total, headed *Ageing by Due Date* / *Ageing by Bill Date* (printed and exported with the rows). **OURS:** all of it. |
| **Tests** | `AgeingMethodAndTypeOfBillsTests.Overdue_receivables_ageing_band_and_row_windows_under_both_bases_off_the_reloaded_book`, `…Overdue_receivables_csv_and_pdf_carry_the_basis_and_its_buckets_under_both_bases`. M7 (drop the band heading) and M8 (builder ignores the basis) each redden them by name. |

### IV-289 · **Bills Receivable's "Overdue Days" column stays due-date-based under Ageing by Bill Date** (wave 9, track fd)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: RPT.** |
| **What we ship** | The per-bill *Ageing* cell, the second-band buckets and its heading ("Ageing Analysis (by bill date)") follow F6; the *Overdue Days* column does not, because overdue is defined on the due date. A bill with no due date (and no credit period) is due on its bill date, so it ages identically under both bases. **OURS.** |
| **Tests** | `AgeingMethodAndTypeOfBillsTests.Bills_receivable_buckets_under_both_bases_off_the_reloaded_book` (INV-A reads 80 overdue days and `90+ days` under bill-date ageing; INV-C with no due date reads `31-60 days` under both), `AgeingMethodTests.A_bill_without_a_due_date_ages_identically_under_both_bases_and_one_due_on_the_as_of_date_is_not_due`. M3 (builder ignores the basis) reddens five by name. |

## 2X. ADDED 2026-11-02 — WAVE 10 TRACK `ga`: THE SERVICE-LEG SAC WALK AND THE LINKED §34 NOTE IN THE HSN SUMMARY AND 3.1(c) (census rows 6.4, 6.12 `T2-167` / `T2-166`, IV-295..IV-299)

> **This track's block is IV-295..IV-299 and it takes all five.** The section letter `2X` is the wave plan's
> pre-assignment; the entry NUMBERS are the stable handle.
>
> **Vendor ground** (TallyPrime), opened BY CONTENT on 2026-11-02:
> `help.tallysolutions.com/india-gst-manage-hsn-code-sac-and-tax-rates-tally/` ("How to Manage HSN Codes/SAC and
> Tax Rates in TallyPrime") gives the two orders "Ledger → Group → Stock Item → Stock Group → Company" and
> "Stock Item → Stock Group → Ledger → Group → Company", says "If not found there, it will move to the Group, then
> Stock Item, and so on", and says "The same explanation is true for even HSN/SAC details." The page does NOT
> discuss service ledgers specifically; applying the walk to a ledger-only (service) leg is the plain reading of
> "HSN/SAC details", not a separate attestation. **No vendor page speaks to how a linked credit/debit note nets in
> the HSN summary or in 3.1(c)**; IV-297 and IV-298 are therefore OURS, grounded in the returns' own arithmetic
> (GSTR-9 Table 17 = Σ Table 12; GSTR-9C 5R = books − returns).

### IV-295 · A service (ledger) leg files the hierarchy's SAC — closes the with-block half of IV-254 (census 6.4; the no-block half stays open)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C → cloned. Area: GST (census 6.4).** Filed returns and a government-portal document. |
| **What TallyPrime does** | Walks Ledger → Group → … → Company for HSN/SAC details under the company's hierarchy option (vendor quotes above). |
| **What we ship** | `Gstr1.ServiceSacOf(company, ledger)` = `GstReportSupport.HsnSacOf(company, null, ledger)` (`GstService.ResolveDocumentHsnSac`, under `SourceOfHsnSacDetails`). With no stock item both item rungs are silent, so either order reaches Ledger → Group → Company. Read by GSTR-1 Table 12 (`AddServiceHsnRow`, taxed and exempt service rows) and so GSTR-9 Table 17, INV-01 `HsnCd` on the taxed leg and on the exempt (`NonTaxableServiceLegs`) leg, the INV-01 T1-81 refusal (now refuses only when no rung declares a SAC, and says so), and the printed service invoice's HSN/SAC column. Measured before (origin/main fdc94d7): Table 12 `(none)`, INV-01 refused, the PDF cell blank. **Unchanged:** a ledger's own SAC still wins over its group's; classification (`IsServiceAccountingInvoice` / `Gstr1.ServiceLegs`) keys on the ledger HAVING a GST block, not on its SAC string, so no voucher changes class. The resolver now trims the code (it did not before). 🔴 **STILL OPEN — THE NO-BLOCK HALF OF IV-254 (added by the wave-10 `ga` reviewer; the census 6.4 cell names it, from the wave-9 review's probe P2).** Because `Gstr1.ServiceLegs`, `EInvoiceJson.ServiceLegsByRate` and the print projector's service lines all key on the ledger HAVING a `SalesPurchaseGst` block, a service ledger with NO block is not a service leg at all, so the hierarchy walk above is never asked. And the Ledger master screen never writes that block (`LedgerMasterViewModel`, "NOT written, on purpose … SalesPurchaseGst"), so every ledger a user creates in the app has none. Measured by the reviewer on f876b26 through the real Accounting Invoice entry mode, then reloaded through a fresh `CompanyStorage`: a ledger with no block under Sales Accounts declaring 998311 / 18% is offered, the rate walk taxes ₹12,345.67 at 18% (Output CGST and SGST ₹1,111.11 each), and then GSTR-1 Table 12 has **no row**, GSTR-9 Table 17 files **0** against Table 4 ₹12,345.67 / ₹1,111.11, INV-01 emits one item with **`HsnCd ""`** (not refused), and the tax-invoice print is **refused** (Grand Total 2,222.22 against the party leg 14,567.89). The same ledger WITH a block and no SAC files 998311 on every document (the half this entry closes). Not fixed here, because widening the service-leg predicate changes which vouchers classify as service invoices on every GST surface. 🟡 **Wave 12 track `ha` (builder; A12 grades): addressed by the vendor shape rather than a wider predicate, IV-315 (the Ledger master now writes the block).** |
| **Tests** | `ServiceSacHierarchyWalkTests` (Desktop; book reloaded through a fresh `SqliteCompanyStore`; GSTR-1 / GSTR-9 JSON bytes, INV-01 JSON bytes, invoice PDF `Tj`; odd paisa ₹12,345.67): group and company carriers under both orders, own-SAC-wins control, exempt service leg, and the no-rung refusal. Mutations, each reverted at once: **M1** `ServiceSacOf` → ledger-only reddens 5 of 8 (all four carrier cases + the exempt case); **M2** the print call site → ledger-only reddens the same 5 at the PDF `Tj`; **M3** INV-01 taxed-leg `hsnCd` → ledger-only reddens 5 at `HsnCd`; **M4** INV-01 exempt-leg `hsnCd` → ledger-only reddens `An_exempt_service_leg_with_no_sac_files_its_groups_sac_too` at `HsnCd` index 1; **M5** the T1-81 refusal → ledger-only reddens 5 (refused); **M6** `AddServiceHsnRow` → ledger-only reddens 5 at Table 12. |

### IV-296 · The INV-01 refusal text now names the group and the company

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: GST / e-invoice.** |
| **What we ship** | **OURS.** When no rung declares a SAC the refusal reads "'X' declares no HSN/SAC code, and neither does its group nor the company. …" and still tells the user to enter it on the ledger. Under the Stock-Item-first option the two stock rungs are also consulted, but a ledger leg has no stock item, so they can never answer; the message does not mention them. |
| **Tests** | `ServiceSacHierarchyWalkTests.When_no_rung_declares_a_sac_the_inv01_is_still_refused`. |

### IV-297 · A linked §34 note nets into GSTR-1 Table 12 and the GSTR-1 exempt bucket (census 6.12 `T2-167`)

| | |
|---|---|
| **Severity** | **HIGH. Class C (ours). Area: GST (census 6.12).** Wrong money on an annual return. |
| **What the sources say** | No vendor page speaks. The return's own structure does: GSTR-9 Table 17 is the HSN summary of outward supplies, and Table 4 / GSTR-3B 3.1(a) already net the note. |
| **What we ship** | **OURS.** `Gstr1.BuildTable9B` now also calls `AccumulateHsn` for each linked note, off the SAME link walk, filters (date, `CountsAsOf`, registration, the T2-162 inward-original skip) and sign (Credit −1, Debit +1) that fold its tax into the header, and the HSN rows are taken after it. An outward reverse-charge note with no forward tax is kept out, as the main sweep keeps its invoice out. The main sweep's `continue` on linked notes is unchanged (it is load-bearing for the tax). Measured before (sale 7 @ ₹123.45, linked credit note 3 @ ₹123.45, 18%): Table 12 / Table 17 taxable 864.15, CGST 77.78, qty 7 against 3.1(a) CGST 44.45. After: 493.80 / 44.45 / 44.44 / 4, equal to Table 4 head by head. **Residuals, not fixed:** a sales-linked DEBIT note is covered by the same code but has no test (the wave-10 reviewer measured one from outside on a reloaded book with Purchase Returns as its value ledger, the screen's shape: Table 12 / Table 17 = Table 4 head by head, 1,234.50 / 111.11 / 111.10; its 9C 5R −370.35 is `T2-165`); ~~the reverse-charge guard on this path is unpinned~~ the reverse-charge guard on this path is now pinned by `LinkedNoteGuardReloadTests.A_linked_credit_note_of_an_outward_reverse_charge_supply_files_no_hsn_row_and_no_exempt_value` (reviewer, mutation RM3); posting-side `T2-164` / `T2-165` (a note keyed against the wrong direction) are untouched. |
| **Tests** | `LinkedNoteHsnAndExemptReloadTests.A_sales_linked_credit_note_nets_in_table_12_so_table_17_equals_3_1_a` (Persistence; reloaded book; GSTR-1 / 3B / 9 JSON bytes; 9C Table 11 and 5R 0.00). **M7** (the `AccumulateHsn` call disabled) reddens it (expected 49,380, actual 86,415) and `An_exempt_sales_linked_credit_note_reduces_3_1_c_so_9c_5r_is_zero` at the GSTR-1 exempt bucket. 🔴 **Two existing `Apex.Ledger.Tests` pinned the defect and were amended (old line struck in place, reason in the comment):** `Gstr1UnlinkedReturnNoteSignTests.A_linked_section_34_note_is_still_projected_once_through_Table_9B` asserted the linked note "stays OUT of the HSN sweep" (Table 12 50,000, exempt 20,000); it now asserts 40,000 / CGST 3,600 / 15,000, the same figures the UNLINKED shape files in that class. `CreditDebitNoteTests.A_cdn_linked_exempt_outward_voucher_reconciles_between_gstr1_and_gstr3b` asserted 1,000 ("excluded by both"); it now asserts 700 and that 3B agrees (its fixture is a Sales voucher tagged with a Credit link, a latent shape whose books and link disagree; the comment says so). M7 reddens both. |

### IV-298 · A linked exempt §34 note reduces GSTR-3B 3.1(c) (census 6.12 `T2-166`)

| | |
|---|---|
| **Severity** | **HIGH. Class C (ours). Area: GST (census 6.12).** |
| **What we ship** | **OURS.** `Gstr3b.ExemptOutwardValue` keeps its `continue` on linked notes in the voucher sweep and then nets each linked note's exempt value once, off the link walk, with `ReadCdn`'s filters (date, `CountsAsOf`, registration, T2-162 inward-original skip, outward reverse charge) and sign. The per-line split is the shared `ExemptValueOf` (non-taxable stock lines of a taxed note; the whole stock value of an untaxed one), so a taxed line is counted only by `ReadCdn` and an exempt line only here. Measured before: 3.1(c) 864.15 and GSTR-9C 5R −370.35. After: 3.1(c) 493.80 = GSTR-1 exempt bucket = GSTR-9 Table 5 exempt; 5R 0. An UNLINKED exempt credit note gives the same 493.80 (control). **Residuals, not fixed:** 3.1(c) reads STOCK lines only; an exempt SERVICE ledger leg is in GSTR-1's exempt bucket but not in 3.1(c) for invoices and notes alike (pre-existing, not widened here); a linked note mixing taxed and exempt lines is covered by `ExemptValueOf` but not tested (the wave-10 reviewer measured one from outside on a reloaded book: 3.1(c) = GSTR-1 exempt = Table 5 = 285.72, Table 17 taxed = Table 4, 5R 0). The walk's reverse-charge and purchase-linked guards were unpinned on the builder's head; they are now pinned by `LinkedNoteGuardReloadTests` (reviewer, mutations RM4 and RM5). The exempt-service residual above is measured by the reviewer on a linked note too: an exempt service sale 1,234.57 with a linked credit note 400.01 files GSTR-1 exempt 834.56 against 3.1(c) and GSTR-9 Table 5 0, so 9C 5R reads 834.56 (on main the note was out of both returns and GSTR-1 read 1,234.57, so the two returns disagreed before this change as well). 🟡 **Wave 12 track `ha` (builder; A12 grades): the exempt-service residual is fixed by IV-317; the reviewer's linked shape now files 834.56 in 3.1(c), Table 5 and GSTR-1, 5R 0.** |
| **Tests** | `LinkedNoteHsnAndExemptReloadTests.An_exempt_sales_linked_credit_note_reduces_3_1_c_so_9c_5r_is_zero`, `…An_unlinked_exempt_credit_note_files_the_same_3_1_c_as_the_linked_one`. **M8** (the netting loop short-circuited) reddens the first (expected 49,380, actual 86,415); **M9** (the note sign flipped) reddens it (actual 123,450). The walk's own filters (wave-10 `ga` verifier): the date floor (**FM2**) and the `CountsAsOf` ceiling (**FM3**) each redden the first test through GSTR-9's month-by-month fold (actual −283,935 and −24,690); the registration filter (**FM4**) was dead in `Apex.Ledger.Tests` and `Apex.Persistence.Sqlite.Tests` and is now pinned by `LinkedNoteRegistrationScopeReloadTests.An_exempt_linked_note_under_another_registration_does_not_move_this_registrations_3_1_c` (two-registration book, reloaded; Maharashtra 3.1(c) expected 35,715, actual 14,286). |

### IV-299 · Correction: the job-work challan already walks the HSN hierarchy (IV-279 was stale)

| | |
|---|---|
| **Severity** | **LOW. Correction of record. Area: PRN / GST.** |
| **What we ship** | `JobWorkChallanPrintProjector.cs:175` reads `GstReportSupport.HsnSacOf(company, item, null)`: the item, stock-group and company rungs under `SourceOfHsnSacDetails` (a challan has no value ledger, so the ledger rungs are silent). IV-279 is amended in place. |
| **Tests** | `JobWorkChallanRouteTests.A_material_out_of_an_item_with_no_hsn_prints_its_stock_groups_hsn_on_the_reloaded_challan` (item with no HSN under a stock group declaring 741220; keyed with the real Ctrl+A, then re-read through a fresh `CompanyStorage`; `(741220) Tj`). **M10** (the call replaced by `ItemRungHsnSacOf(item)`) reddens it. |

## 2Y. ADDED 2026-11-02 — WAVE 10 TRACK `gb`: THE BUDGET'S PARENT (OPEN), AND BUDGET / SCENARIO VERBS BY KEYS (census rows 2.9, 2.10, IV-300..IV-304)

> **This track's block is IV-300..IV-304.** It takes **IV-300 … IV-303** and leaves IV-304 unused. The section
> letter `2Y` is the wave plan's pre-assignment; the entry NUMBERS are the stable handle.
>
> **Vendor ground for the whole section** (TallyPrime). Every page below was opened BY CONTENT on 2026-11-02.
> - **Live budget page** — `help.tallysolutions.com/budgets-tally/` (canonical `help.tallysolutions.com/budgets/`,
>   "Last updated on: October 15, 2026"): step 3 of both "Create Budget for Ledgers" and "Create Budget for Cost
>   Centres" reads **"Under : Select Primary or any other predefined groups, based on your requirement."**; the
>   introduction reads **"You can also create multiple budgets with a hierarchical structure"**; and **"You can
>   alter the Budgets whenever your business requirements change, and delete them when they are no longer
>   needed."** The live page names no key for altering or deleting.
> - **November 3, 2025 budget page** — the same URL, title "Create, Alter, and Delete Budgets in TallyPrime",
>   "Last updated on: November 3, 2025", read off the web.archive.org snapshot **20260310093634** (the review cited
>   20260617104331; the archive served the 20260310093634 capture for that request, and its content carries the
>   same "November 3, 2025" stamp). It says: **"you need to create the budget under Primary from the List of
>   Budgets. After the Department Budget is created, you can further go ahead and create specific Department
>   Budgets such as Sales Department Budget, Marketing Department Budget and so on under the main Department
>   Budget. This shows the budget structure in a hierarchical form."** Its "Delete a Budget" section reads
>   **"Select the required budget."** then **"Press Alt + D and press Y to delete."** and **"As a budget is only an
>   estimation you can delete a budget without any dependency."** Its "Alter a Budget" section gives the route
>   "Gateway of Tally > Alter > Budgets" and **"As always press Ctrl + A to save the Budget Alteration screen."**
> - **Scenario pages** — live `help.tallysolutions.com/scenarios/` ("last updated October 15, 2026"): fields Name /
>   Include actuals / Include / Exclude, **"Select the voucher types to Exclude."**, and **"You can alter the
>   Scenarios whenever your business requirements change, and delete them when they are no longer needed."** The
>   November 3, 2025 version (`help.tallysolutions.com/scenarios-tally/`, web.archive.org snapshot
>   **20260617102932**, "Scenario Management in TallyPrime") additionally carries the two conditional "Exclude …
>   calculations" switches (IV-303) and the route "Gateway of Tally > Alter > Scenario"; it names **no** delete key.
>
> **What is built.** **Nothing for the budget's Under.** A group picker was built in this track (commit
> `b7ad7ff`) and **removed** (A12 decision, following the review): it listed ACCOUNT GROUPS, while the vendor's
> worked example files a budget under another BUDGET; `budgets.under_id REFERENCES groups(id)`, so the picker's
> only effect was to make the chosen group undeletable. Every budget the Budget master writes is Primary
> (`under_id` NULL). Scenario exclusion, alteration and deletion, and budget deletion, were already built (W46 AF,
> W33 C3); this track proves them by the real keys on a fresh store.

### IV-300 · **A budget cannot be filed under a parent budget: the vendor's budget hierarchy is OPEN and needs a migration** (wave 10, track gb)

| | |
|---|---|
| **Severity** | **MEDIUM. Class A (missing capability). Area: MST. OPEN.** |
| **What TallyPrime does** | Budgets form a hierarchy of BUDGETS. The November 3, 2025 page: *"you need to create the budget under Primary from the List of Budgets"* and *"create specific Department Budgets such as Sales Department Budget, Marketing Department Budget and so on under the main Department Budget. This shows the budget structure in a hierarchical form."* The live page (October 15, 2026) keeps *"You can also create multiple budgets with a hierarchical structure"*. ⚠️ **The two vendor texts disagree on the Under field's list:** the live page's step 3 reads *"Under : Select Primary or any other predefined groups"*, while the 2025 page's worked example takes the parent from the *List of Budgets*. A12 has taken the parent-budget model (the worked example, and the only reading under which "a hierarchical structure" of budgets means anything) as the vendor shape; the live step-3 wording is recorded here, not hidden. |
| **What we ship** | **No Under control at all.** Every budget is Primary (`budgets.under_id` NULL). The column exists but `REFERENCES groups(id)`, and `MasterDeletionRules.EnsureGroupDeletable` counts budgets filed under a group because that FK would otherwise fail the next Save. That guard predates this track, is kept (it protects the FK for any book whose column is already set), and is unreachable from any screen now that nothing writes the column. **NOT BUILT, and why:** the parent-budget model needs `under_id → budgets(id)` (plus a cycle guard, and a budget-delete rule for a budget with children, which would qualify the vendor's "without any dependency"). That is a schema migration; this wave's migration (v69) belongs to track gd, so the gap stays **OPEN for a later wave**. A group picker was built and removed in this track; it is not to come back. |
| **Tests** | `BudgetUnderAbsenceTests.Tab_from_the_budget_Name_box_lands_on_the_From_date_and_no_Under_control_is_realised`, `BudgetUnderAbsenceTests.Typing_a_group_name_on_every_budget_selector_still_files_the_budget_at_Primary_and_the_group_stays_deletable` (Tab through the whole header typing a custom group's name on every selector, Ctrl+A, then the raw `budgets.under_id` column and a fresh `CompanyStorage`). Restoring the group picker of `b7ad7ff` (view model + view) reddens both: the first lands on a ComboBox, the second stores the group's id. |

### IV-301 · **WITHDRAWN — the "(unknown group)" option belonged to the removed group picker** (wave 10, track gb)

| | |
|---|---|
| **Severity** | **None. WITHDRAWN.** |
| **What TallyPrime does** | Not stated. |
| **What we ship** | Nothing. This entry recorded an orphan-parent option on the group picker of IV-300's first cut; that picker is removed, so the option does not exist. The number is kept so the handle stays stable. |
| **Tests** | None. |

> **🟢 IV-300 AMENDED 2026-11-23 (wave 12, track `hc`, schema v70, IV-325).** The OPEN capability above is BUILT on
> branch `claude/apex-hc-budget-parent-v70`: `budgets.under_id` now REFERENCES `budgets(id)`, the Budget master
> carries the `BudgetUnderPicker` (Primary + the List of Budgets), and `BudgetUnderAbsenceTests` is replaced by
> `BudgetParentHierarchyTests`. The group-count leg of `EnsureGroupDeletable` described above is removed (a budget
> can no longer be filed under a group). See §2AD.

### IV-302 · **Budget Alter / Delete keys: Alt+D then Y is VENDOR-ATTESTED for budgets; Ctrl+Enter, and every scenario key, are ours** (wave 10, track gb)

| | |
|---|---|
| **Severity** | **LOW. Class B (route). Area: MST / NAV.** |
| **What TallyPrime does** | **Budget delete keys are vendor-attested:** the November 3, 2025 budget page, "Delete a Budget": *"Select the required budget."*, *"Press Alt + D and press Y to delete."*, and *"As a budget is only an estimation you can delete a budget without any dependency."* The vendor reaches the budget through *Gateway of Tally > Alter > Budgets* (or *Alt+G > Alter Master > Budgets*). Budget alteration saves with *Ctrl + A* (same page, "Alter a Budget"). The live pages (October 15, 2026) attest both verbs for budgets and scenarios but name no key. **No version of the scenario page read here names a scenario delete key.** |
| **What we ship** | On the Budget and Scenario masters' existing-lists: arrows to the row, **Ctrl+Enter** opens the alteration screen pre-filled, **Ctrl+A** saves; **Alt+D** then **Y** deletes. Neither delete is guarded (nothing points at a budget or a scenario, consistent with "without any dependency"). **CLONED:** Alt+D then Y, and Ctrl+A, on a budget. **OURS:** reaching the row from the Create screen's existing-list with arrows and Ctrl+Enter (the vendor goes through the Alter menu), and Alt+D then Y on a scenario. This supersedes the "scenario DELETE verb is OURS" note in `ScenarioMasterViewModel` and `BudgetScenarioAlterAndExcludeTests` — the verb is vendor-attested on the live page; only its keys are ours. |
| **Tests** | `ScenarioBudgetByKeysTests.A_scenario_exclusion_ticked_with_Tab_and_Space_is_stored_as_excluded`, `…A_scenario_altered_by_keys_persists_its_rename_untick_and_new_exclusion`, `…A_scenario_deleted_with_AltD_then_Y_is_gone_from_the_reloaded_book`, `…A_budget_deleted_with_AltD_then_Y_is_gone_from_the_reloaded_book` — Tab and Space to tick, real chords to commit, then a fresh `CompanyStorage` the test never saved through. Removing the shell's post-delete `_storage.Save(Company)` reddens both delete tests while every `MasterVerbsW33ResidualDeleteTests` case stays green; dropping the exclusions in `Create` / `Alter` reddens the exclusion and alter tests respectively. |

### IV-303 · **The scenario's two "Exclude … calculations" switches are vendor-attested (November 2025) and NOT built; the live pages have dropped them and the budget "Alter a Budget" section** (wave 10, track gb)

| | |
|---|---|
| **Severity** | **MEDIUM. Class A (missing capability) + GROUNDING. Area: MST. OPEN.** |
| **What TallyPrime does** | The November 3, 2025 scenario page (snapshot 20260617102932): *"Set Exclude forex gain/loss calculations to Yes, if you do not want the Unadjusted Forex Gain/Loss to reflect in the scenario."* — *"This option appears only when you have maintained more than one currency."* — and *"Set Exclude inventory tracking calculations to Yes, if you do not want the Sales/Purchase Bills Pending details to reflect in the scenario."* — *"This option appears only when one of these inventory vouchers is activated – delivery note, receipt note, rejection in or rejection out vouchers."* As read on 2026-11-02 the LIVE scenario page carries neither switch, and the live budget page carries no "Alter a Budget" heading. Silence on the live page is not a ground for removing an attested capability. |
| **What we ship** | Nothing for the two switches (they need new `scenarios` columns, and this wave's migration belongs to track gd). The census 2.10 cell does not name them; **proposed to A12 as a new 2.10 clause.** The older quotes stay in source, marked as no longer on the live page. |
| **Tests** | None — nothing is built. |

## 2AA. ADDED 2026-11-02 — WAVE 10 TRACK `gd`: CTRL+T IN ALTERATION, OPTIONAL STOCK VOUCHERS (SCHEMA v69) AND THE GATEWAY PROVISIONAL REGISTERS (census rows 5.8 / 5.7, IV-310..IV-314)

> **This track's block is IV-310..IV-314.** The section letter `2AA` is the wave plan's pre-assignment; the entry
> NUMBERS are the stable handle.
>
> **Vendor ground for the whole section** (TallyPrime), opened BY CONTENT on 2026-11-02:
> - `help.tallysolutions.com/tally-prime/accounting/accounting-entry-tally/` — **"Any voucher in TallyPrime can be
>   marked as Optional by pressing Ctrl+L (Optional) during voucher entry or in alteration mode"**, **"Once the actual
>   date of such transaction occurs you can regularise the transaction by opening it and pressing Ctrl+L"**, **"Mark
>   vouchers Post-Dated by pressing Ctrl+T (Post-Dated) button from the Button Bar."**, **"This button toggles with
>   Current."**, **"After you pass a voucher, when the DATE OF LAST ENTRY surpasses the Post-Dated voucher, it gets
>   updated automatically."**, **"All Post-dated vouchers are maintained in a Post-Dated voucher Register."**, and the
>   routes **"Gateway of Tally > Display More Reports > Exception Reports > Optional Vouchers."** / **"… > Exception
>   Reports > Post-Dated Vouchers."** (each followed by **"Press Enter on the selected period to view the Voucher
>   Register report."**).
> - `help.tallysolutions.com/tally-prime/accounting-financial-reports/day-book-tally/` — **"The Exception Reports
>   available in the Day Book in TallyPrime are of Optional Vouchers, Cancelled Vouchers, and Post-Dated Vouchers."**
>
> **What is built.** `LedgerService.SetPostDated` / `InventoryPostingService.SetPostDated` (edit-log verb
> `SetPostDated = 5`) and `InventoryPostingService.SetOptional`, each with a bounded compensating undo. Both
> alteration screens apply a Ctrl+L / Ctrl+T delta through those verbs BEFORE `Replace` (whose provisional-state
> guard is unchanged on the accounting side and NEW on the stock side), and roll the flags back newest-first on
> every failure path. `inventory_vouchers.optional` (schema **v69**, no back-fill), the store's writer and reader,
> the canonical JSON/XML member (written only when true) and the import. Ctrl+L, its checkbox and its button-bar
> badge on the stock/order entry screen. Every stock-quantity, stock-value and order/job-work/bills-pending walk
> skips an Optional stock voucher. The Optional register reads both aggregates (its "accounting only" scope note is
> struck because it became false), and both registers are on Gateway > Exception Reports (so Alt+G finds them).

### IV-310 · **Ctrl+T toggles Post-Dated / Current on a voucher opened in ALTERATION; the vendor's automatic clearing is not built** (wave 10, track gd)

| | |
|---|---|
| **Severity** | **LOW. Class B (shape) plus an unbuilt vendor half. Area: VCH.** |
| **What TallyPrime does** | Ctrl+T on the voucher screen's button bar, which *"toggles with Current"*; a post-dated voucher is *"updated automatically"* once the date of last entry passes it. The page names alteration mode for Ctrl+L, not for Ctrl+T. |
| **What we ship** | Ctrl+T works on both entry screens in alteration as well as entry; Ctrl+A applies the move through `SetPostDated` and logs it as its own verb. **OURS:** offering the toggle on an altered voucher. **NOT BUILT:** the automatic last-entry trigger — a post-dated voucher stays flagged until the operator presses Ctrl+T (its figures still count from its own date onward, `LedgerBalances.CountsAsOf`), and there is no Ctrl+T button-bar badge. |
| **Tests** | `ProvisionalVoucherFlagsRouteTests.Ctrl_T_in_accounting_alteration_marks_a_post_dated_cheque_current_off_the_reloaded_book`, `…Ctrl_T_in_stock_alteration_marks_a_post_dated_voucher_current_off_the_reloaded_book`, `VoucherPostDatedStateVerbTests.*`. Disabling either screen's SetPostDated split reddens its route test by name. |

### IV-311 · **An Optional stock/order voucher moves no stock and no stock value, and drops out of the order, job-work and bills-pending registers** (wave 10, track gd)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (ours, by extension). Area: INV.** |
| **What TallyPrime does** | *"Marking voucher as Optional will remove the accounting impact of the transactions from the books of account."* — stated for the accounting impact; *"Any voucher"* can be Optional. No page read says what an Optional stock voucher does to stock. |
| **What we ship** | The stock mirror of the accounting rule: `InventoryLedger`, `StockValuationService`, `BatchStockService`, `InventoryMovements`, `ItemCostAnalysis`, `NegativeStock`, `OrderFulfilment`, `InventoryRegisters`, `JobWorkReports`, `BillsPending` and the negative-stock detector all skip it; the Day Book and the Optional Vouchers register still list it. **OURS:** the whole stock-side reading. |
| **Tests** | `VoucherPostDatedStateVerbTests.An_optional_stock_voucher_moves_no_stock_until_it_is_regularised` (on-hand 4 → 13, and the closing value exactly 40.04 while Optional), `InventoryOptionalV69SchemaTests.Optional_and_post_dated_moves_are_read_back_off_a_fresh_store_handle_with_their_verbs`. Removing the Optional skip from `InventoryLedger.Counts` or `StockValuationService.Counts` reddens them by name. **Wave-10 review:** the other walks are pinned by `OptionalStockVoucherWalkTests` (ten facts, each reading the report the walk feeds while Optional and again after regularising); every one of the sixteen skips the branch added reddens one of them when removed, except the negative-stock detector's, which is an equivalent mutant (it only narrows candidates `InventoryLedger.Counts` re-evaluates). |

### IV-312 · **A flag move on a cancelled voucher is refused; a move to the value already held writes no log line** (wave 10, track gd)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: VCH / AUD.** |
| **What we ship** | `SetOptional` / `SetPostDated` throw on a cancelled voucher (it affects nothing whatever its flags) and are a silent no-op when the flag already holds the value. Each move appends ONE edit-log line under its own verb (`SetOptional = 4`, `SetPostDated = 5`), never an `Alter`. **OURS:** no source speaks to any of it. |
| **Tests** | `VoucherPostDatedStateVerbTests.A_cancelled_voucher_cannot_be_marked_current`, `…Setting_post_dated_to_its_current_value_appends_no_log_line`, `…Discarding_an_uncommitted_post_dated_change_restores_the_register_and_the_log`, `…Replace_refuses_a_stock_replacement_that_moves_optional_or_post_dated`. |

### IV-313 · **Gateway > Exception Reports > Optional / Post-Dated Vouchers opens the register directly on the default period** (wave 10, track gd)

| | |
|---|---|
| **Severity** | **LOW. Class B (shape). Area: RPT / NAV.** |
| **What TallyPrime does** | The Gateway route, then *"Press Enter on the selected period to view the Voucher Register report."* — a period list first. |
| **What we ship** | The two Gateway rows open the same Day-Book-shaped register the Day Book's Ctrl+J opens, over the report's default period (F2 changes it). **NOT BUILT:** the intermediate period list. **OURS:** the register's Day-Book columns (IV-73 already records the Ctrl+J side). |
| **Tests** | `ExceptionReportsViewModelTests.ExceptionReports_menu_lists_the_eight_reports_under_one_section`, `…Activating_an_exception_item_opens_that_report_proving_labels_match_routing` (two new cases), and the arrows + Enter route inside `ProvisionalVoucherFlagsRouteTests.Ctrl_L_marks_a_stock_voucher_optional_and_Ctrl_L_in_alteration_regularises_it_off_the_reloaded_book`, which also asserts the register's CSV bytes. Deleting the `"Optional Vouchers"` dispatch arm reddens both by name. |

### IV-314 · **Residuals of the Optional stock voucher: no scenario view, no Alt+F8, and the Material picker still offers an Optional order** (wave 10, track gd)

| | |
|---|---|
| **Severity** | **LOW. Unbuilt vendor halves plus one ours. Area: INV / RPT.** |
| **What TallyPrime does** | *"Use Scenarios to see the effect of Optional voucher entries on reports and statements."* and *"Press Alt+F8 (Incl Post-Dated) to include the values for post-dated transactions in the report."* |
| **What we ship** | **NOT BUILT:** no scenario includes an Optional STOCK voucher (the stock walks take no scenario), and no report offers Alt+F8. **OURS, recorded rather than fixed:** the Material In / Material Out entry's order picker (`MaterialMovementEntryViewModel`) still offers an Optional Job Work order; a material voucher linked to it posts, but `JobWorkReports` skips the order, so its fulfilment is not reported until the order is regularised. |
| **Tests** | None — these are the open halves. |

## 2Z. ADDED 2026-11-02 — WAVE 10 TRACK `gc`: F6 AGEING CRITERIA (OPERATOR-SET WINDOWS) AND THE CONDENSED P&L (census rows 11.13 and 11.2, advancing 11.9 / T2-24, IV-305..IV-309)

> **This track's block is IV-305..IV-309; it takes all five.** The section letter `2Z` is the wave plan's
> pre-assignment. **This section SUPERSEDES** the "no criteria step" sentence of IV-285 and the "NOT BUILT:
> operator-set windows" sentence of IV-286; both are left as written above so the history reads.
>
> **Vendor ground** (TallyPrime), each opened BY CONTENT on 2026-11-02:
> - `help.tallysolutions.com/manage-receivables-outstanding-tally/` — **"Press F6 (Ageing Method) to configure the
>   report view as per ageing by bill dates or by due dates and set the ageing windows."** The page does not say
>   how the windows are entered.
> - `help.tallysolutions.com/tally-prime/analysis-verification/outstandings-tally/` — **"Select the appropriate
>   Ageing Methods from Ageing by Bill Date or Ageing by Due Date and press Enter."** then **"Specify the required
>   ageing criteria and press Enter."** The page does not name a From / To shape.
> - `help.tallysolutions.com/stock-ageing-analysis-report-tally/` — **"Enter the From and To days."** (the F6 step of
>   Stock Ageing Analysis; borrowed for the outstandings views, IV-306).
> - `help.tallysolutions.com/working-with-reports/` — **"Press Alt+F1 or Alt+F5 (Detailed/Condensed) to view the next
>   level of details for all line entries"**.
> - `help.tallysolutions.com/profit-and-loss-statement-tally/` — **"Indirect Expenses will be deducted from the Gross
>   Profit to show the Nett Profit."** and, of the vertical form, that **"the groups now appear under Trading Account
>   and Income Statements"**.

### IV-305 · **F6 is now basis THEN criteria: Enter on a basis opens the ageing criteria, and Enter there applies both** (wave 10, track gc)

| | |
|---|---|
| **Severity** | **LOW. Class B (shape). Area: RPT / NAV.** |
| **What TallyPrime does** | F6, choose the basis, Enter, then *"Specify the required ageing criteria and press Enter."* |
| **What we ship** | Enter on the F6 picker pops it and pushes the *Ageing Criteria — F6* page column (`Screen.AgeingCriteria`, the Ctrl+B Basis of Values shape) over the live report. Nothing re-projects until the criteria are accepted with Enter, Ctrl+A or the Accept button; Esc pops the column and leaves both basis and windows as they were. The caret starts in period 1's From box. The operator's windows go into the ONE engine call (`Outstandings.Build(..., ageingPeriods)`), which buckets both summaries and is the only source of the per-bill *Ageing* cell's label (`OutstandingsReport.Windows`), on Bills Receivable / Payable and on Overdue Receivables / Payables (via `OverdueBills.Build`). When the windows are the operator's, the Bills Receivable / Payable footnote adds "The ageing windows were set on F6 (ageing criteria)." **OURS:** that footnote sentence. |
| **Tests** | `AgeingCriteriaTests.F6_then_typed_windows_and_Enter_re_age_bills_receivable_by_keyboard`, `…A_refused_set_stays_on_the_criteria_with_the_reason_and_Escape_leaves_the_report_unchanged`, `…Ctrl_A_accepts_the_criteria_and_a_second_F6_reseeds_with_the_windows_in_force`, the four `AgeingMethodAndTypeOfBillsTests.F6_opens_the_ageing_method_picker_and_Enter_on_bill_date_re_ages_the_report` cases (now pressing Enter on the criteria). Mutations: disabling the focus-on-open reddens the three keyboard tests; removing the bare-Enter arm reddens six by name; the engine ignoring the periods reddens seven. |

### IV-306 · **The criteria are six From / To day rows; blank rows are ignored** (wave 10, track gc)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours, borrowed shape). Area: RPT.** |
| **What TallyPrime does** | The outstandings pages do not describe the criteria's fields. Stock Ageing Analysis's own F6 says *"Enter the From and To days."* |
| **What we ship** | Six numbered rows of From / To whole-day boxes, seeded with the windows in force (or the basis's defaults: 0-30/31-60/61-90/91+ by bill date, 1-30/31-60/61-90/91+ by due date). Blank rows are skipped; a non-number is refused with the row named. **OURS:** the From / To shape (borrowed from the stock-ageing page), the six-row cap, and the labels (`"16-60 days"`, `"61+ days"`). |
| **Tests** | `AgeingCriteriaTests.F6_then_typed_windows_and_Enter_re_age_bills_receivable_by_keyboard` (types 15 and 16 into the realised boxes; buckets `Not due`/`1-15`/`16-60`/`61-90`/`91+` read back to the paisa). |

### IV-307 · **Window rules: contiguous from day 1 (due) or day 0 (bill), only the last open, an "Over N days" tail when it is closed, and Not due stays fixed** (wave 10, track gc)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: RPT.** |
| **What TallyPrime does** | Not stated on any page read. |
| **What we ship** | `Outstandings.TryWindowsFor` refuses: no periods; a first period not starting at 1 (by due date) or 0 (by bill date); a gap or overlap (each period starts the day after the previous one ends); To below From; To above 36,500; an open To before the last row. When the last period is closed, `"Over N days"` is appended so no pending amount drops out of the summary. By due date the `Not due` window (0 or fewer days past due) is always first and is not an operator period. Periods equal to the basis's defaults return the basis's own window list, so an unchanged accept is byte-identical to never opening the criteria. A refused set changes nothing on the report; the refusal names the rule (`"Period 1 must start from day 1 …"`, `"Period 2 must start from day 16, the day after period 1 ends."`). **A basis switch never carries operator windows across.** Because a due-date set must start at day 1 and a bill-date set at day 0, no set is valid on both bases. So choosing the other basis on the F6 picker opens the criteria seeded with that basis's own default periods. The windows in force stay on the report until the criteria are accepted, and Esc keeps them. Reopening F6 on the SAME basis reseeds with the windows in force. **OURS:** all of it. |
| **Tests** | `AgeingWindowsTests.Refused_periods_name_the_rule_and_the_engine_refuses_them_too` (eight cases), `…The_default_periods_give_the_basis_own_windows_byte_for_byte`, `…Custom_bill_date_windows_append_an_open_tail_and_lose_no_pending`, `AgeingCriteriaTests.Refused_windows_leave_the_report_exactly_as_it_was`, the keyboard `…The_drawn_refusal_for_a_due_date_period_1_from_0_reads_from_day_1` and `…A_basis_switch_on_F6_seeds_the_new_basis_defaults_and_keeps_the_report_until_accepted`, plus the reloaded-book figures `AgeingCriteriaTests.Bills_receivable_custom_windows_bucket_and_label_every_bill_under_both_bases_off_the_reloaded_book`, `…Bills_payable_…`, `…Overdue_views_take_the_same_custom_windows_under_both_bases_off_the_reloaded_book`, and the egress `…Bills_receivable_csv_and_pdf_carry_the_custom_windows_under_both_bases`, `…Overdue_receivables_csv_and_pdf_carry_the_custom_windows_under_both_bases`. |

### IV-308 · **The ageing windows live on the report viewer only: not saved with an Alt+K view, not stored in the book** (wave 10, track gc)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: RPT.** |
| **What TallyPrime does** | Not stated on any page read. |
| **What we ship** | The operator's windows sit beside the basis on the report viewer. They follow the viewer across the four F6 views, are dropped when it moves to a kind without F6, and are lost when the report closes. They are not captured by Alt+K saved views and not persisted (no schema this wave). **OURS.** |
| **Tests** | None beyond reseeding within one viewer (`AgeingCriteriaTests.Ctrl_A_accepts_the_criteria_and_a_second_F6_reseeds_with_the_windows_in_force`). |

### IV-309 · **The condensed (Alt+F1) Profit & Loss rolls up to PRIMARY groups, and a group row does not drill** (wave 10, track gc)

| | |
|---|---|
| **Severity** | **LOW. Class B (shape) / C. Area: RPT.** |
| **What TallyPrime does** | *"Press Alt+F1 or Alt+F5 (Detailed/Condensed) to view the next level of details for all line entries"*; the P&L page names groups (*"Indirect Expenses will be deducted from the Gross Profit"*). |
| **What we ship** | `ProfitAndLossLine` carries its ledger's primary group (`GroupName`, `GroupId`). The condensed view shows one row per primary group under each side (Sales Accounts, Direct Incomes, Indirect Incomes / Purchase Accounts, Direct Expenses, Indirect Expenses, ...) in first-posted ledger order, with the side total and Net Profit / Loss unchanged. A ledger under a user sub-group (e.g. *Office Expenses* under Indirect Expenses) rolls into the primary group. Before this wave each side collapsed to a single "Income" / "Expenses" row. **OURS:** rolling to the primary rather than the immediate group (the detailed view is ledgers, not the next sub-group level); the row order; a condensed group row is not drillable (Enter does nothing), as on the condensed Balance Sheet. **NOT BUILT:** the vertical P&L form (census 11.2's other clause). |
| **Tests** | `ProfitAndLossCondensedTests.Condensed_view_rolls_each_side_up_to_its_primary_groups_off_the_reloaded_book`, `…Condensed_csv_and_pdf_carry_one_row_per_primary_group`, `…Alt_F1_on_the_profit_and_loss_toggles_the_primary_group_view_by_keyboard`. Mutations: keying on the section header again (N1) and keying on the immediate group (N2) each redden all three by name. |

## 2AB. ADDED 2026-11-22 — WAVE 12 TRACK `ha`: THE LEDGER MASTER CAPTURES THE SALES/PURCHASE GST BLOCK, AND THE EXEMPT SERVICE LEG IN 3.1(c) (census rows 6.4 / 6.12, IV-254 no-block half, IV-279, IV-315..IV-319)

> **This track's block is IV-315..IV-319 and it takes all five.** The section letter `2AB` is the wave plan's
> pre-assignment (the w11 `ha` block was never used). No schema change: `ledgers` already persists the block.
>
> **Sources opened BY CONTENT on 2026-11-22 (R7, ruling 14):**
> - `help.tallysolutions.com/india-gst-manage-hsn-code-sac-and-tax-rates-tally/` ("How to Manage HSN Codes/SAC and
>   Tax Rates in TallyPrime"): "There are different places in TallyPrime where you can define the GST rate and
>   HSN/SAC details", listing "Ledger (sales/purchase)" and "Ledger Group"; the order "Ledger → Group → Stock Item →
>   Stock Group → Company"; "The same explanation is true for even HSN/SAC details."; "Create two sales ledgers and
>   set GST rate as 5% and 12% respectively". The page names none of the ledger screen's field captions.
> - `help.tallysolutions.com/set-up-gst-rate-hsn-sac-details/` ("How to Set Up GST Rate and HSN/SAC Details in
>   TallyPrime"): "In the master creation or alteration screen, set GST applicability to Applicable"; HSN/SAC Details
>   offers "As per Company/Group", "Specify Details Here" (HSN/SAC and Description), "Use GST Classification" and
>   "Specify in Voucher"; GST Rate Details offers the same plus "Slab-Based Tax Rate", with Taxability Type under
>   Specify Details Here. The page does not say a ledger inherits when nothing is set on it.
> - `help.tallysolutions.com/set-up-service-ledgers-for-gst/` ("How to Set Up Service Ledgers for GST in
>   TallyPrime"): set "GST applicability" to "Applicable", specify the "SAC and GST Rate details", and choose
>   "Services" as the "Type of Supply". The page as fetched does not state a default for Type of Supply.
> - No vendor page speaks to the return arithmetic of an exempt service leg; IV-317 is grounded in the returns' own
>   structure (GSTR-9 Table 5 = Σ GSTR-3B 3.1(c); GSTR-9C 5R = books − returns), as IV-297 / IV-298 were.

### IV-315 · The Ledger master captures the sales/purchase ledger's GST block — closes the no-block half of IV-254 (census 6.4)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C → cloned. Area: GST (census 6.4).** Filed returns, a government-portal document and the printed invoice. |
| **What TallyPrime does** | The sales/purchase ledger is a carrier of "GST rate and HSN/SAC details"; on the master the operator sets GST applicability to Applicable and specifies the SAC and rate, with Type of Supply Services for a service ledger (vendor quotes above). |
| **What we ship** | `LedgerMasterViewModel.SalesPurchaseGst` is the shared `MasterGstBlockEditor` (the same editor the Group, Stock Group and company screens host, so the four fields validate by one rule). A *GST Details (sales / purchase ledger)* block on the Ledger master carries **GST Applicable** (check box), **HSN/SAC**, **Taxability**, **GST Rate %** and **Type of Supply**. It is written to `Ledger.SalesPurchaseGst` through the shared create/alter mapping under the hidden-sub-form rule, loaded on alteration, and cleared for the next ledger after a create. Every field is reached from the keyboard: Space ticks the box; Tab goes HSN/SAC → Taxability → Rate → Type of Supply; Enter, an arrow key and Enter pick in a picker; Ctrl+A saves. **The predicate was not widened:** `Gstr1.ServiceLegs`, `EInvoiceJson` and the print projector still key on the ledger HAVING a block. A ledger keyed with GST Applicable, Services and no SAC or rate becomes a service leg, and the existing walk (`HsnSacOf(company, null, ledger)`, IV-295) supplies the group's SAC while the rate walk falls through the rate-less block to the group's 18%. Measured before (origin/main 33ade75, the wave-10 reviewer's probe recorded in IV-295): Table 12 no row, Table 17 0 against Table 4, INV-01 `HsnCd ""`, print refused. After, on a book made by keys and reopened through a fresh `CompanyStorage` (₹12,345.67 @ 18%): Table 12 998311 / 1,234,567 / 111,111 / 111,111 paisa, Table 17 = Table 4 head by head, INV-01 `HsnCd 998311` `IsServc Y`, PDF `(998311) Tj`. **Carried on alteration:** reverse charge, GTA forward charge, the RCM category, Compensation-Cess, RSP valuation and §17(5) eligibility are not on this screen; an alteration copies them from the stored block onto the new one (`MergeSalesPurchaseGst`), so editing the SAC never strips them. Unticking GST Applicable writes null. |
| **Tests** | `LedgerMasterGstBlockServiceLegTests` (Desktop; realised `MainWindow`, real key tunnel, book reopened through a fresh `CompanyStorage`): `A_service_ledger_keyed_with_no_sac_files_its_groups_sac_on_every_reloaded_document`, `Altering_the_sac_on_the_master_keeps_reverse_charge_and_itc_fields_the_screen_does_not_show`, `The_block_is_absent_on_a_party_ledger_and_a_malformed_sac_refuses_the_save`. Mutations, each reverted at once: **H1** (the guarded write removed, main's behaviour) reddens the artefact test at the premise read-back ("wrote no GST block"), the exempt test (null block) and the alteration test (SAC 998211 kept); **H3** (`ReverseChargeApplicable` no longer carried) reddens the alteration test; **H4** (`ShowSalesPurchaseGst` admits a party group) reddens the scope test; **H5** (the `TryBuild` refusal ignored) reddens the scope test (the ledger with a five-digit SAC was saved). **Reach from the top of the form:** `LedgerMasterGstBlockTabReachTests.Tab_from_the_alias_box_reaches_the_gst_block_and_walks_its_fields_in_screen_order` Tabs from the alias box (bounded, 120 stops) to GST Applicable, then through the four fields in screen order. **H8** (`IsTabStop="False"` on the check box) reddens it ("120 Tabs from the alias box never reached 'GST Applicable'") while the four tests above stay green, because they focus the box directly. |

### IV-316 · What is OURS on the ledger's GST block: blank means "As per Company/Group", the scope, and the default supply type

| | |
|---|---|
| **Severity** | **LOW. Class B (shape). Area: GST / masters.** |
| **What we ship** | **OURS.** (1) A BLANK HSN/SAC or rate box stands for the vendor's "As per Company/Group": the walk falls through a block that declares neither. The vendor's explicit choice list is not built, nor the HSN/SAC *Description*, "Use GST Classification", "Specify in Voucher" or "Slab-Based Tax Rate"; storage has no column for any of them, so each would be a schema change. (2) The block is offered on every income or expense ledger (`ClassificationRules.IsProfitAndLossGroup`, so Sales/Purchase Accounts, Direct/Indirect Incomes/Expenses and their sub-groups) while GST is on, never on a party, bank or tax ledger. The vendor's pages name sales/purchase and service ledgers; the exact scope is ours. (3) Type of Supply opens at **Goods** (the shared editor's default). The vendor's service-ledger page as fetched states no default, so the operator picks Services; a Goods block makes `VoucherEntryViewModel` treat the ledger as an item-invoice ledger, as before. (4) The caption reads *GST Applicable* (the vendor writes "GST applicability … Applicable"). (5) 🔴 **Measured and fixed (continuation builder, 2026-11-23): a blank rate carries the taxability with it.** A ledger block always declares a taxability, and the editor defaults it to Taxable. Before: a ledger keyed GST Applicable + Services with HSN/SAC and rate blank, under Sales Accounts declaring Exempt / 999293, posted no tax (the rate walk resolved Exempt), but `Gstr1.IsNonTaxableServiceLedger` read only the ledger's own "Taxable". The sale was filed nowhere. A probe book measured GSTR-1 exempt 0, no Table 12 row, 3.1(a) 0, 3.1(c) 0, GSTR-9C 5R 123,457 paisa. After: the predicate takes the company and voucher. For a Taxable block with no rate of its own it asks `GstService.ResolveRate(null, ledger, voucher.Date)`, the walk the posting path used. An unresolved walk stays taxable (ER-5). Every caller shares the one predicate: GSTR-1's two branches, GSTR-3B 3.1(c), INV-01's two leg splits and the print's two checks. 🔴 **Corrected by the fixer (2026-11-23, wave-12 review R2):** that sentence was not true when written. `GstReportSupport.OutwardSupplyValue` (composition turnover, so CMP-08, GSTR-4 and the composition tax) still read the block's own `IsTaxable` on an as-voucher leg, and its `LineIsTaxable` read the item's block, else the first ledger block on the voucher. Review probe P2 measured a composition Trader taxing a ₹1,234.57 sale through a rate-less Taxable ledger under an Exempt group (base 1,234.57, CGST 6.18). The as-voucher leg now asks `Gstr1.IsNonTaxableServiceLedger` (a leg with no block is still "not classified", per composition finding #1), and the item line asks `GstReportSupport.IsNonTaxableStockLine` against `BucketingValueLedger`, the walk the posting path rates the line with. A behaviour change on existing books, and the intended one: an item line whose walk lands on an Exempt rung (for example a Ledger-first book whose sales ledger declares Exempt over a taxable item) now leaves the composition taxable base, where the item-first read had counted it. Ours: the vendor's "As per Company/Group" is an explicit choice, and here it is a blank box. Also ours, and recorded as the thirteenth `ResolveRate` site in `OneRuleDriftLockTests.ResolveRateHasExactlyTheFourteenKnownCallSites` (renamed by wave 17 track mc, which added the fourteenth, IV-519): the taxability is resolved from today's masters at the voucher's date. If the group's taxability is altered later, an old sale moves between return buckets. `IsNonTaxableStockLine` already carries the same exposure for stock lines. (6) 🔴 **Measured by the wave-12 review (R1, probe P3) and fixed by the fixer (2026-11-23): a block that declares nothing does not win the detail walk.** Ticking GST Applicable and leaving every field at its default writes a Taxable block with no HSN/SAC, rate, cess or reverse charge. Under the Ledger-first order it was the first rung of `GstService.ResolveDetailBlock`, so `ResolveCess` keyed the dated Compensation-Cess master on that block's HSN (none): an item invoice of a 24022090 item (dated cess 5%) through the ticked ledger posted no cess, while the same invoice through an unticked ledger posted it. Reverse charge a stock item declares (`RcmService.BuildReverseCharge` with an item) was masked the same way; the voucher screen passes no item to that builder, so that half is engine-reachable only. Now a LEDGER block that declares nothing (`LedgerBlockDeclaresNothing`: Taxable, no HSN/SAC, no rate, no cess, no reverse-charge flag, GTA flag or category) is passed over, as the rate walk already passes it, and the next declaring rung wins. Ours, and deliberately narrow: only the ledger rung (a stock item's rate-less block stays a declaration, pinned by `GstWinningBlockTests`), and a ledger block that declares a RATE but no HSN still wins and still keys the cess on its own (absent) HSN. See IV-319 for both residuals. |
| **Tests** | `LedgerMasterGstBlockServiceLegTests.The_block_is_absent_on_a_party_ledger_and_a_malformed_sac_refuses_the_save` (scope); the artefact test exercises (1). For (5), `AsPerGroupTaxabilityServiceLegReloadTests` (Persistence; reloaded book; GSTR-1 / 3B / 9 / 9C JSON bytes): `A_rate_less_taxable_ledger_under_an_exempt_group_is_filed_as_exempt_in_every_return` (GSTR-1 exempt = Table 12 999293 = 3.1(c) = Table 5 = 123,457; 5R 0) and the ER-5 control `A_rate_less_taxable_ledger_with_no_rate_anywhere_is_not_an_exemption`. **H9** (a Taxable block with no rate returns false again) reddens the first (expected 123,457, actual 0). **H10** (the `IsUnresolved` guard dropped) reddens the control (expected 0, actual 123,457). For the correction to (5): `AsPerGroupLedgerBlockReloadTests` (Persistence; reloaded book; CMP-08 JSON bytes) `A_composition_trader_does_not_tax_an_as_voucher_sale_the_group_declares_exempt` and `…an_item_sale_the_group_declares_exempt` (Exempt group: base 0, CGST 0; unresolved control: base 123,457, CGST 618). **F-M2** (the as-voucher leg reads `SalesPurchaseGst?.IsTaxable` again) reddens the as-voucher Exempt case (expected 0, actual 123,457); **F-M3** (`LineIsTaxable` reads the item block, else the first ledger block, again) reddens the item Exempt case (expected 0, actual 123,457). For (6): `LedgerMasterAsPerGroupBlockCessTests.An_item_invoice_through_a_ticked_default_sales_ledger_carries_the_items_dated_cess` (Desktop; ledger ticked by Space and created by Ctrl+A on the realised master, item invoice by Ctrl+H and Ctrl+A, book reopened through a fresh `CompanyStorage`: 7 Nos @ ₹1,234.57, cess ₹432.10 on each of the ticked and the unticked control invoice, GSTR-1 Table 12 24022090 `csamt` 86,420 paisa), and `AsPerGroupLedgerBlockReloadTests.Reverse_charge_an_item_declares_survives_a_ticked_default_purchase_ledger` (₹12,345.67 @ 18%, 3.1(d) CGST/SGST 111,111 paisa each, ticked and unticked) and `…The_skip_neither_charges_cess_on_an_exempt_item_nor_unseats_a_ledger_block_that_declares`. **F-M1** (the ledger-rung skip removed) reddens the Desktop test (no cess line on the ticked invoice), the RCM theory's ticked case (reverse charge masked) and the gate test (expected 500, actual null). |

### IV-317 · An exempt SERVICE leg reaches GSTR-3B 3.1(c), and so GSTR-9 Table 5 — closes the residual IV-298 recorded (census 6.12)

| | |
|---|---|
| **Severity** | **HIGH. Class C (ours). Area: GST (census 6.12).** Two filed returns disagreed by the whole exempt service turnover. |
| **What the sources say** | No vendor page speaks. The returns' structure does: GSTR-9 Table 5 is Σ 3B 3.1(c), and 9C 5R is books − returns. |
| **What we ship** | **OURS.** `Gstr3b.ExemptValueOf` read stock lines only. For a document with NO stock lines it now adds each exempt service leg by GSTR-1's own two definitions (`Gstr1.ServiceLegs`, `Gstr1.IsNonTaxableServiceLedger`), whether or not the document also posted tax. GSTR-1 counts such a leg in exactly those two branches. The same function serves the voucher sweep and the linked-note walk (IV-298), so an exempt service credit note nets too. Measured before (origin/main 33ade75): a mixed service invoice (₹7,500.01 @ 18% + exempt ₹1,234.57) filed 3.1(c) 0 against GSTR-1 exempt 1,234.57; the wave-10 reviewer's linked shape (exempt sale 1,234.57, linked credit note 400.01) filed GSTR-1 834.56 against 3.1(c) and Table 5 0, so 5R read 834.56. After: 3.1(c) = GSTR-1 exempt = Table 5 on both, and 5R 0. **Unchanged:** a TAXABLE service ledger posted with no tax legs stays out of both returns' exempt bucket (the `IsTaxable:false` gate is GSTR-1's and is not widened). Its 5R gap, from a mis-posted sale, is pre-existing and not ours to close here. |
| **Tests** | `ExemptServiceLegReturnsReloadTests` (Persistence; reloaded book; GSTR-1 / 3B / 9 / 9C JSON bytes): `A_mixed_service_invoice_files_its_exempt_leg_in_3_1_c_and_table_5`, `An_exempt_service_sale_and_its_linked_credit_note_net_in_3_1_c_as_in_gstr1`, `A_taxable_service_ledger_posted_with_no_tax_is_not_exempt_in_either_return`; and `LedgerMasterGstBlockServiceLegTests.An_exempt_service_ledger_keyed_on_the_master_reaches_3_1_c_and_table_5_so_9c_5r_is_zero` (a ledger keyed Exempt / 999293 on the master, sold for ₹1,234.57 by Ctrl+A, reopened). **H2** (the new loop's predicate made false) reddens the mixed and linked tests (expected 123,457 / 83,456, actual 0) and the Desktop exempt test (expected 123,457, actual 0); **H6** (the loop counts every service leg) reddens the mixed test (actual 873,458) and the control (actual 234,567). |

### IV-318 · The job-work challan's company-rung HSN is pinned — closes IV-279's "inherited case is not tested"

| | |
|---|---|
| **Severity** | **LOW. Test coverage of a vendor-attested walk. Area: PRN / GST.** |
| **What we ship** | No code change. IV-299 pinned the stock-group rung; this pins the company rung: the item and its stock group declare no HSN, the company declares 741220, and the challan reached by the real Ctrl+A and reopened through a fresh `CompanyStorage` draws `(741220) Tj`. Control: an item declaring its own HSN (741299) prints it and not the company's. |
| **Tests** | `JobWorkChallanCompanyHsnTests.A_material_out_of_an_item_and_stock_group_with_no_hsn_prints_the_companys_hsn_on_the_reloaded_challan`, `…The_items_own_hsn_still_wins_over_the_companys_on_the_reloaded_challan`. **H7** (the Company arm of `GstService.ResolveDocumentHsnSac` returns null) reddens the first. |

### IV-319 · What this track did NOT do

| | |
|---|---|
| **What we ship** | **Not built:** the vendor's F12 "Enable Reverse Charge calculation" / "Applicable for Reverse Charge" on the ledger (the flags are carried, not capturable here); §17(5) eligibility capture on the ledger; the "Include in Assessable Value calculation" field. **Not tested by keys:** a purchase/expense ledger's block feeding the inward side (the same mapping writes it; only the outward artefacts were measured). **Not widened:** `Gstr1.ServiceLegs`' block predicate. With the block captured, the existing walk serves GSTR-1, INV-01 and the print. `VoucherPrintProjector.cs` is not touched. `Gstr1.cs`, `GstReportSupport.cs` and `EInvoiceJson.cs` change only where they call `IsNonTaxableServiceLedger`, which now takes the company and voucher (IV-316 (5)). **Not measured by keys:** the IV-316 (5) shape keyed on the master. The Persistence test builds the exact block the screen writes (Taxable, no SAC, no rate, Services). The Desktop artefact test proves the screen writes that block. Row 6.12's O1-O4 (vendor drill-down, F5 Summary View, Registration Period View, rate cell) are untouched. 🔴 **Fixer, 2026-11-23 — three residuals.** (a) **The no-block half of IV-254 still reproduces in the screen's DEFAULT state** (review probe P1, re-run on the fixed tree): a service ledger created on the master WITHOUT ticking GST Applicable, under Sales Accounts declaring 998311 / 18%, is taxed by the rate walk (CGST 1,111.11 + SGST 1,111.11 on ₹12,345.67), yet on the reloaded book GSTR-1 files no Table 12 row, GSTR-9 Table 17 is empty against Table 4 CGST 111,111 paisa, INV-01 files `HsnCd ""` with `IsServc "N"`, and the invoice print is refused. The vendor pages opened by content 2026-11-23 (`set-up-gst-rate-hsn-sac-details/`, `set-up-service-ledgers-for-gst/`) tell the operator to "Set GST applicability to Applicable" and state no default, so defaulting the box on is not grounded, and widening every no-block reader (or stopping the walk from taxing a ledger whose box is off) is not a small change. Left open. (b) A ledger block that declares a rate but no HSN still keys the dated cess on its own absent HSN (the vendor treats rate details as one unit, while assumption A-QA says cess walks independently: a decision, not a fix). (c) A stock item's Taxable block with nothing declared still wins the detail walk under the Stock-Item-first order and so can mask a ledger's reverse charge; pre-existing and pinned by `GstWinningBlockTests`. |

## 2AC. ADDED 2026-11-19 — WAVE 11 TRACK `hb`: WHICH NOTE A SUPPLIER'S CREDIT NOTE IS, AND WHERE AN OUTWARD DEBIT NOTE'S VALUE POSTS (census row 6.12, T2-164 / T2-165 / T2-168, IV-320..IV-324)

> **This track's block is IV-320..IV-324.** The section letter `2AC` is the wave plan's pre-assignment. This section
> takes **IV-320..IV-324** (IV-324 was added by the fix pass for the legacy outward debit note). Row 6.12 does NOT close: O1-O4 (the vendor drill-down, F5 Summary View,
> Registration Period View, the rate cell) are untouched.
>
> **Sources opened BY CONTENT on 2026-11-19 (R7, ruling 14):**
> - `help.tallysolutions.com/increase-in-sale-value/` ("Record Increase in Sale Value in TallyPrime", updated
>   4 Nov 2026): a Debit Note in item-invoice mode, **"Party A/c Name: Select the party to whom the goods were
>   originally sold."**, the original invoice number and date, and **"Select the Sales ledger."**
> - `help.tallysolutions.com/tally-prime/gst-purchase/record-a-debit-note-under-gst/` (updated 23 Jan 2026): purchase
>   returns are recorded **"using a Debit Note"**, and the operator enters **"the credit note number provided by the
>   supplier for the sales return"**.
> - `help.tallysolutions.com/tally-prime/gst-regular-sales/sales-return-using-credit-note/` (updated 13 Jul 2026): a
>   sales return is a Credit Note in item-invoice mode that links "the sales transaction" and selects "the sales ledger".
> - CGST Act §34(1) and §34(3) at
>   `taxinformation.cbic.gov.in/content/html/tax_repository/gst/acts/2017_CGST_act/active/chapter7/section34_v1.00.html`:
>   both notes are issued by **"the registered person, who has supplied such goods or services or both"**.
> - The planner's guessed vendor URL `.../india-gst-credit-note-debit-note-tally/` is still a 404 and is not cited.

### IV-320 · A Credit Note is offered SALES originals only; the supplier's credit note is keyed as a Debit Note (T2-164)

| | |
|---|---|
| **Severity** | **LOW-MEDIUM before the fix (a document filed on the wrong side). Class B (vendor shape) with an OURS refusal. Area: ENT / GST (census 6.12, `T2-164`).** |
| **What the sources say** | §34(1): a credit note is issued by the person who supplied, so on our Credit Note voucher that is us and the original is our sale. The vendor records a supplier's credit note on a purchase with a **Debit Note** (purchase return), entering the supplier's credit-note number, and a sales return with a Credit Note against "the sales transaction". |
| **What we ship** | `VoucherEntryViewModel.BuildSection34Pickers` offers an original through `IsOfferableSection34Original`: a Sales invoice to either note, a Purchase invoice to a **Debit Note only**. A credit note keyed against a purchase used to post a sales-return shape (Sales Returns Dr, Output CGST/SGST Dr, stock IN) against the supplier, file a GSTR-1 `cdnr` row naming the supplier, and reduce 3.1(a). The vendor's shape for the same document (Debit Note, Purchase Returns, Input reversed) is pinned on a reloaded book: Input CGST/SGST Cr 11.25/11.25, Purchase Returns Cr 125.01, no `cdnr` row, 3.1(a) the sale alone, 4(A)(5) net 11.25. **The note's head was NOT switched to Input** on a Credit Note: the Credit Note's stock direction (inward) and value side (debit) come from `VoucherEffects`, so Input tax on that voucher could not balance; the vendor shape avoids the question. |
| **What is OURS** | **The refusal for a note posted before this wave.** A credit note whose link already names a purchase re-opens for alteration with that purchase on the panel (the rehydrate puts the one legacy original back into the picker rather than falling to the consolidated branch, which would silently re-link it), and **Accept is refused** with `VoucherEntryViewModel.CreditNoteOnPurchaseRefusal`, naming the remedy (cancel it, key a Debit Note). The wording is ours. Such a legacy note's returns are unchanged (IV-253's Output-leg clause still keeps it outward). **Not built:** a migration of legacy notes; the engine (`CreditDebitNoteService`, import) still accepts the pair. |
| **Tests** | `Section34NoteDirectionW11Tests.A_credit_note_is_offered_only_sales_originals_and_a_debit_note_both` (realised ComboBox items); `…The_suppliers_credit_note_keyed_as_a_debit_note_is_inward_on_the_reloaded_book`; `…A_pre_wave_11_credit_note_on_a_purchase_is_refused_on_alteration_and_keeps_its_link`. Mutations: **H1** (filter back to Sales-or-Purchase) reddens the picker test; **H2** (refusal removed) and **H3** (legacy insertion removed) each redden the alteration test. `PurchaseLinkedCreditNoteEntryReloadTests` could no longer key its fixture through the picker, so it now builds the pre-wave-11 book (keyed against the sale, link re-pointed at the purchase with the same id); its assertions are unchanged. |

### IV-321 · An outward §34 debit note's VALUE posts to a Sales ledger (T2-165)

| | |
|---|---|
| **Severity** | **MEDIUM before the fix (wrong figure on a filed reconciliation: GSTR-9C 5R = −value). Class A (vendor shape). Area: ENT / GST (census 4.7/4.8, 6.12, `T2-165`).** |
| **What the sources say** | The vendor's increase-in-sale-value Debit Note selects the original customer and **"Select the Sales ledger."** |
| **What we ship** | `VoucherEntryViewModel.ValueLegIsPurchaseFamily` is `IsPurchaseSideInvoice && !IsOutwardSection34DebitNote`, and `IsStockLegLedger` draws the picker from it, so an outward note (§34 on and linked to a Sale, or consolidated to a Sundry Debtors party, IV-278's rule) offers Sales Accounts ledgers and its caption reads **"Sales"**. `RefreshValueLedgerFamily` rebuilds the picker when the §34 tick, the original, or the party moves the family, keeping a still-valid selection. The engine's item pairing (`VoucherValidator.EnsureItemInvoiceValid`) accepts a **Debit Note** whose stock is backed by EITHER family alone, because the §34 link is registered after the voucher posts and so cannot be read there; every note that footed before still foots. Reloaded book (sale 6 × 41.67, note 3 × 41.67): Sales Cr 125.01, Output CGST/SGST Cr 11.25/11.25, customer Dr 147.51, 3.1(a) 375.03 / CGST 33.75, one GSTR-1 `cdnr` Debit row of 125.01, **9C 5R 0**. |
| **What is OURS** | Accepting either family on a Debit Note in the engine (the screen restricts by direction; an import could post a supplier note against Sales). An outward debit note POSTED BEFORE this wave with its value on Purchase Returns re-opens with its own ledger carried (IV-324; the earlier text here predicted a refusal, which the fix pass measured and removed). **Not changed:** the note still moves quantity outward; the vendor's steps say "Do not specify Quantity and Rate" for a value-only revision, which this screen's item line cannot express. |
| **Tests** | `Section34NoteDirectionW11Tests.An_outward_debit_note_linked_to_a_sale_posts_its_value_to_sales_and_9c_5r_is_zero`; `…A_consolidated_debit_note_moves_to_the_sales_family_when_the_debtor_is_chosen`. Mutations: **H4** (`ValueLegIsPurchaseFamily` back to `IsPurchaseSideInvoice`) reddens both; **H5** (the validator's sales-family arm removed) reddens both plus the three customer tests in `Section34OutwardDebitNoteTests` (the engine refuses the pairing); **H6** (the party handler's refresh removed) reddens the consolidated test. |

### IV-322 · A zero-tax note classifies by its ORIGINAL; the "positive test" was not adopted (T2-168)

| | |
|---|---|
| **Severity** | **LOW. Class C. Area: GST (census 6.12, `T2-168`).** No money moves. |
| **What the sources say** | §34 puts both notes on the person who supplied, so the side is the original's (IV-253). |
| **What we ship** | `GstReportSupport.IsInwardLinkedCreditDebitNote` is **unchanged**. T2-168 recorded that a zero-tax Credit Note against a purchase was dropped from `cdnr` while its TAXED twin (Output legs) was listed. After IV-320 neither shape can be keyed on the screen: the supplier's note is a Debit Note, inward whatever its tax. **That is the only sense in which the inconsistency is closed: by prevention, for notes keyed from now on.** On a book that already holds both pre-wave-11 shapes it is unchanged and measured: the TAXED credit note on a purchase is still listed in `cdnr` (one Credit row, `orig_inum` the purchase, `camt_paisa` −1125) and still reduces 3.1(a) CGST to 11.25, while its zero-tax twin is absent. The taxed row agrees with that note's own Output legs (IV-253), not with the zero-tax twin. Nothing surfaces such notes except an attempt to alter one (IV-320's refusal). The census's suggested "positive test" (inward only when an Input leg was posted) was measured and **rejected**: a zero-tax purchase-return Debit Note posts no Input leg, so it would be filed in GSTR-1 as an outward debit note (mutation **H7**). |
| **What is OURS** | Keeping the Output-leg clause for legacy taxed credit notes (IV-253) while classifying every other note by its original. **Residual seen, not fixed (`Gstr1.cs` is not this track's file):** an exempt credit note's `cdnr` row files `txval_paisa` 0, not its value; the test deliberately does not pin either figure. |
| **Tests** | `Section34NoteDirectionW11Tests.Zero_tax_notes_are_classified_by_their_original_in_gstr1_cdnr`: one reloaded book with a zero-tax Debit Note on a purchase (absent), a zero-tax Credit Note on a sale (one Credit row, no tax) and a pre-wave-11 zero-tax Credit Note re-linked to a purchase (absent). **H7** (positive test) reddens it. |

### IV-323 · What this track did NOT touch on row 6.12

| | |
|---|---|
| **Severity** | **Record only.** |
| **What we ship** | **O1-O4 stay open** (vendor drill-down, F5 Summary View, Registration Period View, rate cell). The exempt SERVICE-leg 3.1(c) / Table 5 gap and the service half of T2-166 / T2-167 are track `ha`'s this wave (`Gstr3b.cs` / `Gstr1.cs` were not edited here). `TaxAnalysis.SignOf` was not edited: with IV-320 the screen no longer produces the credit-note-on-purchase shape it disagreed about. **On a legacy book the disagreement T2-164 recorded is unchanged:** `SignOf` returns 0 on the outward side for such a note, which agrees with the link, but the books and the returns treat the same note as outward (Output CGST/SGST Dr, a `cdnr` row naming the supplier, 3.1(a) reduced). Which side is right for that note is exactly what T2-164 said, and the answer (it should not exist) is enforced only for new notes. A migration or a report of legacy notes is not built. |
| **Tests** | The legacy shape is measured in `Section34NoteDirectionW11Tests.A_pre_wave_11_credit_note_on_a_purchase_is_refused_on_alteration_and_keeps_its_link` (Output CGST Dr 11.25 on the posted note, one `cdnr` Credit row with `orig_inum` the purchase and `camt_paisa` −1125, 3.1(a) CGST 1125). Mutation **M6** (the Output-leg clause in `GstReportSupport.IsInwardLinkedCreditDebitNote` made always false, so the taxed twin classifies by its original like the zero-tax one) reddens it at the `cdnr` assertion, and `PurchaseLinkedCreditNoteEntryReloadTests.A_credit_note_keyed_against_a_purchase_files_returns_that_agree_with_its_output_legs` with it. |

### IV-324 · A pre-wave-11 outward debit note valued on Purchase Returns re-opens with that ledger carried (T2-165 residual)

| | |
|---|---|
| **Severity** | **MEDIUM before the fix pass (a posted voucher could not be altered at all). Class C. Area: ENT (census 6.12, `T2-165` residual).** |
| **What the sources say** | Nothing on a note posted under an earlier release of our own screen. No source speaks, so this is **OURS**. |
| **What we ship** | `VoucherEntryViewModel.RehydrateItemInvoiceFrom`: when an outward §34 debit note has no value leg on a Sales-family ledger, and exactly ONE non-tax leg on the value side sits on a Purchase-family ledger (the shape the screen posted before wave 11: Purchase Returns Cr 125.01), that ledger is carried (`_carriedLegacyValueLedgerId`) into the now Sales-family picker and selected. The note re-opens with its figures. An unchanged Accept keeps Purchase Returns Cr 125.01, Output CGST Cr 11.25 and the customer Dr 147.51 on the reloaded book, and the link to the sale. The operator may pick a Sales ledger instead, which posts Sales Cr 125.01, and GSTR-9C 5R then reads 0. Only the carried ledger joins the picker, not the rest of its family (Purchases is not offered). |
| **What is OURS** | Carrying the legacy ledger rather than refusing; nothing moves the value to Sales silently, because re-opening must not change a figure the operator did not touch. While it stays on Purchase Returns the note keeps whatever 9C 5R effect it had before wave 11 (IV-321 recorded −value; not re-measured for the carried case). **Not built:** a note with TWO such legacy legs still falls to the generic refusal ("no Sales leg on it points at a ledger this screen offers"), which does not name the remedy; no screen shape posts that. 🔴 **Re-review (w11c): the carry is for ALTERATION only.** `ForDuplicate` (Alt+2) re-keys through the same rehydrate, and the carried ledger survived `DetachAsDuplicate`, so a duplicate of such a note posted a NEW outward note with its value on Purchase Returns (measured on a reloaded book before the fix: the copy carried no Sales leg). `DetachAsDuplicate` now clears the carry and rebuilds the picker to the Sales family, which falls to its first ledger; the operator sees it before Ctrl+A. |
| **Tests** | `Section34NoteDirectionW11Tests.A_pre_wave_11_outward_debit_note_valued_on_purchase_returns_reopens_and_can_move_to_sales`: the legacy book is made by re-pointing the saved value line in the SQLite file, then reloaded through a fresh store handle. `…A_new_outward_debit_note_reopens_on_the_sales_ledger_it_was_posted_on` (two Sales ledgers, "Alpha Sales" sorts first; the note keyed on "Sales" re-opens on "Sales"). `…Ticking_section_34_on_a_debit_note_to_a_debtor_moves_the_picker_to_sales`. Mutations, run 2026-11-20 on the filtered Desktop set (105 tests), each reverted with `git checkout`: **M1** (legacy acceptance removed) reddens only the legacy test, at the refusal assertion. **M2** (`IsStockLegLedger` ignoring the carried id) reddens only the legacy test, inside `ForAlter`. **M3** (the original picker's `RefreshValueLedgerFamily` removed) reddens only the two-Sales re-open test, at the first family assertion after the Sale is picked. **M5** (the §34 tick's `RefreshValueLedgerFamily` removed) reddens only the tick test. **M4** (the rehydrate's `SelectedStockLedger` assignment removed) reddens the legacy test, the two-Sales test (the selection falls to "Alpha Sales") and `ReturnNoteItemInvoiceTests.A_posted_return_note_item_invoice_can_be_altered_and_the_amendment_reaches_the_book`. **Re-review addition:** `…A_duplicate_of_a_pre_wave_11_outward_debit_note_posts_its_value_to_sales` (the copy posts Sales Cr 125.01 and no Purchase-family leg on the reloaded book; the source keeps Purchase Returns Cr 125.01). Mutation **R1** (the carry-clear in `DetachAsDuplicate` removed) reddens it at the picker assertion; with the picker assertions removed, the unfixed duplicate is accepted and the copy has no Sales leg. |

## 2AD. ADDED 2026-11-23 — WAVE 12 TRACK `hc`: A BUDGET IS FILED UNDER ANOTHER BUDGET (census row 2.9, schema v70, IV-325..IV-329)

> **This track's block is IV-325..IV-329.** The section letter `2AD` is the wave plan's pre-assignment. It closes the
> one clause of row 2.9 that was still open on `origin/main` 33ade75, *"no nested budget (the `UnderId` has no
> picker)"*, and records (IV-329) why the cell's other three clauses are stale. The grade is A12's.
>
> **Sources opened BY CONTENT (R7, ruling 14):**
> - `help.tallysolutions.com/budgets-tally/`, LIVE, opened with WebFetch 2026-11-23, *"Last updated on: November 19,
>   2026"*. Under Create a Budget: *"Under : Select Primary or any other predefined groups, based on your
>   requirement."* The intro keeps *"You can also create multiple budgets with a hierarchical structure"*. Alter and
>   delete are one sentence, with no keys and no condition: *"You can alter the Budgets whenever your business
>   requirements change, and delete them when they are no longer needed."*
> - The same URL, the **November 3, 2025** version, web.archive.org snapshot `20260310093634`, fetched with curl
>   (HTTP 200) and read by content on 2026-11-22 and again on 2026-11-23; WebFetch is refused for web.archive.org.
>   *"Suppose, you want to create a budget for the overall department, you need to create the budget under Primary
>   from the List of Budgets. After the Department Budget is created, you can further go ahead and create specific
>   Department Budgets such as Sales Department Budget, Marketing Department Budget and so on under the main
>   Department Budget. This shows the budget structure in a hierarchical form."* Under "Delete a Budget": *"Press Alt
>   + D and press Y to delete."* and *"As a budget is only an estimation you can delete a budget without any
>   dependency. You can delete a budget even if there is a transaction in the ledger, group or cost centres for which
>   you have created the budget."* That version's creation steps name no Under field.

### IV-325 · A budget's Under is Primary or another BUDGET; the live page's "predefined groups" wording conflicts and is not followed

| | |
|---|---|
| **Severity** | **MEDIUM before the fix (a vendor-described capability absent; IV-300). Class A (vendor shape) against the November 3, 2025 version ONLY, with a recorded source CONFLICT: against the CURRENT page (November 19, 2026) the budget-only Under list is a divergence and is ours. Area: MST (census 2.9).** |
| **What the sources say** | The November 3, 2025 version describes a hierarchy of BUDGETS: a budget created *"under Primary from the List of Budgets"*, then department budgets *"under the main Department Budget"*. The live November 19, 2026 version says *"Select Primary or any other predefined groups"* under Under, and also *"create multiple budgets with a hierarchical structure"*. ⚠️ **The two versions conflict.** The live sentence names no budget as a parent, and a group parent would have no effect on any figure. The archived text is the only one that says what the hierarchy is. |
| **What we ship** | Schema **v70**: `budgets.under_id TEXT NULL REFERENCES budgets(id)` (`Schema.CreateV1` and `Schema.MigrateV69ToV70`, byte-identical; `SchemaDowngrade.V70ToV69` restores the v69 group reference). The Budget master's **Under** picker (`BudgetUnderPicker`, Tab from Name) offers **Primary** and then the List of Budgets in tree order, never a group. The List of Budgets paints a budget indented beneath its parent, and its export carries an **Under** column. Canonical JSON/XML carry `underId` and the importer resolves it through the budget map, parents first. |
| **What is OURS** | **Following the archived version over the live one.** If the vendor really means groups, this is a divergence: a group parent here was removed in wave 10 because it changed nothing except making the group undeletable (IV-300). |
| **Tests** | `BudgetParentHierarchyTests.Tab_from_Name_reaches_the_Under_picker_and_typing_files_the_new_budget_under_a_budget_by_keys` (keys on the realised picker; raw `under_id`; fresh `CompanyStorage`; the realised indented row); `BudgetListExportHierarchyTests.The_exported_List_of_Budgets_names_each_parent_and_lists_a_child_beneath_it_off_a_reloaded_book` (emitted CSV); `BudgetParentV70SchemaTests.*` (five: v69 climb from a downgraded v70 book, byte-identical DDL, downgrade, parent saved after child, FK refuses a group id); `CanonicalBudgetParentRoundTripTests.A_budget_hierarchy_round_trips_through_json_and_xml_and_imports_under_the_new_ids`. Mutations M1-M5, M9-M11, M16 (`Apex-Review-Artifacts/w12/hc/mutations.log`) each redden the named test. |

### IV-326 · The cycle refusal, the tree order and every message are ours

| | |
|---|---|
| **Severity** | **LOW. Class C (ours, no source speaks). Area: MST.** |
| **What the sources say** | Nothing on filing a budget under itself or its own descendant, or on how siblings are ordered in the List of Budgets. |
| **What we ship** | `BudgetHierarchy.ParentRefusal` refuses a parent that is the budget itself or anything under it, by name. An existing loop (only possible through a hand-edited file) is treated as a loop and never walked forever. On Alter the picker leaves out the budget and its subtree, and Save re-asks the refusal. `BudgetHierarchy.TreeOrder` lists depth-first with name-sorted siblings. |
| **What is OURS** | All of it: the refusal wording, the leave-out on Alter, and the order. |
| **Tests** | `BudgetHierarchyTests.Filing_a_budget_under_itself_or_under_its_own_descendant_is_refused_by_name` (M6), `…An_existing_loop_is_treated_as_would_loop_and_never_walked_forever`, `…The_List_of_Budgets_order_is_depth_first_with_name_sorted_siblings`; `BudgetParentHierarchyTests.Alter_leaves_out_the_budget_and_its_subtree_and_refuses_a_parent_that_became_a_descendant` (M13). |

### IV-327 · A budget with budgets under it cannot be deleted (ours)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: MST.** |
| **What the sources say** | Alt+D, Y deletes a budget, and a budget can be deleted *"without any dependency"*, meaning transactions on the budgeted ledgers, groups and cost centres. **No version speaks to a budget that has budgets under it.** |
| **What we ship** | `MasterDeletionRules.EnsureBudgetDeletable` refuses, with the count and the child names, before anything is removed, and `BudgetMasterViewModel.DeleteMaster` calls it. Transactions are not counted, which matches the vendor sentence. The budget's own lines leave with it. `EnsureGroupDeletable` no longer counts budgets (a budget is never filed under a group). |
| **What is OURS** | The refusal. The alternative, silently re-filing the children under Primary, would change the structure without the operator choosing it. |
| **Tests** | `BudgetHierarchyTests.A_budget_with_budgets_under_it_is_refused_with_the_count_and_the_names_and_a_leaf_is_not` (M7), `…The_group_guard_no_longer_counts_budgets_because_a_budget_is_never_filed_under_a_group` (M8); `BudgetParentHierarchyTests.AltD_Y_on_a_budget_with_budgets_under_it_is_refused_by_name_and_both_survive_a_reload` (M12). |

### IV-328 · A legacy GROUP parent becomes Primary, on disk and on import (ours)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: MST / PERSIST / IO.** |
| **What the sources say** | Nothing; it concerns our own v69 storage. |
| **What we ship** | `Schema.MigrateV69ToV70` sets every `under_id` to NULL. Under v69 the column could hold only a group id, and no screen had written one since wave 10. A canonical document written before v70 that files a budget under a group imports it under **Primary** (`ImportPlan.IsLegacyGroupBudgetParent`) and does not refuse the whole import. A parent that is neither a budget nor a group is still a named error. |
| **What is OURS** | Dropping the value instead of keeping a group meaning the vendor shape never had. |
| **Tests** | `BudgetParentV70SchemaTests.A_v69_book_downgraded_from_v70_climbs_back_with_every_budget_and_line_and_the_legacy_group_id_cleared` (M1, M2); `CanonicalBudgetLegacyGroupParentImportTests.A_pre_v70_document_filing_a_budget_under_a_group_imports_it_under_Primary_with_its_lines` (M14 and M15, one per half); `CanonicalBudgetParentRoundTripTests.A_budget_filed_under_an_unknown_budget_is_a_named_error`. |

### IV-329 · Row 2.9's other three clauses are stale on main, and what this track did not do

| | |
|---|---|
| **Severity** | **Record only.** |
| **What we ship** | **Stale on `origin/main` 33ade75, with evidence:** (1) *"no cost-centre target"*: v67 added `budget_lines.cost_centre_id` (`Schema.cs`, `V67BudgetLineColumns`), `BudgetLine.CostCentreId`, and the master offers *"&lt;name&gt;  (Cost Centre)"* targets (`BudgetMasterViewModel.BuildTargets`). Tests: `MasterFieldsV67ReachabilityTests`, `CostCentreBudgetReloadTests.A_cost_centre_budget_line_survives_repeated_saves`. (2) *"no Alter"*: `BudgetMasterViewModel.ForAlter` / `Alter`, test `BudgetScenarioAlterAndExcludeTests.A_budget_is_altered_with_CtrlEnter_then_CtrlA_and_the_name_period_and_figure_all_persist`. (3) *"no Delete service"*: `BudgetMasterViewModel.DeleteMaster` on Alt+D, Y (IV-302), tests `MasterVerbsW33ResidualDeleteTests`, `ScenarioBudgetByKeysTests`. |
| **What is OURS / not done** | Removing a single line from the pending grid is still absent (T2-133; not a census clause). The Budget Variance report does not roll a child budget into its parent; no source says it should. The census cell text was **not** edited; the clauses are proposed for A12 to strike. |
| **Tests** | As cited above. |

## 2AE. ADDED 2026-11-19 — WAVE 11 TRACK `hd`: THE VERTICAL PROFIT & LOSS A/c AND TWO OPTIONAL-VOUCHER RESIDUALS (census rows 11.2 / 5.7, IV-330..IV-334)

> **This track's block is IV-330..IV-334.** The section letter `2AE` is the wave plan's pre-assignment; the entry
> NUMBERS are the stable handle. **This section SUPERSEDES the "NOT BUILT: the vertical P&L form" sentence of IV-309**,
> which is left as written above so the history reads.
>
> **Vendor ground** (TallyPrime), each opened BY CONTENT on 2026-11-19:
> - `help.tallysolutions.com/profit-and-loss-statement-tally/` (last updated November 5, 2026) — **"By default, the
>   Profit & Loss A/c appears in the horizontal format."**; **"If your business prefers the vertical format, then you
>   can set the option Show Vertical Profit & Loss to Yes."**; **"Press F12 to explore and apply the required
>   format."**; of the vertical form, that the groups appear under **"Trading Account and Income Statements"**; of
>   *Show with Gross Profit*, **"This option is available only in the horizontal form of the Profit & Loss A/c."**;
>   and of *Show Percentages*, that each line is expressed as a percentage of sales, sales being 100%. The page does
>   not draw the vertical rows, name their columns, or mention Alt+F1.
> - `help.tallysolutions.com/stock-valuation-faq/` (last updated June 5, 2026; opened BY CONTENT 2026-11-20, fix pass),
>   under *"Enter the opening and closing stock manually"* — **"Similarly, the manually entered opening and closing
>   stock balances will be displayed in the Profit & Loss Account."** This is the ground for IV-333's footing fix. The
>   P&L page itself does not use the word "Stock" anywhere (checked the same day).
> - `help.tallysolutions.com/create-optional-voucher/` (last updated November 6, 2026) — Optional Vouchers **"record
>   tentative or future transactions without affecting your books of accounts"**, and when due you can **"make the
>   entry regular to include its accounting impact in the books of accounts."**

### IV-330 · **F12 "Show Vertical Profit & Loss" (default No) switches the Profit & Loss A/c to a Trading Account / Income Statements form** (wave 11, track hd)

| | |
|---|---|
| **Severity** | **LOW. Class A (cloned) for the option, its default and the two section names as the vendor words them (*Trading Account*, *Income Statements*). Area: RPT.** |
| **What TallyPrime does** | Horizontal by default; F12 *Show Vertical Profit & Loss* = Yes gives the vertical form, with the groups under Trading Account and Income Statements. |
| **What we ship** | A *Show Vertical Profit & Loss* check box on the F12 Configure column, shown only over the Profit & Loss A/c (`ReportsViewModel.SupportsVerticalProfitAndLoss`), default unticked. Space toggles it once it has focus, and Ctrl+A applies it. The test focuses the realised box directly; the Tab path to it is not pinned. When ticked, `BuildVerticalProfitAndLoss` emits a **Trading Account** header and an **Income Statements** header in place of the Income / Expenses sides. **Corrected in the fix pass (2026-11-20):** the build shipped the singular *Income Statement*, which did not match the vendor's wording (*"Trading Account and Income Statements"*). The header now reads **Income Statements**. The vendor gives this phrase in one sentence and draws no heading, so the cloned part is the wording only; where the heading sits is ours (IV-331). The split comes from the new `ProfitAndLossLine.IsTrading`. That flag marks the head set `ComputeGrossProfit` walks: the four seeded trading heads, plus any primary group marked *Does it affect Gross Profits*. Gross Profit and Net Profit are the engine's own figures, never re-summed. The rows reach the screen, the PDF print and the CSV export through the existing row projectors unchanged. The flag is a P&L-only setting: a move to another report kind resets it. It is saved and re-applied by an Alt+K saved view (`SavedReportView.ShowVerticalProfitAndLoss`, in the JSON blob, so no migration). |
| **Tests** | `ProfitAndLossVerticalTests.Default_is_the_horizontal_form_and_the_switch_gives_the_trading_account_and_income_statement`, `…Condensed_vertical_form_rolls_each_block_up_to_primary_groups`, `…A_gross_loss_is_carried_down_as_a_deduction_to_a_net_loss`, `…Vertical_switch_is_offered_on_the_profit_and_loss_only_and_does_not_follow_to_another_report`, `…Csv_and_pdf_carry_each_form_off_the_reloaded_book`, `…The_vertical_form_survives_a_saved_view_through_a_fresh_store_handle`, `…F12_show_vertical_by_keyboard_then_Alt_F1_toggles_both_forms`, and (fix pass) `…Vertical_form_adds_the_inventory_derived_closing_stock_in_the_trading_account` (all on an odd-paisa book reloaded through a fresh `CompanyStorage`). Fix-pass mutation: deleting the vertical *Add: Closing Stock* row reddens the inventory-derived test by name; before the fix pass no test covered that branch. Mutations: the builder ignoring the flag reddens six by name; `IsTrading` always false reddens four; the F12 Apply not passing the flag reddens the keyboard test; `ToSavedView` dropping it reddens the saved-view test; removing the kind-change reset reddens the scope test. |

### IV-331 · **The vertical rows: one Amount column, "Less:" marks a deduction, Gross Profit is carried down as "Gross Profit b/f"** (wave 11, track hd)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: RPT.** |
| **What TallyPrime does** | The page names the two sections and draws nothing inside them. |
| **What we ship** | **Trading Account:** trading income lines (Sales Accounts, Direct Incomes). Then *Add: Closing Stock*, on the inventory-derived closing-stock basis only. On the as-posted basis, closing stock already arrives as a Direct Income adjustment line, so adding it again would count it twice. Then *Less: Opening Stock* (when non-zero), *Less:* each purchase / direct-expense line, and a **Gross Profit** or **Gross Loss** total. **Income Statements:** *Gross Profit b/f* (or *Less: Gross Loss b/f*), the indirect income lines, *Less:* each indirect expense line, and a **Net Profit** or **Net Loss** total. Every amount is a magnitude in one column. A detailed ledger line keeps its drill (Enter opens the ledger's vouchers); the computed stock and b/f lines do not drill. **OURS:** all of the row order, the labels and the one-column shape. |
| **Tests** | As IV-330; the exact detailed, condensed and gross-loss row lists are pinned to the paisa. |

### IV-332 · **Alt+F1, hide-zero, percentages and the Alt+F12 sort/filter act within each block of the vertical form** (wave 11, track hd)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: RPT.** |
| **What TallyPrime does** | Alt+F1 / Alt+F5 show the next level of detail (help.tallysolutions.com/working-with-reports/, IV-309). The P&L page describes *Show Percentages* as a share of sales, with sales at 100%. |
| **What we ship** | The four blocks are trading income, trading expenses, indirect income and indirect expenses. Each rolls up to its primary groups on Alt+F1, exactly as the horizontal sides do (IV-309). Hide-zero, the sort/filter view and percentages each apply inside one block, as they already do inside one horizontal side. **OURS:** the per-block scope. **DIVERGENCE KEPT:** our percentages are a share of the block, not of sales. That matches what the horizontal form already ships, and this track did not change it. |
| **Tests** | `ProfitAndLossVerticalTests.Condensed_vertical_form_rolls_each_block_up_to_primary_groups`, `…F12_show_vertical_by_keyboard_then_Alt_F1_toggles_both_forms`. Hide-zero, percentages and sort/filter in the vertical form have **no dedicated test**. |

### IV-333 · **The horizontal form now foots with its stock lines; still not built: the vertical comparative grid, Show with Gross Profit, and a two-sided horizontal form** (wave 11, track hd; footing fixed in the fix pass 2026-11-20)

| | |
|---|---|
| **Severity** | **HIGH before the fix pass (a wrong statement on the DEFAULT form), now fixed. The items still not built are LOW, Class D. Area: RPT.** |
| **What TallyPrime does** | *Show with Gross Profit* exists in the horizontal form only. The horizontal form is the vendor's default. The opening and closing stock balances are displayed in the Profit & Loss Account (stock-valuation FAQ, quoted at the top of this section). |
| **The footing defect, and the fix** | **Before the fix pass the default form did not foot whenever stock was involved.** The engine charges opening stock, and on the inventory-derived basis credits the derived closing stock, outside its ledger lines. Neither appeared on any row or in either side total. On the builder's own fixture, Total Income 13,777.87 minus Total Expenses 8,444.46 is 5,333.41, but the Net Profit row said 4,098.85: the 1,234.56 opening stock was missing. The screen, CSV, PDF and every Alt+C column were all affected, and `ProfitAndLossVerticalTests.Horizontal` **pinned that output**. **Now** (`ReportsViewModel.HorizontalProfitAndLossSides`): an **Opening Stock** line heads the expense side whenever it is non-zero. On the inventory-derived basis, a **Closing Stock** line follows the last trading income line. Each line sits inside its side total, so *Total Income − Total Expenses* is the Net Profit (or −Net Loss) row on both bases. Both lines are synthetic and do not drill, and Alt+F1 keeps each as its own row. On the books (as-posted) basis no Closing Stock line is added, because the closing stock is already a Direct Income line (its own adjustment ledger) and adding it would double it. `ComparativeReport.BuildProfitAndLoss` gives each Alt+C column the same two cells and the widened totals. **OURS:** where the two lines sit in our stacked single-column list. The vendor says the balances are displayed; it does not say where. |
| **What we ship (still not built)** | (a) **Over a comparative (Alt+C) grid the option is not offered.** That grid is a separate projection which this flag does not reshape, and an F12 box that answers "Applied" while changing nothing is the defect the other F12 gates record. The chosen form comes back when the columns are closed. (b) **No *Show with Gross Profit* option exists** (not built in the fix pass either: it needs a Gross Profit c/o / b/f split of the horizontal form, which is not a trivial change). Our horizontal form is the stacked Income / Expenses / Net Profit list. It now carries the stock lines and foots, but it shows no Gross Profit line and it is single-column, not the two-sided horizontal account. |
| **Tests** | Footing (fix pass): `ProfitAndLossVerticalTests.Horizontal_form_foots_on_the_books_basis_in_both_views_off_the_reloaded_book` (a profit book and a loss book, detailed and Alt+F1). `…Horizontal_form_foots_on_the_inventory_derived_basis_with_the_closing_stock_on_the_income_side` (Closing Stock 622.20, Total Income 1,202.94, Net Profit 165.94). `…Comparative_columns_foot_with_the_stock_lines_on_both_bases_off_the_reloaded_book`. The rewritten `…Default_is_the_horizontal_form…` and `…Csv_and_pdf_carry_each_form_off_the_reloaded_book` now pin Opening Stock 1,234.56 and Total Expenses 9,679.02. The two horizontal footing tests parse the **emitted CSV** and check, from its own figures, that each side's lines sum to its total and that *Total Income − Total Expenses* equals the Net row. The Alt+C test reads the realised grid rows and column captions, and checks the CSV labels. Mutations: deleting the Opening Stock row reddens four tests by name (`Default_is_the_horizontal_form…`, `Horizontal_form_foots_on_the_books_basis…`, `Csv_and_pdf_carry_each_form…`, `F12_show_vertical_by_keyboard…`). Dropping both the row and the widened total (the pre-fix statement) reddens the same four, with "13777.87 − 8444.46 = 5333.41, but the statement says 4098.85". Deleting the horizontal Closing Stock row reddens `Horizontal_form_foots_on_the_inventory_derived_basis…`. Deleting either Alt+C stock cell reddens `Comparative_columns_foot…`. None for (a) or (b). |

### IV-334 · **An Optional item invoice moves nothing in Item Cost Analysis, and an Optional Job Work order is not offered to Material In / Out** (wave 11, track hd; T2-170, T2-171)

| | |
|---|---|
| **Severity** | **MEDIUM (T2-170, a wrong figure) / LOW (T2-171). Class A for the accounting impact; Class C (ours, by extension) for the order picker. Area: INV.** |
| **What TallyPrime does** | Optional Vouchers record transactions *"without affecting your books of accounts"*, and regularising one includes its accounting impact. The page does not mention order pickers. |
| **What we ship** | `ItemCostAnalysis.Accumulate`'s accounting item-invoice walk now skips `v.Optional`, as its pure-inventory walk already did. Before, one report's two walks disagreed, and an Optional cost-tracked sales or purchase invoice moved Cost and Revenue. The Material In / Out *Order No.* list (`MaterialMovementEntryViewModel`) now also drops an Optional Job Work order, as it already dropped a cancelled one. **OURS:** hiding a provisional order from the picker. Regularising the order brings it back. |
| **Tests** | `OptionalVoucherResidualTests.An_optional_cost_tracked_item_invoice_adds_no_cost_or_revenue_until_it_is_regularised` (Cost 1,037.00 / Revenue 568.40 while Optional, then 1,425.85 / 1,568.30 regularised, off a reloaded book), `…The_material_order_picker_does_not_offer_an_optional_job_work_order_until_it_is_regularised`. Mutations: removing `|| v.Optional` from the item-invoice walk reddens the first; removing `&& !v.Optional` from the picker filter reddens the second. |

## 2AF. ADDED 2026-11-22 — WAVE 12 TRACK `he`: THE INVENTORY-DERIVED P&L CHARGES ITEM-MASTER OPENING STOCK AND NO LONGER DOUBLE-COUNTS A POSTED CLOSING STOCK (T2-177, T2-178 part 1; census row 11.2, IV-335..IV-337)

> **This track's block is IV-335..IV-339** (the wave plan's assignment, §2AF; IV-338 and IV-339 are unused). The first
> builder had numbered these entries IV-355..IV-357; the continuation builder renumbered them into the assigned block
> before anything landed.
>
> **Vendor ground** (TallyPrime), each opened BY CONTENT on 2026-11-22:
> - `help.tallysolutions.com/balance-sheet-tally/` (last updated November 5, 2026) — **"TallyPrime considers your stock
>   summary balance as your closing stock."** A manually set closing stock is the route once *Integrate Accounts and
>   Inventory* is set to No.
> - `help.tallysolutions.com/stock-valuation-faq/` (last updated June 5, 2026) — to enter opening and closing stock
>   manually, **"set the option Integrate Accounts with Inventory to No"** and **"Create a Stock-in-Hand ledger and
>   enter the opening stock amount."**; **"Closing stock valuation considers the opening balance of stock item as on
>   date"**; and **"You cannot record a journal voucher for ledgers created under the group Stock-in-Hand."**
> - `help.tallysolutions.com/profit-and-loss-statement-tally/` (last updated November 5, 2026) — **does not mention stock
>   at all** (checked the same day). It is not a ground for anything in this section.
>
> **What the pages settle and what they do not.** On the integrated basis (our *Inventory-derived* closing-stock basis)
> the stock figures come from the stock summary, which includes the item-master openings; a Stock-in-Hand ledger's
> opening is the NON-integrated route. That much is cloned. How the opening charge is laid out, what a window does to
> it, and what becomes of the income side of a closing-stock journal (which the vendor refuses to record at all) are
> OURS.

### IV-335 · **On the inventory-derived basis the Opening Stock charged to the P&L is the stock summary's opening (item-master allocations), not a Stock-in-Hand ledger's opening; window-aware** (wave 12, track he; T2-177 finding 2)

| | |
|---|---|
| **Severity** | **HIGH before this track (a wrong Net Profit on an ordinary integrated book), fixed. Class A for "stock summary governs on the integrated basis"; Class C (ours) for the window rule. Area: RPT.** |
| **What TallyPrime does** | Integrated: closing stock is the stock summary balance, and closing valuation includes the item-master opening. A stock-ledger opening is entered only with integration off. |
| **The defect** | `ProfitAndLoss.BuildCore` took opening stock only from Stock-in-Hand LEDGER openings, but the derived closing stock includes the item-master opening quantity. An opening entered on the item master (`InventoryService.AddOpeningBalance`) was therefore booked as profit. Reviewer probe P3: item opening 10 @ 10.37, purchase 100 @ 10.37, sale 40 @ 14.21 showed **Net Profit 257.30** where the truth is **153.60** (over by exactly 103.70). A book carrying the opening on BOTH the item and the ledger was right only by coincidence. |
| **What we ship** | `InventoryDerivedStock.OpeningValuation` (new, `src/Apex.Ledger/Reports/`). No window, or an Alt+F2 window starting on/before books-begin: Σ of every item-master opening allocation's value (qty × rate, to the paisa). A window starting later: the derived stock value as-at the day before the window, by each item's own valuation method (the same function that values closing stock). On this basis Stock-in-Hand ledgers contribute nothing to the P&L, opening or closing. The books (as-posted) basis is unchanged. |
| **Tests** | `InventoryDerivedStockStatementTests.Inventory_derived_statement_nets_153_60_and_the_sheet_balances_on_every_shape` (P3, P3+journal, P4, P2: Net 153.60 on horizontal detailed, Alt+F1 and vertical; Opening Stock 103.70; read off the CSV and the screen rows of a reloaded book). `…Inventory_derived_opening_stock_is_window_aware_under_Alt_F2` (opening 1,140.70 carried into a window that starts after the purchase). `…Books_basis_is_untouched_by_the_inventory_derived_rules`. Mutations (each reverted, logs under `Apex-Review-Artifacts/w12c/he/mut/`): **M1** restoring the ledger-opening charge (drop the `OpeningValuation` call and the Stock-in-Hand `continue`) reddens P3, P3adj and the window test, P3 reading Net **257.30** (the reviewer's figure); **M1b** ignoring the window (always the item-master sum) reddens the window test alone; **M2** dropping the contra reddens P4, P3adj and the window test, P4 reading **879.50** (the reviewer's figure); **M2b** dropping the contra from Gross Profit only reddens P4 and P3adj ("vertical trading 153.60 != 879.50"); **M3** suppressing the opening-difference line (IV-337) reddens P3 and P3adj on Total Liabilities == Total Assets. **T2-178 part 1** (the books-basis guards, no engine change): `…Books_basis_posted_closing_stock_is_counted_once_on_screen_csv_and_Alt_C` (the reviewer's P1 template, profit and loss books, 2,200.43 / −1,799.57). **MG** removing the basis guard on the horizontal Closing Stock row (`ReportsViewModel.HorizontalProfitAndLossSides`) reddens both rows and `Books_basis_is_untouched…`; **MV** the same on the vertical *Add: Closing Stock* row (`BuildVerticalProfitAndLoss`) reddens both rows; **MC** the same in `ComparativeReport.BuildProfitAndLoss` (Alt+C) reddens both rows. |

### IV-336 · **On the inventory-derived basis the P&L side of a posting to a Stock-in-Hand ledger is ignored, as the stock side already is** (wave 12, track he; T2-177 finding 3)

| | |
|---|---|
| **Severity** | **MEDIUM before this track (closing stock counted twice; Balance Sheet out of balance), fixed. Class C (ours): the vendor refuses the voucher that causes it. Area: RPT.** |
| **What TallyPrime does** | *"You cannot record a journal voucher for ledgers created under the group Stock-in-Hand."* The situation cannot arise there. |
| **The defect** | We do allow that journal. A book that posts closing stock (Dr Stock-in-Hand / Cr a Direct Income adjustment) and is viewed on the inventory-derived basis kept the adjustment as income while the engine also credited the derived closing stock. Reviewer probe P4: *Closing Stock Adj 725.90* AND *Closing Stock 725.90*, Net Profit 879.50 (truth 153.60), Balance Sheet 2,020.20 against 1,294.30. |
| **What we ship** | `InventoryDerivedStock.StockPostingContra`: in each counted voucher whose Stock-in-Hand legs net to S ≠ 0, the P&L legs on the opposite side are removed from those ledgers' P&L figures (and from Gross Profit) up to |S| in total, pro rata when they exceed it (paisa rounding, remainder on the last leg). A two-leg closing-stock journal is removed exactly, so the adjustment ledger disappears from the statement. The voucher filter is the one the ledger balance uses (in-window movement under Alt+F2, else cumulative under the optional scenario). **Not changed:** the journal is still accepted on entry (refusing it would be the vendor's behaviour, but it would strand every books-basis company that records closing stock this way, and the books basis is our documented route for that, IV-333). |
| **Tests** | As IV-335 (the P3+journal and P4 rows assert the adjustment ledger is absent, 725.90 appears exactly once, and the sheet balances). |

### IV-337 · **On the inventory-derived basis the Balance Sheet carries a "Difference in Opening Balances" line when item-master openings and Stock-in-Hand ledger openings disagree** (wave 12, track he)

| | |
|---|---|
| **Severity** | **LOW. Class B: the line and its name are the vendor's; applying it to an item-master opening is ours. Area: RPT.** |
| **What TallyPrime does** | `help.tallysolutions.com/accounting-faq/` (last updated June 10, 2026), opened by content 2026-11-23: *"While providing the opening balance in ledgers, an equivalent contrary balance will appear as Difference in opening balances"*, and it stops showing once the difference is balanced. `help.tallysolutions.com/trial-balance-tally/` (last updated November 5, 2026), same day: *"The difference in Opening Balances is also displayed in the report."* Neither page says whether an item-master opening with no ledger counterpart feeds that line. |
| **What we ship** | Once IV-335 charges the item-master opening, an item opening entered with no ledger/capital counterpart (probe P3) is an opening position that was itself out of balance by that amount. `BalanceSheet.BuildCore` (inventory-derived basis only) adds one synthetic, non-drillable line `Difference in Opening Balances` = item-master opening value − Σ Stock-in-Hand ledger signed openings: on the Liabilities side when positive, on the Assets side when negative, nothing when equal (the usual integrated book, P2/P4). Other unbalanced ledger openings are NOT folded in (unchanged behaviour). **This is a divergence from the vendor, whose line carries every unmatched ledger opening; ours carries only the stock one, and only on the inventory-derived basis.** |
| **Tests** | As IV-335: P3 shapes carry the line at 103.70 and Total Liabilities == Total Assets in detailed and Alt+F1 views; P2/P4 carry no such line. The Assets-side branch (ledger opening above the item openings) is pinned by the reviewer's `InventoryDerivedOpeningDifferenceAssetSideTests.A_stock_ledger_opening_above_the_item_openings_balances_through_an_asset_side_difference` (item opening 51.85 and none against a 103.70 ledger opening: Net 153.60, Total 1,294.30, difference on the Assets side); mutation **MA** (disable that branch) reddens both rows and no builder test. |

## 2AG. ADDED 2026-11-23 — WAVE 12 TRACK `hf`: ALTER AND DELETE ON THE NATURE OF PAYMENT (TDS SECTION) MASTER (census row 6.28, T1-21, IV-340..IV-344)

> **This track's block is IV-340..IV-344.** The section letter `2AG` is the wave plan's pre-assignment; the entry
> NUMBERS are the stable handle. **This section SUPERSEDES the census cell's "CREATE ONLY, and the seeded masters are
> immutable by design" (T1-21)**: the screen's own doc comment that said so is struck, not deleted.
>
> **Vendor ground** (TallyPrime), each opened BY CONTENT (re-read first-hand 2026-11-23):
> - `help.tallysolutions.com/tds-faq-tally/` — of the predefined *Purchase of Any Goods* nature: **"Manually change
>   the No PAN rate to 5%."**; of §194Q: **"You can set the threshold/exemption limit for purchases with TDS u/s 194Q
>   in the Nature of Payment master."**; under Q *"Can I update Section and Payment code in existing Nature of Payment
>   master?"*: **"Updating Section or Payment code in existing TDS Nature of Payment will affect the Payment Entries
>   and return filing process for the previous period/year."**, and the page recommends creating a new Nature of
>   Payment with a new Applicable-from date instead; of Nature of Remittance: **"manually enter the applicable Nature
>   of Remittance in the Nature of Payment master."**
> - `help.tallysolutions.com/create-tds-masters/` — creation is **"Press Alt+G (Go To) > Create Master > TDS Nature of
>   Payments"**; **"The Section and Payment code are displayed automatically."**; rates for individuals/HUF with and
>   without PAN and the threshold/exemption limit are entered; Ctrl+I offers *TDS Details (History)*.
> - `help.tallysolutions.com/tally-prime/india-tds/tds-masters-tally/` — says nothing about creating, altering or
>   deleting a Nature of Payment beyond pointing to the create page above.
>
> **No vendor page opened says anything about DELETING a Nature of Payment.** Every deletion rule below is ours.

### IV-340 · **A Nature of Payment can be altered — name, both rates and both thresholds — predefined sections included** (wave 12, track hf)

| | |
|---|---|
| **Severity** | **MEDIUM before this wave (T1-21: a wrong seeded rate had no in-app remedy). Class A (cloned) that a predefined nature's rates and threshold are editable in the master; Class C (ours) for the route. Area: TDS.** |
| **What TallyPrime does** | The FAQ tells the user to change a predefined nature's No-PAN rate by hand and to set the §194Q threshold in the Nature of Payment master. The vendor's route is the Go To menu's Alter Master (🔴 built 2026-11-24, wave 13 track ic — IV-379). |
| **What we ship** | On the Nature of Payment screen (Gateway → Create → Nature of Payment) the arrows walk the existing list, **Ctrl+Enter** opens the highlighted nature as *Nature of Payment Alteration* (the same form, pre-filled), and **Ctrl+A** saves (`NatureOfPaymentMasterViewModel.Alter`; the mouse button runs the same `Accept`). The master keeps its id (`NatureOfPayment.WithTerms`), so every ledger default and every posted TDS line still resolves, and the cumulative-threshold projection, which keys on the id, does not restart. `TdsConfig.ReplaceNatureOfPayment` replaces it in place. **No schema change**: the store already writes this list by delete-and-reinsert on every save. A voucher posted after the alteration computes with the new rate; a voucher posted before keeps the rate and amount stored on its TDS line. `SeedTdsTcsRates` is unchanged. |
| **Tests** | `NatureOfPaymentAlterDeleteTests.Altered_predefined_rate_is_read_back_from_a_fresh_store_and_drives_the_next_TDS_deduction` (§194J(b) 10% → 7.5%, reloaded through a fresh store, then a journal of ₹1,23,456.78 posted from a second shell over a fresh store deducts ₹9,259, read back off a third), `…Altered_threshold_persists_and_the_engine_applies_it`, `NatureOfPaymentAlterDeleteRulesTests.Replace_keeps_id_and_position_and_publishes_the_new_terms`. |

### IV-341 · **Section code and Form-26Q code: locked on a predefined section, and refused on a custom one once TDS has been posted under it** (wave 12, track hf)

| | |
|---|---|
| **Severity** | **LOW. Class A (cloned) for the warning that a code change affects posted entries and return filing, and for the remedy offered (create a new nature); Class C (ours) for turning that warning into a refusal, and for the predefined lock. Area: TDS.** |
| **What TallyPrime does** | The FAQ warns that changing Section or Payment code on an existing nature affects payment entries and return filing for the previous period, and recommends creating a new one. On creation the two codes are filled from the chosen name. Neither page says the codes are read-only. |
| **What we ship** | `NatureOfPaymentRules.EnsureAlterable`: on a **predefined** section both codes are read-only on the alteration form (`IsCodeLocked`) and a forced change is refused by name. On a **custom** nature that posted TDS lines carry, a code change is refused, naming the vouchers (up to three, then a count), and the message tells the user to create a new Nature of Payment. A custom nature with no posted TDS may change both codes. |
| **Tests** | `NatureOfPaymentAlterDeleteTests.Predefined_section_and_payment_codes_are_locked_and_a_forced_change_is_refused_by_name` (realised TextBoxes read-only), `…Custom_nature_with_posted_TDS_refuses_a_code_change_naming_the_voucher_but_accepts_a_rate_change`, `NatureOfPaymentAlterDeleteRulesTests.EnsureAlterable_locks_predefined_codes_but_not_rates`. |

### IV-342 · **Alt+D then Y deletes a custom Nature of Payment; a predefined section, or one a ledger or a posted TDS line uses, is refused by name** (wave 12, track hf)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours) throughout: no vendor page speaks to deleting a Nature of Payment. Area: TDS.** |
| **What TallyPrime does** | Not documented on any page opened. |
| **What we ship** | The screen joins the shared master-list arm, so Alt+D raises the Y/N confirmation for the highlighted row and Y runs `NatureOfPaymentRules.EnsureDeletable` (a new file, not `MasterDeletionRules`). It refuses: a **predefined** section (remedy: alter its rates); a nature **posted TDS lines** carry, cancelled vouchers included, naming the vouchers; a nature a **ledger** names as its default, naming the ledgers. Neither reference has a foreign key in the store, so without the guard the book would save with an orphaned id that Form 26Q and the TDS exception reports could not resolve. Alt+D is inert while the form is altering. |
| **Tests** | `NatureOfPaymentAlterDeleteTests.Delete_of_a_predefined_section_is_refused_by_name`, `…Delete_refuses_a_nature_a_ledger_names_and_deletes_an_unused_custom_nature`, `…Delete_refuses_a_nature_a_posted_TDS_line_carries_naming_the_voucher`, `…Alt_D_is_inert_on_the_alteration_screen`, `NatureOfPaymentAlterDeleteRulesTests.EnsureDeletable_refuses_predefined_and_ledger_named_natures`; the "cancelled vouchers included" clause, cancelled by Alt+X then Y from the Day Book: `NatureOfPaymentAlterVerifierTests.A_cancelled_voucher_still_blocks_deleting_the_nature_it_withheld_under`. |

### IV-343 · **NOT BUILT: dated rate history, and Nature of Remittance on the master — both need a schema version this track did not own** (wave 12, track hf)

| | |
|---|---|
| **Severity** | ~~**MEDIUM. Class D (not built). Area: TDS.**~~ 🔴 **RETIRED AS "NOT BUILT" 2026-12-02 (wave 14, track jc, schema v72): the dated rate history is built — see IV-418..IV-422. The Nature of Remittance half was already superseded by IV-378.** |
| **What TallyPrime does** | Ctrl+I *TDS Details (History)* shows rates and exemption limits for different dates; the FAQ's remedy for a changed code is a new nature with a new Applicable-from date. The FAQ also tells the user to enter the applicable Nature of Remittance in the Nature of Payment master. |
| **What we ship** | One set of figures per nature: altering a rate changes it for every voucher entered afterwards, whatever that voucher's date; vouchers already posted keep their stored rate and amount. ~~and for a voucher re-derived on alteration~~ 🔴 **CORRECTED BY REVIEW 2026-11-23: a posted voucher is NOT re-derived at the new figures. Every voucher alteration re-computes its TDS, and `VoucherEntryViewModel.ApplyReCarve` refuses one that would restate a reported deduction, so after a rate or threshold alteration every voucher posted under the old figures refuses alteration, a narration-only edit included, until the section is set back.** ~~every voucher posted under the old figures~~ 🔴 **NARROWED BY THE INDEPENDENT VERIFIER 2026-11-23: not every such voucher — only one whose rate or deduction the new figures would move. A voucher the alteration does not move (for instance one still above a raised threshold, so it re-computes to the same deduction) stays alterable (`NatureOfPaymentAlterVerifierTests.Threshold_alteration_leaves_a_voucher_whose_deduction_it_does_not_move_alterable`). The master's warning already says "wherever the new rate or threshold would change its deduction".** That is the visible cost of having no dated history. The master's save now says so when such vouchers exist, and the voucher's threshold refusal names the threshold alteration as a cause (`NatureOfPaymentAlterPostedVoucherTests`). ~~There is no Nature of Remittance field: `nature_of_payment` has no column for it.~~ 🔴 **SUPERSEDED 2026-11-24 (wave 13, track ic): the field is built on schema v71 — see IV-378.** Both need a schema version, and v70 belongs to track hc this wave. The brief listed Nature of Remittance under Alter; it is reported as not done, not invented. |
| **Tests** | None for the two unbuilt items. The consequence above: `NatureOfPaymentAlterPostedVoucherTests.Altering_the_rate_warns_that_posted_vouchers_keep_the_old_rate_and_their_alteration_is_refused`, `…Altering_the_threshold_names_that_cause_in_the_posted_vouchers_refusal`, `…A_name_only_alteration_carries_no_posted_voucher_warning`; driven through the real keys (Ctrl+Enter / Ctrl+A on the master, Day Book Ctrl+Enter / Ctrl+A on the voucher), `NatureOfPaymentAlterVerifierTests.Rate_alteration_by_keys_warns_and_the_posted_voucher_refuses_a_narration_edit_naming_both_rates`, `…Threshold_alteration_by_keys_warns_and_the_refusal_names_the_threshold_alteration`, `…Threshold_alteration_leaves_a_voucher_whose_deduction_it_does_not_move_alterable`. |

### IV-344 · **Altering a per-month section loads its Cumulative-FY threshold blank, and saving drops the stored inert figure** (wave 12, track hf)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: TDS.** |
| **What TallyPrime does** | Not documented. |
| **What we ship** | §194-I tests its threshold per month and the engine never reads a stored cumulative figure on it; an older book can still carry the superseded ₹6,00,000 there. Create already refuses a cumulative figure on such a section, so pre-filling the stored figure would make every alteration of that row refuse itself. `NatureOfPaymentMasterViewModel.ForAlter` loads the field blank and the save stores none. No computation changes. |
| **Tests** | `NatureOfPaymentPerMonthAlterTests.Altering_a_per_month_section_carrying_an_inert_cumulative_figure_saves_and_drops_that_figure` (reddens when `ForAlter` pre-fills the stored figure unconditionally). |

## 2AH. ADDED 2026-11-24 — WAVE 13 TRACK `ia`: A STOCK-IN-HAND VALUE LEG IS CHARGED AS PURCHASES ON THE INVENTORY-DERIVED BASIS, AND F12 *SHOW WITH GROSS PROFIT* ON THE HORIZONTAL P&L (T2-180; census row 11.2 clause (4), IV-333; IV-358..IV-360)

> **This track's block is IV-358..IV-367** (the orchestrator's assignment for this run, which overrides the wave
> plan's IV-345..349; IV-361..IV-367 are unused). The section letter `2AH` is the wave plan's.
>
> **Vendor ground** (TallyPrime), each opened BY CONTENT on 2026-11-24:
> - `help.tallysolutions.com/profit-and-loss-statement-tally/` (last updated November 5, 2026) — **"If you want to
>   split the Profit & Loss A/c to see the trading profit, then set Show with Gross Profit to Yes."** and **"This
>   option is available only in the horizontal form of the Profit & Loss A/c."** The page names no c/o or b/f line,
>   no Opening/Closing Stock row and no Purchase row (checked the same day), so the layout of the split is OURS.
> - `help.tallysolutions.com/stock-valuation-faq/` (last updated June 5, 2026) — **"Any ledger created under the group
>   Stock-in-Hand is used only for entering the opening and closing values"** and **"You cannot record a journal
>   voucher for ledgers created under the group Stock-in-Hand."** The vendor never posts a purchase to such a ledger,
>   so how one is charged on the integrated basis is OURS.

### IV-358 · **On the inventory-derived basis, a Stock-in-Hand ledger's movement in a voucher that also carries a Balance-Sheet leg is charged to the trading account as purchases** (wave 13, track ia; T2-180)

| | |
|---|---|
| **Severity** | **HIGH before this track (a wrong Net Profit and an unbalanced Balance Sheet), fixed. Class C (ours). Area: RPT.** |
| **What TallyPrime does** | A Stock-in-Hand ledger carries only opening and closing values; the shape cannot arise. |
| **The defect** | We accept a Purchase item invoice whose value leg is a Stock-in-Hand ledger (`VoucherValidator.IsStockLegLedger`; not changed — refusing it needs a legacy-book decision). On the inventory-derived basis `ProfitAndLoss` skipped every Stock-in-Hand ledger and `BalanceSheet` suppressed it, so the purchase was charged nowhere: purchase 100 @ 10.37 to Stock-in-Hand, sale 40 @ 14.21, Net **1,190.60** where the truth is **153.60**, Balance Sheet 2,227.60 against 1,190.60 (out by exactly 1,037.00). |
| **What we ship** | `InventoryDerivedStock.StockPostings` (new) classifies every counted voucher whose Stock-in-Hand legs net to S ≠ 0. When ANY other leg is a Balance-Sheet ledger (supplier, cash, bank), S is charged per Stock-in-Hand ledger as a trading expense: a line under the stock ledger's own name (Enter drills into its vouchers), rolled up under *Purchase Accounts* in Alt+F1, inside Gross Profit. A credit (a return to the supplier through the stock ledger) charges a negative amount. The voucher filter is the one IV-336 uses (in-window movement under Alt+F2, else cumulative under the optional scenario), so a purchase dated before an Alt+F2 window is the window's opening stock, not a second charge. The Balance Sheet needs no change: the stock ledger stays suppressed and the folded Net Profit now carries the charge. Books (as-posted) basis unchanged. 🔴 **Amended by the wave 13 review of track `ia`: the charge applies only to an ITEM INVOICE (a voucher with inventory lines).** An accounting-only posting to a Stock-in-Hand ledger is a value adjustment (the vendor's stock ledger *"is used only for entering the opening and closing values"*), so it keeps the pre-track IV-336 treatment even against a Balance-Sheet ledger. As first built, a closing-stock journal Dr Stock-in-Hand / Cr the seeded *Profit & Loss A/c* ledger was charged as a purchase, double-counting the value (Net Loss 468.60 where the truth is Net Profit 153.60) while the sheet still balanced, so no invariant saw it; an item-master opening whose accounting side was booked Dr Stock-in-Hand / Cr Capital was charged twice the same way. **Still open (pre-existing, not introduced here):** on the derived basis such an accounting-only posting's Balance-Sheet counter-leg has no counterpart, so that sheet does not balance; the reviewer's test asserts only the Net Profit and deliberately does not pin the sheet. |
| **Tests** | `InventoryDerivedStockLegPurchaseTests.A_stock_in_hand_value_leg_is_charged_as_purchases_and_the_sheet_balances` (Plain 153.60; Discount 190.60; Journal 153.60 — horizontal detailed and Alt+F1, vertical Gross 153.60, Balance Sheet detailed and Alt+F1 with equal sides, all off the CSV and the screen rows of a book reloaded through a fresh `CompanyStorage`). `…A_purchase_before_an_Alt_F2_window_is_opening_stock_not_a_second_charge`. Mutations (each logged before it was made and reverted; `Apex-Review-Artifacts/w13/ia-mutations.log`): **M1** never adding the charge line reddens all three rows; **M3** leaving the charge out of Gross Profit reddens all three rows (vertical trading block); **M4** the pre-track behaviour (contra in every voucher, no charge) reddens all three rows. Review addition: `…An_accounting_only_stock_posting_against_a_Balance_Sheet_ledger_is_not_charged_as_a_purchase` (ProfitAndLossLedger and Capital rows, Net 153.60 on horizontal detailed / Alt+F1 and vertical); mutation **R5** (dropping the item-invoice condition) reddens both rows (Net -468.60). |

### IV-359 · **The IV-336 contra is limited to a genuine closing-stock posting — one whose every other leg is a P&L ledger** (wave 13, track ia; T2-180)

| | |
|---|---|
| **Severity** | **MEDIUM before this track (a Discount Received leg on such a purchase was stripped from income), fixed. Class C (ours). Area: RPT.** |
| **What TallyPrime does** | Not documented (the vendor refuses the voucher that IV-336 handles). |
| **The defect** | `InventoryDerivedStock.StockPostingContra` removed opposite-side P&L legs up to the size of S in ANY voucher touching a stock ledger. On the purchase above with the credit split Supplier 1,000.00 + Discount Received 37.00 it removed the 37.00 discount: Net 1,190.60 where the truth is 190.60. |
| **What we ship** | The contra applies only when every non-stock leg of the voucher is a P&L ledger (the Dr Stock-in-Hand / Cr Direct Income closing-stock journal IV-336 exists for, whose behaviour is unchanged: still 153.60). Any voucher with a Balance-Sheet leg is charged instead (IV-358) and keeps every P&L leg. **This amends IV-336's "What we ship" cell, which still describes the contra as applying to any voucher.** |
| **Tests** | As IV-358 (the Discount row: Discount Received 37.00 present, Net 190.60; the Journal row: the closing-stock adjustment ledger absent, 622.20 once). Mutation **M2** (charge AND keep applying the contra on a Balance-Sheet voucher) reddens the Discount row alone. The four IV-336 shapes in `InventoryDerivedStockStatementTests` stay green. |

### IV-360 · **F12 *Show with Gross Profit* splits the horizontal P&L into a Trading Account and a Profit & Loss A/c joined by "Gross Profit c/o" / "Gross Profit b/f"** (wave 13, track ia; census 11.2 clause (4), closes IV-333 (b))

| | |
|---|---|
| **Severity** | **LOW. Class B: the option, its purpose and its horizontal-only scope are the vendor's; the rows are ours. Area: RPT.** |
| **What TallyPrime does** | As quoted above: Yes splits the P&L to show the trading profit; horizontal form only. |
| **What we ship** | A checkbox *Show with Gross Profit* in the report's F12 panel, shown on the Profit & Loss A/c with no comparative column, and hidden at once while the panel's *Show Vertical Profit & Loss* is ticked (vertical wins if both were set). Yes gives: **Trading Account** — Income (trading income lines, *Closing Stock* on the inventory-derived basis, and *Gross Loss c/o* when a loss) / Expenses (*Opening Stock*, trading expense lines, and *Gross Profit c/o* when a profit), the two totals equal; **Profit & Loss A/c** — Income (*Gross Profit b/f*, indirect income) / Expenses (*Gross Loss b/f*, indirect expenses), Total Income − Total Expenses = the Net Profit row. The c/o and b/f amounts are the engine's Gross Profit; the trading split is the set Gross Profit is computed over. Alt+F1, hide-zero, percentages and the Alt+F12 view act within each block and never on the c/o / b/f lines. Saved views carry the flag in the JSON blob (no migration). **Ours, not the vendor's:** the c/o / b/f labels, the stacked (not side-by-side) layout, which is the same stacked layout the default form already uses (IV-333 (c), still not built: a two-sided horizontal form). |
| **Tests** | `ProfitAndLossShowWithGrossProfitTests.Show_with_Gross_Profit_splits_the_horizontal_form_and_both_blocks_foot_on_screen_csv_and_pdf` (profit book: trading 1,190.60 both sides, c/o 153.60, Net 162.73; loss book: trading 1,037.00, Gross Loss c/o 213.60, Net Loss 204.47; detailed and Alt+F1; foots read off the emitted CSV; c/o, b/f and the amount drawn in the PDF). `…Show_with_Gross_Profit_is_horizontal_only_and_P_and_L_only`. `…Save_View_round_trips_Show_with_Gross_Profit_through_a_fresh_store`. `…F12_Show_with_Gross_Profit_by_keyboard_splits_the_form_and_Vertical_hides_the_box` (real `MainWindow`: F12, Space on the realised box, Ctrl+A; then ticking Vertical hides the box). Mutations: **G1/G1b** dropping the c/o line (profit / loss branch), **G2/G2b** dropping the b/f line, **G3** never dispatching to the split form, **G4** not saving the flag, **G5** the panel not applying it, **G6** the panel box not hiding under Vertical, **G7** the report offering it on the vertical form, **G8** putting indirect income in the Trading Account — each reddens at least one of the four tests (log as IV-358). |

## 2AI. ADDED 2026-11-24 — WAVE 13 TRACK `ib`: A SERVICE LEDGER SAVED WITHOUT TICKING GST APPLICABLE FILES ITS GROUP'S SAC, AND A LINKED NOTE ON IT NETS TABLE 12 (census rows 6.4 IV-319(a), 6.12 `T2-167`, IV-368..IV-371)

> **This track's block is IV-368..IV-377** (the wave orchestrator's assignment, which overrides the plan file's
> IV-350..354). It takes **IV-368..IV-371** (the reviewer added IV-372) and leaves IV-373..IV-377 unused. No schema change.
>
> **Sources opened BY CONTENT on 2026-11-24 (R7, ruling 14):**
> - `help.tallysolutions.com/india-gst-manage-hsn-code-sac-and-tax-rates-tally/` ("HSN/SAC & GST Rate Hierarchy in
>   TallyPrime", updated 23 Feb 2026): "There are different places in TallyPrime where you can define the GST rate
>   and HSN/SAC details" (sales/purchase ledgers, ledger groups, stock items, stock groups, the company); the
>   Ledger hierarchy is the default; "TallyPrime first checks the ledger for the details." The page does NOT
>   discuss a ledger that carries no GST details, nor a default for GST applicability.
> - `help.tallysolutions.com/set-up-service-ledgers-for-gst/` ("How to Set Up Service Ledgers for GST in
>   TallyPrime", updated 1 Sep 2026): set GST applicability to Applicable, specify the SAC and rate, set Type of
>   Supply to Services. It states no default and does not say what happens when applicability is left unset.
> - `einv-apisandbox.nic.in/version1.03/generate-irn.html` (NIC), item validation 3: "If Is Service is selected,
>   then the HSN codes must belong to services."
>
> So ticking GST Applicable by default is NOT grounded (the brief forbids it), and how a no-block ledger files is
> **OURS**, built on the vendor's hierarchy walk.

### IV-368 · A no-block income/expense ledger whose walk declares a chapter-99 SAC is a service leg (census 6.4, closes IV-319(a))

| | |
|---|---|
| **Severity** | **HIGH. Class C (ours). Area: GST (census 6.4).** A taxed supply filed nowhere on two returns and a government-portal document. |
| **What TallyPrime does** | Walks Ledger → Group → … → Company for rate and HSN/SAC (quotes above). Silent on a ledger with no GST details. |
| **What we ship** | **OURS.** `Gstr1.IsNoBlockServiceLedger(company, ledger)` admits a ledger with NO `SalesPurchaseGst` block to `Gstr1.ServiceLegs` when it is an income/expense (P&L) ledger, is not `Round Off` (`GstService.RoundOffLedgerName`), is not under Stock-in-Hand or Duties & Taxes, has no `GstClassification`, AND `GstReportSupport.HsnSacOf(company, null, ledger)` (the group, then company, walk) returns a code beginning `99` — the SAC chapter. Every reader of `ServiceLegs` moves with it, by construction: GSTR-1 Table 12 and so GSTR-9 Table 17 (`AccumulateServiceHsn`), the INV-01 writer (`ServiceLegsByRate`, `NonTaxableServiceLegs`, the T1-79/T1-81 refusals), the printed service invoice (`ProjectServiceInvoice`), and the predicate `GstReportSupport.IsServiceAccountingInvoice` (whose footing conjunct used to fail, because the projection held the tax but not the leg). `Gstr3b.cs` and `LedgerMasterViewModel.cs` are not edited; `Gstr3b.ExemptValueOf` reads `ServiceLegs` and so gains the exempt no-block leg (IV-369). INV-01 `IsServc` now reads `Gstr1.IsServiceSupplyLeg`: a block's own Type of Supply when there is one, else Y (a no-block leg is admitted only on a SAC, which NIC's validation 3 requires for Y). **Measured before** (origin/main 6f8c936, a ledger keyed on the master with the box unticked under Sales Accounts declaring 998311 / 18%, ₹12,345.67): Table 12 no 998311 row; Table 17 empty; INV-01 `HsnCd ""` / `IsServc "N"`; print refused. **After:** Table 12 998311 1,234,567 / 111,111 / 111,111 paisa; Table 17 == Table 4 == 3.1(a); INV-01 `HsnCd 998311` / `IsServc Y`; PDF `(998311) Tj` and `(12,345.67) Tj`. **Deliberately left out:** a no-block ledger whose walk lands on a GOODS HSN (nothing states the supply's nature; a goods accounting invoice stays as on main), a Balance-Sheet ledger, Round Off, and a ledger with no code anywhere (the plain As-Voucher sale, ER-13, still `HsnCd ""` per `PINNED_an_income_ledger_with_no_declared_HSN_or_SAC_still_emits_an_empty_HsnCd`). The `99` test is ours; no vendor page states it. |
| **Tests** | `NoBlockServiceLedgerFilingTests.An_unticked_service_ledger_under_a_sac_group_files_on_every_reloaded_document` (Desktop; ledger saved on the realised Ledger master with the real Ctrl+A and the GST box untouched; Accounting Invoice reached by Ctrl+H and accepted with Ctrl+A; read off a fresh `CompanyStorage`). `NoBlockServiceLedgerPredicateTests` (Ledger) pins the boundary. Mutations, each reverted at once: **B1** (`IsNoBlockServiceLedger` returns false, main's behaviour) reddens both Desktop tests (Table 12 `Assert.Single` no match; exempt 123,457 vs 0) and the Persistence T2-167 test; **B2** (`IsServiceSupplyLeg` no-block arm false) reddens the clause test at `IsServc` (Expected "Y", Actual "N"); **B4** (Round Off check removed) reddens `Round_off_is_never_a_service_leg_even_under_a_company_sac`; **B5** (`99` test removed) reddens `A_no_block_ledger_whose_walk_lands_on_a_goods_hsn_is_not_a_service_leg`; **B6** (P&L test removed) reddens `A_balance_sheet_ledger_is_not_a_service_leg_under_a_company_sac`. |

### IV-369 · A no-block service leg takes its taxability from the walk, so a group declaring Exempt files it as exempt

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (ours). Area: GST (census 6.4 / 6.12).** |
| **What we ship** | **OURS**, the same reading IV-316 (5) gives a rate-less block. `Gstr1.IsNonTaxableServiceLedger` asks `GstService.ResolveRate(null, ledger, voucher.Date)` for a no-block service leg as it already did for a rate-less Taxable block; an unresolved walk stays taxable (ER-5). Measured before on main: the same unticked ledger under Sales Accounts declaring Exempt / 999293, ₹1,234.57: GSTR-1 exempt bucket **0**, 3.1(c) 0, no 999293 row. After: GSTR-1 exempt == 3.1(c) == GSTR-9 Table 5 == 123,457 paisa, a zero-tax 999293 Table 12 row, 9C 5R 0. Same exposure as IV-316 (5): the taxability is resolved from today's masters at the voucher's date. |
| **Tests** | `NoBlockServiceLedgerFilingTests.An_unticked_service_ledger_under_an_exempt_sac_group_files_as_exempt_in_every_return`. **B3** (the no-block arm returns false) reddens it (Expected 123457, Actual 0); B1 reddens it too. |

### IV-370 · `T2-167` — the linked note on a no-block service ledger nets Table 12 (census 6.12)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (ours). Area: GST (census 6.12).** |
| **What we ship** | **The goods half of `T2-167` was already fixed on main by IV-297 (wave 10)**: `BuildTable9B` nets each linked outward note into the HSN summary, and `LinkedNoteHsnAndExemptReloadTests` passes on 6f8c936 (re-run in this track's gate). The service half rides the same call (`AccumulateHsn` → `AccumulateServiceHsn` → `ServiceLegs`) and was dead for a no-block ledger, so a service sale and a credit note linked to it filed nothing in Table 12. With IV-368 both are read, signed: sale ₹12,345.67 and linked credit note ₹4,000.01 at 18% file a 998311 row of 834,566 / 75,111 / 75,111 paisa; Table 17 == Table 4 == 3.1(a); 9C Table 11 and 5R 0; still one `cdnr` document. No code beyond IV-368. |
| **Tests** | `NoBlockServiceLinkedNoteReloadTests.A_linked_credit_note_on_a_no_block_service_ledger_nets_table_12_so_table_17_equals_3_1_a` (Persistence; built on the domain, reloaded through a fresh `SqliteCompanyStore`; JSON bytes). **B1** reddens it (Table 12 empty); **B7** (the `AccumulateHsn` call in `BuildTable9B` disabled) reddens it (Expected 834566, Actual 1234567). |

### IV-371 · What this track did NOT do

| | |
|---|---|
| **What we ship** | **Not changed:** the Ledger master still opens GST Applicable unticked (no vendor default). A no-block ledger under a GOODS HSN in an Accounting Invoice is not a service leg (no Table 12 row, as on main). `GstReportSupport.ResolveValueLedger` / `BucketingValueLedger` still prefer a ledger with a block. ~~`TaxedLegsCarryTheirTax` cannot see a no-block leg's rate (it reads the declared block), so a no-block taxable leg billed at NIL GST is not demoted by that conjunct.~~ 🟡 **Superseded by the reviewer's fix, IV-372 (R-F1).** **Not keyed:** the group's 998311 block is written on the domain in the Desktop test (as `LedgerMasterGstBlockServiceLegTests` does), and the T2-167 credit note is built on the domain (a Credit Note has no Accounting Invoice mode), not by keys. Row 6.12's O1-O4 and `T2-166` / `T2-176` are untouched. |

### IV-372 · REVIEWER's fixes to IV-368: the F9 nil-GST demotion and a deduction leg (wave 13 ib review, commit `611cf29`)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (ours). Area: GST (census 6.4).** Both were regressions of the builder's head against main, measured on a reloaded book. |
| **What we ship** | **OURS.** **R-F1:** an accounting invoice posted with NO tax leg (GST off when keyed) on a no-block ledger, under a group later classified 998311 / 18%, became `IsServiceAccountingInvoice` True on the builder's head, so it would print as a "Tax Invoice" at NIL GST (main: False; the F9 guarantee pinned by `InvoicePrintFootingTests` held only for a blocked ledger). `GstReportSupport.TaxedLegsCarryTheirTax` now asks `DeclaresNonZeroRate`: a block's own rate as before, else the walk's resolved rate (the same resolve `IsNonTaxableServiceLedger` already makes for a no-block leg). It can only demote; an unresolved walk and a zero rate are left alone. **R-F2:** under a company-level SAC, a no-block Discount Allowed DEBIT on a sale was admitted and its magnitude added to Table 12 / GSTR-9 Table 17 (11,000.01 against 3.1(a) 9,000.01; main 10,000.01). `Gstr1.ServiceLegs` now admits a no-block leg only on `NaturalServiceLegSide`; a null side admits none. The gross-vs-net question for a deduction on a BLOCKED leg is pre-existing (T1-79) and unchanged. |
| **Tests** | `NoBlockServiceLegReviewTests` (Persistence, reloaded through a fresh `SqliteCompanyStore`). **MF1** (the no-block arm of `DeclaresNonZeroRate` returns false) reddens `An_untaxed_invoice_on_a_no_block_ledger_under_a_taxed_sac_group_is_not_a_tax_invoice` (Expected False, Actual True). **MF2** (natural-side conjunct dropped) reddens `A_no_block_discount_debit_on_a_sale_under_a_company_sac_is_not_added_to_table_12` (Expected [Consulting], Actual [Discount Allowed, Consulting]). The zero-rated control stays a tax invoice. |

## 2AJ. ADDED 2026-11-24 — WAVE 13 TRACK `ic`: NATURE OF REMITTANCE (SCHEMA v71), GO TO > ALTER MASTER, ALTER AND DELETE ON THE NATURE OF GOODS MASTER, AND THE T2-181 RESIDUALS (census rows 6.28, 6.36, T2-181, IV-378..IV-387)

> **This track's block is IV-378..IV-387** (the orchestrator's assignment, which overrides the wave plan's IV-360..364;
> the section letter `2AJ` is the plan's). IV-386 and IV-387 are **unused** and are left unallocated rather than
> padded.
>
> **Vendor ground** (TallyPrime), each opened BY CONTENT on 2026-11-24:
> - `help.tallysolutions.com/tds-faq-tally/` — under *"Is TallyPrime's TDS Nature of Payment updated with the new
>   Nature of Remittance notified by the department?"*: the product does not yet carry it, and the user is told to
>   **"manually enter the applicable Nature of Remittance in the Nature of Payment master."**, the entered value being
>   exported in the non-resident e-return (the page names the department's TDS Form 144).
> - `help.tallysolutions.com/tally-prime/india-tds/form-27q-tally/` — FVU 8.2, *Field 36: Nature of Remittance*:
>   **"Enter the applicable numeric Nature of Remittance code in Field 36 as per Annexure 8."**; and, for Field 33,
>   **"Press Alt+G (Go To) > Create Master/Alter Master > TDS Nature of Payments."**
> - `help.tallysolutions.com/tcs-faq-tally/` — under the question on TCS rates revised to 2%: **"Press Alt+G (Go To) >
>   Alter Master > TCS Nature of Goods and press Enter."**, **"Select the required TCS Nature of Goods and press
>   Enter."**, and the rate is entered on the existing master; under *"Can I update Section and Payment code in existing
>   TCS Nature of Goods master?"*: **"Updating Section or Payment code in existing TCS Nature of Goods will affect the
>   payment entries"** and **"We recommend you to create a new Nature of Goods"**.
> - `help.tallysolutions.com/create-tds-masters/` — gives only the CREATE route (*Create Master > TDS Nature of
>   Payments*); it does not mention Alter Master or Nature of Remittance. `help.tallysolutions.com/tcs-nature-of-goods/`
>   is a reference list of natures with section and payment codes; it gives no route and no field list.
>
> **No vendor page opened says anything about DELETING a Nature of Goods.** Every deletion rule in IV-382 is ours.

### IV-378 · **Nature of Remittance is entered on the Nature of Payment master and stored (schema v71) — but no return files it** (wave 13, track ic)

| | |
|---|---|
| **Severity** | **MEDIUM before this wave (census 6.28 clause i, IV-343: no field). Class A (cloned) for a remittance code entered on the master; Class C (ours) for digits-only validation and for capturing a value nothing exports. Area: TDS.** |
| **What TallyPrime does** | The FAQ tells the user to enter the applicable Nature of Remittance in the Nature of Payment master and says the value is exported in the non-resident e-return; the Form 27Q page calls it a numeric code (Field 36, Annexure 8). |
| **What we ship** | A **Nature of Remittance** box on the Nature of Payment form (sharing the Name row, so the form's height is unchanged), captured on **Create** and on **Alter** (Ctrl+A), pre-filled on Ctrl+Enter, stored in the new nullable column `nature_of_payment.nature_of_remittance` (`Schema.MigrateV70ToV71`, `SchemaDowngrade.V71ToV70`), and carried by the canonical JSON/XML export and import (omitted when blank, so existing exports are byte-identical). Blank means none; anything else must be digits only (`NatureOfPayment.NormalizeNatureOfRemittance`), refused by name otherwise. 🔴 **This product has no Form 27Q (nor the 2025-Act successor the vendor page names), so the value is captured, stored and round-tripped, and NOTHING FILES IT.** No list of valid codes is shipped: Annexure 8 is not reproduced on any vendor page opened. |
| **Tests** | `NatureOfPaymentRemittanceAndAlterMasterTests.Nature_of_remittance_is_captured_on_create_and_alter_and_read_back_from_a_fresh_store`; `NatureOfRemittanceV71SchemaTests` (a real v70 book climbs with every nature row, ledger default and TDS line intact and nothing back-filled; migrated contract equals CreateV1; the downgrade keeps the PK and index; written and read back off a fresh store handle); `CanonicalNatureOfRemittanceRoundTripTests` (JSON and XML byte-stable, landing on the target's own nature; absent when blank). |

### IV-379 · **Go To (Alt+G) > Alter Master reaches the Nature of Payment and the Nature of Goods** (wave 13, track ic)

| | |
|---|---|
| **Severity** | **LOW. Class A (cloned) for the route; Class C (ours) for the picker labels and for "TDS Nature of Payment" singular (the vendor writes "Payments"). Area: TDS / TCS.** |
| **What TallyPrime does** | Alt+G > Alter Master > TDS Nature of Payments / TCS Nature of Goods, then select the nature and press Enter. |
| **What we ship** | The Gateway's Masters section gains an **Alter Master** group (only when TDS or TCS is on). It holds **TDS Nature of Payment** and **TCS Nature of Goods** (each only when its tax is on); each opens a data-driven picker of the company's own natures, labelled *code - name* (so a typed letter filters), and Enter opens that nature's alteration screen through the same opener Ctrl+Enter on the master's own list uses. Go To indexes the menu, so Alt+G, typing "TCS Nature of Goods" and Enter lands on the picker. Supersedes the route clause of IV-340 ("alteration is reachable only from the master's own list"). |
| **Tests** | `NatureOfPaymentRemittanceAndAlterMasterTests.Go_To_Alter_Master_reaches_and_alters_a_nature_of_payment`, `…Go_To_Alter_Master_reaches_and_alters_a_nature_of_goods` (Alt+G, the realised search box, arrows, Enter, Ctrl+A, read back off a fresh store), `…Alter_Master_is_gated_on_the_statutory_features`. |

### IV-380 · **Alter Master lists only the two statutory masters** (wave 13, track ic)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours, a narrowing). Area: navigation.** |
| **What TallyPrime does** | Alter Master is the route to every master (ledger, group, godown, currency and so on). |
| **What we ship** | Only the Nature of Payment and the Nature of Goods are listed. Every other master is still altered from its own list (Ctrl+Enter), as IV-29 and the existing alter arms record. Widening this group is not this wave's work. The group is hidden in a company with neither TDS nor TCS, so that company's Gateway is unchanged. |
| **Tests** | `NatureOfPaymentRemittanceAndAlterMasterTests.Alter_Master_is_gated_on_the_statutory_features`. |

### IV-381 · **A Nature of Goods can be altered — name, both rates and the threshold — predefined natures included; the collection code is locked on a predefined nature and refused on a posted one** (wave 13, track ic)

| | |
|---|---|
| **Severity** | **MEDIUM before this wave (census 6.36: create-only, so a wrong seeded TCS rate had no remedy in-app). Class A (cloned) for altering a predefined nature's rate on the existing master and for the warning against changing codes; Class C (ours) for turning that warning into a refusal, for the predefined code lock, and for the threshold being editable on the same form. Area: TCS.** |
| **What TallyPrime does** | The TCS FAQ changes a predefined nature's rate by altering the existing master, and warns that changing the Section or Payment code of an existing nature affects payment entries, recommending a new nature instead. |
| **What we ship** | The Nature of Goods screen mirrors the Nature of Payment one (PR #214): the arrows walk the list, **Ctrl+Enter** opens *Nature of Goods Alteration* pre-filled, **Ctrl+A** saves through `Accept` (the button runs the same). `NatureOfGoods.WithTerms` keeps the id, the base-includes-GST flag, the effective date and the §206C(1H) legacy gate; `TcsConfig.ReplaceNatureOfGoods` replaces in place. `NatureOfGoodsRules.EnsureAlterable` (a NEW file) locks the code of a predefined nature (the realised box is read-only) and refuses a code change on a custom nature a posted TCS line carries, naming the vouchers. A failed save puts the original back. The save reports how many live vouchers the new figures would have assessed differently (the IV-383 measure); posted lines keep their stored rate and amount. `SeedTdsTcsRates` is unchanged; §206C(1G) is out of scope and still absent. |
| **Tests** | `NatureOfGoodsAlterDeleteTests.Altered_predefined_rate_and_threshold_persist_and_drive_the_next_TCS_collection`, `…Predefined_collection_code_is_locked_and_a_forced_change_is_refused_by_name`, `…Custom_nature_with_posted_TCS_refuses_a_code_change_but_accepts_a_rate_change`, `…A_refused_save_rolls_the_alteration_back_out_of_the_shared_book`; `NatureOfGoodsAlterDeleteRulesTests.Replace_keeps_id_position_and_the_legacy_gate_and_publishes_the_new_terms`, `…EnsureAlterable_locks_codes_on_predefined_and_posted_natures_only`. |

### IV-382 · **Alt+D then Y deletes a custom Nature of Goods; a predefined nature, or one a posted TCS line, a ledger or a stock item uses, is refused by name** (wave 13, track ic)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours) throughout: no vendor page speaks to deleting a Nature of Goods. Area: TCS.** |
| **What TallyPrime does** | Not documented on any page opened. |
| **What we ship** | The screen joins the shared master-list arm (both hand-maintained lists in the shell: `MasterListScreen` and the Alt+D switch), so Alt+D raises the Y/N confirmation and Y runs `NatureOfGoodsRules.EnsureDeletable`. It refuses: a **predefined** nature; one **posted TCS lines** carry, cancelled vouchers included, naming the vouchers; one a **ledger** names; one a **stock item** names (`TcsService.ResolveNature` reads the item's nature first, so an orphaned item id would silently stop collecting). None of these references has a foreign key in the store. Alt+D is inert while altering. The highlight is restored by id after every list rebuild, so a Create that re-sorts the list cannot move the next Alt+D onto a neighbour. |
| **Tests** | `NatureOfGoodsAlterDeleteTests.Delete_of_a_predefined_nature_is_refused_by_name`, `…Delete_refuses_natures_a_ledger_or_stock_item_names_and_deletes_an_unused_one`, `…Delete_refuses_a_nature_a_posted_and_cancelled_TCS_line_carries`, `…After_a_create_re_sorts_the_list_Alt_D_deletes_the_master_still_highlighted`, `…Alt_D_is_inert_on_the_alteration_screen`; `NatureOfGoodsAlterDeleteRulesTests.EnsureDeletable_refuses_predefined_posted_ledger_and_stock_item_by_name`. |

### IV-383 · **T2-181: the alteration warning counts only the live vouchers the new figures move** (wave 13, track ic)

| | |
|---|---|
| **Severity** | **LOW (wording and test coverage; no wrong figure). Class C (ours): no vendor page speaks to this warning. Area: TDS / TCS.** |
| **What TallyPrime does** | Not documented. |
| **What we ship** | ~~The Nature of Payment save counted `VouchersCarrying` whenever any figure moved~~ — that included cancelled vouchers (which cannot be altered) and vouchers the new figures leave untouched. `NatureOfPaymentRules.VouchersMovedBy` now computes each live posted TDS line's withholding twice with the one engine (`TdsService.ComputeWithholding`, old terms and new, over the line's own assessable value, deductee and date, the voucher excluded from its own prior aggregate) and counts the voucher when the rate or the amount differs — exactly the vouchers whose next alteration `ApplyReCarve` would refuse because of this change, so the message now says "is now refused" without the old "wherever" qualifier. A deductee that no longer resolves is counted (the warning over-states rather than hides). `NatureOfGoodsRules.VouchersMovedBy` is the TCS mirror. 🔴 **One existing test pinned the overstatement and was updated:** `NatureOfPaymentAlterVerifierTests.Threshold_alteration_leaves_a_voucher_whose_deduction_it_does_not_move_alterable` asserted the "1 voucher already posted" sentence on an alteration that moves nothing; it now asserts the sentence is absent (the voucher-alterable half of that test is untouched). The rollback on a failed save and the highlight-restore by id, unpinned at wave 12, are now pinned. |
| **Tests** | `NatureOfPaymentRemittanceAndAlterMasterTests.The_alteration_warning_counts_only_live_vouchers_the_new_figures_move`, `…A_refused_save_rolls_the_nature_of_payment_alteration_back_out_of_the_shared_book`, `…After_a_create_re_sorts_the_list_Alt_D_deletes_the_nature_of_payment_still_highlighted`; `NatureOfGoodsAlterDeleteRulesTests.VouchersMovedBy_counts_only_live_vouchers_whose_withholding_the_new_terms_change`, `…Nature_of_goods_VouchersMovedBy_excludes_cancelled_and_unmoved`. **Review fix (wave 13 ic review):** as first built, the count recomputed WITHOUT the posted rate / assessable / TDS that the re-carve hands the engine, so it missed a grandfathered §194C voucher a rate alteration makes unalterable and counted a §194-I voucher whose pinned outcome keeps it alterable; it now hands in the same three carriers — `NatureOfPaymentMovedByGrandfatheringTests.A_grandfathered_194C_voucher_the_rate_alteration_makes_unalterable_is_counted`, `…A_194I_voucher_whose_posted_outcome_is_pinned_is_not_counted` (both red without the carriers). **Verifier fix (wave 13 ic):** the count still compared only old-terms against new-terms, so a RESTORING alteration (back to the rate a voucher was posted at, which makes it alterable again) counted it and the save said altering it "is now refused"; a voucher is now counted only when, in addition, the new-terms outcome differs from its POSTED rate or TDS — the comparison the refusal makes — `NatureOfPaymentMovedByGrandfatheringTests.Restoring_the_rate_a_voucher_was_posted_at_does_not_count_it`, `NatureOfPaymentAlterVerifierTests.Restoring_the_rate_a_voucher_was_posted_at_does_not_claim_its_alteration_is_now_refused` (by keys; the Day Book narration-only Ctrl+A is then accepted on a reloaded book). |

### IV-384 · **STILL NOT BUILT: dated rate history (Ctrl+I) on either master** (wave 13, track ic)

| | |
|---|---|
| **Severity** | ~~**MEDIUM. Class D (not built). Area: TDS / TCS.**~~ 🔴 **RETIRED 2026-12-02 (wave 14, track jc, schema v72): built on both masters — see IV-418..IV-422.** |
| **What TallyPrime does** | `create-tds-masters` offers Ctrl+I *TDS Details (History)* with Applicable-from dates; the TCS FAQ tells the user not to remove or alter the existing line of a revised nature because it affects recorded transactions. |
| **What we ship** | One set of figures per nature, as IV-343 records; out of this wave's scope by the plan (6.28 clause ii). The Nature of Goods now inherits the same consequence: an alteration changes the figures for every sale posted afterwards. |
| **Tests** | None for the unbuilt item. |

### IV-385 · **The v71 rung skips its ALTER on a file with no `nature_of_payment` table** (wave 13, track ic)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours; storage). Area: persistence.** |
| **What TallyPrime does** | Not applicable. |
| **What we ship** | Every real book holds `nature_of_payment` (v25 created it; CreateV1 carries it). Nineteen MINIMAL legacy fixtures in the persistence suite hand-build only the tables their own rung reads and then climb the whole ladder; this is the first rung since v25 to alter that table, so it probes `sqlite_master` and skips the ALTER when the table is absent. Nothing a reader sees changes: there is no row to carry a remittance. |
| **Tests** | The nineteen `Legacy_vNN_database_auto_migrates_…` tests (red without the probe, measured on this branch); `NatureOfRemittanceV71SchemaTests.A_real_v70_book_climbs_…` for the real path. |

## 2AK. ADDED 2026-11-24 — WAVE 13 TRACK `id`: OPTIONAL VOUCHERS LEAVE THE PICKERS AND STATUTORY REPORTS THAT SKIPPED ONLY CANCELLED ONES (T2-174; census row 5.7, IV-388..IV-397)

> **This track's block is IV-388..IV-397.** The section letter `2AK` is the wave plan's pre-assignment; the entry
> NUMBERS are the stable handle. (The wave plan's track text also names "IV-365..369"; the orchestrator's block
> assignment overrides it, and those numbers are not used here.)
>
> **Vendor ground** (TallyPrime), opened BY CONTENT 2026-11-24:
> - `help.tallysolutions.com/create-optional-voucher/` — Optional Vouchers record tentative or future transactions
>   **"without affecting your books of accounts"**; when the transaction is due you can **"make the entry regular to
>   include its accounting impact in the books of accounts"** by opening the voucher and pressing **Ctrl+L
>   (Regular)**. They are viewed in the Day Book and the Optional Vouchers Register, and can be included in a
>   Scenario.
> - **The page does NOT say** whether an Optional voucher is offered as a credit-note original, an advance
>   adjustment, an ITC-reversal anchor, or appears in an e-invoice / e-Way Bill list, a GST set-off, or a TDS/TCS
>   report or return. Every exclusion below is therefore ours, **by extension** of "without affecting your books of
>   accounts" — the same extension IV-334 made for the Material In / Out order picker.
> - **Citation correction:** the wave plan quoted the page as saying "remove the accounting impact". **That phrase is
>   not on the page** (re-fetched and checked 2026-11-24). The page's own words are the two quoted above. See IV-396.
>
> **No schema change.** Every fix is a one-clause filter. The engine verb Ctrl+L calls (`LedgerService.SetOptional`)
> is unchanged.

### IV-388 · **The §34 credit/debit-note original picker and the advance-adjustment invoice picker do not offer an Optional sale** (wave 13, track id)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (ours, by extension of the vendor's "without affecting your books of accounts"). Area: GST.** |
| **What TallyPrime does** | The Optional-voucher page says nothing about either picker. |
| **What we ship** | `VoucherEntryViewModel.BuildSection34Pickers` and the invoice half of `BuildAdvancePickers` now filter `!v.Cancelled && !v.Optional`. Before, a credit note could name an Optional sale as its original, which wrote a `GstCreditDebitNoteLink` (and a GSTR-1 cdnr row) against a supply that is not on the books; an advance could be adjusted against one. Regularising the sale (Ctrl+L) puts it back on both lists. **Review fix (wave 13):** a note POSTED while its original was Regular keeps that link when the original is later marked Optional: `RehydrateSection34From` puts that one original back on alteration (as it does for a T2-164 legacy purchase), because the filter alone sent the re-opened note to the consolidated branch and re-accepting it rewrote the link to `OriginalInvoiceVoucherId` null, which regularising the original did not undo. Pinned by `OptionalOriginalNoteAlterationTests.Altering_a_note_whose_original_sale_was_later_made_optional_keeps_the_posted_link`. **Verifier fix (wave 13):** the review fix re-opened the leak on the DUPLICATE door. Alt+2 runs the same rehydration, so a copy of such a note kept the Optional sale selected and Ctrl+A posted a NEW note with a link naming it by id. `DetachAsDuplicate` now takes that original off the copy's picker and moves the copy to the consolidated reference with the original's number and date, which is where a duplicate of a note whose original was cancelled already lands. Pinned by `OptionalOriginalNoteAlterationTests.Duplicating_a_note_whose_original_sale_was_later_made_optional_does_not_link_the_optional_sale` (driven through `RequestDuplicateHighlightedVoucher` on the Day Book of a reloaded book). |
| **Tests** | `OptionalFilterSweepPickerTests.The_section_34_original_invoice_picker_does_not_offer_an_optional_sale_until_regularised`, `…The_advance_adjustment_invoice_picker_does_not_offer_an_optional_sale_until_regularised` (each over a book reloaded through a fresh `CompanyStorage`, then regularised on that reloaded book, saved and reloaded again). Mutations: removing `&& !v.Optional` from either filter reddens its own test by name, and only that test. |

### IV-389 · **Generate e-Invoice and Generate e-Way Bill do not list an Optional voucher — unless it already holds a generated IRN / EWB** (wave 13, track id)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (ours, by extension). Area: GST.** |
| **What TallyPrime does** | Not documented on the Optional-voucher page. |
| **What we ship** | `GenerateEInvoiceViewModel.Rebuild` and `GenerateEWayBillViewModel.Rebuild` skip an Optional voucher, so no IRN or e-Way Bill is prepared for a supply that is not on the books. **OURS, deliberately:** an Optional voucher whose record is already `Generated` stays listed. These screens are the only route in the app to cancel an IRN / EWB; dropping the row would strand a live portal document, which is the exact trap the Alt+X blocker (`MainWindowViewModel.LiveStatutoryDocumentBlocker`) records for a cancelled voucher. A `Pending` or `Failed` record on an Optional voucher is not listed (nothing was sent to the portal). |
| **Tests** | `OptionalFilterSweepPickerTests.Generate_e_invoice_does_not_list_an_optional_sale_until_regularised`, `…Generate_e_invoice_keeps_an_optional_sale_that_holds_a_generated_irn`, `…Generate_e_way_bill_does_not_list_an_optional_sale_until_regularised`, `…Generate_e_way_bill_keeps_an_optional_sale_that_holds_a_generated_bill`. Mutations: deleting the skip line reddens the "does not list" test; dropping the Generated carve-out (`if (v.Optional) continue;`) reddens the "keeps" test — each by name, for each screen. |

### IV-390 · **Run Set-Off does not net an Optional cash discharge; Post ITC Reversal does not anchor to an Optional purchase; Record ISD Credit does not list an Optional receipt** (wave 13, track id)

| | |
|---|---|
| **Severity** | **MEDIUM (set-off: a wrong "still due" figure) / LOW (the two lists). Class C (ours, by extension). Area: GST.** |
| **What TallyPrime does** | Not documented on the Optional-voucher page. |
| **What we ship** | `RunSetOffViewModel.DischargedCashFor` skips an Optional 3B cash discharge, so the head it paid shows as still due until it is regularised (before, an Optional discharge read as paid and the screen asked for nothing). `PostItcReversalViewModel.BuildSourceVouchers` and `PrimaryHasAnchorablePurchase` (the same predicate, used by the second-registration refusal) skip an Optional purchase. `RecordIsdCreditViewModel.Rebuild` drops an Optional ISD receipt from the recorded list and its total. **Review finding F2 (wave 13) — FIXED:** `GstDepositService.AvailableCash` used to net the Optional cash draw, so Run Set-Off showed CGST Required 111.11 next to Available 88.89 and Pay Residual Cash refused as "underfunded" although the Electronic Cash Ledger's book balance was 288.89. `AvailableCash` now skips an Optional voucher on BOTH sides: an Optional draw has drawn nothing, and a PMT-06 challan whose deposit voucher is Optional has deposited nothing, until Ctrl+L makes it Regular. The cell is then in step with the cash ledger's own book balance. The one change also reaches DRC-03 cash payment, the Electronic Ledgers view and `EnsureCashAvailable`, all of which read `AvailableCash`. **Still open (pre-existing, not Optional):** a challan whose deposit voucher is CANCELLED is still counted as deposited. |
| **Tests** | `OptionalFilterSweepPickerTests.Pay_residual_cash_is_funded_by_the_cash_an_optional_discharge_did_not_draw` (Available 200.00 while the discharge is Optional; Pay Residual Cash posts one Regular CGST discharge of 111.11, read back off a second reload, cell then 88.89) and `…Pay_residual_cash_is_not_funded_by_an_optional_pmt06_deposit_until_regularised` (refused "CGST (need ₹111.11, have ₹0.00)" and nothing posted while the deposit is Optional; paid after it is regularised). Mutations: reverting the draw-side clause reddens the first with the exact F2 refusal; reverting the deposit-side clause reddens the second (it pays ₹222.22). `OptionalFilterSweepPickerTests.Run_set_off_does_not_net_an_optional_cash_discharge_until_regularised` (CGST Required 111.11 while the CGST discharge is Optional, 0.00 after), `…Itc_reversal_does_not_offer_an_optional_purchase_as_an_anchor_until_regularised`, `…Itc_reversal_refusal_does_not_point_at_an_optional_purchase_until_regularised`, `…Record_isd_credit_does_not_list_an_optional_receipt_until_regularised`. Mutations: removing the Optional clause at each of the four sites reddens its own test by name. |

### IV-391 · **Form 24Q: an Optional payroll voucher is not an Annexure I deductee row, and is not in Annexure II's gross salary or tax deducted** (wave 13, track id)

| | |
|---|---|
| **Severity** | **MEDIUM (a filed-return figure). Class C (ours, by extension). Area: PAY / TDS.** |
| **What TallyPrime does** | Not documented on the Optional-voucher page. |
| **What we ship** | `Form24Q.CollectDeductions`, `SumPostedTaxableGross` and `SumPostedSalaryTds` skip an Optional voucher. Filter only; no payroll feature changed. `CollectDeductions` was not in the wave plan's site list (the plan named the two Annexure II walks); it is the same report's third walk with the same defect, so it was fixed with them. |
| **Tests** | `OptionalFilterSweepStatutoryReportTests.An_optional_payroll_month_is_absent_from_form_24q_until_regularised` (April Optional: Q1 has 2 deductee rows and ₹16,250 deducted, Annexure II gross ₹13,75,000 and tax deducted ₹89,375; regularised: 3 rows, ₹24,375, ₹15,00,000, ₹97,500). Mutations: removing the Optional clause at each of the three walks reddens this test by name. |

### IV-392 · **Ledgers without PAN: an Optional no-PAN deduction adds no tax at the no-PAN rate** (wave 13, track id)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours, by extension). Area: TDS / TCS.** |
| **What TallyPrime does** | Not documented on the Optional-voucher page. |
| **What we ship** | `LedgersWithoutPan.Build`'s posted-line walk skips an Optional voucher (both its TDS and its TCS halves, which share the loop). The ledger-master supplement is untouched: a party with no PAN is still listed. |
| **Tests** | `OptionalFilterSweepStatutoryReportTests.An_optional_no_pan_deduction_adds_no_no_pan_tax_until_regularised` (₹20,000 while Optional, ₹30,864 after). Mutation: removing the Optional clause reddens it by name. |

### IV-393 · **TDS / TCS coverage: an Optional deduction or collection is not deducted, collected or outstanding** (wave 13, track id)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (ours, by extension). Area: TDS / TCS.** |
| **What TallyPrime does** | Not documented on the Optional-voucher page. |
| **What we ship** | `TdsCoverage.CollectUnits` and `TcsCoverage.CollectUnits` skip an Optional voucher. They feed TDS/TCS Outstanding, the §201(1A) / §206C(7) interest reports and the Nature-wise Summary's deducted/collected columns. The `order` counter still advances on a skipped voucher, so the remaining units keep the indices `Form26Q` / `Form27EQ` give them. **DIVERGENCE LEFT OPEN:** `Form26Q` and `Form27EQ` themselves still include an Optional voucher (see IV-395), so on a book holding an Optional TDS/TCS voucher these reports and the quarterly returns now disagree. |
| **Tests** | `OptionalFilterSweepStatutoryReportTests.Optional_tds_vouchers_are_not_deducted_not_outstanding_and_not_below_threshold_until_regularised` (194J(b) deducted ₹10,000 while Optional, ₹22,346 after), `…Optional_tcs_sales_are_not_collected_not_outstanding_and_not_below_threshold_until_regularised` (6CE collected ₹1,180, then ₹1,821). Mutations: removing the Optional clause from either coverage walk reddens its own test by name. |

### IV-394 · **TDS Not Deducted / TCS Not Collected and the Nature-wise Summaries' below-threshold columns skip an Optional voucher** (wave 13, track id)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours, by extension). Area: TDS / TCS.** |
| **What TallyPrime does** | Not documented on the Optional-voucher page. |
| **What we ship** | Both below-threshold walks in `TdsExceptionReports` (Not Deducted; Nature-wise Summary) and in `TcsExceptionReports` (Not Collected; Nature-wise Summary) skip an Optional voucher. **Not changed:** the "aggregate in window" these rows show comes from `TdsService` / `TcsService` projections, which still count an Optional voucher (IV-395). |
| **Tests** | As IV-393: one Optional below-threshold §194C payment (₹23,456.78) and one Optional 6CL sale (₹1,23,456.78). Not Deducted 1 row → 2 rows (Σ ₹12,345.67 → ₹35,802.45); 194C below-threshold count 1 → 2. Not Collected Σ ₹2,36,000 → ₹3,81,679; 6CL count 1 → 2. Mutations: removing the Optional clause at each of the four walks reddens its test by name. |

### IV-395 · **NOT FIXED: further Cancelled-only filters found by the re-grep on main** (wave 13, track id)

| | |
|---|---|
| **Severity** | **MEDIUM (Form 26Q / 27EQ and the TDS/TCS threshold engine), otherwise LOW. Area: TDS / TCS / GST / PAY.** |
| **What we ship** | The wave plan scoped this track to the listed sites and "touch nothing else". The re-grep of `origin/main` 6f8c936 found these further filters that skip a cancelled voucher but not an Optional one. Each was left as it is and is reported here, not decided: **returns** `Form26Q.cs:276`, `Form27EQ.cs:286` (an Optional deduction/collection is still in the quarterly return, which now disagrees with IV-393's reports); **challan liveness** `TdsCoverage.ChallanIsLive`, `TcsCoverage.ChallanIsLive`, `Form26Q.cs:364`, `Form27EQ.cs:368`, `ChallanReconciliation.cs:48, :88`, `TcsChallanReconciliation.cs:49, :89` (an Optional Stat-Payment still counts as a deposited challan); **threshold engine** `TdsService.cs:473`, `TcsService.cs:167` (an Optional voucher still counts toward the cumulative threshold of later postings); **GST engine** `GstDepositService.AvailableCash` (an Optional cash draw reduced the electronic cash balance) — **since FIXED (F2, see IV-390)**, `GstIsdCreditService.cs:193` (the duplicate-document check: an Optional receipt still blocks re-entry of its document number, which may be right); **advance receipts** `VoucherEntryViewModel.BuildAdvancePickers` outstanding-advance list (`FindVoucher(a.ReceiptVoucherId) is { Cancelled: false }`); **payroll** `PayrollComputationService.cs:483, :580, :608`, `PayrollVoucherService.cs:203`, `PayrollReportSupport.cs:56`, `PayHeadBreakup.cs:174`, `PayrollStatutorySummary.cs:145`, `Payslip.cs:161`, `ReportsViewModel.cs:1379` (default payroll month); **registers / other** `PosRegister.cs:53`, `MemorandumRegister.cs:39`, `ReversingJournalRegister.cs:41`, `MasterDeletionRules.cs:497`. Some of these may be right to keep (a register may list an Optional voucher, as the Day Book does); none was decided here. **Wave 14 (track jb, §2AM): the returns, challan-liveness, threshold-engine, ISD and advance-receipt sites above are now DECIDED — see IV-408..IV-413. The payroll and register sites remain open (IV-414).** |
| **Tests** | None. |

### IV-396 · **Citation correction: the vendor page does not say "remove the accounting impact"** (wave 13, track id)

| | |
|---|---|
| **Severity** | **Process. Class: mis-citation caught.** |
| **What TallyPrime does** | `help.tallysolutions.com/create-optional-voucher/` (re-fetched 2026-11-24) says Optional vouchers record transactions "without affecting your books of accounts", and that making one regular includes "its accounting impact in the books of accounts". |
| **What we ship** | The wave plan told this track to ground on the phrase "remove the accounting impact" on that page. The phrase is not there. Every comment and test this track wrote quotes the page's actual words instead. |
| **Tests** | n/a. |

### IV-397 · **Kept on purpose: the Scenario path still counts an Optional voucher** (wave 13, track id)

| | |
|---|---|
| **Severity** | **None (faithful). Class A. Area: RPT.** |
| **What TallyPrime does** | The Optional-voucher page says Optional vouchers can be included in a Scenario "to analyse their impact on reports". |
| **What we ship** | `LedgerBalance.CountsAsOf(v, asOf, scenario, company)` (`LedgerBalance.cs:70`) skips only a cancelled voucher and then lets the scenario decide on an Optional one. That is the vendor's Scenario behaviour and is deliberately not changed. `MultiVoucherPrintViewModel.cs:160` carries the Cancelled flag for printing and is not a filter. |
| **Tests** | Unchanged (the existing scenario tests). |

## 2AL. ADDED 2026-12-02 — WAVE 14 TRACK `ja`: PMT-06 CHALLAN LIVENESS, THE T2-185 NO-BLOCK SERVICE-LEG RESIDUALS, AND T2-166 PROVED (census rows 6.4 / 6.9 / 6.12, IV-398..IV-402)

> **This track's block is IV-398..IV-407** (orchestrator's assignment, overriding the wave plan's IV-398..402 block of
> five); IV-403..IV-407 are not used. The section letter `2AL` is the wave plan's pre-assignment.
>
> **Vendor ground** (TallyPrime), opened BY CONTENT 2026-12-02:
> - `help.tallysolutions.com/create-optional-voucher/` (last updated 2026-11-23) — Optional vouchers "record tentative
>   or future transactions without affecting your books of accounts"; making one regular is "to include its
>   accounting impact in the books of accounts".
> - `help.tallysolutions.com/tally-prime/accounting/accounting-faq/` (last updated 2026-06-10) — of a cancelled
>   voucher: "Voucher details will not be stored."
> - `help.tallysolutions.com/set-up-service-ledgers-for-gst/` (last updated 2026-09-01) — "Specify the SAC and GST Rate
>   details for the service." The page says nothing about a document posted with neither, and does not contain the
>   phrase "As per Company/Group".
> - Statutory: `einv-apisandbox.nic.in/version1.03/generate-irn.html`, "Validations on Items": "a minimum of 1 item
>   should be available"; the schema types `AssVal` `"minimum": 0` and has no `minItems` on `ItemList`.

### IV-398 · **A PMT-06 challan whose deposit voucher is Optional or Cancelled has deposited nothing** (wave 14, track ja)

| | |
|---|---|
| **Severity** | **MEDIUM (wrong figure on GSTR-9 Table 9 and on the QRMP deposit advisory). Class A (vendor-grounded). Area: GST.** |
| **What TallyPrime does** | An Optional voucher does not affect the books; a cancelled voucher keeps its number but its details are not stored (pages above). Neither is money in the electronic cash ledger. |
| **What we shipped** | `Gstr9.ReadTable9` (Table 9 paid-in-cash) and `GstQrmp.TaxCashDeposited` (the QRMP fixed-sum and already-deposited basis) summed every `GstChallan` with no voucher check; `GstDepositService.AvailableCash` and the Electronic Cash Ledger cells skipped an Optional deposit but not a Cancelled one (the residual IV-390 recorded). Measured on the fixture below on main: Table 9 paid-in-cash ₹6,234.61 against one live deposit of ₹1,234.57. |
| **What we ship now** | One predicate, `GstDepositService.ChallanCountsAsDeposited`: a challan counts only while its voucher is neither Optional nor Cancelled. All four readers use it; the Electronic Cash Ledger surfaces a cell only for a live deposit. A challan whose voucher is not on the book at all (only reachable by import; screen deletion of a challan voucher is refused) still counts, as before — the vendor does not speak to it. |
| **Tests** | `GstChallanLivenessReloadTests` (Persistence; three deposits CGST ₹1,234.57 live, CGST ₹2,000.01 cancelled, SGST ₹3,000.03 Optional, reloaded through a fresh `SqliteCompanyStore`): GSTR-9 JSON `tbl9_paid_in_cash_paisa` 123457; QRMP Q1 M1 `AlreadyDeposited` 1,234.57; a single Electronic Cash Ledger cell CGST/Tax 1,234.57 equal to the ledger balance; Ctrl+L's engine verb on the reloaded book brings the Optional deposit back everywhere (Table 9 423460). Mutations: M1 (drop the Gstr9 predicate) reddens the Table 9 and regularise tests; M2 (drop the QRMP predicate) the QRMP and regularise tests; M3 (predicate checks Optional only) all four; M4 (drop the cell skip) the Electronic Cash Ledger test. |

### IV-399 · **A rate-less block or an unresolved walk no longer passes as a zero-rated declaration** (wave 14, track ja — T2-185 (2)(3))

| | |
|---|---|
| **Severity** | **LOW (a document titled Tax Invoice at nil GST). Class B — OURS where the vendor is silent. Area: GST / PRINT.** |
| **What TallyPrime does** | Not stated. The service-ledger page asks for the SAC and GST rate details; it does not describe a document posted with no rate and no tax. |
| **What we shipped** | `GstReportSupport.DeclaresNonZeroRate`'s block arm read only `block.RateBasisPoints`, so a Taxable block with no rate of its own (IV-316) under a group declaring 998311 / 18% declared "no non-zero rate" (V6); and a taxable leg whose walk resolved no rate anywhere was "left alone" (V7). Either way an accounting invoice posted while GST was off re-opened as a "Tax Invoice" at nil GST with an empty rate breakup. |
| **What we ship now (OURS)** | A rate-less block reads the same dated walk a no-block leg does; an unresolved walk on a taxable leg counts as declaring a taxable supply (ER-5: silence is not an exemption — `Gstr1.IsNonTaxableServiceLedger` already reads it as taxable). Such a document is demoted to the plain voucher. This only demotes; no rupee is priced, and a leg the walk resolves to an explicit 0% stays a tax invoice. The resolution is the existing `BucketingRateOf` call, un-collapsed in a private `BucketingResolution` (the D10 count is unchanged). The loop moved to the public `GstReportSupport.UntaxedDeclaredTaxableServiceLeg` so INV-01 refuses the same document (IV-401). |
| **Tests** | `NoBlockServiceLegResidualReloadTests` (Persistence, reloaded book): V6 ₹6,789.03 and V7 ₹4,444.47 are not service tax invoices; zero-rated control ₹3,210.09 stays one. `RateLessBlockPrintTitleReloadTests` (Desktop): the invoice keyed on the real Accounting Invoice screen with GST off (₹5,432.19), then GST enabled and the group classified, re-opened through a fresh `CompanyStorage`, has `DocumentLabel` "" and prints as a Voucher (main: "Tax Invoice"); zero-rated control stays a tax invoice. Mutations: M5 (restore the block-only arm) reddens the V6 tests in both files; M6 (unresolved returns false) reddens the V7 tests in both. |

### IV-400 · **Composition turnover counts a no-block service ledger the walk admits** (wave 14, track ja — T2-185 (4))

| | |
|---|---|
| **Severity** | **LOW-MEDIUM (a §10(2A) / Trader dealer's CMP-08 tax understated). Class B — OURS (follows IV-368). Area: GST.** |
| **What we shipped** | `GstReportSupport.OutwardSupplyValue`'s as-voucher arm counted toward the TAXABLE component only a ledger with its own `SalesPurchaseGst` block, so a no-block service ledger (the Ledger master's default state) under a group declaring 998311 / 18% dropped out of the §10(2A) base while GSTR-1 files the same leg (IV-368). |
| **What we ship now** | The taxable component also counts a ledger `Gstr1.IsNoBlockServiceLedger` admits, classified by the walk (`IsNonTaxableServiceLedger`, IV-369). A no-block ledger under an Exempt SAC group stays out. The same helper feeds the e-way consignment value's exempt split, which is corrected in the same direction (the leg is no longer read as exempt). |
| **Tests** | `NoBlockServiceLegResidualReloadTests.A_section_10_2A_dealer_counts_no_block_service_income_under_a_taxable_sac_group_in_cmp08`: CMP-08 JSON `turnover_base_paisa` 1234567, `tbl3i_out_cgst_paisa` / `sgst` 37037 each (main: 0); exempt-group control 0. Mutation M7 (restore the block-only condition) reddens it. |

### IV-401 · **INV-01 refuses the demoted untaxed invoice instead of emitting AssVal 0 and an empty ItemList** (wave 14, track ja — T2-185 (5))

| | |
|---|---|
| **Severity** | **LOW (a payload the IRP rejects). Class A (NIC-grounded). Area: GST / E-INVOICE.** |
| **What we shipped** | For the IV-399 shapes, `EInvoiceJson.BuildInv01` emitted `AssVal 0` and an empty `ItemList`: the leg joined no posted rate group and was not a non-taxable leg, so it vanished. NIC requires "a minimum of 1 item". |
| **What we ship now** | `RefuseUnregistrableLedgerInvoice` refuses it through the same predicate as the print (`UntaxedDeclaredTaxableServiceLeg`), naming the ledger. **Kept on purpose, NOT a general empty-ItemList refusal:** a zero-rated export still emits an empty `ItemList`, which is a separately pinned user decision (`EInvoiceInv01SchemaConformanceTests.PINNED_a_zero_rated_export_emits_no_item_lines_at_all`); a general refusal was tried and reddened that pin and ten conformance tests built on the same fixture, so it was withdrawn. |
| **Tests** | `NoBlockServiceLegResidualReloadTests` V6 / V7 assert the refusal message names `'Advisory'` / `'Retainer'`; `RateLessBlockPrintTitleReloadTests` asserts the refusal on the keyed, reopened book. Mutation M8 (disable the refusal) reddens both Persistence tests. |

### IV-402 · **T2-166 is fixed on main: an exempt sales-linked credit note reduces 3.1(c)** (wave 14, track ja — proof, no code)

| | |
|---|---|
| **Severity** | **Process. Area: GST.** |
| **What we ship** | `Gstr3b.ExemptOutwardValue` nets each linked §34 note's exempt value off the link walk (IV-298, wave 10). Re-proved on this tree by `LinkedNoteHsnAndExemptReloadTests.An_exempt_sales_linked_credit_note_reduces_3_1_c_so_9c_5r_is_zero` (reloaded book: 3.1(c) 49380, GSTR-1 exempt bucket 49380, GSTR-9 Table 5 49380, GSTR-9C 5R 0). Mutation M9 (return before the link walk) reddens it: 3.1(c) 86415. The register entry also names a note linked to a PURCHASE; that limb is the posting-side T2-164 class recorded as ours in IV-297 and was not changed here. 🟡 **Reviewer correction (wave 14 `ja` review, 2026-12-02): the PURCHASE limb is NOT fixed on this tree.** Measured from outside on a reloaded book (exempt purchase 7 @ ₹123.45, exempt credit note 3 @ ₹123.45 posted Sales Dr / supplier Cr and linked to the purchase): 3.1(c) 0, GSTR-1 exempt 0, GSTR-9 Table 5 0, **GSTR-9C 5R −37,035 paisa** — the same −370.35 the register entry recorded. `Gstr3b.ExemptOutwardValue`'s own comment calls it "OURS, NOT YET FIXED". The shape can no longer be keyed on the screen (T2-164, PR #207); it survives only on legacy and imported books, which is `T2-179`'s class — but `T2-179` does not name this 3.1(c) / 9C 5R figure. So T2-166 closes on its SALES limb only, and its purchase limb must be carried by `T2-179` (A12's call). |
| **Tests** | Existing (wave 10); no new code. |

## 2AM. ADDED 2026-12-02 — WAVE 14 TRACK `jb`: OPTIONAL-VOUCHER SWEEP II — FORM 26Q / 27EQ, CHALLAN LIVENESS, THE CHALLAN RECONCILIATIONS, THE TDS/TCS THRESHOLD ENGINE, THE ADVANCE PICKER AND THE ISD GUARD (T2-174; census rows 5.7 / 6.35, IV-395; IV-408..IV-417)

> **This track's block is IV-408..IV-417.** The section letter `2AM` is the wave plan's pre-assignment; the entry
> NUMBERS are the orchestrator's block assignment, which overrides the plan's printed "IV-403..407" (that range
> overlapped). IV-415..IV-417 are reserved for this track's review fixes; IV-415 is used by the review (printed ahead of IV-414), IV-416..IV-417 are not used yet.
>
> **Vendor ground** (TallyPrime), `help.tallysolutions.com/create-optional-voucher/`, opened BY CONTENT 2026-12-02
> (page "last updated" 2026-11-23): Optional Vouchers "record tentative or future transactions **without affecting
> your books of accounts**"; when due, open the voucher and press **Ctrl+L (Regular)** to "**include its accounting
> impact in the books of accounts**". The page mentions **no** TDS, TCS, return, challan, threshold, advance or ISD
> behaviour. Every entry below is therefore **Class C — ours, by extension** of those two quoted phrases (the
> extension IV-388..IV-394 already made). This is a documented divergence, not a vendor-verified behaviour.
>
> **No schema change.** Each fix is a one-clause filter. The verb Ctrl+L calls (`LedgerService.SetOptional`) is
> unchanged. Form 16A, Form 27D and Form 27A are built from `Form26Q.Build` / `Form27EQ.Build`, so they inherit
> IV-408 / IV-409 with no change of their own.

### IV-408 · **Form 26Q / 27EQ: an Optional deduction or collection is not a deductee / collectee row** (wave 14, track jb)

| | |
|---|---|
| **Severity** | **MEDIUM (a filed-return figure). Class C (ours, by extension). Area: TDS / TCS.** |
| **What TallyPrime does** | Not documented on the Optional-voucher page. |
| **What we ship** | `Form26Q.CollectDeductions` and `Form27EQ.CollectCollections` skip an Optional voucher (`order` still advances, so the remaining units keep the indices `TdsCoverage` / `TcsCoverage` give them). This closes the divergence IV-393 left open: TDS/TCS Outstanding and the quarterly returns now agree on a book holding an Optional voucher. |
| **Tests** | `OptionalFilterSweepTdsTcsReturnTests.Form_26q_has_no_deductee_row_for_an_optional_deduction_until_regularised` (Q1: 1 deductee row, ₹10,000, one FVU `DD` record while Optional; 2 rows, ₹22,346 after Ctrl+L), `…Form_27eq_has_no_collectee_row_for_an_optional_collection_until_regularised` (₹1,180 and one FVU `CL` record; then 2 rows, ₹1,821). Mutations: reverting `|| v.Optional` in `Form26Q.cs` (M1) / `Form27EQ.cs` (M3) reddens its own test by name, and only that test. |

### IV-409 · **Challan liveness: a challan whose Stat-Payment is Optional has deposited nothing** (wave 14, track jb)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (ours, by extension). Area: TDS / TCS.** |
| **What TallyPrime does** | Not documented on the Optional-voucher page. |
| **What we ship** | The six "is the booking Stat-Payment live" checks — `Form26Q.ChallanIsLive`, `Form27EQ.ChallanIsLive`, `TdsCoverage.ChallanIsLive`, `TcsCoverage.ChallanIsLive`, `ChallanReconciliation.ChallanHasLiveVoucher`, `TcsChallanReconciliation.ChallanHasLiveVoucher` — require the voucher to be neither Cancelled nor Optional. An Optional Stat-Payment is not a CD block in the return, does not cover a deduction in TDS/TCS Outstanding (nor in the §201(1A) / §206C(7) interest reports, which read the same coverage), and is not "deposited" in the reconciliation, until Ctrl+L. This keeps those figures in step with the TDS/TCS Payable ledger, which (`LedgerBalance.CountsAsOf`) already ignores an Optional voucher outside a Scenario. |
| **Tests** | `OptionalFilterSweepTdsTcsReturnTests.Form_26q_has_no_challan_block_for_an_optional_stat_payment_until_regularised` (one challan "00001", one FVU `CD`, one `DD`; then "00001","00002", two `CD`, two `DD`), `…Tds_outstanding_is_not_discharged_by_an_optional_stat_payment_until_regularised` (deducted ₹22,346, deposited ₹10,000, outstanding ₹12,346; then 0), `…Challan_reconciliation_does_not_count_an_optional_stat_payment_as_deposited_until_regularised`, and the TCS mirrors `…Form_27eq_has_no_challan_block…`, `…Tcs_outstanding_is_not_discharged…` (₹641 outstanding, then 0), `…Tcs_challan_reconciliation_does_not_count_an_optional_stat_payment_as_deposited…`. Mutations M2, M4, M5, M6, M8, M10 (dropping `Optional: false` at each of the six sites) each redden exactly their own test by name. |

### IV-410 · **Challan Reconciliation (TDS and TCS): an Optional deduction / collection is not "deducted" / "collected"** (wave 14, track jb)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours, by extension). Area: TDS / TCS.** |
| **What TallyPrime does** | Not documented on the Optional-voucher page. |
| **What we ship** | The deducted side of `ChallanReconciliation.Build` and the collected side of `TcsChallanReconciliation.Build` skip an Optional voucher, so the section/code ties to its challans until the voucher is regularised. |
| **Tests** | `OptionalFilterSweepTdsTcsReturnTests.Challan_reconciliation_does_not_count_an_optional_deduction_until_regularised` (deducted ₹10,000, remaining 0; then ₹22,346, remaining ₹12,346), `…Tcs_challan_reconciliation_does_not_count_an_optional_collection_until_regularised` (₹1,180 / 0; then ₹1,821 / ₹641). Mutations M7 / M9 redden their own test by name. |

### IV-411 · **The TDS / TCS cumulative threshold does not count an Optional voucher — and regularising one does NOT re-carve vouchers posted meanwhile** (wave 14, track jb)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (ours, by extension). Area: TDS / TCS.** |
| **What TallyPrime does** | Not documented on the Optional-voucher page. |
| **What we ship** | `TdsService.ProjectPriorBetween` (both the FY and the §194-I per-month window) and `TcsService.ProjectPriorCumulative` (§206C(1H)) skip an Optional voucher, so a later posting's threshold test does not count it. This also changes the "aggregate in window" column of TDS Not Deducted / TCS Not Collected, which IV-394 noted still counted it. **OURS, and stated plainly:** Ctrl+L does not revisit vouchers posted while the voucher was Optional. A payment posted below the threshold then stays at TDS 0 after the earlier Optional payment is regularised; only LATER postings see the regularised amount. Re-carving already-posted vouchers on Ctrl+L would change saved vouchers silently, which no source asks for. **Existing books:** a voucher posted before this change whose prior aggregate included an Optional voucher keeps its posted TDS/TCS (the posted carriers are what reports read); ~~re-opening it for alteration recomputes against the new prior, exactly as any other change to the prior does~~ 🔴 **CORRECTED BY THE REVIEW (IV-415): it does NOT recompute.** While the gross is unchanged, `VoucherEntryViewModel.ApplyReCarve` REFUSES an alteration whose re-carve differs from the posted TDS (the drift guard that already refuses after a sibling is cancelled or deleted), so such a voucher cannot take even a narration edit until the Optional sibling is regularised or the gross is amended. The same refusal now follows Ctrl+L on a sibling in either direction — see IV-415. §194-I alone is grandfathered (`TdsService.GrandfatheredLiability`) and re-carves to its posted figure. The grandfathering in `TdsService` / `NatureOfPaymentRules` is unchanged and is track jc's. |
| **Tests** | `OptionalFilterSweepTdsTcsReturnTests.An_optional_payment_does_not_count_toward_a_later_payments_tds_threshold_until_regularised` (§194C: ₹29,000 + ₹29,000 Regular, ₹29,876.54 Optional; a later ₹12,345.67 is posted with TDS 0, read back off a reload; after Ctrl+L a further ₹1,234.56 carries ₹12), `…An_optional_sale_does_not_count_toward_a_later_sales_206c_1h_threshold_until_regularised` (FY 2024-25, 6CR: ₹20,00,000 Regular, ₹15,00,000 Optional; a later ₹18,00,000.37 collects 0; after Ctrl+L a further ₹1,00,000 is wholly above ₹50 lakh and collects its full 0.1%). Mutations M11 (TdsService) / M12 (TcsService) redden their own test by name. |

### IV-412 · **The outstanding-advance picker does not offer an advance whose booking Receipt is Optional** (wave 14, track jb)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (ours, by extension). Area: GST.** |
| **What TallyPrime does** | Not documented on the Optional-voucher page. |
| **What we ship** | `VoucherEntryViewModel.BuildAdvancePickers` lists an outstanding advance only when its Receipt voucher is neither Cancelled nor Optional, on both routes (Journal = adjust, Payment = refund). An Optional receipt's `Cr Output {head}` / `Dr Output Tax on Advances` pair is not on the books, so adjusting or refunding against it would release suspense that was never recognised — the same harm Phase 10.11 S3 closed for a cancelled receipt. The `GstAdvanceReceipt` record itself survives; Ctrl+L on the receipt puts the advance back on both lists. (The invoice half of the same method was fixed in IV-388.) |
| **Tests** | `OptionalFilterSweepAdvanceAndIsdTests.An_advance_on_an_optional_receipt_is_not_offered_for_adjustment_or_refund_until_regularised` (₹10,000.37 live and ₹4,321.59 Optional service advances; both routes list only the live one while Optional, both after). Mutation M13 reddens it by name. |

### IV-413 · **Kept on purpose: an Optional ISD receipt still blocks a second receipt for the same ISD document** (wave 14, track jb)

| | |
|---|---|
| **Severity** | **None (a guard kept). Class C (ours). Area: GST.** |
| **What TallyPrime does** | Not documented on the Optional-voucher page. |
| **What we ship** | `GstIsdCreditService.FindExisting` frees a document number held by a CANCELLED receipt (unchanged) but NOT one held by an Optional receipt. Decided, not left: the Optional receipt claims no credit while Optional, but Ctrl+L can regularise it at any time, and a second Regular receipt for the same ISD invoice would then claim the credit twice in Table 4(A)(4) and in the books. The operator regularises (or cancels) the Optional one instead. Record ISD Credit reports the refusal through its message; nothing is posted. |
| **Tests** | `OptionalFilterSweepAdvanceAndIsdTests.An_optional_isd_receipt_still_blocks_a_second_receipt_for_the_same_document` (`Record()` returns false with "has already been recorded"; the reloaded book's voucher count is unchanged). Mutation M14 (adding `|| v.Optional` to the skip) reddens it by name. |

### IV-415 · **Review fix: Ctrl+L on a sibling refuses a narration edit of a later TDS voucher, and the refusal now names the cause** (wave 14, review of track jb)

| | |
|---|---|
| **Severity** | **MEDIUM (a voucher that cannot be altered, with a refusal that blamed an action the operator never took). Class C (ours). Area: TDS.** |
| **What TallyPrime does** | Not documented on the Optional-voucher page (`help.tallysolutions.com/create-optional-voucher/`, opened by content 2026-12-02), which is silent on TDS. |
| **What we ship** | Because IV-411 stops an Optional voucher counting toward the threshold, Ctrl+L on a sibling moves the aggregate under vouchers already posted. Measured through the real alteration screen on §194J(b), two ₹30,000.30 journals: (1) the first Optional, the second posted with TDS 0, then Ctrl+L on the first: a narration-only alteration of the second computes ₹3,000.00 and is REFUSED; (2) both Regular, the second withholding ₹3,000.00, then the first made Optional with Ctrl+L: the same edit computes ₹0.00 and is REFUSED. On `origin/main` 40098c2 both edits were accepted, because an Optional voucher still counted. The refusal is the existing drift guard and is kept (re-computing would restate a deduction already reported); what was wrong is that its sentence named only "a voucher cancelled, deleted or re-dated", which the operator never did. It now also names a voucher made Regular (Ctrl+L) or made Optional. The way out is unchanged: amend the gross, or put the sibling back. **Existing books** written before IV-411 meet case (2) with no action at all, because the old engine counted an Optional sibling when the voucher was posted. They are refused the same way, and the message gives the cause. |
| **Tests** | `OptionalSiblingAlterationRefusalTests.Regularising_an_optional_sibling_refuses_a_narration_edit_of_a_below_threshold_voucher_and_names_ctrl_l` and `…Making_a_sibling_optional_refuses_a_narration_edit_of_a_voucher_that_withheld_and_names_the_cause`. Each refusal is checked to leave the book unmoved in memory and on disk (canonical export, then a reload). Mutation: restoring the old refusal sentence reddens both tests by name. |

### IV-414 · **Re-grep on 40098c2: Cancelled-only filters still open, and two new ones** (wave 14, track jb)

| | |
|---|---|
| **Severity** | **LOW. Area: PAY / RPT / TDS / TCS. Reported, not decided.** |
| **What we ship** | Unchanged and still Cancelled-only: the payroll sites listed in IV-395 (OUT of this wave under ruling 30), `PosRegister.cs:53`, `MemorandumRegister.cs:39`, `ReversingJournalRegister.cs:41`, `MasterDeletionRules.cs:497`, `ReportsViewModel.cs:1379`. **Not in IV-395's list:** `NatureOfPaymentRules.cs:81` and `NatureOfGoodsRules.cs:82` (the "vouchers a rate alteration would move" walks) still count an Optional voucher; they sit in track jc's files this wave and were not touched. `VoucherEntryViewModel.cs:3015` (`legacy is { Cancelled: false }`, the T2-164 legacy-purchase rehydration) is an alteration-time restore of an already-posted link, the same kind IV-388's review fix kept, and was left as it is. |
| **Tests** | None. |

## 2AN. ADDED 2026-12-02 — WAVE 14 TRACK `jc`: DATED TDS / TCS RATE HISTORY (Ctrl+I), SCHEMA v72 (census rows 6.28 clause ii and 6.36; T2-186 (1); IV-418..IV-427)

> **This track's block is IV-418..IV-427.** The section letter `2AN` is the wave plan's pre-assignment; the entry
> NUMBERS are the stable handle (the orchestrator's block assignment overrides the plan's IV-408..412).
>
> **Vendor ground** (TallyPrime), opened BY CONTENT 2026-12-02:
> - `help.tallysolutions.com/create-tds-masters/` (last updated 2026-11-18): *"To view the history of Rate and
>   Exemption Limit Details provided for different dates, press Ctrl+I (More Details) > type or select TDS Details
>   (History)"*; *"The details will appear with the breakup of rate With PAN and Without PAN."* **The page does NOT
>   use the words "Applicable From" and does not say how a rate change is entered.**
> - `help.tallysolutions.com/tcs-faq-tally/` (last updated 2026-11-24): *"Press Ctrl+I (More Details) > TCS Details
>   (History)."*, *"Add a new line below the existing one."*, *"Do not remove or alter the existing line, as it will
>   affect the recorded transactions."*, *"Applicable from: 01-Apr-2026."* **The page does not say how the product
>   picks the line for a given sale date**; the rule below (the last line on or before the voucher date) is ours, and
>   is the only reading under which "do not alter the existing line, as it will affect the recorded transactions" is
>   true.

### IV-418 · **The master's own figures are the FIRST line; the history table holds only the later lines** (wave 14, track jc)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours) for the storage shape; the behaviour it gives is the vendor's. Area: TDS / TCS.** |
| **What TallyPrime does** | Shows a list of rate and exemption-limit lines for different dates; does not document how the first line is stored. |
| **What we ship** | `nature_of_payment` / `nature_of_goods` keep their rate and threshold columns, and those figures govern every date before the earliest dated line ("Books start" in the panel). v72 adds `nature_of_payment_rate_lines` and `nature_of_goods_rate_lines` for the LATER lines. The wave plan asked for "the existing rate becomes the first line from the books start"; that is what the first line IS here, but no row is copied into the new table, because the same figures held in two places could be driven apart by a later alteration. So the migration back-fills nothing and an empty table is the v71 book, figure for figure. |
| **Tests** | `DatedRateLinesV72SchemaTests.A_real_v71_book_climbs_to_v72_with_every_nature_and_tds_line_intact_and_no_line_invented`, `…Migration_v71_to_v72_matches_CreateV1`. |

### IV-419 · **Ctrl+I opens the history inline on the ALTERATION screen only, not on Create** (wave 14, track jc)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours): a narrowing. Area: TDS / TCS.** |
| **What TallyPrime does** | Ctrl+I (More Details) > *TDS Details (History)* / *TCS Details (History)* from the master. |
| **What we ship** | On the Nature of Payment / Nature of Goods Alteration screen (reached by Ctrl+Enter on the list, or Alt+G > Alter Master), Ctrl+I toggles a *TDS / TCS Details (History)* panel on the same screen (`MainWindowViewModel.CanOpenRateHistory`), with the first line and every dated line, each with the with-PAN and without-PAN rate and the thresholds. A second Ctrl+I closes it. There is no sub-menu to "type or select" from, because the history is the only More Details item this master has. On the Create screen Ctrl+I opens nothing: a nature not yet saved has no history, so the operator creates it, then alters it. |
| **Tests** | `NatureRateHistoryKeyboardTests.CtrlI_adds_a_dated_tds_line_by_keys_and_two_vouchers_either_side_deduct_at_their_own_rates`, `…CtrlI_adds_a_dated_tcs_line_by_keys_and_two_sales_either_side_collect_at_their_own_rates`, `…CtrlI_is_refused_on_create_and_a_duplicate_date_is_refused_by_name`. |

### IV-420 · **A dated line can be ADDED but not removed or edited in the product** (wave 14, track jc)

| | |
|---|---|
| **Severity** | **MEDIUM. Class C (ours). Area: TDS / TCS.** |
| **What TallyPrime does** | *"Add a new line below the existing one."* / *"Do not remove or alter the existing line, as it will affect the recorded transactions."* The vendor warns against it; the page does not say it is impossible. |
| **What we ship** | Ctrl+A while the panel is open adds the entry row as a new line (date, both rates, the thresholds — pre-filled with the figures in force on the latest line). The date may fall anywhere (lines are kept in date order); a second line on a date that already has one is refused by name. **There is no way to remove or change a dated line once added**, so a mistaken line can only be overridden by another line. The save reports how many posted vouchers on or after the date the new line would deduct differently; those vouchers then refuse alteration, as after any master alteration. |
| **Tests** | `NatureRateHistoryKeyboardTests.CtrlI_is_refused_on_create_and_a_duplicate_date_is_refused_by_name`; `DatedTdsTcsRateHistoryTests.The_line_in_force_is_the_last_one_on_or_before_the_date`, `…A_dated_line_moves_only_the_vouchers_dated_on_or_after_it`. |

### IV-421 · **IV-343 and IV-384 retired as "not built"; Ctrl+A on the master form still alters the FIRST line** (wave 14, track jc)

| | |
|---|---|
| **Severity** | **LOW. Area: TDS / TCS.** |
| **What TallyPrime does** | As IV-420. |
| **What we ship** | The dated history IV-343 and IV-384 recorded as not built is built (v72). The master form's own rate and threshold fields still edit the first line in place, as before, with the same posted-voucher warning (the vendor warns against altering an existing line rather than forbidding it); every dated line is kept across that alteration (`NatureOfPayment.WithTerms` / `NatureOfGoods.WithTerms` carry the history). So "an alteration overwrites the rate" is now true only of the first line, and only when the operator alters the form rather than adding a line. |
| **Tests** | `DatedTdsTcsRateHistoryTests.Altering_the_first_line_keeps_every_dated_line`. |

### IV-422 · **The engine reads the line in force ON THE VOUCHER DATE for rate and thresholds; derived section rules are not dated** (wave 14, track jc)

| | |
|---|---|
| **Severity** | **MEDIUM. Class A (cloned) for dated rates and thresholds; Class C (ours) for the lookup rule and for what is not dated. Area: TDS / TCS.** |
| **What TallyPrime does** | Rates and exemption limits "for different dates"; the page does not state the lookup rule. |
| **What we ship** | `TdsService.ComputeWithholding` and `TcsService.Compute` first project the nature with `AsOf(date)`: the last line whose Applicable-from is on or before the voucher date, else the first line. The with-PAN rate, the without-PAN rate, the single-transaction threshold and the cumulative threshold all come from that line. **Not dated:** the rules derived from the section code (§194C's 2% other-than-individual arm, §194-I's ₹50,000 per-month window, §194Q's excess-only charge, §192A/§194EE's inclusive boundary, §194-O's condition) stay fixed whatever line is in force. **And a cumulative threshold is always tested against the whole financial-year aggregate**, including payments made under an earlier line; no source says otherwise. A voucher posted before this change keeps its stored rate and amount. |
| **Tests** | `DatedTdsTcsRateHistoryTests.Two_tds_vouchers_either_side_of_an_applicable_from_date_deduct_at_their_own_rates`, `…The_threshold_of_the_line_in_force_on_the_voucher_date_is_the_one_tested`, `…Two_tcs_sales_either_side_of_an_applicable_from_date_collect_at_their_own_rates`; `DatedRateLinesV72SchemaTests.Dated_lines_are_read_back_off_a_fresh_store_and_drive_vouchers_either_side_of_the_date`. |

### IV-423 · **TDS Not Deducted / TCS Not Collected show the threshold in force on the voucher date** (wave 14, track jc)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: TDS / TCS.** |
| **What TallyPrime does** | Not documented. |
| **What we ship** | The two below-threshold advisories measure the threshold and shortfall against `AsOf(voucher date)`, the same figures the engine tested, so a row never shows a threshold the engine did not apply. |
| **Tests** | `DatedTdsTcsRateHistoryTests.The_not_deducted_report_uses_the_threshold_in_force_on_the_voucher_date`, `…The_not_collected_report_uses_the_threshold_in_force_on_the_sale_date`. |

### IV-424 · **The master lists show the LATEST line's figures** (wave 14, track jc)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: TDS / TCS.** |
| **What TallyPrime does** | Not documented. |
| **What we ship** | The Nature of Payment and Nature of Goods lists show the latest dated line's rates and threshold (the first line when there is none), even when that line's date is still in the future. The Ctrl+I panel shows every line. |
| **Tests** | None of its own (display only). |

### IV-425 · **Canonical JSON / XML carry the dated lines; an export without them is byte-identical** (wave 14, track jc)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: Data.** |
| **What TallyPrime does** | Not applicable (our own interchange format). |
| **What we ship** | `NatureOfPaymentDto.RateHistory` / `NatureOfGoodsDto.RateHistory` (JSON, omitted when empty) and a `<rateHistory><rateLine …/></rateHistory>` child element (XML, absent when empty). Import carries the lines verbatim onto the target's re-minted natures; a line with no date is refused by name. |
| **Tests** | `CanonicalDatedRateHistoryRoundTripTests.Json_carries_the_dated_lines_and_import_lands_them_on_the_target_natures`, `…Xml_carries_the_dated_lines_and_import_lands_them_on_the_target_natures`, `…A_book_without_dated_lines_emits_no_key_or_element`. |

### IV-426 · **The v72 tables carry no foreign key to the nature; the downgrade drops every dated line** (wave 14, track jc)

| | |
|---|---|
| **Severity** | **LOW. Class C (ours). Area: Data.** |
| **What TallyPrime does** | Not applicable. |
| **What we ship** | `nature_id` is a bare id (primary key `(nature_id, applicable_from)`, a by-company index, `company_id REFERENCES companies(id)`), because the nature tables are deleted and rewritten on every save, as `ledgers` and `tds_lines` already assume. `SchemaDowngrade.V72ToV71` drops both tables and their indexes and stamps 71; it loses every dated line, and a v71 reader computes every voucher at the first line's figures, which is what v71 did. Every downgrade chain in the test suite now starts at `V72ToV71`. |
| **Tests** | `DatedRateLinesV72SchemaTests.The_v72_downgrade_drops_the_two_tables_and_the_book_climbs_back`; `VoucherEditLogSchemaTests.The_downgrade_removes_the_table_and_its_index_and_touches_nothing_else` (expectation extended with the v72 objects). |

### IV-427 · **T2-186 (1) pinned; T2-186 (2)-(5) not taken** (wave 14, track jc)

| | |
|---|---|
| **Severity** | **LOW. Area: TDS.** |
| **What TallyPrime does** | Not documented. |
| **What we ship** | The old-versus-new half of `NatureOfPaymentRules.VouchersMovedBy` (`&& (before != after)`) is now pinned: a voucher already unalterable by drift is not counted by a later alteration that does not move it. **Not done:** T2-186 (2) (a drift-refused voucher that moves again is counted), (3) (the TCS mirror counts a restoring alteration), (4) (the Alter Master picker label is stale after a rename) and (5) (the Alter Master root row shifts accelerators) were not decided or changed. |
| **Tests** | `DatedTdsTcsRateHistoryTests.A_voucher_already_unalterable_by_drift_is_not_counted_by_an_alteration_that_does_not_move_it` (mutation M7, the census entry's M2, reddens it). |

## 2AO. ADDED 2026-12-02 — WAVE 14 TRACK `jd`: A MEMORANDUM CONVERTS INTO THE TYPE AND AMOUNT THE OPERATOR CHOOSES (census 4.17 clause 1), AND THE 2.10 REGRADE PROOF (IV-428..IV-437)

> **This track's block is IV-428..IV-437.** The section letter `2AO` is the wave plan's pre-assignment; the entry
> NUMBERS are the stable handle. (The wave plan's own table printed `IV-413..417` for this track; the orchestrator's
> block assignment overrides it because the plan's blocks of five overlap, and those numbers are not used here.)
> IV-436 and IV-437 are unused.
>
> **Vendor ground** (TallyPrime), opened BY CONTENT 2026-12-02:
> - `help.tallysolutions.com/memorandum-voucher/` (last updated October 22, 2026): open the register with
>   **Alt+G (Go To) > Memorandum Register**, drill down from a month to the list of memoranda, and **"record the actual
>   transaction by changing the voucher type and entering the required amount"**. The page names **no key** for the
>   conversion and **no list** of types a memo may become. Ctrl+H appears on it only for Change View.
> - `help.tallysolutions.com/scenarios/` (last updated November 5, 2026): the creation fields are **Name / Include
>   actuals / Include / Exclude** ("Select the voucher types to Exclude."); scenarios may be altered and deleted
>   ("You can alter the Scenarios whenever your business requirements change"). No "Exclude forex gain/loss" or
>   "Exclude inventory tracking" switch is on the live page. No key is named for alter or delete.
>
> **No schema change.** `LedgerService.ConvertToRegular` gains an overload taking the target type id and an optional
> amount; the old two-argument form delegates to it.

### IV-428 · **The Convert Memorandum chooser and its keys are ours** (wave 14, track jd)

| | |
|---|---|
| **Severity** | **LOW. Class: route divergence. Area: ENT.** |
| **What TallyPrime does** | Drill into the memo from the Memorandum Register and change its voucher type and amount in the voucher screen (page above). No key is named. |
| **What we ship** | On the Memorandum Register, bare **C** (unchanged, already ours since T2-9) now opens a **Convert Memorandum** overlay: **Up/Down** move the type highlight, the caret sits in the **Amount** box with its text selected, **Enter** raises the existing Y/N confirmation naming the chosen type and amount, **Esc** closes it with nothing armed. `ConvertMemorandumViewModel`, `MainWindowViewModel.RequestConvertHighlightedMemorandum / ConfirmConvertMemorandumChoice / CloseConvertMemorandum`, the overlay in `MainWindow.axaml`, the key arm in `MainWindow.OnKeyDown`. The capability (choose type and amount) is cloned; this build has no voucher-type change inside alteration, so the surface is ours. |
| **Tests** | `MemorandumConvertTargetShellTests` (5), `MemorandumConversionTests` (updated: C, then Enter). |

### IV-429 · **Which types a memo may become, and the Journal default, are ours** (wave 14, track jd)

| | |
|---|---|
| **Severity** | **LOW. Class: unspecified by vendor. Area: ENT.** |
| **What TallyPrime does** | "changing the voucher type" — the page lists no allowed set. Its older worked example converts to a Payment. |
| **What we ship** | Every **active**, non-specialised (not a manufacturing journal, not a POS till) type whose base kind is Contra, Payment, Receipt, Journal, Sales, Purchase, Credit Note or Debit Note (`LedgerService.IsConvertibleTargetBaseType`, `ConvertMemorandumViewModel.TargetTypes`), user-defined series included and chosen by identity. Memorandum, Reversing Journal, inventory, order, job-work, attendance and payroll kinds are not offered and the engine refuses them. The highlight starts on the Journal series, so C, Enter, Y does what it did before. |
| **Tests** | `MemorandumConvertTargetShellTests.An_inactive_type_is_not_offered_and_a_second_series_is_chosen_by_identity`; `MemorandumConvertTargetTests.A_non_accounting_or_provisional_target_kind_is_refused`, `A_user_defined_second_Payment_series_is_converted_into_by_identity`. |

### IV-430 · **The amount is re-entered only on a plain two-line memo, and both legs take it** (wave 14, track jd)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent. Area: ENT.** |
| **What TallyPrime does** | "entering the required amount" — the page does not say what happens to a memo of more than two lines. |
| **What we ship** | `LedgerService.AdmitsAmountChange`: exactly two lines, one Dr and one Cr, no bill / cost / bank allocation, forex, GST, TDS, TCS or payroll detail. Such a memo takes the re-entered amount on both legs (positive, paisa-exact). Any other memo shows the amount box read-only with a one-line reason and converts at its own figures; the engine refuses a different amount on it by name. The operator can alter the memo first. |
| **Tests** | `MemorandumConvertTargetTests` (two-line rescale at 2,499.99; three-line and Dr/Cr/Cr refusals; zero and sub-paisa refusals); `MemorandumConvertTargetShellTests.A_three_line_memo_shows_a_locked_amount_and_converts_at_its_own_figures`, `A_sub_paisa_amount_is_refused_in_the_chooser_with_the_reason_shown`. |

### IV-431 · **No ledger-shape gate on the chosen type** (wave 14, track jd)

| | |
|---|---|
| **Severity** | **LOW. Class: kept consistent with voucher entry. Area: ENT.** |
| **What TallyPrime does** | Not stated on the memorandum page. |
| **What we ship** | A memo converted to a Payment, Receipt or Contra is not checked for a cash/bank leg. The voucher-entry screen applies no such check either (no `IsCashOrBankLedger` filter in `VoucherEntryViewModel`), so a converted voucher is one the operator could have keyed directly. If a shape rule is added to entry, it belongs here too. |
| **Tests** | n/a (no behaviour added). |

### IV-432 · **The engine refuses an inactive or non-accounting target as well as the shell** (wave 14, track jd)

| | |
|---|---|
| **Severity** | **None (hardening). Area: ENT.** |
| **What TallyPrime does** | Not stated. |
| **What we ship** | `ConvertToRegular(memoId, targetTypeId, amount)` refuses an inactive target ("activate it before converting") and a non-accounting or specialised one, so no caller (import, a future route) can post a "real" voucher under a switched-off series. Before this the engine accepted any type id. Same rule as `VoucherTypeResolver.ResolveForEntry`. |
| **Tests** | `MemorandumConvertTargetTests.An_inactive_target_type_is_refused_by_the_engine_and_the_memo_survives`. |

### IV-433 · **Citation update: the conversion is now attested on a TallyPrime page** (wave 14, track jd)

| | |
|---|---|
| **Severity** | **Process.** |
| **What TallyPrime does** | `help.tallysolutions.com/memorandum-voucher/` (see the section header). |
| **What we ship** | The T2-9 comments cited only a Tally.ERP 9 page for the conversion and said the TallyPrime pages describe none. The TallyPrime page above does describe it (register, drill-down, change type, enter amount). The comment on `RequestConvertHighlightedMemorandum` now says so; the bare-C key stays ours (IV-428). |
| **Tests** | n/a. |

### IV-434 · **The conversion prompt's wording and amount format are ours** (wave 14, track jd)

| | |
|---|---|
| **Severity** | **None. Area: ENT.** |
| **What TallyPrime does** | Not stated. |
| **What we ship** | "Convert Memorandum No. 1 dated … to Payment for 2,499.99? The memorandum counts for nothing today — the converted voucher will move every balance it touches, and the memorandum is removed. This cannot be undone. (Y/N)". The amount uses Indian digit grouping (`en-IN`, two decimals). |
| **Tests** | `MemorandumConvertTargetShellTests.A_memo_becomes_a_Payment_for_a_re_entered_amount_by_keys_on_a_reloaded_book`. |

### IV-435 · **Census 2.10: the three open clauses re-proved across fresh shells; the scenarios page re-read** (wave 14, track jd)

| | |
|---|---|
| **Severity** | **None (proof, no build). Area: MST.** |
| **What TallyPrime does** | `help.tallysolutions.com/scenarios/` (last updated November 5, 2026): Name / Include actuals / Include / Exclude; alter and delete attested; no keys named; no Exclude switches on the live page. |
| **What we ship** | Unchanged code. `ScenarioMasterReloadedBookTests` creates a scenario with Payment excluded, alters it (rename, un-exclude) and deletes it, each by real keys in a shell that opened the book from disk, each read back off a fresh store. It also checks the effect on a figure: the excluded real Payment of 1,234.57 is out of the scenario-aware closing balance and back in after the alteration. Keys for alter and delete stay ours (IV-302). The Exclude switches recorded in `ScenarioMasterViewModel` against the November 2025 archived page (IV-303) are still not on the live page. |
| **Tests** | `ScenarioMasterReloadedBookTests.Exclusion_alter_and_delete_by_keys_each_survive_a_fresh_shell_and_move_the_scenario_figure` (mutations S1-S3 each redden it). |

## 2AP. ADDED 2026-12-03 — WAVE 15 TRACK `ka`: GST LEGACY NOTE DIRECTION — THE IMPORT REFUSAL, THE CREDIT-NOTES-AGAINST-PURCHASES FINDER, THE T2-191 PROBE AND THE O1-O4 GROUNDING NOTE (census 6.12; T2-166 purchase limb, T2-179, T2-191; IV-438..IV-442)

> **This track's block is IV-438..IV-442.** The section letter `2AP` is the wave plan's pre-assignment. IV-436 and
> IV-437 (reserved by wave-14 track `jd`) stay unused.
>
> **Vendor ground** (TallyPrime), opened BY CONTENT 2026-12-03:
> - `help.tallysolutions.com/tally-prime/gst-purchase/record-a-debit-note-under-gst/` (last updated November 25, 2026):
>   *"When you have to return goods to the supplier, you can record such returns using a Debit Note in TallyPrime."*
>   It also says to enter the supplier's credit note number on that Debit Note. It does not describe recording a purchase
>   adjustment on a Credit Note voucher.
> - `help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/` (last updated April 15, 2026), for O1-O4
>   (IV-442). It names Ctrl+J (Exception Reports) as the place to "view such vouchers and take action".
> - `help.tallysolutions.com/tally-prime/gstr-9-9c/file-gstr-9-tally/` (last updated November 18, 2026), the page the brief
>   named, read by content. It is about the portal filing steps. It does not cover the drill-down, F5, the Registration
>   Period View or the rate cell.
>
> **No schema change.**

### IV-438 · **The import refuses a Credit Note linked to a Purchase, by name, all-or-nothing** (wave 15, track ka — T2-179)

| | |
|---|---|
| **Severity** | **LOW (legacy / hand-built files only). Class: cloned rule, our wording. Area: IMP / GST.** |
| **What TallyPrime does** | A purchase return, or a supplier's credit note against a purchase, is recorded on a **Debit Note** (page above). The vendor's screen gives no route to a Credit Note against a purchase. |
| **What we shipped** | Since T2-164 (wave 11) the voucher screen offers a Credit Note sales originals only. The canonical import still registered every `CreditDebitNoteLink` with no direction check (`ImportPlan.cs` ~1085). A file exported before wave 11, or written by hand, therefore brought the refused shape back. |
| **What we ship now** | `CompanyImportService.ValidateCreditDebitNoteLinks` refuses, as a pre-flight error, any CREDIT note whose original resolves (batch voucher, a batch type re-used by name, or a voucher already in the target) to a PURCHASE. The error names the note and the purchase (type, number, date), gives the remedy (cancel it, re-enter it as a Debit Note, export again) and points to the finder (IV-439). Nothing is imported. A Debit Note linked to the same purchase still imports. The wording is ours. |
| **Tests** | `CreditNoteOnPurchaseImportRefusalTests` (Io): the refusal by name in XML and JSON with the target untouched; a Debit Note on the same purchase imports; a purchase already in the target is resolved and refused. Mutation M1 (`false &&` on the guard) reddens 3 of 4. |

### IV-439 · **Legacy credit notes on purchases are kept as posted, and a finder explains them** (wave 15, track ka — T2-166 purchase limb, T2-179)

| | |
|---|---|
| **Severity** | **MEDIUM (the figure is a 9C 5R difference). Class: OURS — a decision where the vendor is silent, because its screen cannot key the shape. Area: GST / RPT.** |
| **What TallyPrime does** | Cannot create the shape (IV-438), so it has no report for it. |
| **What we ship** | **The return engines are NOT changed.** An exempt legacy Credit Note with no Output-tax leg linked to a purchase is still read as the supplier's document and skipped in 3.1(c) and GSTR-1 (`Gstr3b.cs` ~722, comment now says "DECIDED, NOT FIXED"). If it posted to a Sales ledger, the books still move, so GSTR-9C 5R carries **−37,035 paisa** on the T2-166 fixture. That is a genuine books-vs-returns difference, not an engine error. Re-filing history through a changed predicate was rejected: a book's figures would change after the fact. A TAXED legacy twin posts Output tax and is filed as our outward note (3.1(a) −37,035 taxable, −3,333 / −3,333 CGST / SGST, one GSTR-1 cdnr row, 5R 0). **New report: Gateway > Exception Reports > Credit Notes against Purchases** (Regular dealers only; also reachable by Alt+G). It lists each such note in the annual-return window: date, number, party, the original purchase, how the returns read it, its 3.1(a) taxable / tax, 3.1(c), books turnover and 9C 5R effect, plus a Total row and a footnote giving the remedy. The 5R column uses the engines' own predicates (`IsInwardLinkedCreditDebitNote`, `InvoiceTaxableValue`, `Gstr3b.ExemptValueOf`, the P&L income rule), so Σ 5R effect equals the filed 5R. The report name, the columns and the menu placement are ours. |
| **Tests** | `CreditNotesAgainstPurchasesReloadTests` (Persistence, reloaded through a fresh `SqliteCompanyStore`, figures read off the 3B / GSTR-1 / 9C JSON bytes): the exempt note's row 5R == filed 5R == −37,035; the taxed twin's 3.1(a) columns == filed 3.1(a); a cancelled note is not listed; the controls (a Debit Note on the purchase, a Credit Note on a sale) are not listed. `CreditNotesAgainstPurchasesMixedNoteTests` (Persistence, same method): a mixed note (one taxed and one exempt line) files 3.1(a) −37,035 and 3.1(c) −37,035, and the row's 3.1(c) and 5R (0) columns equal the filed figures. Without it, dropping the 3.1(c) term from the 5R formula survived every test (mutation K4-M1); with it, the same mutation reddens the test (K4-M1b). `CreditNotesAgainstPurchasesFinderTests` (Desktop): reached by arrow keys and Enter through Exception Reports and by Alt+G; the exported row carries the 5R; a GST-off company is not offered the row. Mutations M2-M7b and M8b-M11b redden them (`Apex-Review-Artifacts/w15/ka-mutations.log`). `CreditNotesAgainstPurchasesWindowTests` (Persistence, added at review): the next year's finder does not list the note and that year's filed 9C 5R is 0. Dropping the finder's lower date bound survived every other test (reviewer mutation R-M4) and reddens this one (R-M4b, `Apex-Review-Artifacts/w15/rka/rka-mutations.log`). Its second test (added at verification) pins the upper bound: the previous year's finder does not list the note and that year's filed 9C 5R is 0. Widening the finder's `to` to the end of time survived every other test (verifier mutation V-M3) and reddens it (V-M3b, `Apex-Review-Artifacts/w15/vka/vka-mutations.log`). The finder's registration, outward reverse-charge and Stock-in-Hand filters copy the engines' own and are still unpinned (R-M3, R-M5, R-M6 survived). |

### IV-440 · **The finder sits under Exception Reports; the vendor's Ctrl+J Exception Reports set does not include it** (wave 15, track ka)

| | |
|---|---|
| **Severity** | **None (placement). Class: route divergence. Area: RPT.** |
| **What TallyPrime does** | The annual computation page sends the operator to "Ctrl+J (Exception Reports) to view such vouchers and take action" for vouchers the return cannot read. It names no Credit-Notes-against-Purchases report. |
| **What we ship** | The row is added to the Gateway "Exception Reports" column (`BuildExceptionReportsColumn`), gated `ReportFeatureGate.RegularGstDealer`, next to Overdue Receivables / Payables. It is not added to the Day Book Ctrl+J picker or the GST-return Ctrl+J panels. The vendor's direction ("view such vouchers and take action") is cloned; the location is ours. |
| **Tests** | `CreditNotesAgainstPurchasesFinderTests.The_exception_reports_menu_reaches_the_finder_by_keyboard`, `A_company_without_gst_is_not_offered_the_row` (mutations M8b, M9b). |

### IV-441 · **T2-191 measured: IV-399's demotion does not reach an inward reverse-charge purchase's return** (wave 15, track ka)

| | |
|---|---|
| **Severity** | **None for the return (measured). Area: GST.** |
| **What TallyPrime does** | Not stated for this combination. |
| **What we measured** | A reverse-charge Legal Fees purchase of ₹4,321.07 from an unregistered intra-state advocate, keyed on the real Purchase screen in **Accounting Invoice** and **As Voucher** modes. The ledger shapes were an explicit 18% block, a rate-less block under a group declaring 18%, and a rate-less block with an unresolved walk. On the book reloaded through a fresh `CompanyStorage`, GSTR-3B **3.1(d)** and **4(A)(3)** file **38,890 / 38,889** paisa (CGST / SGST) in all six cases. The domestic reverse-charge rate comes from the notified category (`RcmService.Resolve`), not the walk, so an unresolved walk still self-accounts. **Two observations, measured and NOT pinned:** (a) the reloaded voucher prints as the plain voucher, not the recorded service invoice, on all three shapes. The explicit-18% control is included, so this predates IV-399 and IV-399 changed nothing here. (b) **On the Accounting Invoice screen, the Rule 47A self-invoice box is ignored on every shape.** The RCM panel shows and Accept succeeds, but no self-invoice document is created and no message is given. `AcceptAccountingInvoice` never calls `GenerateRcmDocuments`, while the As Voucher path does. This is a defect, reported for filing. It is not fixed here because `VoucherEntryViewModel.cs` is outside this track's files. |
| **Tests** | `InwardReverseChargeDemotionFilingTests` (Desktop, 6 cases). Mutations: M12 (the RCM sweep skips a demoted document) reddens 6/6; M13 (an unresolved walk refuses reverse charge) reddens the two unresolved cases; M14 (the accounting-invoice RCM shape detector returns null) reddens the three Accounting Invoice cases. |

### IV-442 · **O1-O4 grounding note (read-only, no build)** (wave 15, track ka — census 6.12)

| | |
|---|---|
| **Severity** | **Process (grounding for wave 16).** |
| **What TallyPrime does** | From `help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/` (April 15, 2026), opened by content: **O1 drill-down:** "You can drill down from any section to view the overall summary, monthly-summary, voucher register, and vouchers", and from a category to a "month-wise summary", a "place of supply or supply-type breakup" and "voucher-level transactions". **O2 / O3:** "Press F5 to switch between Summary View and Registration Period View." In Summary View the HSN/SAC summary drills to transactions. The Registration Period View is "a period-wise view"; you drill from Outward or Inward Supplies and select the GST registration. **O4 rate cell:** "In case a HSN/SAC has multiple tax rates, each rate is shown separately." The page also names Alt+J (Stat Adjustment) and Ctrl+J (Exception Reports). It names no F2 / Alt+F2 / F12 for this report. These features are attested on the **GST Annual Computation** report that feeds GSTR-9. The `file-gstr-9-tally` page (November 18, 2026) says nothing about any of the four. Wave 16 must therefore build O1-O4 on the annual computation surface, or relabel our GSTR-9 screen against it. |
| **What we ship** | Unchanged. O1-O4 stay open on row 6.12. |
| **Tests** | n/a. |

## 2AQ. ADDED 2026-12-04 — WAVE 15 TRACK `kb`: ALLOW TRANSPORTER CATEGORY ON NATURE OF PAYMENT (F12), SCHEMA v73, AND THE T2-187 / T2-186 (2)-(4) RESIDUALS (census row 6.28 gap entries; IV-443..IV-447)

> **This track's block is IV-443..IV-447.** The section letter `2AQ` is the wave plan's pre-assignment.
>
> **Vendor ground** (TallyPrime), opened BY CONTENT with WebFetch on 2026-12-03 and again on 2026-12-04:
> - `help.tallysolutions.com/create-tds-masters/` (last updated November 18, 2026), Create TDS Nature of Payment:
>   *"Press F12 (Configure)."* and *"Set Allow transporter category to Yes, to capture the value of transaction
>   recorded with party having PAN, under Exempt in lieu of PAN available in Form 26Q."* The page also names Ctrl+I
>   for the history of Rate and Exemption Limit Details. It says **nothing** about how a party is marked as a
>   transporter, how the Form 26Q report lays the category out, or which history line an Alteration form shows.
>
> **Statutory ground: NOT VERIFIED.** The code cites Income-tax Act, 1961 §194C(6) (`incometaxindia.gov.in/w/section-194c`)
> and, for vouchers dated from 01-04-2026, Income-tax Act, 2025 §393(4) Table Sl. No. 8(a)
> (`incometaxindia.gov.in/w/section-393-6`). 🔴 **No builder on this track has opened either page by content.**
> Both returned HTTP 403 to WebFetch and curl on 2026-12-03, and incometaxindia.gov.in and the India Code copy
> returned 403 again on 2026-12-04. The sub-section text in the code comments was written by the first builder,
> and none of its scratch shows the page was read (its saved copies are the 403 page). **Treat the statutory quote
> as UNVERIFIED until a reviewer opens it.** The engine has no date branch, so if the 2025 Act's table differs,
> only the citation moves.
>
> **Schema v72 → v73** (taken by this track only, as the wave plan assigned): `nature_of_payment.allow_transporter_category`,
> `ledgers.is_transporter` and `tds_lines.exempt_in_lieu_of_pan`. Each is `INTEGER NOT NULL DEFAULT 0` and nothing is
> back-filled. The pieces are `Schema.MigrateV72ToV73Steps`, the `SqliteCompanyStore` ladder step, and
> `SchemaDowngrade.V73ToV72` as the new top rung. The downgrade rebuilds `tds_lines` by hand to keep its
> `AUTOINCREMENT` key. Canonical JSON/XML carry all three fields and omit them when false (ER-13). Tests:
> `TransporterCategoryV73SchemaTests` (a real v72 book climbs with its rows intact; CreateV1 equivalence; downgrade
> and re-climb; fresh-store artefact) and `CanonicalTransporterCategoryRoundTripTests`.

### IV-443 · **The party's Transporter flag, and requiring it alongside the F12 option, are ours** (wave 15, track kb)

| | |
|---|---|
| **Severity** | **LOW. Class: invented field. Area: TDS / MST.** |
| **What TallyPrime does** | The vendor page names only the Nature of Payment option (see above). It does not say how a party is declared a transporter. |
| **What we ship** | A **Transporter (declaration furnished with PAN)** check box in the Ledger master's TDS block (`LedgerIsTransporter`, `Ledger.IsTransporter`). `TdsService.ComputeWithholding` deducts **nothing** only when all three of these hold: the nature's `AllowTransporterCategory` is on, the party's `IsTransporter` is on, and the party has a valid PAN (`panApplied`). If any one is missing, the ordinary computation runs (threshold, §206AA rate). So switching the option on can never exempt a contractor who filed no declaration. The posted line is stamped `TdsLineTax.ExemptInLieuOfPan` (TDS 0, PAN applied). Every report reads the stamp, never the master or the party, so flipping either flag later does not rewrite a filed quarter. 🔴 *Kb review (2026-12-04):* that was false on ALTERATION until the review fix — the re-carve pin carried no stamp, so a narration-only alteration re-stamped a posted voucher after the flag changed (measured on a real v72 book climbed to v73). `TdsPin.PostedExemptInLieuOfPan` and a guard in `VoucherEntryViewModel.ApplyReCarve` now refuse that, naming the transporter cause (`TransporterExemptAlterationGuardTests`). The entry screen's TDS panel says *"transporter with PAN — no TDS (Exempt in lieu of PAN)"* instead of "below threshold". The TDS Not Deducted report and the nature summary's below-threshold count both skip the stamped line. |
| **Tests** | `TransporterCategoryTests` (Ledger, 9 cases) and `TransporterCategoryKeyboardTests.A_transporter_party_keyed_on_the_ledger_master_posts_exempt_and_form_26Q_shows_it_on_a_reloaded_book`. Mutations K1-K4, K8, K9, K27 and K28 each turn a test red (logs: `Apex-Review-Artifacts/w15/kb2/mutations.log`, `w15/kb4/mutations.log`). *Kb verifier (2026-12-04):* the review's stamp guard has two halves no review test pinned, now pinned: `TransporterExemptAmendedGrossTests` (an amended gross releases the guard and re-carves; mutation V-M8 red) and `TransporterOptionMovedCountDriftTests` (the Nature of Payment save does not say "now refused" for a voucher drift had already made unalterable; mutation V-M5 red). Log: `w15/kbver/mutations.log`. |

### IV-444 · **Form 26Q shows Exempt-in-lieu-of-PAN rows in their own block, outside the deductee list, the challans and the FVU file** (wave 15, track kb)

| | |
|---|---|
| **Severity** | **MEDIUM. Class: layout / filing divergence. Area: TDS returns.** |
| **What TallyPrime does** | The value is captured *"under Exempt in lieu of PAN available in Form 26Q"*. The page does not describe how that appears in the report or in the e-return file. |
| **What we ship** | `Form26Q.ExemptInLieuOfPan` holds one row per stamped line (value credited, TDS 0, limited to the quarter's dates), with `TotalExemptInLieuOfPan` as the total. The Form 26Q page shows the heading *"Exempt in lieu of PAN (transporter with PAN, no TDS): n transactions, ₹…"* and one line per row. These rows are **kept out of** `Deductees`, FIFO challan matching, the control totals, the FVU writer and Form 16A, so no nil-TDS row reaches the e-return file. **This is ours, and it is a known gap.** We have not confirmed from a statutory or FVU source how a §194C(6) transporter is reported in the 26Q deductee record. We emit no record for it, so a 26Q file from this build may leave out the transporter's payment. A quarter whose only activity is such a payment is no longer `IsEmpty`. *Kb review (2026-12-04):* the page's status line and the export status now say the FVU file does NOT include these transactions (`Form26QViewModel.FvuOmissionNote`); before, the page said "ready to export to FVU" over a file that left them out. |
| **Tests** | `TransporterCategoryTests.Form_26Q_reports_the_transporter_under_exempt_in_lieu_of_pan_and_not_as_a_deductee` and `.A_quarter_with_only_an_exempt_transporter_payment_is_not_empty`, plus the keyboard test above (the realised block on a reloaded book). Mutations K5-K7 and K29 each turn a test red. |

### IV-445 · **T2-187: the Alteration form says it edits the FIRST rate line; Ctrl+I puts the caret in Applicable-from** (wave 15, track kb)

| | |
|---|---|
| **Severity** | **LOW. Class: UX labelling (ours). Area: MST.** |
| **What TallyPrime does** | The vendor's TCS FAQ warns not to alter an existing line (quoted in `T2-187`). No page says which line an Alteration form shows. |
| **What we ship** | **Decision: label the line rather than move the form to the latest line.** Moving it would make a plain Ctrl+A alteration rewrite the line in force for recent vouchers, which is the riskier direction the vendor warns about. On a Nature of Payment or Nature of Goods with dated lines, the Alteration form says *"Rates and threshold(s) here are the FIRST line (Books start). The list shows the latest line, from dd-Mmm-yyyy. To change a rate from a date, press Ctrl+I and add a dated line."* (`EditingLineNote`; null when there is no dated line). The note updates when Ctrl+A adds a line. Ctrl+I now focuses `NopRateHistoryFrom` / `NogRateHistoryFrom` through the new `MainWindowViewModel.NamedFocusRequested` → `MainWindow.OnNamedFocusRequested`, so the date can be typed at once. |
| **Tests** | `TransporterCategoryKeyboardTests.The_alteration_form_names_the_line_it_edits_and_ctrl_i_puts_the_caret_in_applicable_from` and `.Ctrl_i_on_a_nature_of_goods_alteration_puts_the_caret_in_applicable_from`. Mutations K30-K32 each turn a test red. |

### IV-446 · **T2-186 (2), (3) and (4): the newly-refused count, the TCS restoring alteration, and the stale Alter Master picker** (wave 15, track kb)

| | |
|---|---|
| **Severity** | **LOW. Area: MST.** |
| **What TallyPrime does** | Not stated. These are our own warning counts and our own Alter Master route (IV-379/380). |
| **What we ship** | **(2)** `NatureOfPaymentRules.VouchersMovedBy` counts a voucher only if this alteration **newly** refuses it (`refusedAfter && !refusedBefore`). A voucher that drift had already made unalterable is no longer blamed on the save. When `!refusedBefore` holds, `before` equals the posted figures, so the T2-186 (1) old-vs-new condition is implied; jc's test still pins it. **(3)** `NatureOfGoodsRules.VouchersMovedBy` counts a voucher only when the new terms also differ from what it was **posted** at, so a restoring alteration no longer counts it. **(4)** Opening a nature from Alter Master now passes an `onChanged` that rebuilds the open picker column (`RefreshAlterPicker`) and puts the highlight on the nature's new label. After a rename and Esc, the picker shows the new label and Enter re-opens the nature. Both TDS and TCS are wired, but only the TDS route has a key test. **(5) is not done:** in a TDS/TCS company, the Alter Master root row still shifts the greedy root accelerators. |
| **Tests** | `NatureAlterationCountResidualTests` for (2) and (3), and `TransporterCategoryKeyboardTests.After_a_rename_and_esc_the_alter_master_picker_shows_the_new_label_and_enter_opens_it` for (4). Mutations K21, K22 and K33 each turn a test red. |

### IV-447 · **Census placement of the transporter category** (wave 15, track kb)

| | |
|---|---|
| **Severity** | **None (bookkeeping). Area: census.** |
| **What we ship** | T2-188 was filed as a gap entry on row 6.28 (Nature of Payment master), which is COMPLETE. The capability crosses three surfaces: the master option (6.28), the party flag, and the Form 26Q reporting (row 6.35). **Builder's proposal (A12 decides):** do not open a new census row. Close T2-188 against 6.28 for the option. Record the IV-444 e-return gap (no 26Q deductee record for the exempt transporter) on row 6.35, which is already PARTIAL for Form 27Q and other return work. |
| **Tests** | — |

## 2AR. ADDED 2026-12-03 — WAVE 15 TRACK `kc`: THE MEMORANDUM REGISTER IS MONTH-WISE, AND A MEMO IS CONVERTED BY CHANGING ITS VOUCHER TYPE IN ALTERATION (census 4.17 clause 2; T2-189 F3/F4/F6; IV-448..IV-452)

> **This track's block is IV-448..IV-452** (wave-15 plan pre-assignment).
>
> **Vendor ground** (TallyPrime), opened BY CONTENT 2026-12-03: `help.tallysolutions.com/memorandum-voucher/` (last
> updated October 22, 2026): *"The Memorandum Register in TallyPrime provides a month-wise view of all recorded
> memorandum vouchers."*; open it with *"Press Alt+G (Go To) > type or select Memorandum Register > press Enter."*;
> *"Drill down from a particular month to view the list of Memorandum Vouchers."*; and from the list one can *"drill
> down to individual vouchers and record the actual transaction by changing the voucher type"* and entering the
> required amount. The page names **no key** for changing the type and does not use the word "convert".
>
> **No schema change.** The vendor route reuses `LedgerService.ConvertToRegular(memoId, targetTypeId, amount)` (wave
> 14, IV-428..IV-434) and the existing Y/N slot, so the edit log still records `VoucherEditVerb.ConvertMemorandum`.

### IV-448 · **The register's month layer is cloned; its empty months and captions are ours** (wave 15, track kc)

| | |
|---|---|
| **Severity** | **LOW. Class: cloned shape, our detail. Area: RPT.** |
| **What TallyPrime does** | A month-wise view; drill from a month to the list of memoranda (page above). |
| **What we ship** | `ReportsViewModel.BuildMemorandumRegister` now draws one row per calendar month of the window (`MonthAxis`, the buckets every register uses) with "N memoranda" and the month's value, and a Total. Enter on a month opens the voucher-wise list as its own cascade column (`OpenRegisterMonth`, `registerVoucherLevel: true`), titled "Memorandum Register — <month>". **Ours:** an EMPTY month is listed and drills to "No memorandum vouchers in this period." rather than being hidden, provided the window holds at least one memorandum; a window with NONE shows that sentence once, as a structural header row, instead of twelve "0 memoranda" months (so the empty state stays distinguishable from content); the count wording; the list title. After a conversion every open Memorandum Register pane (month and list) is rebuilt. |
| **Tests** | `MemorandumVendorRouteTests.A_memo_is_converted_to_a_Payment_by_changing_its_voucher_type_in_alteration_on_a_reloaded_book` (month row "1 memorandum / 2,500.01", then "0 memoranda" on the reloaded book and on the live month pane); `ReportBatchW46Tests.Enter_on_a_memorandum_register_month_then_memo_opens_the_memo_in_alteration`. `MemorandumVendorRouteTests.An_empty_window_shows_one_header_row_and_a_single_memo_brings_every_month_back`; `ReportEmptyStateShapeTests.An_empty_company_produces_no_data_row_in_any_guarded_report(MemorandumRegister)`. Mutations K14 (flat register), K17 (no month-pane rebuild) and K18 (no empty-window header) each redden. |

### IV-449 · **Enter on a memo opens it in ALTERATION, not the read-only detail** (wave 15, track kc)

| | |
|---|---|
| **Severity** | **LOW. Class: route divergence. Area: ENT/RPT.** |
| **What TallyPrime does** | "drill down to individual vouchers and record the actual transaction by changing the voucher type" — the drilled voucher is the one the type is changed on. The page does not say which screen opens. |
| **What we ship** | On the register's voucher-wise level Enter raises `ReportsViewModel.AlterVoucherRequested`, and the shell opens the memo on the accounting alteration screen through the same door Ctrl+Enter uses (`MainWindowViewModel.OpenMemorandumForAlteration` → `ShowVoucherAlteration`). The Reversing Journal Register keeps its read-only drill. Leaving the screen with Esc and no type key changes nothing. |
| **Tests** | `ReportBatchW46Tests.Enter_on_a_memorandum_register_month_then_memo_opens_the_memo_in_alteration`, `Drilling_a_provisional_register_leaves_the_books_untouched`. Mutation K2 (memo row raises the old read-only drill) reddens both and seven vendor-route tests. |

### IV-450 · **The keys that change a memo's voucher type, the badge and Ctrl+A → Y/N are ours** (wave 15, track kc)

| | |
|---|---|
| **Severity** | **LOW. Class: unspecified by vendor (no key named). Area: ENT.** |
| **What TallyPrime does** | "changing the voucher type" on the drilled voucher; no key named. |
| **What we ship** | On a memorandum's alteration screen this build's own voucher-type keys — **F4** Contra, **F5** Payment, **F6** Receipt, **F7** Journal, **F8** Sales, **F9** Purchase, **Alt+F5** Debit Note, **Alt+F6** Credit Note — CHANGE THE TYPE the memo will be recorded as instead of refusing as unsaved work or opening a fresh voucher (`MainWindowViewModel.ChooseMemorandumConvertTarget`, resolving the company's active series by rule as the same key does on a fresh entry). Nothing is posted by the key: a header badge "→ Payment (Ctrl+A asks to convert)" (`MemorandumConvertBadge`; it read "Ctrl+A converts" until wave 16 lb, T2-196, IV-469 — Ctrl+A raises the Y/N, it does not convert) and the screen title name the new type. **Ctrl+A** raises the same Y/N question the chooser raises (IV-434 wording); **Y** converts through `ConvertToRegular` and pops the alteration screen; **N** leaves the memo a memo. A kind with no active series is refused by name at the key. The screen-level refusals of an inactive, non-accounting or POS-till target cannot be reached by keys (the resolver filters them) and are pinned by API test rather than left as dead guards. |
| **Tests** | `MemorandumVendorRouteTests`: the headline test (F5, re-keyed 2,499.99, Y; Day Book, ledger closings ±2,499.99 and the `ConvertMemorandum` edit-log line read off a FRESH store), `A_three_line_memo_changed_to_Journal_converts_at_its_own_figures`, `N_then_Escape_after_changing_the_type_converts_nothing`, `A_type_key_whose_kind_has_no_active_series_is_refused_by_name`, `Alt_F6_on_the_memo_alteration_changes_its_type_to_Credit_Note`, `The_screen_refuses_an_inactive_a_non_accounting_and_a_POS_target_by_name`. Mutations K1, K3, K10, K11, K12, K13, K15 each redden. |

### IV-451 · **Up/Down move the highlight on the Memorandum Register only; the same gap on every other report is NOT fixed** (wave 15, track kc)

| | |
|---|---|
| **Severity** | **MEDIUM (the residual). Class: keyboard reachability. Area: RPT.** |
| **What TallyPrime does** | Report rows are walked with the arrow keys (the register drill above presumes it). |
| **What we ship** | Measured on 9837f81: on a report page the window's key tunnel sends Up/Down to `MainWindowViewModel.StepActive`, which has no report arm, so the row highlight cannot be moved by keyboard at all (probe: Trial Balance, three Down presses, `SelectedRow` stayed null). This track adds a `StepActive` arm scoped to `IsMemorandumRegisterReport` (`ReportsViewModel.MoveMemorandumRegisterHighlight`: from no highlight Down takes the first drillable row, Up the last; steps over the total and the empty-state note; clamps, no wrap). **Every other report keeps the gap** — fixing it globally touches every report's key behaviour and is left for a reviewed slice of its own. |
| **Tests** | `MemorandumVendorRouteTests.Up_and_Down_move_the_register_highlight_on_both_levels`; every vendor-route test now reaches the month and the memo by real Down presses only. Mutation K9 reddens nine tests. |

### IV-452 · **Only the amount may be changed on the conversion screen; the chooser stays; T2-189 F3/F4/F6** (wave 15, track kc)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent. Area: ENT.** 🔴 **CORRECTED 2026-12-21 (wave 18, track nb, `T2-215`): the premise and the amount-only rule are SUPERSEDED on the alteration route — see `IV-548`.** The newer vendor page (`help.tallysolutions.com/create-memorandum-voucher/`, last updated November 23, 2026, read by content) says *"Select the required voucher type and make the necessary changes."*, so "nothing about other fields" is no longer true. The alteration screen now takes every change the target type allows and posts it through that type's own entry; the refusals below (date, narration, ledger, side, line count, line detail, Ctrl+T) are gone there. What still stands: the bare-C chooser and the T2-189 items. |
| **What TallyPrime does** | "entering the required amount" after changing the type. Nothing about other fields. *(Superseded: see the correction above and `IV-548`.)* |
| **What we ship** | `VoucherEntryViewModel.TryReadMemorandumConversion`: the memo converts with its own ledgers, date and narration. Lines identical to the posted memo → its own figures (any shape); a plain two-line memo whose two legs carry the same new amount → that amount (IV-430 rule); a changed date, narration, ledger, side or line count is **refused by name** so a conversion never silently drops an edit (alter and save first, then change the type). **Wave 15 kc review R1:** a changed **line narration or bill / cost-centre / bank / forex detail** is refused by name too — the builder's check compared only ledger, side and amount, so such an edit was silently dropped (the converted voucher carried the memo's own detail); each posted line is now rehydrated through the same row view model and compared, so an untouched line always matches. **Wave 15 kc verifier:** the header sibling — **Ctrl+T (post-dated) pressed on the memo's alteration screen** — was dropped the same way (`ConvertToRegular` always posts `postDated: false`); a changed post-dated mark is now refused by name too (press Ctrl+T again, convert, then mark the converted voucher). **Superseded in part by IV-468 (wave 16 lb):** the comparison `IsPostDated != memo.PostDated` refused an un-marking and let a memo left marked lose its mark; the rule is now "refuse while the screen shows the mark set". **The bare-C Convert Memorandum chooser (IV-428) is KEPT** as a second route; IV-428's sentence "this build has no voucher-type change inside alteration" is superseded by IV-450. T2-189: **F3** the dead `IsActive` re-check in `ConfirmConvertMemorandumChoice` is DELETED (any screen change closes the chooser; the engine refuses an inactive target, IV-432); **F4** Up/Down and the C-open now scroll the chooser's highlighted row into its 260px viewport (`ScrollConvertMemoSelectionIntoView`, twin of the Go To fix); **F6** the hint reads "Enter to confirm (Y/N)" instead of "Enter to convert". Bare C on a month row says to drill the month first. |
| **Tests** | `MemorandumVendorRouteTests.An_edited_narration_is_refused_by_name_rather_than_dropped_by_the_conversion` (K5), `The_chooser_keeps_the_highlight_in_view_and_its_hint_says_Enter_asks` (rendered geometry after Down×30 / Up×30 with 20+ targets; K6, K8), `Bare_C_on_a_month_row_names_the_drill_instead_of_doing_nothing` (K16), `A_three_line_memo_changed_to_Journal_converts_at_its_own_figures` (K7); `MemorandumConversionEditGuardTests.P1_an_edited_line_narration_is_not_silently_dropped_by_the_conversion` (R1), `P3_an_untouched_memo_with_a_bill_allocation_still_converts_and_keeps_its_bill` (no false refusal), `P2_each_type_key_converts_and_the_balance_sheet_balances` (F4/F6/F8/F9/Alt+F5 by keys, Balance Sheet balanced on the reloaded book); `MemorandumConversionVerifierTests` — one refusal per fingerprint arm (`An_edited_bank_instrument_number_…`, `An_edited_cost_centre_…`, `An_edited_forex_rate_that_keeps_the_base_amount_…`, `An_edited_bill_reference_…`), `An_untouched_memo_of_each_detail_shape_converts_and_keeps_its_detail` (bank/cost/forex/bill, no false refusal), `A_reentered_amount_on_a_cost_applicable_plain_memo_converts_and_keeps_the_line_narration`, `Ctrl_T_on_the_memo_alteration_screen_is_refused_by_name_rather_than_dropped_by_the_conversion`, `Ctrl_T_pressed_twice_converts_normally`. |

## 2AS. ADDED 2026-12-03 — WAVE 15 TRACK `kd`: LEDGER AND GROUP OUTSTANDINGS (census 11.9), AND THE 11.13 F6-WINDOWS REGRADE PROOF (IV-453..IV-457)

> **This track's block is IV-453..IV-457**, pre-assigned by the wave plan. No schema change.
>
> **Vendor ground** (TallyPrime), opened BY CONTENT 2026-12-03:
> - `help.tallysolutions.com/manage-receivables-outstanding-tally/` (last updated November 23, 2026): the routes
>   **"Gateway of Tally > Display More Reports > Statements of Accounts > Outstandings > Ledger"** and **"... >
>   Outstandings > Group"**; "Select the required customer/supplier ledger from the List of Ledgers."; on the group
>   view the amounts in the **Credit column represent payables** and those in the **Debit column receivables**;
>   **"Press F5 (Ledger-wise) to view the outstanding amount for each customer/supplier."**; **"Press Enter on a ledger
>   to drill down and view the list of outstanding transactions."**; and **"Press F6 (Ageing Method) to configure the
>   report view as per ageing by bill dates or by due dates"** and set the ageing windows.
> - `help.tallysolutions.com/tally-prime/analysis-verification/outstandings-tally/` (last updated December 14, 2022):
>   **"The Ledger Outstandings report displays the details of the Bill-wise and On Account transactions"**, with
>   Date, Ref No./On Account, Opening Amount, Pending Amount, Due On and Overdue by days; Receivables - Age Wise:
>   **"Specify the required ageing criteria and press Enter."** This page has no section on Group Outstandings.
>
> **What is cloned:** both report kinds (`ReportKind.LedgerOutstandings`, `ReportKind.GroupOutstandings`), the two
> routes, the List of Ledgers, the Debit = receivable / Credit = payable reading, Enter from a group's ledger to that
> ledger's outstanding transactions and on to the voucher, F6 basis and windows, F2 / Alt+F2, Ctrl+P, Ctrl+E and the
> Alt+K token. `PartyOutstandings` (Apex.Ledger) is a view over the one `Outstandings` bill engine and the one
> `LedgerBalances` closing rule, so no second netting exists.

### IV-453 · **Census 11.13 and 11.9: what was re-proved, and which 11.9 clauses are stale** (wave 15, track kd)

| | |
|---|---|
| **Severity** | **None (proof and record). Area: RPT.** |
| **What TallyPrime does** | The F6 sentence and the ageing-criteria step quoted above. |
| **What we ship** | **11.13:** unchanged code (wave-10 `gc`, IV-305..IV-309). `OutstandingsAgeingWindowsRegradeTests` saves a book in one shell, opens it in a second shell over a fresh store, reaches Bills Receivable and Overdue Payables with the arrow and Enter keys, types the F6 windows into the criteria boxes, and reads the re-aged figures off the report. **11.9, re-checked on 9837f81:** the "dedicated page Screen / null report context" clause is **stale**. W-V2 re-homed Receivables / Payables onto `ReportKind`s with a live report context (`RehomedReportSurfaceTests`), and both new kinds are report contexts too (asserted in the group test). Ctrl+P, Ctrl+E, F2/Alt+F2 and Alt+K work on them. F12 has its period half only, and Alt+F12 says it cannot act (W-V2's own count). The "no reminder letter / no confirmation of accounts" clause is **stale as an absence**: both are shipped by the multi-account print (`MultiAccountDocumentKind.ReminderLetter`, `ConfirmationOfAccounts`, census 12.7). Their wording is ours under ruling 9. Neither is reached from the Outstandings report itself. **Grade: 11.9 stays PARTIAL** (wave-15 review G1). The F12-configure and Alt+F12 parts of the null-context clause are NOT fully stale (F12 has only its period half; Alt+F12 cannot act), and three vendor-attested keys are not built: Ctrl+F8 (Bill-wise) on Group Outstandings, Enter to show/hide transaction details, and F12 (Configure) values — recorded as open in IV-455. F5 on Group Outstandings is a key a source speaks to, so IV-455 records it as a gap, not an invention. |
| **Tests** | `OutstandingsAgeingWindowsRegradeTests.Bills_receivable_F6_due_date_windows_typed_by_keyboard_re_age_the_reloaded_book`, `Overdue_payables_F6_bill_date_windows_typed_by_keyboard_put_a_bill_on_its_edge` (mutations M1, M2 each redden one). |

### IV-454 · **The Ledger Outstandings total is the ledger's own closing; On Account is the remainder** (wave 15, track kd)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent. Area: RPT.** |
| **What TallyPrime does** | Lists the Bill-wise and On Account transactions. The page does not say how On Account is computed. |
| **What we ship** | `LedgerOutstandings.SignedTotal` = `LedgerBalances.SignedClosing` as of the report date. **Every open bill is its own row on its own side** — including a bill pending on the side OPPOSITE the ledger's natural side: a named **Advance** (received from a debtor, paid to a creditor) and a bill **settled for more than it was raised**. Each such row shows its magnitude in the column its money sits on (a debtor's advance in Credit beside the debit invoices) and ages by its own bill / due date like any bill (its row label therefore reads "N days overdue" off its own due date, the same wording a natural-side bill gets, although the group view's overdue part leaves it out; ours); on the ledger's ageing band the opposite column carries those bills bucket for bucket. **On Account** = the closing minus the **signed sum of all listed bills**, shown on its own side, so it carries **only** money no bill carries: opening balances, lines posted without allocations and explicit On Account allocations. The report can never total to a figure the ledger does not hold. A ledger that does not keep bill-by-bill shows its whole closing On Account and no bills, the same selection Bills Receivable / Payable make. **Group Outstandings** counts every open bill row (advances and over-settled bills included) in a party's "N pending bills"; its overdue part counts only natural-side bills (an advance is money the party is owed, not money overdue from it — ours); its ageing band puts each bill in the Debit or Credit column by the side its money sits on. **Decision record (wave-15 review F1, taken by the orchestrator 2026-12-04, ours):** before this, the shared projection dropped every bill pending ≤ 0 toward the natural side, so an advance ADV-9 777.77 Cr on a debtor with opening 1,000.11 Dr and an invoice D-1 5,000.55 Dr vanished and On Account read 222.34 Dr instead of 1,000.11 Dr. Vendor ground for listing it: the report *"displays the details of the Bill-wise and On Account transactions"* (`help.tallysolutions.com/tally-prime/analysis-verification/outstandings-tally/`, reopened by content 2026-12-04) — an Advance carries a bill reference, so it is a bill-wise transaction. The page does not show an advance row; the side-of-row and ageing treatment are ours. **Scope:** the change lives in a separate engine entry point, `Outstandings.AllOpenBillsFor`, read only by `PartyOutstandings`. `Outstandings.OpenBillsFor` and `Outstandings.Build` keep the natural-side filter, because Bills Receivable / Payable, Overdue Receivables / Payables, interest (`InterestCalculation`), reminder letters and confirmations (`MultiAccountPrintProjector`), bill settlement, the company split and the ratio cover guard all read a bill's pending as money owed toward the natural side; none of their figures changes. |
| **Tests** | `LedgerGroupOutstandingsTests.Ledger_outstandings_lists_each_open_bill_and_the_on_account_money_and_totals_to_the_ledger_closing`, `A_ledger_without_bill_by_bill_is_wholly_on_account` (mutation M3 reddens six tests). A malformed book (a bill-by-bill party whose group is gone) shows "This report could not be built: …" as a row of either view instead of throwing: `ScopedOutstandingsGuardTests` (mutation M10 reddens both). **F1 fix** — `KdAdvanceOutstandingsTests` (book reloaded through a fresh store): `A_named_advance_is_its_own_credit_row_and_on_account_carries_only_the_opening` (D-1 5,000.55 Dr, ADV-9 777.77 Cr, On Account 1,000.11 Dr, total 5,222.89 Dr), `An_over_settled_bill_is_listed_on_the_credit_side_and_leaves_no_on_account_money` (OS-1 2,000.37 less 2,345.69 → 345.32 Cr), `A_creditors_advance_paid_is_a_debit_row_beside_its_credit_bills`, `Group_outstandings_counts_every_open_bill_and_ages_an_advance_on_its_own_side`, `Group_then_Enter_on_the_party_shows_the_advance_row_by_keyboard_on_a_fresh_store`, and `The_shared_bill_projection_still_drops_opposite_side_bills` (pins the scope). Mutations (log `Apex-Review-Artifacts/w15/fkd/mutations.log`): MA engine filter reverted → 5 red; MB group overdue counts advances → 1 red; MC bill row on the natural column → 4 red; MD shared projection un-scoped → 1 red; ME On Account netting the old way → 4 red; MF group ageing drops opposite bills → 1 red; MG ledger opposite ageing column suppressed → 1 red; MH the group bill pass narrowed to the group's members → `ScopedOutstandingsGuardTests.Group_outstandings_over_a_book_holding_an_orphan_party_reports_the_cause_instead_of_throwing` red (the group pass stays company-wide, the selection `Outstandings.Build` made, so an orphan bill-wise party still refuses the view). |

### IV-455 · **Group Outstandings opens straight on the ledger-wise level; there is no F5 toggle** (wave 15, track kd)

> 🟢 **SUPERSEDED IN PART 2026-12-20 (wave 17, track `mb`).** F5 (Ledger-wise) and Ctrl+F8 (Bill-wise) now act here, F12 offers the outstandings values and Alt+F12 the Range Filter: see **IV-508, IV-511, IV-512**. The sentences below saying they do not are the state before that. F4 on Ledger Outstandings still opens a Contra (U-6).

| | |
|---|---|
| **Severity** | **LOW. Class: partial clone. Area: RPT.** |
| **What TallyPrime does** | The group view has an **F5 (Ledger-wise)** toggle to show the amount per customer or supplier, then Enter on a ledger drills to its transactions. |
| **What we ship** | The group view always shows the ledger-wise level: every ledger under the group, at any depth, whose closing is non-zero or which still has an open bill, in name order. Each row shows the closing in Debit or Credit, the open-bill count and the overdue part. Below the total is the ageing of all those bills, each in the Debit or Credit column by the side its money sits on (receivable bills in Debit, payable bills and a debtor's advance in Credit — IV-454). **F5 does not toggle a level here.** It keeps its app-wide meaning and opens a new Payment voucher, which replaces the report column (measured by the wave-15 reviewer with the real F5 key on a fresh shell). Likewise F4 on Ledger Outstandings opens a Contra voucher, where the 2022 vendor page lists *F4 (Ledger)* to change the party. Both belong to the chord-map ruling U-6. Enter on a ledger opens its Ledger Outstandings as a drill column, carrying the group view's as-of date and F6 basis and windows, so the ledger total matches the row. Esc returns to the group. **OPEN — not built (wave-15 review G1; vendor `help.tallysolutions.com/manage-receivables-outstanding-tally/`, reopened by content 2026-12-04, last updated November 23, 2026):** (a) on Group Outstandings, *"Press Ctrl+F8 (Bill-wise) to view the due date, number of days overdue, and so on for each bill."* — there is no bill-wise level on the group view; the per-bill facts are reached only by Enter into a ledger. Ctrl+F8 keeps its app-wide meaning here and opens a new Sales Order voucher, which replaces the report column (measured by the wave-15 re-reviewer with the real key on a fresh shell). ~~(b) On both views, *"Select any outstanding line and press Enter to show/hide the transaction details."* — Enter here DRILLS (to the ledger, to the voucher, or to the ledger's vouchers from the On Account row); there is no in-place show/hide of transaction detail~~ 🟢 **(b) BUILT 2026-12-08 (wave 16, track `lc`): Enter on a Ledger Outstandings bill shows / hides its transactions in place (IV-479); a Group Outstandings ledger row still drills to its Ledger Outstandings, which the vendor's own Group section describes.** (c) On both views, *"Press F12 (Configure) to set the values you want to view."* — F12 here has only the app-wide period half; no outstandings-specific value configuration exists, and Alt+F12 (Range, the 2022 page) says it cannot act. These three are **open gaps, not divergences we chose**; 11.9 stays **PARTIAL** until they are built or ruled. |
| **Tests** | `Group_outstandings_lists_every_ledger_under_the_group_with_its_debit_or_credit_closing_and_ageing` (M7), `Outstandings_Group_then_Enter_on_a_ledger_then_Enter_on_a_bill_by_keyboard_on_a_fresh_store` (M4, M6c), `A_group_drill_carries_the_F2_as_of_and_the_F6_windows_into_the_ledger_view_on_a_fresh_store` (M8). Reviewer: `KdReviewerOutstandingsTests.Group_outstandings_reaches_a_sub_group_party_and_drops_a_memorandum_from_the_closing` (MR1, MR2 each redden it). |

### IV-456 · **The six bill facts sit in one label plus a Dr/Cr column, not six grid columns** (wave 15, track kd)

| | |
|---|---|
| **Severity** | **LOW. Class: layout. Area: RPT.** |
| **What TallyPrime does** | Date, Ref No./On Account, Opening Amount, Pending Amount, Due On, Overdue by days. |
| **What we ship** | Each bill row is "date  reference" with a secondary line "Opening …  ·  Due …  ·  N days overdue / not overdue  ·  ageing window". The pending amount sits in the ledger's natural Debit or Credit column. The CSV writes the same text, so the egress columns are Particulars, Debit and Credit. The ageing heading row adds "(windows set on F6)" when the operator set windows, because the CSV has no subtitle. |
| **Tests** | `Csv_bytes_carry_the_ledger_and_group_figures_in_their_debit_and_credit_columns`, `The_printed_page_draws_the_ledger_figures`, `Outstandings_Ledger_picker_then_F6_criteria_re_age_and_Ctrl_E_writes_the_csv_on_a_fresh_store`. |

### IV-457 · **Which ledgers the List of Ledgers offers, and what a saved view does not keep** (wave 15, track kd)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent, plus one known gap. Area: RPT.** |
| **What TallyPrime does** | "Select the required customer/supplier ledger from the List of Ledgers." |
| **What we ship** | The picker lists the ledgers under Sundry Debtors or Sundry Creditors at any depth, plus any other ledger that keeps bill-by-bill. A bare letter filters it, as on the Account Books pickers. The Group picker lists every group. The picker column titles are "Ledger Outstandings" and "Group Outstandings", because "Ledger" already names the Account Books picker. **Known gap:** like Group Summary, an Alt+K saved view stores the kind token but not the ledger or group. Re-applying it opens the kind with a "Choose a ledger / group" line, so the operator must go through the picker again. Fixing this needs a master field on `SavedReportView`, which was out of scope here. |
| **Tests** | `Outstandings_Ledger_picker_then_F6_criteria_re_age_and_Ctrl_E_writes_the_csv_on_a_fresh_store` (asserts the Sales ledger is not offered; mutation M9 reddens it). |

## 2AT. ADDED 2026-12-08 — WAVE 16 TRACK `la`: GST ANNUAL COMPUTATION — DRILL-DOWN, F5 SUMMARY / REGISTRATION PERIOD VIEW, ONE HSN ROW PER RATE (census 6.12 O1-O4; IV-458..IV-465)

> **This track's entries are IV-458..IV-465.** The wave plan pre-assigned IV-458..IV-462; the finish pass added
> IV-463 and IV-464 and the review added IV-465. The sibling tracks' entries begin at IV-468, so the three do not
> collide. No schema change.
>
> **Vendor ground** (TallyPrime), `help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/`
> ("Last updated on: April 15, 2026"), opened BY CONTENT 2026-12-08 (IV-442 is the wave-15 grounding note):
> - **O1:** *"You can drill down from any section to view the overall summary, monthly-summary, voucher register, and
>   vouchers"*; from a Liability category to a "month-wise summary" and "voucher-level transactions".
> - **O2 / O3:** *"Drill down from Outward or Inward Supplies, and then select the required GST registration."* and
>   *"Press F5 to switch between Summary View and Registration Period View."* In Summary View you see the HSN/SAC
>   summary and drill to the transactions; in Registration Period View you see a period-wise view, drill from a period,
>   select the HSN/SAC and drill to the transactions.
> - **O4:** *"In case a HSN/SAC has multiple tax rates, each rate is shown separately."*
> - The page's top-level sections are Total Vouchers, Liability, Input Tax Credit, ITC Reversal and Ineligible ITC
>   Declared, and HSN/SAC Summary; its columns are the taxable value and the tax values. It also names **Alt+J** (Stat
>   Adjustment) and **Ctrl+J** (Exception Reports). Its breadcrumb is "GST Reports > GST Annual Computation"; it states
>   no Gateway menu path.

### IV-458 · **GST Annual Computation: overall summary → monthly summary → voucher register → voucher** (wave 16, track la — census 6.12 O1)

| | |
|---|---|
| **Severity** | **None for what is built (clone). LOW for the sections not built. Area: GST.** |
| **What TallyPrime does** | The O1 sentence above, on the report that feeds GSTR-9. |
| **What we ship** | `ReportKind.GstAnnualComputation`, reached at Statutory Reports > Annual Returns > **GST Annual Computation** (a Regular GST dealer only; the menu path is ours — the vendor gives a breadcrumb only). The overall summary shows, under Liability, **4** (outward, tax payable), **4G** (inward on reverse charge) and **5** (outward, tax not payable); under Input Tax Credit, **6** (ITC availed) and **7** (ITC reversed, shown, not drillable); under HSN/SAC Summary, **17** (outward) and **18** (inward). Columns: Particulars, Taxable Value, IGST, CGST, SGST/UTGST, Cess, Total Tax — on screen, in print and in export (one `ReportColumnBands` declaration). 🔴 **No figure is a second aggregation:** the summary IS `Gstr9.Build`; a month IS that month's `Gstr3b.Build` (the returns GSTR-9 sums); each level opens as its own drill column, so Esc returns one level. Enter on a voucher row opens the voucher's detail. **Ours / not built at wave 16 (the sections, breakup, categories and Table 7 drill are BUILT by wave 17, IV-518..IV-521, and the two chords by IV-523):** the Total Vouchers section (included / incomplete HSN / not relevant / uncertain), the place-of-supply and supply-type breakup, the per-category rows of Liability (B2C, B2B, exports, SEZ, advances, notes as separate rows) and of ITC (imports, ISD, all other ITC as separate rows), Table 7's drill, and Alt+J / Ctrl+J on this report. The monthly summary is twelve calendar months even for a quarterly (QRMP) filer — it still foots, because a GSTR-3B figure is a sum of posted amounts with no rounding step (proved on a quarterly book in IV-463). |
| **Tests** | `GstAnnualComputationTests.Section_to_month_to_register_to_voucher_by_keys_foots_to_gstr9_table_4_on_a_fresh_store` (menu walk, Down and Enter by real keys in a second shell over a fresh store; April CGST 251.85 = 111.11 + 140.74; Table 4 7,037.03; Esc returns to the register); `Every_level_of_every_section_foots_to_gstr9_on_the_reloaded_book_for_both_registrations`. Mutations (log `Apex-Review-Artifacts/w16/la/mutations.log`): M3 StepActive arm removed → both key tests red; M5 the Drill arm removed → both key tests red; M7 months shifted one month → all five red. |

### IV-459 · **The voucher register reads each document by GSTR-3B's own rule, and shows any remainder instead of hiding it** (wave 16, track la)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent. Area: GST.** |
| **What TallyPrime does** | Drills from the monthly summary to a voucher register. The page does not say how a voucher's share is computed. |
| **What we ship** | `GstAnnualComputation.Register` reads each document's posted tax lines by the same rules `Gstr3b` applies to that section: 4 = forward Output lines signed by the return-note rule plus §34-linked outward notes signed by note type; 4G = the RCM liability legs; 5 = `Gstr3b.ExemptValueOf` on both sweeps; 6 = 4(A)(5) signed by `SignOf` (a purchase-linked credit note subtracts), the RCM ITC legs and the ISD receipts. The register's total is the month's GSTR-3B figure, and **any part of it no voucher row carries is shown as a "Not attributed to a voucher" row**; the monthly summary likewise shows a "Difference from the annual return" row if its months do not reach the GSTR-9 figure. Neither appears on the test book (asserted). Cess is not in 4's register for the reason it is not in 3.1(a) here: `Gstr3b.ReadSide` reads no cess head. |
| **Tests** | `Every_level_of_every_section_foots_to_gstr9_on_the_reloaded_book_for_both_registrations` (Unattributed is zero in every month of every section for both registrations; Σ registers = GSTR-9). Mutation M2 (the outward register's sign set to 0.5) reddens it and the key test (the "Not attributed" row appears). |

### IV-460 · **One HSN/SAC row per rate, built by the filed Table-12 rule with a finer key** (wave 16, track la — census 6.12 O4)

| | |
|---|---|
| **Severity** | **None (clone) for the annual computation; LOW for the GSTR-9 screen, which keeps one row per HSN. Area: GST.** |
| **What TallyPrime does** | *"In case a HSN/SAC has multiple tax rates, each rate is shown separately."* |
| **What we ship** | `Gstr1.HsnSummaryByRate`, `Gstr1.InwardHsnSummaryByRate` and `Gstr1.HsnByVoucher` run the SAME accumulation as GSTR-1 Table 12 / GSTR-9 Table 18, with an accumulator keyed by (HSN/SAC, rate) — and, for the transactions level, by voucher. The rate is the integrated rate of the posted rate group the line's tax came from; an exempt / nil line is the 0% row. Per HSN, the money of its rate rows sums to the filed row exactly. **The filed Table 12 / 17 / 18 and the GSTR-9 screen are unchanged** (still one row per HSN): `Gstr1.Build` passes a plain dictionary, and the new `RateBasisPoints` / `VoucherId` members of `Gstr1HsnRow` stay null there. Whether the filed tables should carry a rate column is not decided here. The annual Summary View sums the months' rate rows by (HSN, rate) with GSTR-9's own unit rule (incommensurable months fall back to the base-unit quantity). ~~The quantity rides in the Particulars cell beside the rate (no quantity column on this grid).~~ Type of Supply, UQC and Quantity have their own columns since wave 17 (IV-524). |
| **Tests** | `Each_rate_of_an_hsn_is_its_own_row_and_the_rate_rows_foot_to_tables_17_and_18` (SAC 998313 at 12% 2,345.67 / 140.74 and 18% 4,691.36 / 422.22; Σ rate rows = Table 17 / 18 for both registrations; Σ vouchers = each rate row); `The_summary_view_csv_carries_one_row_per_rate_under_the_seven_captions` (CSV bytes). Mutation M1 (rate dropped from the key) reddens both. |

### IV-461 · **F5 Summary View / Registration Period View, and choosing the GST registration** (wave 16, track la — census 6.12 O2 / O3, 6.23)

| | |
|---|---|
| **Severity** | **LOW. Class: partial clone. Area: GST.** |
| **What TallyPrime does** | The O2 / O3 sentences above. |
| **What we ship** | Enter on **17** or **18** opens a "Select GST Registration" level listing every registration except an Input Service Distributor's (which files GSTR-6) when the book holds more than one, else the Summary View directly. **F5** on the Summary View or the Registration Period View switches the column between the two in place (scoped ahead of the app-wide F5 = Payment, as on the Deposit Slip). The Summary View lists each (HSN/SAC, rate) for the year and drills to its vouchers; the Registration Period View lists the twelve months and drills to that month's HSN/SAC rows and on to their vouchers. **Ours:** the overall summary and the section drills (4 / 4G / 5 / 6) are scoped to the PRIMARY registration, as the GSTR-9 screen is, and say so in a line when the book has more than one; ~~a branch's section drill is **not reachable** from this report (its HSN/SAC summary is).~~ A branch is reached from the summary's Other GST Registrations rows since wave 17 (IV-522). The vendor's sentence places the registration choice on the HSN/SAC branch only. |
| **Tests** | `Hsn_summary_choose_registration_then_F5_period_view_then_rate_row_to_voucher_by_keys_on_a_fresh_store` (real keys: 17 → Gujarat → Summary View with a 12% and an 18% row → F5 → Registration Period View, total = branch Table 17, F5 did not open a Payment → June → the 12% row → its voucher, 567.81 / 34.07). Mutations M4 (the F5 arm disabled) and M6 (the registration level skipped) each redden it. |

### IV-462 · **What the levels do not carry** (wave 16, track la)

| | |
|---|---|
| **Severity** | **LOW. Class: known gaps. Area: GST.** |
| **What TallyPrime does** | After drilling to vouchers "you can correct entries if needed"; names Alt+J and Ctrl+J. |
| **What we ship** | Enter on a voucher row opens the read-only voucher detail (the product's drill target everywhere); correction is the operator's next step from there, not from this report. ~~Alt+J / Ctrl+J are not bound on this report.~~ Both are bound since wave 17 (IV-523). An Alt+K saved view of any level reopens the overall summary (the token stores the kind, not the level — the IV-457 limitation). F2 / Alt+F2 choose the financial year on the overall summary (the `GstAnnualReturnWindow` rule GSTR-9 uses); a drill column carries the year it was opened with. |
| **Tests** | n/a (record). |

### IV-463 · **The annual computation foots with credit notes and for a quarterly filer** (wave 16, track la, finish pass)

| | |
|---|---|
| **Severity** | **None (proof of IV-458 / IV-459 / IV-460 on two shapes the first build's book did not hold). Area: GST.** |
| **What TallyPrime does** | The O1 / O4 sentences above. The page says nothing about notes or the filing periodicity. |
| **What we ship** | No code change. A credit note linked to a sale (§34) and an unlinked credit note (a return note) each stand in the voucher register and in their rate row's transactions as a NEGATIVE row, and the rate rows net them. For a quarterly (QRMP) filer, GSTR-9 is built from four quarterly returns while the monthly summary shows twelve months; the months still sum to every GSTR-9 section, and every month's register sums to its month with nothing unattributed. |
| **Tests** | `GstAnnualComputationNotesQuarterlyReloadTests.Quarterly_filer_months_and_registers_foot_to_gstr9_with_both_credit_notes_netted` (Table 4 2,666.67 / CGST 210.00; June register = the linked note at −555.55 / −50.00; July = the unlinked note at −111.11 / −6.67) and `Quarterly_filer_rate_rows_net_their_notes_and_foot_to_table_17` (998313 @ 12% 1,000.00 / 60.00, @ 18% 1,666.67 / 150.00; Σ = Table 17). Both on a book reloaded through a fresh `SqliteCompanyStore`. Mutations: M8 (unlinked return-note sign forced +1) and M9 (linked credit-note sign forced +1) redden the first; M10 (`Gstr1.HsnKey` ignores the voucher key) reddens the second. |

### IV-464 · **The annual computation's own pane is in the on-screen band sweep** (wave 16, track la, finish pass)

| | |
|---|---|
| **Severity** | **None (a guard the first build broke, now restored). Area: GST / reports.** |
| **What TallyPrime does** | Not applicable (a test guard: what prints and exports is what the grid shows). |
| **What we ship** | The first build drew the GST Annual Computation in a new named pane, `GstAnnualComputationPane`. The sweep `ReportBandOnScreenAgreementTests.Every_report_prints_and_exports_the_column_headings_its_own_grid_shows` reads headings only from the panes it names, so it reported this report as "NO column heading laid out on screen" and the full Desktop gate went red (1 of 5740). The pane is now in the sweep's list. The sweep then compares the seven on-screen headings with the printed and exported bands, and they agree. The key-driven tests in IV-458 found the realised `ListBox` but never checked that it was visible. This sweep does check that. |
| **Tests** | `ReportBandOnScreenAgreementTests.Every_report_prints_and_exports_the_column_headings_its_own_grid_shows` (green). Mutation M11 forces the pane's `IsVisible` to `False`, and the sweep reddens with "GstAnnualComputation: NO column heading laid out on screen". |

### IV-465 · **Review record: the goods and ITC shapes, and the HSN/SAC columns the vendor names that we do not show** (wave 16, track la, reviewer)

| | |
|---|---|
| **Severity** | **LOW. Class: known gaps (the columns) plus a proof (the goods and ITC shapes). Area: GST.** |
| **What TallyPrime does** | The same page, re-opened by content 2026-12-09, says the outward HSN/SAC summary shows, for each HSN/SAC, "the corresponding Type of Supply", the UQC, the quantity and the tax values, and says the same of the inward summary (re-opened by content 2026-12-19). Both of our HSN/SAC summaries draw their rows through the one label, so the gap below applies to outward and inward alike. |
| **What we ship** | **Not shown:** the Type of Supply (goods / services) of an HSN/SAC row. The UQC and quantity are shown, but inside the Particulars cell beside the rate (IV-460), not in columns of their own. The Table 7 row on the overall summary shows its Total Tax, while its IGST / CGST / SGST cells are blank, because GSTR-9 Table 7 here is kept by rule (7A..7H), not by tax head. **Proved here:** the branch's own books were services-only and held no purchase return, reverse-charge purchase or ISD receipt. A goods book reloaded through a fresh `SqliteCompanyStore` now holds a two-rate invoice, an inter-state sale, a mixed taxable / exempt invoice, a linked and an unlinked credit note, a purchase, a purchase return, an RCM purchase and an ISD receipt. Every section foots month by month and voucher by voucher, with nothing unattributed. HSN 847130 shows as a 12% row and an 18% row whose money and quantity sum to the Table-17 row. |
| **Tests** | `GstAnnualComputationGoodsItcReloadTests.Goods_book_with_purchase_return_rcm_and_isd_foots_every_register_to_gstr9` (Table 4 3,012.33 / IGST 82.22 / CGST 213.33; 4G 900.00 / 900.00; Table 6 CGST 2,602.55, cess 50.05; the purchase return at −22.51 / −22.50) and `Goods_hsn_rows_split_by_rate_and_foot_to_tables_17_and_18`. Reviewer mutations (log `Apex-Review-Artifacts/w16/la-review/rmutations.log`): RM1 (the goods line passes rate 0 to the HSN key) reddens the second; RM2 (the 4G register skips the RCM liability legs), RM3 (the Table-6 register ignores `SignOf`), RM4 (ISD receipts dropped from the register) and RM5 (RCM ITC legs dropped from the register) each redden the first. All five survived every test the branch shipped. |

## 2AU. ADDED 2026-12-08 — WAVE 16 TRACK `lb`: MEMORANDUM REGISTER VIEWS (census 4.17, T2-198), THE MEMO POST-DATED GUARD, T2-196, AND CONFIRMATION OF ACCOUNTS (census 12.7, T2-194) (IV-468..IV-474)

> **This track's block is IV-468..IV-477**, as assigned by the wave-16 build brief (which overrode the plan file's
> IV-463..467); IV-474 was added by the finish builder (2026-12-09); IV-475..IV-477 are unused. No schema change.
>
> **Vendor ground** (TallyPrime), `help.tallysolutions.com/memorandum-voucher/` (last updated October 22, 2026),
> opened BY CONTENT 2026-12-08: **"To view the Voucher Register in column-based format, press F8 (Columnar) and enable
> the options you want to view."**; **"Alternatively, press Ctrl+H (Change View) and select Columnar."**; **"To view the
> extract of all Memorandum vouchers, press Ctrl+H and select Extract."**; **"To view the list of cancelled vouchers
> and post-dated vouchers, press Ctrl+J (Exception Reports)."** The page does not say which columns the Columnar view
> carries, what the Extract contains, or what the "options" are. It names no key for converting a memo (IV-450).
>
> **What is cloned:** the three doors (F8, Ctrl+H > Columnar / Extract, Ctrl+J > cancelled / post-dated) on the
> Memorandum Register, at its month level and at a month's list level, each through the real window key handler.

### IV-468 · **A memo is converted only while the screen shows it NOT post-dated** (wave 16, track lb)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent. Area: ENT.** |
| **What TallyPrime does** | Nothing on this page about a post-dated memorandum beyond listing it under Ctrl+J. |
| **Correction** | 🔴 **SUPERSEDED 2026-12-21 (wave 18, track nb, `T2-215`) — see `IV-552`.** The alteration route no longer posts through `ConvertToRegular`; it posts the screen, so the mark the screen shows is CARRIED onto the converted voucher instead of being refused. The text below is the wave-16 rule, kept for the record. |
| **What we ship** | `VoucherEntryViewModel.TryReadMemorandumConversion` refuses by name whenever `IsPostDated` is true — a memo still marked post-dated ("This memorandum is marked post-dated (Ctrl+T) … press Ctrl+T to clear it, convert, then open the converted voucher and press Ctrl+T there") or one marked on this screen. A post-dated memo whose mark the operator CLEARS with Ctrl+T converts, as an un-marked voucher. Before: the guard was `IsPostDated != memo.PostDated`, so (a) clearing the mark was falsely refused and (b) a memo left marked passed and `ConvertToRegular` (which always posts `postDated: false`) dropped the mark silently. We refuse rather than carry the mark through, because carrying it would change `LedgerService.ConvertToRegular`'s contract for every caller. |
| **Tests** | `MemorandumPostDatedConversionGuardTests.A_post_dated_memo_unmarked_with_Ctrl_T_converts_to_an_unmarked_journal`, `A_post_dated_memo_left_marked_is_refused_by_name_and_survives_marked` (both read off a fresh store). Mutation M1 (restore `IsPostDated != memo.PostDated`) reddens both. The kc verifier's two Ctrl+T tests stay green. |

### IV-469 · **The convert badge says Ctrl+A ASKS to convert** (wave 16, track lb; T2-196)

| | |
|---|---|
| **Severity** | **NIT. Class: wording. Area: ENT.** |
| **What TallyPrime does** | No badge; no key named (IV-450). |
| **What we ship** | `MemorandumConvertCaption` reads "→ Payment (Ctrl+A asks to convert)". Ctrl+A raises the Y/N question; it never converts on the keystroke. IV-450 is corrected to match. |
| **Tests** | `MemorandumPostDatedConversionGuardTests.The_realised_convert_badge_says_Ctrl_A_asks_to_convert` reads the realised `MemorandumConvertBadge` TextBlock and then checks the Y/N rises. Mutation M2 (old wording) reddens it. |

### IV-470 · **Confirmation of Accounts and Reminder Letter list every open bill on its own side plus On Account** (wave 16, track lb; T2-194, census 12.7)

| | |
|---|---|
| **Severity** | **MEDIUM (was: a document sent to a party did not explain its own balance). Class: ours (ruling 9 wording); figures fixed. Area: PRT.** |
| **What TallyPrime does** | No admissible source states the layout of either letter (ruling 9; the wording is ours). |
| **What we ship** | `MultiAccountPrintProjector.ItemsOf` reads `Outstandings.AllOpenBillsFor` (natural-side bills AND named advances / over-settled bills) and the ledger's signed closing; the On Account line is the remainder. Each bill prints on its own side ("777.77 Cr" on a debtor's page). The Confirmation lists the bills, On Account and a Total equal to "Balance per our books"; the Reminder Letter lists the same items and its "Total outstanding" is now the ledger's closing (it was the natural-side bills alone, overstating what a party with an advance owes). The overdue sentence counts natural-side bills only. `Outstandings.cs` is unchanged. A Confirmation for a party with no open bills still states the balance alone, as before. |
| **Tests** | `ConfirmationOfAccountsItemisedBalanceTests` (three tests; the PDF Tj operands of a document projected off a book reloaded through a fresh store; the census measurement's own figures 6,210.58 Dr = 5,000.55 + 1,111.14 − 777.77 + 876.66). Mutations M3 (natural-side projection), M4 (no On Account row), M5 (reminder skips opposite-side bills) each redden. |

### IV-471 · **Memorandum Register COLUMNAR: which columns, the fold beyond five ledgers, and F8 toggling back** (wave 16, track lb; T2-198)

> **SUPERSEDED 2026-12-20 by `IV-528` and `IV-529` (wave 17):** the options step is built, the five-slot fold is gone, and F8 no longer toggles back.

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent (the door is cloned). Area: RPT.** |
| **What TallyPrime does** | "press F8 (Columnar) and enable the options you want to view"; "press Ctrl+H (Change View) and select Columnar". The columns and the options are not described. |
| **What we ship** | F8 (the button bar's single F8 row reads "Columnar" on this report and fires through the window's bare-F8 dispatch) or Ctrl+H > Columnar re-projects the register in place: Date, Vch No., Particulars, Amount, then one column per ledger the period's live memoranda touch, in first-appearance order, each cell the memo's NET amount on that ledger with Dr/Cr. Five ledger slots; with more than five ledgers the fifth is "Other Ledgers", the net of the rest, so every row still foots. The total row carries each column's net. Rows keep the memo id: Up/Down, Enter (alteration) and bare C (convert) work as on the list. On the month level it covers the whole period (the views list vouchers, not months); on a month's list level, that month. F8 again returns to the register (the badge then reads "Register"). **Not built:** the vendor's "enable the options you want to view" step — there is no column/option chooser. It prints and exports through a declared band (`ReportColumnBands`). |
| **Tests** | `MemorandumRegisterViewsTests.F8_on_the_month_level_shows_the_columnar_view_with_a_column_per_ledger_and_footing_totals`, `F8_on_a_months_list_level_shows_that_month_only_and_Enter_on_a_row_opens_the_memo_in_alteration`, `Ctrl_H_lists_Columnar_and_Extract_first_and_Columnar_opens_the_columnar_view`. Mutations V1b (no F8 bar row), V3 (no Ctrl+H rows), V7 (no band — the PDF loses the columns), V9 (no fold) each redden. **Review fixes (wave 16 lb review, 2026-12-09):** R1 — the ledger captions were notified only by a view switch, so Alt+F2 / F2 and the rebuild after an alteration or conversion left the realised header naming the previous build's ledgers over the new figures (measured: Courier 100.01 Dr under "Office Rent"); they are now notified on every build. R2 — the five ledger tracks were 110px, which clipped every Dr/Cr figure of one crore or more; they are 130px. Pinned by `MemorandumColumnarRebuildTests` (Alt+F2 and conversion re-caption the realised grid; a 99-crore-with-side per-track static lock; a 12-crore figure in full on the PDF). |

### IV-472 · **Memorandum Register EXTRACT: gross Debit and Credit per ledger** (wave 16, track lb; T2-198)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent (the door is cloned). Area: RPT.** |
| **What TallyPrime does** | "To view the extract of all Memorandum vouchers, press Ctrl+H and select Extract." The content is not described. |
| **What we ship** | Ctrl+H > Extract: one row per ledger the period's live memoranda touch, with the GROSS debit and the GROSS credit posted to it, and a Grand Total whose two sides each equal the register's total (every memo balances). Rows carry no drill key (memo lines never reach a ledger book), so Enter and the arrows are inert on this view. Ctrl+H > Show Original View undoes Columnar, Extract and the Ctrl+J lists IN PLACE (a month's list stays that month's list). |
| **Tests** | `MemorandumRegisterViewsTests.Ctrl_H_Extract_on_the_list_level_shows_gross_debit_and_credit_per_ledger_that_tie_to_the_register`. Mutations V8 (Show Original View reopens the month-wise register), V10 (debit summed from credit lines) each redden. |

### IV-473 · **Memorandum Register Ctrl+J: a two-row menu; a cancelled memo opens read-only and is not converted** (wave 16, track lb; T2-198)

| | |
|---|---|
| **Severity** | **LOW. Class: the two lists are cloned; the menu shape and the cancelled-memo rules are ours. Area: RPT.** |
| **What TallyPrime does** | "To view the list of cancelled vouchers and post-dated vouchers, press Ctrl+J (Exception Reports)." |
| **What we ship** | Ctrl+J on the register opens an "Exception Reports" menu column of exactly "Cancelled Vouchers" and "Post-Dated Vouchers" (`Screen.MemorandumExceptionReportsMenu`, an action menu, so no bare-letter report arm claims a key while it is up; a second Ctrl+J does not stack another). Choosing one re-projects the register in place over the level's own period: the cancelled memoranda, or the live ones marked post-dated. Post-dated memoranda remain in the register itself too (as before). Enter on a CANCELLED memo opens the read-only voucher detail, not the alteration screen, and bare C on one is refused by name ("… is cancelled; a cancelled memorandum is not converted.") — before this view a cancelled memo was never reachable under C. The Ctrl+J badge is enabled on exactly the predicate the door accepts. **Wave 16 lb review 2:** the "not converted" promise held only for bare C. Ctrl+Enter (on the cancelled row, or on the read-only detail Enter opens; the Day Book's own Ctrl+J > Cancelled Vouchers reaches the same screen) opens the memo's alteration screen, where F7, Ctrl+A and Y posted a LIVE Journal for the cancelled memo's full amount (`ConvertToRegular` posts `cancelled: false` and had no guard). Now the voucher-type key refuses a cancelled memo by name ("This memorandum is cancelled; a cancelled memorandum is not converted.", `VoucherEntryViewModel.SetMemorandumConvertTarget`), and `LedgerService.ConvertToRegular` refuses one for every caller. |
| **Tests** | `MemorandumRegisterViewsTests.Ctrl_J_offers_cancelled_and_post_dated_and_each_lists_exactly_those_memoranda`, `Ctrl_J_on_a_months_list_level_lists_that_months_cancelled_memo_and_Enter_opens_it_read_only`. Mutations V2 (no Ctrl+J arm), V4 (cancelled scope inverted), V5 (cancelled row opens alteration), V6 (no cancelled-convert refusal) each redden. Review 2: `MemorandumCancelledConversionTests` (Ctrl+Enter on the row; Enter then Ctrl+Enter on the detail; each F7 refused by name and the book read back off a fresh store still holds the cancelled memo and no regular voucher) and `Apex.Ledger.Tests.MemorandumCancelledConvertTests` (the engine refusal). |

### IV-474 · **Bare C on a post-dated memorandum is refused by name** (wave 16, track lb finish; the bare-C sibling of IV-468)

| | |
|---|---|
| **Severity** | **LOW (was: a post-dated memo converted from the register lost its mark without a word). Class: ours where the vendor is silent. Area: RPT.** |
| **What TallyPrime does** | The vendor lists post-dated memoranda under Ctrl+J and names no conversion key (IV-450); nothing is said about converting a post-dated memo. |
| **What we ship** | `MainWindowViewModel.RequestConvertHighlightedMemorandum` (the bare-C chooser, IV-428) refuses a memo whose `PostDated` is set, with a notice naming the memo and the way through (open it, Ctrl+T to clear, convert, then mark the converted voucher). `LedgerService.ConvertToRegular` always posts `postDated: false`, so before this the chooser dropped the mark silently; IV-468 closed only the alteration-screen route, and Ctrl+J > Post-Dated Vouchers (IV-473) put exactly these memos under bare C. Refusal rather than carrying the mark keeps one rule on both routes; carrying it would be an engine change outside this track. |
| **Tests** | `MemorandumPostDatedBareConvertTests.Bare_C_on_a_post_dated_memo_is_refused_by_name_and_the_memo_survives_marked` (real keys: Alt+G > Memorandum Register > Ctrl+J > Post-Dated Vouchers > C; the memo is read back off a fresh store, still a post-dated memorandum, and no regular voucher exists) and the control `Bare_C_on_an_unmarked_memo_still_opens_the_convert_chooser`. Mutation F1 (`if (false && voucher.PostDated)`) reddens the first by its own message ("bare C opened the convert chooser on a post-dated memorandum"). |

## 2AV. ADDED 2026-12-08 — WAVE 16 TRACK `lc`: ARROWS ON EVERY REPORT PAGE (T2-195), AND AN OUTSTANDING BILL'S TRANSACTION DETAILS SHOWN AND HIDDEN IN PLACE (T2-199; census 11.13, 11.9; T2-197; IV-478..IV-482)

> **This track's block is IV-478..IV-487** (the orchestrator's assignment, which overrides the wave plan's
> IV-468..IV-472). IV-478..IV-482 are used; IV-483..IV-487 are unused. No schema change.
>
> **Vendor ground** (TallyPrime), opened BY CONTENT 2026-12-08:
> `help.tallysolutions.com/manage-receivables-outstanding-tally/` (last updated November 23, 2026):
> **"Select any outstanding line and press Enter to show/hide the transaction details."** (in its Receivables,
> Payables, Ledger Outstandings and Group Outstandings sections), **"Press Enter on the transaction details to view
> the voucher in alteration mode."** and, for Group Outstandings, **"Press Enter on a ledger to drill down and view
> the list of outstanding transactions."** The generic report drill is attested on
> `help.tallysolutions.com/working-with-reports/` (re-opened by content 2026-12-09 by the wave-16 `lc` reviewer, last
> updated October 30, 2026): *"you can drill down from any report line to view detailed information for deeper
> analysis."* **Corrected by that review:** this block first quoted *"You can drill down on any line by simply
> pressing Enter"*, copied from the census 11.13 arm of `ReportsViewModel.Drill` (opened there 2026-10-13); that
> sentence is NOT on the page as it reads today, and the page names no arrow keys, so how Up / Down move is ours
> (`IV-478`).
>
> **What is cloned:** Enter on an outstanding bill shows its transaction details in place, and a second Enter hides
> them. This works on Bills Receivable, Bills Payable, Overdue Receivables, Overdue Payables and Ledger Outstandings.
> Enter on a transaction detail opens that voucher in alteration. Group Outstandings keeps its ledger drill (the
> vendor's next level), and the show/hide then works on the Ledger Outstandings it opens.
> **`IV-246` is superseded and `IV-455` (b) is closed by this block.**

### IV-478 · **Up / Down on every report page: what they stop on, and where they stop** (wave 16, track lc, T2-195)

> **RESIDUE CLOSED 2026-12-20 by `IV-530` (wave 17).**

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent, plus a recorded residue. Area: NAV / RPT.** |
| **What TallyPrime does** | Every report line can be selected and drilled with Enter (`working-with-reports`). The page does not say how the highlight treats totals or the ends of the list. |
| **What we ship** | `MainWindowViewModel.StepActive` has one generic report arm after the Memorandum Register arm and before `IsGatewayCascade`. It applies whenever a report is the live page (`IsLiveReportPage`). `ReportsViewModel.MoveReportHighlight` does the move. On a matrix report (`IsPayrollMatrix`: Bills Receivable / Payable, the cost-centre, payroll and annual-GST matrices, the credit-note finder) it moves `SelectedMatrixRow` over the non-total rows. The row template paints that row amber (`PayrollMatrixRowVm.IsSelected`, the brush the cascade menus use). On every other report it moves `SelectedRow` over `Rows`. **OURS:** totals, headings and blank spacer rows are skipped (`IsKeyboardRow`: a row stops the highlight if it drills, or if it is a content line that is not a total or heading). From no highlight, Down takes the first row and Up the last. The highlight stops at either end instead of wrapping; this is the Memorandum Register's existing rule, so the two arms behave the same. **RESIDUE (not built):** (1) report families drawn by a plain ItemsControl over `Rows` show no highlight. Their `SelectedRow` moves, and Enter drills it, but nothing is painted. Only the accounting grid (TB, BS, P&L, Day Book and the two-column reports), Stock Summary, the Reorder grid and the ledger-vouchers column are ListBoxes. (2) On a matrix report the painted row is not scrolled into view, so on a list longer than the pane the highlight can move off screen. (3) Reports whose rows live in their own collections (Comparative, the Payslip, the second matrix band) do not move. |
| **Tests** | `LcReportArrowsBillDetailTests.Down_and_Enter_on_the_Day_Book_reach_and_open_a_voucher`, `Down_on_the_Trial_Balance_steps_over_totals_and_Enter_opens_the_ledger`, `Bills_receivable_Enter_shows_and_hides_a_bills_transactions_and_Enter_on_one_opens_it_in_alteration` (asserts the realised amber row). Mutations (log `Apex-Review-Artifacts/w16/lc-mut/log.txt`): M1, removing the StepActive arm, turns six tests red. M6, making `IsKeyboardRow` always true, turns the Trial Balance test red. M7, removing the row template's Background binding, turns the Bills Receivable test red. |

### IV-479 · **Show / hide is in place, the detail rows are laid out by us, and any rebuild collapses them** (wave 16, track lc, T2-199)

| | |
|---|---|
| **Severity** | **LOW. Class: cloned behaviour, ours where the vendor is silent. Area: RPT.** |
| **What TallyPrime does** | Enter on an outstanding line shows or hides its transaction details. The page does not describe how the detail lines are laid out. |
| **What we ship** | `ReportsViewModel.ToggleBillTransactions` handles the two-column and single-amount reports, and `ToggleMatrixBillTransactions` handles Bills Receivable / Payable. Each inserts the bill's transaction rows directly under the bill row, or removes them if they are already showing. The highlight stays on the bill. The screen and the cascade do not change, and no column opens. **OURS, the layout:** on Overdue Receivables / Payables, a detail row reads "date  Voucher-type No. n" with the ref type (New Ref / Agst Ref / Advance) beside it and "amount Dr/Cr" in the Amount column. On Ledger Outstandings the amount sits in the Debit or Credit column of the side its ledger line is on. On Bills Receivable / Payable the voucher identity goes in Party, the ref type in Ref. No., the voucher date in Date, and "amount Dr/Cr" in Original. **OURS, the lifetime:** expansion is not remembered. Anything that rebuilds the report collapses every bill: F2 / Alt+F2, F6, Ctrl+B and re-opening the report (measured for a re-applied as-of on Overdue Receivables and Bills Receivable, `LcBillDetailEgressTests`; the other triggers share the same rebuild and were not measured one by one). Print and export write what is on screen, expanded rows included. **Fixed in the finish pass:** on Overdue Receivables / Payables a detail row's "7,777.77 Dr" was exported as an EMPTY Amount cell, because the CSV/XLSX projector's money parser refuses a letter, so the detail money silently vanished from Ctrl+E while screen and print showed it. Such a row now travels as the text on screen (`ReportTabularProjector.BillDetailAwareAmount`); every other row is unchanged. **OURS, the rows that do not toggle:** a party heading row on Overdue Receivables / Payables and the On Account row on Ledger Outstandings still open the ledger's vouchers from books-begin. A bill row keeps its opening voucher id, so the voucher verbs that resolve it (Alt+X, Alt+D, Ctrl+Enter) work from that row as they did before. |
| **Tests** | `LcBillDetailEgressTests.Overdue_receivables_csv_carries_the_expanded_details_and_a_rebuild_collapses_them` and `Bills_receivable_csv_carries_the_expanded_details_of_the_matrix_row` read the emitted CSV bytes (the Overdue one was RED on the unfixed projector, measured before the fix; a formal revert-mutation F1 was started but aborted before its test ran). `Overdue_receivables_Enter_on_a_bill_shows_its_transactions_in_place_and_Enter_on_one_alters_it`, `Overdue_receivables_second_Enter_on_the_bill_hides_the_details`, `Group_then_ledger_outstandings_by_keys_expand_a_bill_on_the_ledger_side_columns`, `Bills_receivable_Enter_shows_and_hides_…`. The two earlier tests that pinned `IV-246` now pin this behaviour: `OverdueExceptionReportsTests.Enter_on_a_bill_row_shows_its_transactions_and_on_a_party_row_opens_the_ledger` and `LedgerGroupOutstandingsTests.Outstandings_Group_then_Enter_on_a_ledger_then_Enter_on_a_bill_by_keyboard_on_a_fresh_store`. Mutations: M4 (the Drill arm's toggle removed) turns 3 tests red, and M8 (the shell's matrix Enter arm removed) turns 1 red. |

### IV-480 · **What "the transaction details" of a bill are** (wave 16, track lc)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent. Area: RPT.** |
| **What TallyPrime does** | It shows "the transaction details" and does not say which transactions they are. |
| **What we ship** | `Outstandings.TransactionsOf(company, ledgerId, reference, asOf)` is a new read-only entry point; `Build`, `OpenBillsFor` and `AllOpenBillsFor` are untouched. It returns every bill allocation on the bill's party ledger that names the bill's reference, on a voucher counted by the bill projection's own voucher rule (`CountsUnder`, actual books). On Account allocations are skipped. References are matched case-insensitively, exactly as the projection keys a bill. Results are in date order, and same-day vouchers keep their book order. Because the rules are the projection's own, the signed sum of the details **is** the bill's pending amount, so the expanded rows can never disagree with the line they sit under. A Memorandum or Reversing Journal that names the bill is not listed. |
| **Tests** | `Transactions_of_a_bill_are_its_allocations_in_date_order_memo_excluded_and_foot_to_its_pending`, on a reloaded book. Its fixture: ORB-1 7,777.77 less 2,222.21 less 1,111.11 keyed "orb-1" = 4,444.45, plus a memo naming ORB-1 for 999.99. Mutations: M2 (the voucher rule removed) turns 5 tests red, and M3 (the match made case-sensitive) turns 5 red. |

### IV-481 · **Enter on a transaction detail goes through the Ctrl+Enter alteration door** (wave 16, track lc)

| | |
|---|---|
| **Severity** | **LOW. Class: cloned, with one inherited limit. Area: RPT / ENT.** |
| **What TallyPrime does** | "Press Enter on the transaction details to view the voucher in alteration mode." |
| **What we ship** | Enter on a detail row raises `ReportsViewModel.AlterVoucherRequested`. The shell's handler, which the Memorandum Register's drill already used, calls the same `ShowVoucherAlteration` that Ctrl+Enter uses. So a POS bill opens on the POS screen, and a voucher shape the alteration screen cannot carry is refused by name on the notice bar rather than opened wrong. That refusal is the same one Ctrl+Enter gives on the same voucher, and it is inherited, not introduced here. What happens to the expansion after the alteration is SAVED was not measured by this track. |
| **Tests** | The Bills Receivable, Overdue and Ledger Outstandings tests above each open the voucher in alteration by real Enter and assert `IsAltering` and the voucher's id. The Ledger test also reads the reloaded invoice's odd-paisa amount off the alteration grid. Mutations: M5 (the matrix detail sent to the read-only drill) turns 1 test red, and M9 (the two-column detail's alteration arm removed) turns 2 red. |

### IV-482 · **Enter on a Credit Notes against Purchases row opens the note's read-only detail** (wave 16, track lc, T2-197)

| | |
|---|---|
| **Severity** | **LOW. Class: ours (the finder itself is ours, IV-439). Area: RPT.** |
| **What TallyPrime does** | Nothing; the vendor has no such report. |
| **What we ship** | Each finder row carries its note's voucher id (`PayrollMatrixRowVm.DrillVoucherId`). Down moves the matrix highlight over the notes and skips the total; Enter opens the note's read-only voucher detail as a drill column, and Esc returns. **OURS:** the target is the detail, not the alteration screen. The finder's remedy is to cancel the note and re-enter it as a Debit Note, so the operator needs to see the note, not edit it. **Not built:** Alt+X / Alt+D straight from a finder row. Those verbs resolve `SelectedRow`, which a matrix report does not set. |
| **Tests** | `LcCreditNoteFinderEnterTests.Down_then_Enter_on_a_finder_row_opens_the_credit_note_it_names` (a book saved and reopened through a fresh store). Mutation M10, which drops the row's note id, turns it red. |

## 2AW. ADDED 2026-12-08 — WAVE 16 TRACK `ld`: THE VALUE-ONLY §34 PRICE-REVISION DEBIT NOTE (T2-176) AND THE RULE 47A SELF-INVOICE ON THE ACCOUNTING INVOICE PATH (T2-192) (census 6.12; IV-488..IV-497)

> **This track's block is IV-488..IV-497**, assigned by the wave-16 build task (it overrides the plan file's
> IV-473..477). IV-488..IV-495 are used (IV-493/494 by the finish pass of 2026-12-09, IV-495 by the second review of 2026-12-18,
> IV-496/497 by the landing fix of 2026-12-19). **The block is full.** **No schema change: v74 stays
> free.** The value-only line rides on the existing `voucher_inventory_lines` columns (IV-489).
>
> **Vendor ground** (TallyPrime), opened BY CONTENT 2026-12-08:
> - `help.tallysolutions.com/increase-in-sale-value/` (Debit Note; last updated November 23, 2026): "Press Ctrl+H
>   (Change Mode) and select **Item Invoice** mode."; "Select the Sales ledger."; "Under **Name of Item**, select the
>   stock item sold originally. **Do not specify Quantity and Rate.**"; "In **Amount**, enter the additional sale
>   value."; "In the Bill-wise Details screen, select New Ref." The page does not say whether stock is affected and does
>   not mention GSTR-1 or any return.
> - `help.tallysolutions.com/tally-prime/gst-reverse-charge-transactions/india-gst-inward-supply-from-unregistered-dealers-rcm-tally/`
>   (last updated March 31, 2026): "Press Ctrl+H (Change Mode) to select the required voucher mode (**Accounting
>   Invoice**, in this case)." and, in the Raise Tax Liability steps, "report this transaction to the department as a
>   **self-invoice**". The page does not mention Rule 47A or a "generate self-invoice" option; its own liability step
>   is a Stat Adjustment journal (Alt+J).
>
> **Statutory ground — NOT re-verified this wave.** Rule 47A (CGST Rules) could not be opened by content: the CBIC
> rule page `taxinformation.cbic.gov.in/.../rule47A_v1.00.html` returned HTTP 500 and then "Request Rejected", and the
> consolidated CGST Rules copies the search returned predate the rule. The engine's existing 30-day check
> (`RcmService.GenerateSelfInvoice`) is unchanged and rests on its earlier grounding; this track did not re-verify it.

### IV-488 · **The Rule 47A self-invoice is now raised on the Accounting Invoice accept path (T2-192)** (wave 16, track ld)

| | |
|---|---|
| **Severity** | **MEDIUM (closed). Class: defect fixed. Area: GST.** |
| **What TallyPrime does** | Its own steps for a reverse-charge purchase from an unregistered dealer use **Accounting Invoice** mode, and say the transaction is reported "as a self-invoice". |
| **What we ship** | `AcceptAccountingInvoice` now calls `GenerateRcmDocuments` after a successful post, under the same gate as the As Voucher path (a reverse-charge pair actually posted). A ticked "Generate self-invoice (Rule 47A)" box raises the self-invoice; a ticked "Generate payment voucher (Rule 52)" box raises the payment voucher; the accept message names the document. Each document is unwound with the voucher if the save is refused. The automatic document itself is **ours** (the vendor page raises the liability by a Stat Adjustment journal) — that is the pre-existing As Voucher behaviour, now consistent on both paths. |
| **Tests** | `AccountingInvoiceRcmSelfInvoiceKeysTests` — Ctrl+H to Accounting Invoice, Space on the realised checkbox, Ctrl+A, read back through a fresh `CompanyStorage`: `Ticked_self_invoice_box_on_accounting_invoice_raises_the_rule_47a_document_on_the_reloaded_book` (one SelfInvoice, series 1, the voucher date, linked to the purchase and the advocate; RCM CGST+SGST ₹777.79 on ₹4,321.07), `Ticked_payment_voucher_box_..._rule_52_...`, and the control `Unticked_box_on_accounting_invoice_raises_no_rcm_document`. Mutation M1 (the generate gate forced false) reddens the two ticked tests. The refused-save unwind of the documents (left unpinned by the first pass) is pinned by the finish pass, see IV-494. |

### IV-489 · **A value-only line is a zero-quantity item line whose Rate field holds the amount** (wave 16, track ld)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent (storage encoding). Area: GST / INV.** |
| **What TallyPrime does** | The note names the item, leaves Quantity and Rate blank, and takes an Amount. How it is stored is not documented. |
| **What we ship** | `VoucherInventoryLine` with `Quantity` = 0 and `BilledQuantity` = 0 is a value-only line (`IsValueOnly`); its `Rate` field carries the amount and `Value` returns it. The constructor accepts quantity 0 only with no billed quantity and a positive amount. This uses the existing `quantity_micro` / `rate_paisa` columns, so **no migration**; SQLite and canonical JSON/XML round-trip it unchanged. The two stock engines that turn item-invoice lines into movements skip it (`ItemInvoiceStock`, `InventoryMovements`), so on-hand and stock value do not move. **Corrected 2026-12-19:** this entry used to list `ItemCostAnalysis` as a third. That report is not a stock engine, its skip had no test that failed without it, and it dropped a cost-tracked lot's revenue; it is removed, see IV-497. The validator accepts a value-only line on a **Debit Note only** and refuses it by name on any other voucher. The item stays on the note, so its HSN and GST rate reach GSTR-1 (cdnr and the HSN summary at quantity 0). |
| **Tests** | `ValueOnlyInventoryLineTests` (Apex.Ledger.Tests): stock unchanged on a posted value-only debit note, no movement row, refusal on a Sales invoice (mutations M2 stock skip removed, M3 validator guard off, M4 movement skip removed each redden one test); `CanonicalValueOnlyLineRoundTripTests` (Apex.Ledger.Io.Tests, JSON and XML, byte-stable, imported book still stock-unchanged). |

### IV-490 · **The Amount box is on the item row's second line, captioned "Amount (no Qty/Rate)", only on an outward §34 debit note** (wave 16, track ld)

| | |
|---|---|
| **Severity** | **LOW. Class: layout, and a gate that is ours. Area: VCH.** |
| **What TallyPrime does** | The item invoice has an Amount column; the vendor page uses it with Quantity and Rate left blank. |
| **What we ship** | Our item grid has no Amount column (the value is derived). On a §34 debit note to a customer (`IsOutwardSection34DebitNote`, from T2-163) each item row shows an **"Amount (no Qty/Rate)"** box on its second line, beside the tracking fields. With Quantity and Rate blank and an amount typed, the row is value-only. Typing a quantity or a rate makes it an ordinary goods row again. The box is **not** offered on a debit note to a supplier (a purchase return) or on any other voucher. The godown is still required on the row (the vendor page does not mention one). The note posts to the Sales ledger as T2-165 already allows. |
| **Tests** | `ValueOnlyPriceRevisionDebitNoteTests` (Apex.Desktop.Tests), keyed through the real window (Alt+F5, Ctrl+H, the amount typed into the realised box, Ctrl+A) and read off a fresh `CompanyStorage`: `Value_only_debit_note_moves_no_stock_and_files_the_revision_on_the_reloaded_book` (item on the note at quantity 0, value ₹125.01, Widget on hand 94, Sales Cr ₹125.01, Output CGST/SGST ₹11.25 each, customer Dr ₹147.51; GSTR-1 cdnr Debit ₹125.01 / CGST ₹11.25, GSTR-3B 3.1(a) ₹375.03 / CGST ₹33.75, GSTR-9C 5R 0, off JSON bytes), `Value_only_debit_note_carries_the_item_hsn_into_the_gstr1_hsn_summary_with_no_quantity` (847130 at quantity 6, ₹375.03), `Debit_note_to_a_supplier_offers_no_value_only_amount`, `Value_only_debit_note_reopens_for_alteration_with_its_amount_and_reposts_value_only`. Mutations: M5 (the value-only arm posts quantity 1) reddens two; M6 (the row's value-only completeness arm removed) reddens two; M7 (the gate drops the outward-§34 condition) reddens the supplier test; M8 (GST skips the value-only line) reddens the filing test; M9/M10 (the rehydration arm or its gate removed) redden the alteration test. |

### IV-491 · **What the value-only note does not cover yet** (wave 16, track ld)

| | |
|---|---|
| **Severity** | **LOW. Class: known gaps, measured or not examined. Area: GST / PRN.** |
| **What we ship** | (a) **Print:** a §34 note prints through the credit/debit-note projection, which reads the posted ledger legs and shows no item rows (read from source, `VoucherPrintProjector.ProjectInvoice` routes a note to `ProjectCreditDebitNote`; not run); that is unchanged, so the printed note does not name the item. (b) **e-Invoice / e-Way JSON**: not examined in the first pass; since closed, the e-Invoice by IV-495, the e-Way Bill by IV-493 (a note of price revisions only) and IV-496 (a note that mixes goods and a price revision). (c) Only the **Item Invoice** path is built; the vendor page uses that mode alone. (d) The tests focus the realised Amount box directly and type into it; the Tab order from the Rate cell to it was not tested in the first pass and is now (IV-494); no dedicated chord was added. |
| **Tests** | None for (a)-(d) in the first pass; they were recorded as gaps, not closures. **Finish pass (2026-12-09):** (a) and (d) are now run and pinned (IV-494); the e-Way half of (b) was a defect and was recorded here as fixed by IV-493. **That was overstated (corrected 2026-12-19):** IV-493 covers only a note whose every line is value-only; a mixed note still declared the revision until IV-496. The e-Invoice half of (b) was then left open — read from source only (not run), `EInvoiceJson` appears to emit a value-only line as `Qty` 0 with `UnitPrice` = the amount and `TotAmt` = the amount, so its own Qty × UnitPrice = AssAmt identity does not hold. No vendor or NIC page was found that says how a price-revision DBN item should be declared, so nothing was changed. **Second review (2026-12-18): closed by IV-495.** |

### IV-492 · **Rule 47A was not re-verified from an official source this wave** (wave 16, track ld)

| | |
|---|---|
| **Severity** | **LOW. Class: grounding gap, reported. Area: GST.** |
| **What we ship** | T2-192 is grounded on the vendor page above (Accounting Invoice mode; "report ... as a self-invoice"). The Rule 47A text itself (time limit for a recipient-issued invoice) could not be opened by content on a CBIC host this wave (HTTP 500, then "Request Rejected"). No statutory claim is added by this track; the existing 30-day check in `RcmService.GenerateSelfInvoice` is unchanged and was not re-checked here. |
| **Tests** | None (a grounding note). |

### IV-493 · **A debit note whose every item line is value-only needs no e-Way Bill** (wave 16, track ld, finish pass)

| | |
|---|---|
| **Severity** | **MEDIUM (closed). Class: defect fixed; the rule is ours where the vendor is silent. Area: GST / EWB.** |
| **What TallyPrime does** | The vendor's price-revision page (re-opened by content 2026-12-09) does not mention an e-Way Bill for the note at all. No official e-Way Bill source could be opened by content this pass (the CBIC rules PDF returned unreadable streams; the NIC docs host returned 403), so the rule below is **ours**, not a cited statute. |
| **What we ship** | `EWayBillService.CoverageOf` counts a Debit Note with item lines as a goods-movement document. A value-only note (IV-489) moves no stock, yet before this fix an inter-state ₹59,374.80 price revision read **Required**. Now, when every item line on the document is value-only, coverage is **NotApplicable**. A note that carries even one goods line is still a movement; what it is valued at is IV-496. |
| **Tests** | `ValueOnlyDebitNoteEWayCoverageTests` (Apex.Ledger.Tests): `A_value_only_price_revision_debit_note_needs_no_e_way_bill` and the control `Control_the_same_debit_note_carrying_one_unit_of_goods_still_needs_an_e_way_bill` (Required). Mutation MX1 (the new arm removed) reddens the first test; the control stays green. The arm was then folded into the existing guard so no cited line number in the file moves (`LoadBearingCitationContentTests` caught the shift of `EWayBillService.cs:482`); MX1b (the folded conjunct removed) reddens the same test. |

### IV-494 · **Finish pass: the Amount box reached by Tab, the printed note run, and the RCM refused-save unwind pinned** (wave 16, track ld, finish pass)

| | |
|---|---|
| **Severity** | **LOW. Class: verification of shipped behaviour (no new behaviour). Area: VCH / PRN / GST.** |
| **What we ship** | Unchanged code, now proven. (1) From the item row's Rate cell, **Tab** alone reaches the "Amount (no Qty/Rate)" box (bounded at 16 presses), the amount is typed, and Ctrl+A posts the value-only note. (2) The printed §34 debit note, projected from the reloaded book, shows no item row, taxable ₹125.01, CGST ₹11.25, SGST ₹11.25 and grand total ₹147.51 (the posted party leg). It does **not** name the item, as IV-491(a) says. (3) On the Accounting Invoice path, a refused save removes the purchase **and** both RCM documents; after the PIN is repaired and the book saved, a fresh store reads back no voucher and no document. |
| **Tests** | `ValueOnlyDebitNoteKeyboardAndPrintTests.Tab_from_the_rate_cell_reaches_the_amount_box_and_the_keyed_note_prints_from_the_reloaded_book` — mutation MX3 (`IsTabStop="False"` on the Amount box) reddens it; `AccountingInvoiceRcmSaveRefusalTests.A_refused_save_on_accounting_invoice_unwinds_the_self_invoice_and_payment_voucher_with_the_purchase` — mutation MX2 (the document unwind in the save-failure catch removed) reddens it. |

### IV-495 · **The e-Invoice (INV-01) item of a value-only debit note declares no Qty/Unit** (wave 16, track ld, second review)

| | |
|---|---|
| **Severity** | **MEDIUM. Class: an IRP payload that declared a false quantity, closed. Area: GST / e-Invoice.** |
| **What TallyPrime does** | Not stated. The vendor's price-revision page (`help.tallysolutions.com/increase-in-sale-value/`, re-opened by content 2026-12-18) says "Do not specify Quantity and Rate." and does not mention the e-Invoice. No NIC page was opened for this entry; the rule applied is the writer's own, already cited in `EInvoiceJson` (the "Validations" sheet of the NIC INV-01 schema it transcribes). |
| **What we ship** | **Ours.** Before this fix the IV-491(b) gap was real: `EInvoiceJson.BuildItems` sent a value-only line through `UqcResolver.Declare` with quantity 0 and emitted `"Qty": 0` and a `Unit` beside `UnitPrice` = `TotAmt` = the amount. That makes "Gross Amount of Item = Quantity X Selling Unit Price" computable and false, which the writer already refuses for a ledger leg. A value-only line now follows the ledger-leg rule: `Qty` and `Unit` are omitted, `UnitPrice` = `TotAmt` = `AssAmt` = the posted line value, and HSN, `GstRt` and tax are unchanged. Like the ledger-only goods line in the writer's "not yet conformant" list, a goods item with no `Qty` still falls short of "Validations on Items" rule 5. An absent quantity is incomplete; a zero quantity is false. |
| **Tests** | `ValueOnlyDebitNoteInv01Tests` (Apex.Ledger.Io.Tests): `A_value_only_debit_note_line_declares_no_quantity_and_its_unit_price_is_its_amount`, the control `Control_the_same_note_as_one_unit_of_goods_still_declares_its_quantity`, and `A_value_only_debit_note_leaves_stock_in_hand_and_the_balance_sheet_gap_unchanged`. Reverting the fix reddens the first test by name (review2 mutation R2-M1). |

### IV-496 · **On a debit note that mixes goods and a price revision, the e-Way Bill covers the goods alone** (wave 16, track ld, landing fix)

| | |
|---|---|
| **Severity** | **MEDIUM (closed). Class: a wrong figure on a statutory document, fixed; applying the rule to a price revision is our reading. Area: GST / EWB.** |
| **What the sources say** | Opened by content 2026-12-19. CGST Rule 138(1) (`cbic-gst.gov.in/pdf/24092021-CGST-Rules-2017-Part-A-Rules.pdf`): the bill is due from a person "who causes movement of goods of consignment value exceeding fifty thousand rupees"; Explanation 2 takes the value from the document "issued in respect of the said consignment", with the tax charged. The e-Way Bill portal's FAQ (`docs.ewaybillgst.gov.in/html/faq.html`), on an invoice for goods and services: "Consignment value and HSN needs to be determined for goods only not for services as only the goods are in movement". Neither names a price revision. The vendor's price-revision page (`help.tallysolutions.com/increase-in-sale-value/`) does not mention the e-Way Bill, nor a note that mixes the two. |
| **What we ship** | A value-only line adds neither its value nor its tax to the consignment and is not an item on the EWB-01. One rule, `EWayConsignment`, is read by the threshold test, the e-Way Bill screen's value column, the stored record, the alteration warning and the EWB-01 writer, so they cannot disagree. Before, one Pump of ₹10,987.13 (with tax) beside a ₹41,003.47 revision read **Required** at ₹59,371.23 and declared a second item of quantity 0. The goods' taxable value is exact. Their tax is the posted tax taken pro rata, so it can differ by a paisa from tax worked on the goods alone. Cess keeps what the revision did not bear (a per-unit cess follows quantity and stays whole). **Ours:** if the revision's GST rate was changed after a note with several rates was posted, its share of the tax cannot be known, and preparing the bill is refused naming the item. **Corrected 2026-12-19 (wave 16 census): two statements above are too broad.** The refusal does not cover every such change: if the item is made Exempt after posting, or is re-rated onto a rate the note already carries, nothing is refused and the value is wrong (measured: 59,371.23 for goods worth 10,987.13). And the pro-rata tax was measured up to 2 paise away, not one. Both are closed by `IV-531` (wave 17). |
| **Tests** | `ValueOnlyDebitNoteEWayCoverageTests` (threshold; two rates with ad-valorem cess; per-unit cess; exempt goods; the refusal), `MixedDebitNoteEwb01Tests` (emitted EWB-01 bytes, inter-state and intra-state, equal to those of the goods alone), and `ValueOnlyPriceRevisionDebitNoteTests.Goods_with_a_price_revision_key_post_and_e_way_bill_the_goods_alone` (keyed through the window, reloaded, listed and written from the e-Way Bill screen). Mutations F1a to F1f each redden at least one. |

### IV-497 · **A price-revision line keeps its Cost Tracking No. and refuses a batch** (wave 16, track ld, landing fix)

| | |
|---|---|
| **Severity** | **LOW (closed). Class: typed data silently dropped, fixed; the treatment is ours where the vendor is silent. Area: VCH / INV.** |
| **What TallyPrime does** | Not stated. The price-revision page mentions no batch, tracking number or cost tracking number (opened by content 2026-12-19). |
| **What we ship** | Before, a Batch/Lot or Cost Tracking No. typed on a value-only row vanished on accept. (1) **Cost Tracking No.** is now stored, and the amount is more revenue on that lot in Item Cost Analysis, with no quantity. It is shown again when the note is altered. (2) **Batch/Lot** is refused by name: no goods move, so there is no lot to record. (3) **Tracking No.** needs nothing: that box is offered on Purchase and Sales invoices only, never on a debit note. A value-only line imported with a batch or tracking number is refused by name when opened for alteration. |
| **Tests** | `InventoryCostingTrackingReportTests.A_price_revision_on_a_lot_adds_its_revenue_and_no_quantity` (mutation F2, the old skip restored, reddens it) and the mixed-note Desktop test named in IV-496 (mutations F3a batch refusal off, F3b number dropped on accept, F3c number dropped on re-open, each redden it). |

## 2AX. ADDED 2026-12-19 — WAVE 17 TRACK `ma`: ALTERING A SALES ITEM INVOICE AND A SALES ACCOUNTING INVOICE (T2-11, T2-199), AND THE TRACKING NUMBERS ALTERATION DROPPED (T2-203) (census 5.1, 11.9, 11.13; IV-498..IV-502)

> **This track's block is IV-498..IV-507**, assigned by the wave-17 build task. IV-498..IV-502 are used. **Schema v74 is
> taken:** `voucher_inventory_lines.list_rate_paisa` and `discount_percent_millis`, both nullable, nothing back-filled.
>
> **Vendor ground** (TallyPrime), opened BY CONTENT 2026-12-19: `help.tallysolutions.com/manage-receivables-outstanding-tally/`
> (last updated December 16, 2026), Receivables, Payables and Ledger-wise sections: "Press **Enter** on the transaction
> details to view the voucher in alteration mode." The page names no voucher type that is excluded, and says nothing about
> how a discounted rate, a tracking number or a tax collection is treated in alteration. Those parts are ours.

### IV-498 · **A sale re-opens on the list rate and discount recorded on its line; an older sale re-opens at its posted rate** (wave 17, track ma, T2-11)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent. Area: VCH.** |
| **What TallyPrime does** | Opens the voucher in alteration mode (quoted above). What it shows for a sale whose discount was never stored does not arise for it, and is not stated. |
| **What we ship** | The list rate and discount % are stored beside the posted (discounted) rate, only when a discount was applied. Re-opening shows those two; accepting unchanged re-posts the same voucher. The price list and the market-valuation auto-fill never write over a re-opened row, even if the list has moved. The Discount cell and its heading stay on screen for such a row when the price-level feature is off. A line posted before v74 has no recorded list rate: it opens at the **posted** rate with a blank discount, and no list rate is guessed. The screen does not say that a discount may have been given on it. A discount finer than 3 decimals is now refused at entry by name, because the column (like a price-list slab) holds 3. |
| **Tests** | `SalesItemInvoiceAlterationTests` and `KeyedListRateV74SchemaTests` (a real v73 file climbed), `CanonicalKeyedListRateRoundTripTests`. |

### IV-499 · **An alteration keeps the Tracking No. and the lot, or refuses by name; a duplicate keeps the lot only** (wave 17, track ma, T2-203)

| | |
|---|---|
| **Severity** | **LOW (closed). Class: silent data loss, fixed; the treatment is ours where the vendor is silent. Area: VCH / INV.** |
| **What TallyPrime does** | Not stated on the page above. |
| **What we ship** | Before, an unchanged alteration of an item invoice blanked both numbers on every ordinary goods row. Now both are shown and kept. If the number's column is not on the screen (the F11 feature was switched off, a return note, or the POS grid, which shows neither), the alteration is refused and the sentence names the number. **Alt+2 (Duplicate)** copies the Cost Tracking No. but leaves Tracking No. blank, because the original already bills that note and a second bill would overstate it in Bills Pending; with a feature off, the duplicate opens without the number. |
| **Tests** | `ItemInvoiceTrackingCarryTests`. |

### IV-500 · **Alteration does not add, drop or restate a TCS collection** (wave 17, track ma, T2-11)

> 🟢 **SUPERSEDED 2026-12-20 (wave 18, track `nc`, T2-214): see IV-560.** The test named below is now `Alteration_keeps_a_tcs_collection_and_does_not_acquire_one`.

| | |
|---|---|
| **Severity** | **MEDIUM. Class: ours where the vendor is silent. Area: VCH / TCS.** |
| **What TallyPrime does** | Not stated on the page above. |
| **What we ship** | A sale posted with a TCS detail, including a below-threshold one, is refused when opened. A sale posted without TCS opens, and accepting it is refused by name if today's masters would collect TCS on it. So a company collecting TCS cannot yet alter those sales; it cancels and re-raises. |
| **Tests** | `SalesItemInvoiceAlterationTests.Alteration_neither_restates_nor_adds_a_tcs_collection`. |

### IV-501 · **A sales accounting invoice re-opens on its Particulars grid; a purchase one is still refused** (wave 17, track ma, T2-199)

> 🟢 **THE PURCHASE HALF IS SUPERSEDED 2026-12-20 (wave 18, track `nc`, T2-214): see IV-558.**

| | |
|---|---|
| **Severity** | **MEDIUM. Class: the sales half follows the vendor; the purchase half is an open gap. Area: VCH.** |
| **What TallyPrime does** | Opens the voucher in alteration mode, with no voucher type excluded. The sentence is in the Payables section too. |
| **What we ship** | Sales: the service rows are editable and the party leg, its tax and its default bill are re-derived from them, so the party total cannot be moved off the rows. A moved GST rate is refused by name, as on an item invoice. A cost-centre, bank or currency detail that grid cannot show (an import can carry one) is refused by name. **Purchase accounting invoices are still refused by name:** their TDS and reverse-charge legs need an inverse of their own. |
| **Tests** | `SalesAccountingInvoiceAlterationTests`; the purchase refusal is `VoucherAlterRefusalTests.A_Purchase_accounting_invoice_is_refused_with_its_own_message`. |

### IV-502 · **An alteration that changes which GST legs an invoice has is refused** (wave 17, track ma review, T2-11, T2-199)

> 🟢 **SUPERSEDED 2026-12-20 (wave 18, track `nc`, T2-213): see IV-561.** The tests named below were replaced by the ones named there.

| | |
|---|---|
| **Severity** | **MEDIUM. Class: open gap, ours. Area: VCH / GST. Older than this track on purchase invoices and POS bills; the sales invoices inherit it.** |
| **What TallyPrime does** | Opens the voucher in alteration mode; the page above states no limit on what may then be changed. |
| **What we ship** | Amounts, quantities, rates, discounts and lines at a GST rate the invoice already carries can be altered. Adding a line at another GST rate, removing the last line at a rate, moving to a party in another state, or moving to a date when another rate applied is refused, because the same check that stops a moved rate master from restating a filed figure compares the tax heads and rates of the whole invoice. The refusal used to say only that a master had moved, which is false for these edits and told the operator to change the master; it now names both causes, and the party's state among the masters. |
| **Tests** | `SalesItemInvoiceAlterationTests.Adding_a_line_at_another_gst_rate_is_refused_by_a_sentence_that_names_the_edit`, `SalesItemInvoiceAlterationTests.Each_cause_of_a_changed_gst_shape_is_refused_by_a_sentence_that_names_it`, `PurchaseAndPosAlterationTests.A_pos_bill_moved_to_a_party_in_another_state_is_refused_by_a_sentence_that_names_the_edit`. |

## 2AY. ADDED 2026-12-20 — WAVE 17 TRACK `mb`: THE F12 VALUES OF THE OUTSTANDINGS VIEWS (T2-206; census 11.13, 11.9), THE ALT+F12 RANGE, AND F5 / CTRL+F8 ON GROUP OUTSTANDINGS (census 11.9) (IV-508..IV-513)

> **This track's block is IV-508..IV-517** (assigned by the build task). IV-508..IV-513 are used; IV-514..IV-517 are
> unused. No schema change.
>
> **Vendor ground**, opened BY CONTENT 2026-12-20. **The edition matters, so each is labelled:**
> - **TallyPrime**, `help.tallysolutions.com/manage-receivables-outstanding-tally/` (last updated December 16, 2026):
>   *"Press F12 (Configure) to set the values you want to view."* (Receivables, Payables, Ledger) and *"... to show the
>   values you want to view."* (Group); *"Press F5 (Ledger-wise) to view the outstanding amount for each
>   customer/supplier."*; *"Press Ctrl+F8 (Bill-wise) to view the due date, number of days overdue, and so on for each
>   bill."* **It does not list the F12 values, and it does not say which Group view opens first.**
> - **TallyPrime**, `help.tallysolutions.com/outstandings-tally/` (last updated December 14, 2022): *"Press Alt+F12
>   (Range): to use the Range Filter option to search the specific Vouchers"*, and of Ledger Outstandings *"For details
>   on the F12 options refer to Bills Outstandings report."*
> - **Tally.ERP 9 (the older edition, not ground truth on its own)**,
>   `help.tallysolutions.com/docs/te9rel61/Reports/MIS_Reports/display_receivables.htm`: names the F12 values of Bills
>   Receivable, and the fields of the range filter.
> - **Tally.ERP 9, three more pages that also list F12 values** (found by the reviewer, opened by content 2026-12-20; the
>   builder's sentence that the page above was the only one was wrong): `docs/te9rel66/Reports/MIS_Reports/`
>   `Group_Outstandings_Report.htm`, `BillParty_wise_Outstanding_Report.htm` and `Overdue_Receivables.htm`. **No live
>   TallyPrime page lists the values**: the four outstandings pages were searched in full for "Sorting Method".

### IV-508 · **The F12 values are the ERP 9 list, on a key TallyPrime attests** (wave 17, track mb, T2-206)

| | |
|---|---|
| **Severity** | **MEDIUM (closes T2-206 but for the order number). Class: cloned from two editions. Area: RPT.** |
| **What TallyPrime does** | F12 sets "the values you want to view" on each outstandings view. The values are named only on ERP 9 pages. The Bills Receivable one: Include Post-Dated Transactions; Show Bills in Foreign Exchange; Show Opening Amount; Show Due On; Show Overdue days / Age of Bill in Days; Range of Bills to show; Show Order Number, Show Qty Info and Show Narrations in the detailed format; Appearance of Names; Sorting Method. That TallyPrime offers the same list is **our inference**. |
| **What we ship** | All of them except the order number, on Bills Receivable / Payable, Overdue Receivables / Payables, Ledger Outstandings and Group Outstandings. Each acts on the screen, the CSV and the printed page, because all three read the same rows. On Bills Receivable / Payable a value is a column that appears or goes; on the other four it is a fact on the bill's line (the IV-456 layout). **The defaults reproduce the earlier output byte for byte**, except that the notes under a printed matrix report (this one and the payroll forms) now run across the page, wrapped, instead of being cut to the first column (reviewer's and verifier's fixes). Opening Amount therefore starts off on the two Overdue views, which never showed it. Group Outstandings ledger-wise lists whole ledgers, so it offers only the three values that act there, and a line naming Ctrl+F8 for the rest. Range of Bills is the same state Ctrl+B > Type of Bills sets; the Overdue views do not offer it. **NOT BUILT: Show Order Number.** A sales or purchase voucher here stores no order number, so it needs a migration; the panel says so. **Also not built, from the ERP 9 Group and Overdue pages:** Show Nett Balances (our ledger-wise level is always net), Show Contact Details, Scale factor for Values, and Expand all levels in detailed format; Show overdue using Bill Date is our F6 ageing basis, which does not change the overdue days. The values are not kept by an Alt+K saved view (like F6, IV-308), which would need a column. |
| **Tests** | `MbOutstandingsConfigureTests.F12_hides_and_adds_the_receivable_columns_on_screen_in_the_csv_and_on_the_page` (and that setting the values back is byte-identical), `F12_on_overdue_receivables_changes_the_bill_facts_and_the_order_and_offers_no_range_of_bills`, `The_payable_views_take_the_same_values`, `F12_overdue_bills_on_ledger_outstandings_drops_on_account_and_labels_the_total`, `F12_on_the_ledger_wise_group_offers_only_what_acts_and_carries_into_the_ledger_it_opens`, `Every_F12_value_is_reachable_by_Tab_and_inside_the_window_at_1280_by_720`. Mutation M4 (the values never stored) and the others in `Apex-Review-Artifacts/w17/mb-mutations.log`. |

### IV-509 · **The name styles are the vendor's ERP 9 four; our sorting methods cover part of its list** (wave 17, track mb)

| | |
|---|---|
| **Severity** | **LOW. Class: partial clone of the older edition; TallyPrime's pages are silent. Area: RPT.** |
| **What TallyPrime does** | Not stated. **ERP 9 lists both** (corrected by the reviewer; this entry first said it did not). Names, on the Group and Bill-Party wise pages: *"Name only , Alias only , Name (Alias) or Alias (Name)"*, which is our list. Sorting, Group page: Amount and Alphabets, each Decreasing or Increasing. Sorting, Bill-Party wise page: party, then bills by Amount, Currency, Date, Due Date or Ref No., each Decreasing or Increasing. |
| **What we ship** | Names: Name Only, Alias Only, Name (Alias), Alias (Name); a ledger with no alias shows its name. Sorting: Default, Alphabetical and Amount in each direction, Bill Date, Due Date. Alphabetical goes by the name as displayed, then the reference. On the Overdue views the bills are sorted within their party, and the parties are sorted too for a name or amount sort (by the party's total). Ledger-wise, the two date sorts are not offered, and applying F12 there sets a date sort chosen bill-wise back to Default. **Not offered, from the ERP 9 list:** the two dates in decreasing order, Ref No. and Currency. |
| **Tests** | `F12_names_sorting_and_range_of_bills_reorder_and_filter_the_receivables_and_the_total_says_overdue`; M13 (the style ignored) reddens it. |

### IV-510 · **Post-dated and foreign amounts stand beside the pending amount, never in it** (wave 17, track mb)

| | |
|---|---|
| **Severity** | **MEDIUM. Class: ours where the vendor is silent. Area: RPT.** |
| **What TallyPrime does** | ERP 9: the post-dated option displays *"the column Post-Dated Amount"*; the foreign one lets you *"view the transactions that are recorded using foreign currency"*. Two other ERP 9 pages say more (found by the reviewer): Overdue Receivables works out *"Final Balance (Pending Amount – Post-Dated Amount)"*, and Bill-Party wise *"will show only those bills raised in foreign currency"*, a filter. TallyPrime's pages say neither. Its `outstandings-tally/` page does put post-dated money on another key: *"In Ledger Vouchers report for Ledger Outstandings, you can Include Post-dated Vouchers also"*, under Ctrl+B (Basis of Values). We offer it on F12 only. |
| **What we ship** | **Post-dated:** the bill's allocations on post-dated vouchers dated after the as-of date, with their Dr / Cr side. Pending, the totals and the ageing do not change, because such a voucher is not yet in the books; we print no Final Balance column, so the reader subtracts. A bill is listed only if it is pending as of the date, so a line below the report (on an empty one too, and whole on the printed page) gives the post-dated money no listed bill shows (On Account, a bill a post-dated voucher would open, a bill out of range), its debits and credits apart. Open a bill and its post-dated transactions are listed after the others, marked "(post-dated)". **A trap that predates this track:** a report opens as at the LAST voucher's date, post-dated ones included, so on a book with post-dated vouchers the operator must set F2 first; at the default date nothing is post-dated. **Foreign:** the bill's pending amount in its currency, shown only when every transaction of the bill was recorded in that one currency. Otherwise the cell is blank, as no single foreign figure would be true. Ours is a column; bills in rupees stay listed. |
| **Tests** | The two F12 tests on receivables and overdue above; `F12_detail_values_add_the_item_the_narration_and_the_post_dated_receipt_under_an_open_bill`. Mutations M5, M9, M18, M19. Reviewer's book: `MbReviewOutstandingsTests` (the two-sided total and a long currency name fit their column, the note is whole on the page, a bill with a rupee settlement has no foreign figure, cancelled and optional cheques never count, an empty ledger-wise group still gives its post-dated money). |

### IV-511 · **Group Outstandings: which level opens first, and why the two levels' column totals differ** (wave 17, track mb; amends IV-455)

| | |
|---|---|
| **Severity** | **LOW. Class: cloned keys, ours where the vendor is silent. Area: RPT / NAV.** |
| **What TallyPrime does** | F5 (Ledger-wise) and Ctrl+F8 (Bill-wise), quoted above. |
| **What we ship** | The report still opens ledger-wise. Ctrl+F8 lists every open bill under the group with its party, due date and overdue days, then each ledger's On Account money; F5 returns. Both keys are taken only on this report, where the global keys open a Payment and a Sales Order, and neither falls through while one of the report's own panels is up. The button bar shows both. Enter on a bill shows or hides its transactions; Enter on an On Account row opens that ledger's outstandings. **Bill-wise, the two column totals are gross:** a party with bills on both sides counts in both columns. They can each exceed the ledger-wise totals, which net each party first; Debit less Credit is the same on both. A change of level clears a range set on the other one. |
| **Tests** | `Ctrl_F8_lists_the_groups_bills_and_F5_returns_to_the_ledgers_instead_of_opening_vouchers`: M2 (the Ctrl+F8 arm disabled), M21 (the F5 row back to Payment), M10 (On Account left out of the total) and M20 (the panel guard) redden it. |

### IV-512 · **Alt+F12 is the Range Filter here, and a filtered total says so** (wave 17, track mb; closes IV-455 (c)'s Alt+F12 half)

| | |
|---|---|
| **Severity** | **MEDIUM. Class: cloned key and fields, our panel. Area: RPT.** |
| **What TallyPrime does** | Alt+F12 (Range) opens the Range Filter. ERP 9 names the fields: Date, Original Amount, Pending Amount, Ledger, Reference number. |
| **What we ship** | One panel with all five: date and the two amounts as inclusive from / to bounds, ledger (name or alias) and reference as "contains". Conditions combine with AND. The vendor's own step-by-step (one field and one comparison at a time) is not reproduced. Only fitting fields are offered: no ledger on a single ledger's view; only ledger and pending amount (tested against the closing) on the ledger-wise group. A value that cannot be read is refused and the report keeps its range. **The total, the party totals and the ageing are then those of the listed bills, and the total row reads "(range filtered)"**, because neither the CSV nor a copied row carries the subtitle. The On Account row is left out, as it is not a bill. Before this, Alt+F12 here answered that it could not act. |
| **Tests** | `Alt_F12_range_filters_the_receivables_by_each_field_and_the_total_and_buckets_are_the_listed_bills`, `Alt_F12_range_on_overdue_ledger_and_group_lists_and_totals_only_the_matching_rows`; M3, M6, M11, M16, M17. |

### IV-513 · **The quantity and narration lines under an open bill** (wave 17, track mb; extends IV-479)

| | |
|---|---|
| **Severity** | **LOW. Class: cloned content, our layout. Area: RPT.** |
| **What TallyPrime does** | ERP 9 shows the item name, quantity and rate, and the narration, when the report is in its detailed mode (Alt+F1). |
| **What we ship** | They appear under each transaction of a bill whose details are open (Enter, IV-479). **There is no Alt+F1 that opens every bill at once.** Bills open when F12 is applied stay open, so the change is seen; any other rebuild still collapses them. The item lines are the whole voucher's, even when the voucher was allocated to several bills. On Bills Receivable / Payable the narration is broken over several rows to fit the Party column. With Opening Amount off, the transaction amounts move to the Pending column. **Screen limit, inherited from IV-456:** the one-line views cut a long line at its right-hand end, so on a narrow window or a portrait A4 page the ageing window and the opening amount are the first facts lost; the CSV always has the whole line. |
| **Tests** | `F12_detail_values_add_the_item_the_narration_and_the_post_dated_receipt_under_an_open_bill`: M7 (open bills not restored) and M8 (amounts left to the hidden column) redden it. |

## 2AZ. ADDED 2026-12-19 — WAVE 17 TRACK `mc`: GST ANNUAL COMPUTATION — TOTAL VOUCHERS, CATEGORY ROWS, PLACE OF SUPPLY, TABLE 7, AND HSN/SAC TYPE OF SUPPLY (census 6.12; T2-200, T2-201; IV-518..IV-525)

> **This track's block is IV-518..IV-527.** IV-518..IV-525 are used; IV-526 and IV-527 are unused. No schema change.
>
> **Vendor ground** (TallyPrime), `help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/`
> ("Last updated on: April 15, 2026"), opened BY CONTENT 2026-12-19:
> - **Total Vouchers** shows a number of vouchers, under it *Included in Return*, *Included in HSN/SAC Summary*,
>   *Incomplete HSN/SAC information*, *Not relevant for this Report* ("no GST implication or have been manually excluded")
>   and *Uncertain Transactions (Corrections needed)*.
> - **Liability / ITC / ITC Reversal** are lists of category rows; from any category: a month-wise summary, a place of
>   supply or supply-type breakup, and the voucher-level transactions.
> - **HSN/SAC Summary**, outward and inward alike, shows for each code its Type of Supply, UQC, quantity details and tax
>   values.
> - **Alt+J** (Stat Adjustment) and **Ctrl+J** (Exception Reports) on the report.
>
> **The book behind every test named below** is `GstAnnualSectionsBook`: two registrations, odd paisa, one document of
> each kind, every figure read off the book RELOADED through a fresh `CompanyStorage`. Mutations are M1..M18 in
> `Apex-Review-Artifacts/w17/mc/mutations.log`; each was reverted and the diff checked empty.

### IV-518 · **Total Vouchers: five lines and a sixth of ours that partition every voucher in the book** (wave 17, track mc — T2-200 (1))

| | |
|---|---|
| **Severity** | **LOW. Class: clone, with the classing rule ours where the vendor states none. Area: GST.** |
| **What TallyPrime does** | The five lines above, each drilling to its vouchers; Total and Included in Return also to a voucher-type breakup. The page gives no rule for a borderline document and does not say whether the lines add up. |
| **What we ship** | Counts in a **Vouchers** column on the overall summary. *Included in Return* + *Not relevant* + *Uncertain* = *Total Vouchers*, and *Included in HSN/SAC Summary* + *Incomplete HSN/SAC information* + **"HSN/SAC not applicable (stat adjustments)"** = *Included in Return*. **That last line is ours:** an ISD receipt or an ITC reversal is in the return and supplies nothing, so without it the HSN lines would not add up. Enter on Total or Included opens the voucher types, then the vouchers; on the other lines, the vouchers; on a voucher, its detail. **Ours:** (a) a voucher is *included* when a figure of this computation actually reads it, not by a separate rule; (b) cancelled, optional, provisional and stock or order vouchers are counted and stand under *Not relevant*, because the vendor's line is the vouchers recorded; (c) a GST set-off or payment is *Not relevant*; (d) every sale, purchase or note no figure reads, and any other voucher posting to a GST ledger, is *Uncertain*, with the reason on its row — that includes an outward reverse-charge supply and advance tax, which our GSTR-9 does not carry (IV-525); (e) a voucher whose code is missing is *Incomplete* but is still in our HSN/SAC summary, on its "(none)" row, where the vendor leaves it out; (f) a stock voucher names no registration and is counted under the first one. An Input Service Distributor registration has no annual computation, so its vouchers are in no registration's total. |
| **Tests** | `GstAnnualComputationSectionsTests.Total_vouchers_lines_partition_every_voucher_in_the_book` (M1, M2, M15 redden it); `Total_vouchers_drills_by_type_to_its_vouchers_by_keys` (M1, M2, M11, M15). |

### IV-519 · **One row per category under Liability and Input Tax Credit** (wave 17, track mc — T2-200 (3))

| | |
|---|---|
| **Severity** | **LOW. Class: partial clone. Area: GST.** |
| **What TallyPrime does** | Lists B2C, B2B, exports, SEZ, deemed exports and advances under tax payable, each with its credit and debit notes; exports and SEZ without payment, outward reverse charge, exempted, nil rated and non-GST under tax not payable; import of goods, import of services, reverse charge, ISD and all other ITC, and ITC reclaimed, under Input Tax Credit. |
| **What we ship** | Under **4**: B2C (net of notes, as the vendor has it), B2B and exports with payment. Under **5**: exports without payment, exempted, nil rated, non-GST. Under **6**: import of services, reverse charge, ISD, all other ITC. **6H** (ITC reclaimed) is its own row because it is not part of our Table 6 figure. A category that holds a note also shows its supply, credit-note and debit-note rows. The category rows sum to the GSTR-9 figure above them; a remainder would show as "Not attributed to a category". Each category drills as its section does. **Ours / not told apart:** **SEZ and deemed exports** sit inside B2B, because the party master has no such flag; **import of goods** has no row, because GSTR-3B here files it under all other ITC; **advances** and **outward reverse charge** are not in our GSTR-9 tables (IV-525); a **mixed invoice** is split by line between 4 and 5, as our GSTR-3B does, where the vendor puts the whole B2C invoice in one row; a supply rated at an explicit 0% is shown as nil rated. A row of ours, **"Other supplies with no tax charged (not declared exempt)"**, appears only when Table 5 holds value whose masters do not declare it exempt. |
| **Tests** | `Category_rows_carry_the_hand_computed_figures` (M4, M13, M18); `Every_grouping_of_every_section_foots_to_gstr9_for_both_registrations` (M5). |

### IV-520 · **Place of supply under Liability, judged from the registration that issued the document** (wave 17, track mc — T2-200 (2))

| | |
|---|---|
| **Severity** | **LOW here. 🔴 It exposes a filed-field defect elsewhere, not fixed by this track. Area: GST.** |
| **What TallyPrime does** | A place of supply or supply-type breakup from any Liability category. The page does not say which category gets which. |
| **What we ship** | Below the months of a section or category: for **4** and **5** one row per **place of supply** (State code and name), for **4G** one row per **supply type** (inter-State / intra-State, read from the tax posted). Each opens its vouchers for the year. The split between the two is ours. **The State compared with is the issuing registration's own.** `GstReportSupport.IssuedPlaceOfSupply`, which GSTR-1 and the printed invoice use, compares with the company's FIRST registration's State; measured on the base commit with this book, the Gujarat branch's local invoice (CGST and SGST, buyer in Gujarat) is filed in its GSTR-1 B2B rows with place of supply **27** (Maharashtra). That reader is not changed here; it needs its own entry. **CLOSED 2026-12-20 by `IV-538` (wave 18):** the two now share one rule. |
| **Tests** | `Breakup_rows_name_the_place_of_supply_from_the_issuing_registrations_state` (M3); `A_category_drills_to_months_place_of_supply_and_vouchers_by_keys` (M13, M16). |

### IV-521 · **Table 7 shows its tax heads and drills by rule to the voucher** (wave 17, track mc — T2-200 (4))

| | |
|---|---|
| **Severity** | **LOW. Class: clone, one row always nil. Area: GST.** |
| **What TallyPrime does** | Rows for Rule 37, Rule 39 (ISD credit note), Rule 42, Rule 43, section 17(5) and other reversals, each drilling to its transactions. |
| **What we ship** | Those six rows under **7**, with IGST, CGST, SGST/UTGST and cess filled on the section and on every row. Rule 37A is in the Rule 37 row and an accepted credit note is in Other reversals, as GSTR-9 groups them here. 🔴 **The Rule 39 row is always nil:** no screen or import in this product can record an ISD credit note, so there is nothing to show in it. `Gstr9` gained head-wise members for Table 7 and 6H; the GSTR-9 JSON does not write them and is unchanged. |
| **Tests** | `Itc_reversal_shows_its_heads_and_drills_by_rule_to_the_voucher_by_keys` (M4, M5); `Filed_gstr9_json_is_byte_identical_to_the_base_commit` (hashes taken from the same book in a copy of `ea200f4d`; M14 reddens it). |

### IV-522 · **A branch registration's whole computation is reached from the summary** (wave 17, track mc — closes the gap IV-461 recorded)

| | |
|---|---|
| **Severity** | **LOW. Class: ours. Area: GST.** |
| **What TallyPrime does** | Places a registration choice on the HSN/SAC drill only; it does not say how the other sections are drawn for another registration. |
| **What we ship** | On a book with more than one registration the summary ends with **Other GST Registrations**, one row each; Enter opens the same summary for that registration, and every drill below it stays on it. The report still opens on the first registration. |
| **Tests** | `A_branch_registrations_sections_are_reached_and_foot_to_its_own_gstr9_by_keys` (M3, M8, M16). |

### IV-523 · **Ctrl+J and Alt+J on the annual computation** (wave 17, track mc — T2-200 (5))

| | |
|---|---|
| **Severity** | **LOW. Class: partial clone. Area: GST.** |
| **What TallyPrime does** | Ctrl+J opens two lists, *Transactions Accepted as Valid* and *Vouchers Ignored with Conflicts*. Alt+J records an adjustment of GST liability or of input tax credit. |
| **What we ship** | **Ctrl+J** opens a menu of *Uncertain Transactions* and *Incomplete HSN/SAC information* for the registration and year on screen. **The vendor's own two lists are not built:** both need a per-voucher override (accept, or exclude, despite a conflict) that this product does not store. **Alt+J** offers the two adjustment screens that exist, Post ITC Reversal and Record ISD Credit, opened beside the report on the registration it shows; after a posting every open level is rebuilt. There is no screen for a **liability** adjustment. |
| **Tests** | `Ctrl_J_lists_exceptions_and_Alt_J_posts_a_reversal_the_report_then_shows` (M6, M9, M12); `Alt_J_screens_are_drawn_in_their_own_column_and_not_over_the_report` (review fix: both posting forms were also drawn on top of the report, in its own column; reviewer mutations R1, R2 redden it; posts a Record ISD Credit too). |

### IV-524 · **Type of Supply, UQC and Quantity in their own columns on both HSN/SAC summaries** (wave 17, track mc — T2-201)

| | |
|---|---|
| **Severity** | **None (clone); the goods-or-services test is ours. Area: GST.** |
| **What TallyPrime does** | Shows the three for each code, outward and inward. |
| **What we ship** | Three columns on every HSN/SAC row level (summary, one period, transactions), on screen, in print and in export; the other levels carry a Vouchers column instead. A leg is **Services** when its master says so or its code is in chapter 99 (the SAC chapter), else **Goods**; a code carrying both reads "Goods and Services" on one row rather than being split. A service's UQC and quantity are blank. |
| **Tests** | `Both_hsn_summaries_carry_type_of_supply_uqc_and_quantity_on_screen_print_and_export` (M7, M10, M17); `GstAnnualComputationTests.The_summary_view_csv_carries_one_row_per_rate_under_its_captions` (M7, M10; its expected captions changed with this entry). |

### IV-525 · **What the annual computation still does not carry** (wave 17, track mc)

| | |
|---|---|
| **Severity** | **MEDIUM for the first point (a filed return omits it), LOW for the rest. Class: known gaps. Area: GST.** |
| **What TallyPrime does** | Advances on which tax was paid but no invoice was issued, and outward supplies subject to reverse charge, are rows of the report. |
| **What we ship** | (1) `Gstr9.Build` sums GSTR-3B 3.1(a) and 3.1(c), which carry neither **advances** nor **outward reverse-charge supplies**; this track could not change a filed figure, so such vouchers are listed as *Uncertain* with the reason instead of being added. (2) *Total Vouchers* has no statistics by account type. (3) A voucher cannot be excluded by hand or brought back from *Not relevant*. (4) There is no Total Invoice Value column. (5) A drill column rebuilds the overall summary once before showing its own level. (6) *Included in HSN/SAC Summary* is judged on the tax: an item invoice whose freight or other service ledger bears the items' own rate has all its tax on the item row, so it reads as included, although the ledger's own value is on no Table 17 row (that omission is GSTR-1 Table 12's and predates this track); **closed 2026-12-20 by `IV-541` (wave 18)**. (7) On a printed page a long category caption is cut to the column's width. |
| **Tests** | n/a (record). |

## 2BA. ADDED 2026-12-20 — WAVE 17 TRACK `md`: THE COLUMNAR OPTIONS STEP (census 4.17, T2-198), THE REPORT HIGHLIGHT ON EVERY REPORT (T2-195), E-WAY RESIDUALS (T2-202), THE POST-DATED MEMO IN THE ENGINE (T2-204) (IV-528..IV-532)

> **This track's block is IV-528..IV-537**; IV-533..IV-537 are unused. No schema change.
>
> **Vendor ground** (TallyPrime), both pages opened BY CONTENT 2026-12-20:
> `help.tallysolutions.com/memorandum-voucher/` (last updated October 22, 2026): **"press F8 (Columnar) and enable the
> options you want to view."** `help.tallysolutions.com/tally-prime/sales-process/how-to-work-with-sales-register-in-tallyprime/`
> (last updated November 4, 2026), on the Voucher Register's F8: **"In the Columnar Register Alteration screen, configure
> the details to be displayed."**, with *Show buyer name* and *Show order details* as its examples, then **"Select the
> required Type of Column and Name of Account."**, the types being *All items (automatic columns)*, *All items (in one
> column)*, *Group* and *Ledger*, each described in one sentence. The options are named on the Sales Register's page; that
> the Memorandum Register's F8 opens the same screen is our reading, since both pages call the report a Voucher Register.
>
> **What is cloned:** the step, its name, the four Types of Column and Name of Account, from F8 and from Ctrl+H >
> Columnar. "All items (automatic columns)" now gives **each** ledger its own column, as the page says; the five-slot
> fold of `IV-471` is gone.

### IV-528 · **Columnar Register Alteration on the Memorandum Register: the switches, the keys, how long it lasts** (wave 17, track md; T2-198)

| | |
|---|---|
| **Severity** | **LOW. Class: the step is cloned; the list of switches and the keys are ours. Area: RPT.** |
| **What TallyPrime does** | Names two switches as examples (*Show buyer name*, *Show order details*) and says the register can show the party's address, GSTIN, PAN and port code. It lists no further switch, no default and no key. |
| **What we ship** | F8 opens the step over the unchanged register. Five Yes/No switches, all No at first: *Show party name*, *Show party address*, *Show GSTIN/UIN*, *Show PAN*, *Show narration*. Then Type of Column and, for Group or Ledger, Name of Account, repeated until *End of List*. **Switches that cannot apply to a memorandum, and are not offered:** buyer name as such (a memorandum has no buyer or consignee; its party takes that place), order details (it carries no order reference), port code (no export detail). *Show narration* is ours. **Party:** the one the memo records, else the first ledger it touches under Sundry Debtors or Sundry Creditors; none, and the cells are blank. **Keys, ours:** Up/Down, Enter and Tab move, Y/N and Space change a switch, Space and Left/Right step the type, typing filters accounts by the start of the name, Ctrl+A accepts, Esc closes with nothing changed; every other key is held while the step is up. The options are kept while the report is open and proposed again by the next F8; they are not stored. **F8 no longer toggles back** (it was ours, `IV-471`): on the Columnar view it re-opens the step, and Ctrl+H > Show Original View returns to the register. |
| **Tests** | `MemorandumColumnarOptionsTests` (real keys, a reloaded book; screen, CSV bytes, PDF operands), with the updated `MemorandumRegisterViewsTests` and `MemorandumColumnarRebuildTests`. Mutations (log `Apex-Review-Artifacts/w17/md-mutations.log`): A3 (party not read off the ledgers), A5 (typed letters never reach the account box), A6 (Y/N taken on an account line), A7 (F8 skips the step), A8 (print and export stop at five columns) and A9 (chords reach the register behind the step) each redden. |

### IV-529 · **How chosen columns foot: Other Ledgers, "(others)", and the one-column layout** (wave 17, track md; T2-198)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent. Area: RPT.** |
| **What TallyPrime does** | Says what one Group or Ledger column shows; not what happens to accounts in none of them, nor to a ledger chosen beside its own group. |
| **What we ship** | Every ledger goes into exactly one column, so each row nets to nil: its own Ledger column, else its nearest chosen group, else a last column *Other Ledgers*, present only when something is left out. A group that gives up a ledger to a more specific column is captioned "Cash-in-Hand (others)" so the figure is not read as the whole group. The same account twice is refused by name. **All items (in one column):** the memo's ledgers are listed under one another as Ledger Account with the gross amount and side beside it, and two total lines whose debit and credit each equal the Amount total. A list inside one cell was rejected: the printed page clips a long text cell and would lose figures. The arrows stop on memos only. |
| **Tests** | `MemorandumColumnarOptionsTests.Group_and_Ledger_columns_chosen_by_typing_foot_through_Other_Ledgers`, `A_ledger_chosen_beside_its_own_group_is_counted_once_and_the_group_says_others`, `All_items_in_one_column_lists_every_ledger_under_its_memo_and_the_arrows_stop_on_memos_only`. Mutations A1 (a chosen ledger no longer wins over its group) and A2 (no "(others)") each redden. |

### IV-530 · **The report highlight is painted and kept on screen on every report** (wave 17, track md; T2-195, closes the residue of IV-478)

| | |
|---|---|
| **Severity** | **MEDIUM (was: Enter could act on a row off screen). Class: ours where the vendor is silent. Area: NAV / RPT.** |
| **What TallyPrime does** | "you can drill down from any report line to view detailed information for deeper analysis." (`working-with-reports`, opened by content 2026-12-20.) It does not describe the highlight. |
| **What we ship** | The three gaps `IV-478` records are closed. (1) On a report drawn without a list control the highlighted line is scrolled into view, vertically only, so a wide report does not jump sideways. (2) Those reports paint it amber, as the matrix reports do. An inventory or tax line whose text is in its columns alone (Godown Summary) was not a stop for the arrows and now is. (3) A comparative report, the Payslip (earnings, deductions, employer contributions, in that order) and a matrix report's second section move too. **Residue:** Enter on a comparative or Payslip line does nothing. Adding a comparison column clears the single-column highlight, because Enter would otherwise open a row that is hidden. |
| **Tests** | `ReportHighlightOnEveryReportTests`: every report kind over the populated fixture in a 620px window, Down to the last line, the painted control found and inside every scroller around it. Enter on a 60-bill Bills Receivable is pinned on its own reloaded book. Mutations B1 (no scroll), B2 (Godown Summary not painted), B3 (comparative), B4 (Payslip), B5 (second section), B6 (Price List's first slab), B7 (hidden highlight kept) and B8 (matrix highlight kept over a rebuild) each redden. |

### IV-531 · **A mixed debit note's goods are valued apart from its price revision only when every posted figure is explained** (wave 17, track md; T2-202, replaces part of IV-496)

| | |
|---|---|
| **Severity** | **LOW (closed). Class: a wrong figure on a statutory document after a master change; the method is ours. Area: GST / EWB.** |
| **What the sources say** | As `IV-496`; nothing on a master changed after posting. |
| **What we ship** | The voucher does not store which rate group a line was taxed in, so the masters assign it and the result is **checked against the posted figures**: every group's taxable value and cess must come out exactly. If they do not (an item re-rated onto a rate the note also carries, goods made exempt, a changed cess), preparing the bill **and writing the EWB-01** are refused, naming the revision; until then the threshold test reads the whole note, which can only over-state. On a single-rate note a revision made exempt or re-rated is still separable and is left out. A line taxable at 0% posts no GST leg, so it is in no group; when the lines taxable now do not add up it is set aside and the check is run again (review fix: an unaltered note holding one was refused). CGST/SGST/IGST on the goods is the posted rate on their own value when that rule explains the posted tax (else pro rata), so amending the revision alone no longer moves the goods by a paisa; cess is the goods' own. A leg that falls to nil is dropped, so goods without cess no longer declare `cessRate` 12. **Limit:** two items that swapped rates on lines of equal value still add up, and cannot be told apart. Two unaltered shapes are still refused, never mis-stated, because a line's tax is in no group of its own: a 0% item that carries cess, and an item at a rate no other line shares whose value is too small to bear a paisa of tax (under ₹0.10 at 5%). Raise the price revision on its own note there. A note whose lines never agreed with its tax (a hand-built import) is refused rather than estimated. |
| **Tests** | `MixedDebitNoteAfterRerateEwb01Tests` (EWB-01 bytes and refusals), `ValueOnlyDebitNoteEWayCoverageTests` (two figures corrected by a paisa: they pinned the pro-rata drift), `ValueOnlyPriceRevisionDebitNoteTests.A_value_only_line_carrying_a_batch_is_refused_by_name_on_re_open`. Mutations N1, N2, N3 and N6 of the wave-16 review, which survived, now redden; so do C4 to C9, and RV1 (the 0% lines counted in the groups) reddens `A_zero_rated_taxable_line_does_not_stop_the_split`; V4 (0% lines always set aside) reddens `A_revision_re_rated_to_zero_beside_exempt_goods_is_still_left_out`. |

### IV-532 · **The engine refuses to convert a memorandum marked post-dated** (wave 17, track md; T2-204)

| | |
|---|---|
| **Severity** | **LOW (no user could reach it). Class: ours where the vendor is silent. Area: ENT.** |
| **What we ship** | `LedgerService.ConvertToRegular` refuses a marked memo as it refuses a cancelled one, because the voucher it posts is un-marked. The alteration screen, where the operator has cleared the mark with Ctrl+T (`IV-468`), says so explicitly (`postDatedMarkCleared`) and converts as before. |
| **Tests** | `MemorandumPostDatedConvertTests` (engine) and the existing `MemorandumPostDatedConversionGuardTests` (the cleared-mark route by real keys). Mutations E1 (engine guard) and E2 (cleared mark not passed on) each redden. |

## 2BC. ADDED 2026-12-21 — WAVE 18 TRACK `nb`: A MEMORANDUM IS CONVERTED WITH ANY CHANGE ITS NEW TYPE ALLOWS (census 4.17, T2-215), EFFECTIVE DATE DISCLOSED (census 14.4), F4 AND THE POST-DATED NOTE ON THE OUTSTANDINGS VIEWS (T2-216 (5)(6)), FULL-WIDTH ROWS IN THE PRINT PREVIEW (T2-217 (1)), THE CARET AFTER GO TO (T2-220 (1)) (IV-548..IV-556)

> **This track's block is IV-548..IV-557**; IV-557 is unused. No schema change.
>
> **Vendor ground** (TallyPrime), opened BY CONTENT 2026-12-21:
> - `help.tallysolutions.com/create-memorandum-voucher/` (last updated November 23, 2026), under "Can I convert a
>   Memorandum voucher into a regular voucher?": *"Press Alt+G (Go To) > type or select Memorandum Register."*,
>   *"Select the required Memorandum voucher and press Enter."*, **"Select the required voucher type and make the
>   necessary changes."**, *"Press Ctrl+A to save."* The same page: **"To enter the Effective Date for your voucher,
>   press Ctrl+I (More Details)"**, then *"select Effective Date"*. The page does not mention post-dated vouchers.
> - `help.tallysolutions.com/outstandings-tally/` (last updated December 14, 2022), "Button options in Ledger
>   Outstanding report": **"Press F4 (Ledger): change the party to view the Outstanding details for a different
>   Party."** The newer `help.tallysolutions.com/manage-receivables-outstanding-tally/` (last updated December 16,
>   2026) does not mention F4 or post-dated vouchers.
>
> **Corrections made by this block:** `IV-452` (its premise that the vendor names only the amount is no longer true,
> and its refusals are gone on the alteration route) and `IV-468` (a post-dated mark is now carried, not refused, on
> the alteration route). Both entries carry a pointer here.

### IV-548 · **The alteration screen converts a memorandum by posting the screen through the new type's own entry** (wave 18, track nb; T2-215; supersedes the refusals of IV-452 and IV-468 on this route)

| | |
|---|---|
| **Severity** | **MEDIUM (closes the clause that held 4.17). Class: cloned where the vendor speaks; the Y/N question is ours (IV-450). Area: ENT.** |
| **What TallyPrime does** | Memorandum Register > the memo > Enter > *"Select the required voucher type and make the necessary changes."* > Ctrl+A. |
| **What we ship** | From the voucher-type key on, the memo's alteration screen **is the target type's entry screen** (`VoucherEntryViewModel.SetMemorandumConvertTarget` sets the screen's type, the target series' next number, its reference capture, its withholding, reverse-charge, advance and §34 panels). The date, ledgers, sides, added or removed lines, header and line narrations, bill, cost-centre, bank and forex detail, the Supplier Invoice No. / Reference and Ctrl+T are taken as that type allows. Ctrl+A raises the same Y/N question as before (naming the debit total keyed); **Y posts the screen ONCE through that type's ordinary build and validation** (`AcceptMemorandumConversion` → `PostAndSave`), so its own TDS carve-out and reverse-charge pair are derived as on a fresh entry; then `LedgerService.RetireConvertedMemorandum` writes **one** `ConvertMemorandum` edit-log line (its before-snapshot is the memo as it stood) and removes the memo, inside the same guarded window, before the one save. **Any refusal or failure, the save included, unwinds the window**: the memo is put back at its own position, the log line is dropped, no regular voucher remains. Unchanged: a cancelled memo, an inactive or non-accounting target (each refused by name), and a memo altered without a type key (an ordinary memo alteration). The bare-C chooser (`IV-428`) still converts a memo at its own lines or a new amount through `ConvertToRegular`. |
| **Tests** | `MemorandumConversionAnyEditTests` (a three-line odd-paisa memo with every field changed, made a Purchase by F9: one Purchase on the reloaded book, Day Book on the new date, one log line; the Journal's TDS carve-out; a target-refused date leaves the book unchanged; F5 then F7 re-targets), `MemorandumConversionNbFinishTests` (a failed save puts memo and log back; the Purchase's RCM pair 1,800.00 on 10,000.01), and the superseded refusal tests turned to carry-tests (`MemorandumConversionVerifierTests`, `MemorandumConversionEditGuardTests.P1_…`, `MemorandumVendorRouteTests.An_edited_narration_is_carried_…`, `MemorandumPostDatedConversionGuardTests.A_post_dated_memo_left_marked_converts_to_a_post_dated_journal`). Mutations (log `Apex-Review-Artifacts/w18/nbmut/log.txt`): N0 (Y takes the chooser route), N1 (the type key leaves the screen's type alone), N2 (the conversion drops the post-dated mark), N3b (the memo is not retired), N4 (no undo for the retirement) each redden by test name. |

### IV-549 · **What the converted screen does NOT let the operator change: the GST registration, and the view it is keyed in** (wave 18, track nb; T2-215)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent. Area: ENT.** |
| **What TallyPrime does** | Says to make the necessary changes; names no field that cannot be changed. |
| **What we ship** | (a) **F3 (Company/Tax Registration)** stays locked on the converted screen, as on every alteration screen (`RegistrationLockedOnAlterationRefusal`): the converted voucher carries the memo's registration. (b) The type is changed from the Dr/Cr grid only: a second type key from an invoice view is refused by name ("Press Ctrl+H back to the Dr/Cr grid …"), because the Payment it would make has no invoice builder. (c) The number is the target series' next number (a Manual series takes the keyed number, as on a fresh entry). (d) Ctrl+A > Y, not Ctrl+A alone: the question is kept from `IV-450`. |
| **Tests** | `MemorandumConversionAnyEditTests.An_item_invoice_view_is_refused_by_name_and_the_memo_survives` (the second type key), `A_second_type_key_retargets_the_conversion`. |

### IV-550 · **A memorandum is not converted from an item or accounting invoice view** (wave 18, track nb; T2-215)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent; it MAY hold row 4.17 (A12's call). Area: ENT.** |
| **What TallyPrime does** | Says to make the necessary changes after selecting the type. It does not say whether the converted voucher can be keyed as an item invoice. |
| **What we ship** | After F8 / F9, Ctrl+H can move the screen to the Item Invoice or Accounting Invoice view. Ctrl+A there is **refused by name** ("A memorandum is converted from the Dr/Cr grid; it cannot be recorded here as a Purchase accounting invoice. Press Ctrl+H back to As Voucher, or convert it and then enter the invoice."), no question rises, and the memo is untouched. A memorandum carries no stock lines and its screen re-keys it on the Dr/Cr grid; the invoice builders are not wired to retire a memo. Single Entry is refused the same way. **Reported as the one shape this conversion cannot take.** |
| **Tests** | `MemorandumConversionAnyEditTests.An_item_invoice_view_is_refused_by_name_and_the_memo_survives`, `MemorandumConversionNbFinishTests.An_accounting_invoice_view_is_refused_by_name_and_the_memo_survives`. Mutations N5 (item arm) and N5b (accounting arm) each redden. |

### IV-551 · **Effective Date is disclosed on Ctrl+I, not built** (wave 18, track nb; census 14.4, T2-215)

| | |
|---|---|
| **Severity** | **LOW. Class: vendor-attested and not built; disclosed. Area: ENT.** |
| **What TallyPrime does** | *"To enter the Effective Date for your voucher, press Ctrl+I (More Details)"*, then *"select Effective Date"*. |
| **What we ship** | `MoreDetailsViewModel.WithheldFields` names it — "Effective Date — not stored; a voucher has no effective date apart from its own date" — so the panel's realised footnote says so on every voucher, the converted memo's screen included. `Voucher` has no such field, and storing one is a schema migration; this wave's only migration (v75) belongs to track `nd`. Effective Date sits on row 14.4, not 4.17. |
| **Tests** | `MemorandumConversionNbFinishTests.Ctrl_I_on_the_conversion_screen_discloses_that_Effective_Date_is_not_available` (real Ctrl+I, the realised footnote), `MoreDetailsTests.The_footnote_names_every_vendor_field_this_build_cannot_reach` (count 3 → 4). Mutation N6 (entry dropped) reddens both. |

### IV-552 · **The post-dated mark is carried onto the converted voucher on the alteration route** (wave 18, track nb; T2-215; corrects IV-468, leaves IV-532)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent (the page does not mention post-dated vouchers). Area: ENT.** |
| **What we ship** | Ctrl+T is one of the changes the screen takes: whatever the screen shows when Y is pressed is posted on the converted voucher (marked or not). `IV-468`'s refusal ("press Ctrl+T to clear it, convert, then mark the converted voucher") is gone on this route, because the conversion no longer goes through `ConvertToRegular`, whose post is always un-marked. The engine guard of `IV-532` stays for the bare-C chooser, which still uses `ConvertToRegular`; the alteration route calls the shared checks (`LedgerService.EnsureMemorandumConvertible`) with `postDatedMarkCleared: true` because nothing is lost. |
| **Tests** | `MemorandumConversionVerifierTests.Ctrl_T_on_the_memo_alteration_screen_is_carried_onto_the_converted_voucher`, `Ctrl_T_pressed_twice_converts_normally`, `MemorandumPostDatedConversionGuardTests.A_post_dated_memo_left_marked_converts_to_a_post_dated_journal`, the headline any-edit test. Mutation N2 reddens three. |

### IV-553 · **F12 on the outstandings views says when Include Post-Dated can list nothing** (wave 18, track nb; T2-216 (5))

| | |
|---|---|
| **Severity** | **LOW (no wrong figure). Class: ours where the vendor is silent. Area: RPT.** |
| **What TallyPrime does** | The 2022 page says post-dated vouchers can be included (*"Ctrl+B (Basis of Values) > set Include Post-dated Vouchers as Yes"*, on Ledger Vouchers). No page found says how the report date and post-dated vouchers interact. |
| **What we ship** | A report opens as at the last voucher's date, post-dated ones included (unchanged), so every post-dated voucher on or before that date is counted as an ordinary entry and the option lists nothing. The F12 panel of the six outstandings views now says so under the switch: "N post-dated vouchers on this book are dated on or before this report's date (…), so they are counted as ordinary entries and Include Post-Dated Transactions does not list them. To see post-dated vouchers listed, press F2 and set a date before …" (the earliest such date). The count is the whole book's (`OutstandingsDisplay.IsPostDatedAfter`'s kinds: not cancelled, optional or provisional). The note is absent once F2 puts every post-dated voucher after the date. **The opening date itself is NOT changed** — that touches every report. |
| **Tests** | `NbOutstandingsLedgerKeyTests.F12_says_why_Include_Post_Dated_lists_nothing_at_the_opening_date` (realised text block, then gone after F2). Mutation N8 reddens it. |

### IV-554 · **F4 (Ledger) on Ledger Outstandings changes the party in place** (wave 18, track nb; T2-216 (6))

| | |
|---|---|
| **Severity** | **LOW. Class: cloned (the 2022 page); the list and what carries are ours. Area: RPT.** |
| **What TallyPrime does** | *"Press F4 (Ledger): change the party to view the Outstanding details for a different Party."* |
| **What we ship** | On Ledger Outstandings the button bar's F4 reads *Ledger* (it opened a Contra voucher before). F4 opens a *List of Ledgers* column with the party on view highlighted; Enter re-projects **the same view** for the chosen party: its as-at date, F6 basis and windows and F12 values stay; an Alt+F12 range is cleared, as on a change of Group level (`IV-511`). The list is the parties Outstandings > Ledger lists (`IV-457`). F4 everywhere else is unchanged (Contra, or Voucher Type on the Day Book family). |
| **Tests** | `NbOutstandingsLedgerKeyTests.F4_on_Ledger_Outstandings_changes_the_party_in_place_rather_than_opening_a_Contra` (CSV of the re-scoped view byte-identical to a fresh view of that party at the same date), `F4_elsewhere_is_still_Contra`. Mutations N7 (the button arm) and N7b (the pick does not re-scope) each redden. |

### IV-555 · **The print preview draws a full-width prose row across the whole line** (wave 18, track nb; T2-217 (1))

| | |
|---|---|
| **Severity** | **LOW (the PDF was right). Class: ours (layout). Area: PRT.** |
| **What we ship** | `PrintPreviewViewModel.BuildPreviewPage` lays a `PrintRow.FullWidth` row out as ONE cell as wide as the sheet's header band, as `ReportPdf` draws it across the content width. Before, it sat in column 0 beside empty cells, so a footnote the projector wraps to the page width (the ageing basis on Bills Receivable) showed as pieces each clipped to that column. |
| **Tests** | `NbPrintPreviewFullWidthTests.A_wrapped_footnote_is_previewed_across_the_whole_line_piece_by_piece` (realised text blocks after Ctrl+P). Mutation N10 reddens it. |

### IV-556 · **Closing Go To over the Columnar options step puts the caret back in its box** (wave 18, track nb; T2-220 (1))

| | |
|---|---|
| **Severity** | **LOW (keyboard-first; no wrong figure). Class: ours (keys, IV-528). Area: RPT.** |
| **What we ship** | Alt+G over the Columnar options step (or the bare-C convert chooser) took the caret into Go To's search box; closing Go To (Esc, or Alt+G again) left nothing focused, so typed letters were lost. `MainWindow.RestoreOverlayCaretAfterGoTo` puts the caret back into the step's account box (or the chooser's amount box) whenever Go To closes with one of them still up. |
| **Tests** | `NbColumnarGoToCaretTests.Alt_G_then_Esc_over_the_account_line_puts_the_caret_back_in_the_account_box`, `Alt_G_pressed_twice_…`. Mutations N9 (Esc arm) and N9b (Alt+G arm) each redden. |

## 2BD. ADDED 2026-12-20 — WAVE 18 TRACK `nc`: ALTERING A PURCHASE ACCOUNTING INVOICE, A SALE CARRYING TCS, AND THE GST LEGS OF ANY INVOICE (T2-214, T2-199, T2-213; census 11.13, 11.9, 5.1), AND TDS COUNTED TWICE ON FORM 26Q (IV-558..IV-563)

> **This track's block is IV-558..IV-567**, assigned by the wave-18 build task. IV-558..IV-563 are used. No schema change.
>
> **Vendor ground** (TallyPrime), opened BY CONTENT 2026-12-20: `help.tallysolutions.com/manage-receivables-outstanding-tally/`
> (last updated December 16, 2026). In the Bills Receivable, Payables and Ledger-wise sections: "Press **Enter** on the
> transaction details to view the voucher in alteration mode." The page names no voucher type that is excluded. It says
> nothing about how TDS, reverse charge, TCS, a self-invoice or a moved rate is treated in alteration. Those parts are ours.

### IV-558 · **A purchase accounting invoice opens in alteration; its TDS and reverse-charge legs are worked out again from the rows** (wave 18, track nc, T2-214, T2-199)

| | |
|---|---|
| **Severity** | **LOW. Class: the opening follows the vendor; the re-derivation is ours where the vendor is silent. Area: VCH. Supersedes the purchase half of IV-501.** |
| **What TallyPrime does** | Opens the voucher in alteration mode from a bill under Payables. |
| **What we ship** | The invoice re-opens on its Particulars grid with the rows as keyed. The party's net, the TDS Payable leg, the reverse-charge pairs, the input tax and the default bill are worked out again from the rows on accept. An unchanged accept changes nothing. An import of services and a composition dealer's non-creditable pair open too. **Not stored, so inferred:** the "promoter" and "body corporate" boxes re-open on the first combination under which exactly the posted rows attract reverse charge. **Still refused by name:** a cost-centre, bank or currency detail on a leg (an import can carry one; this grid has no panel for it). On the plain Dr/Cr grid an import of services and a composition pair are still refused, as before. |
| **Tests** | `PurchaseAccountingInvoiceAlterationTests.An_unchanged_accept_is_byte_identical_on_the_reloaded_book`, `.Enter_on_an_overdue_payables_detail_alters_the_purchase_invoice`, `.Enter_on_an_overdue_payables_detail_alters_a_reverse_charge_invoice` (GSTR-3B 3.1(d) and 4(A)(3) read back after Ctrl+A). |

### IV-559 · **Alteration restates the amount of a TDS withholding, not its party, its section or its existence** (wave 18, track nc, T2-214)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent. Area: VCH / TDS.** |
| **What TallyPrime does** | Not stated on the page above. |
| **What we ship** | The Dr/Cr grid's rule, now on the service invoice too. The year's threshold is tested as it stood when the invoice was posted: without this invoice, and without anything posted after it. A changed fee can therefore cross the threshold or fall below it. Moving the withholding to another party or section, choosing Not Applicable, or adding a withholding to an invoice posted without one is refused by name. If a party or an expense ledger became TDS-applicable after posting, the invoice opens on Not Applicable and does not acquire a deduction. A moved rate, PAN or flag is refused by name. |
| **Tests** | `PurchaseAccountingInvoiceAlterationTests.The_threshold_is_tested_as_it_stood_when_the_invoice_was_posted`, `.A_posted_withholding_keeps_its_party_and_section`, `.A_family_switched_on_after_posting_is_not_acquired`, `.A_moved_master_is_refused_by_name`, `.A_sibling_moved_since_posting_does_not_restate_an_unchanged_withholding` (a sibling deleted or cancelled since posting: a narration-only accept is refused by name while the restored gross is unchanged). |

### IV-560 · **A sale carrying TCS opens in alteration and its collection follows the rows** (wave 18, track nc, T2-214, T2-199)

| | |
|---|---|
| **Severity** | **LOW. Class: the opening follows the vendor; the rest is ours where the vendor is silent. Area: VCH / TCS. Supersedes IV-500.** |
| **What TallyPrime does** | Opens the voucher in alteration mode from a bill under Receivables. |
| **What we ship** | A sales item invoice with a collection, or with a below-threshold assessment, opens. On accept the collection and its assessable value are worked out again. The year's receipts under 206C(1H) are those before the sale was posted. A row the operator adds or removes can start or end a collection. The posted sale is first re-opened untouched under today's masters: if they would collect something else on the same rows (PAN, collectee type, an item's nature, the nature's rate, the company's TCS setting), the accept is refused by name. If only the amount differs, because the threshold or another sale of the year changed, it is refused while the assessable value is as posted. **Not covered:** a POS bill has no TCS engine, so one carrying TCS (an import) is still refused. One below-threshold detail is recorded per invoice, as at entry. |
| **Tests** | `TcsSaleAlterationTests`, `SalesItemInvoiceAlterationTests.Alteration_keeps_a_tcs_collection_and_does_not_acquire_one`, `NatureAlterationCountResidualTests.The_tcs_count_tests_each_sales_year_as_it_stood_when_the_sale_was_posted` (the same rule in the Nature of Goods Alteration's count of sales a new rate would have assessed differently: before, a below-threshold sale counted itself as prior and was reported as moved). |

### IV-561 · **An edit that changes which GST legs an invoice has is posted; a moved master is still refused** (wave 18, track nc, T2-213)

| | |
|---|---|
| **Severity** | **LOW. Class: closes the gap of IV-502; the refusal that remains is ours. Area: VCH / GST.** |
| **What TallyPrime does** | Opens the voucher in alteration mode; the page above states no limit on what may then be changed. |
| **What we ship** | On sales and purchase invoices and POS bills, a row at another GST rate, removing the last row at a rate, a party in another State, and a date under another rate all post, and the tax follows. On a purchase accounting invoice a reverse-charge row can be added or removed. To tell this from a moved master, the posted voucher is re-opened untouched under today's masters, with its own party and date: if they no longer give the posted tax, the accept is refused by name, whatever else was edited. A posted reverse charge cannot be declined on its panel. |
| **Tests** | `SalesItemInvoiceAlterationTests.An_edit_that_changes_which_gst_legs_the_sale_has_is_posted`, `.A_moved_gst_master_is_refused_whatever_else_was_edited`, `PurchaseAndPosAlterationTests.A_pos_bill_moved_to_a_party_in_another_state_posts_igst`, `PurchaseAccountingInvoiceAlterationTests.A_reverse_charge_row_can_be_added_and_removed_but_not_declined`. |

### IV-562 · **A self-invoice or payment voucher already raised is kept, once, when its purchase is altered** (wave 18, track nc, T2-214)

| | |
|---|---|
| **Severity** | **LOW. Class: ours where the vendor is silent. Area: VCH / GST.** |
| **What TallyPrime does** | Not stated on the page above. |
| **What we ship** | The two boxes re-open ticked when the document exists, and it keeps its number and its date. Ticking a box in alteration raises the document then; before, the box was ignored in alteration. Clearing the box of a document already raised, moving the voucher to another supplier, or leaving no reverse charge on it is refused by name. If the voucher date moves, the document keeps its own date and the existing warning says so. This holds on the Dr/Cr grid as well. |
| **Tests** | `PurchaseAccountingInvoiceAlterationTests.The_self_invoice_is_kept_once`, `.A_self_invoice_can_be_raised_in_alteration`. |

### IV-563 · **TDS on a purchase accounting invoice was counted twice; each withholding is now read once** (wave 18, track nc)

| | |
|---|---|
| **Severity** | **HIGH (closed). Class: our defect, a filed figure. Area: TDS. It came in with the purchase accounting invoice (G-7).** |
| **What TallyPrime does** | Not a fidelity question. |
| **What we ship** | The screen recorded the withholding on the party leg as well as on the TDS Payable leg, and the readers walk the legs. Form 26Q, the challan reconciliation, TDS Outstandings and the year's threshold total all showed double the deduction and double the amount paid. New invoices carry one record. A book written earlier still holds both, and every reader now skips the party's copy (`Voucher.TdsAssessments`). Altering such an invoice leaves one. The canonical export of an untouched old invoice still shows both records. |
| **Tests** | `AccountingInvoiceTdsCountedOnceTests` (Form 26Q, the challan reconciliation, TDS Outstandings, the threshold total, and Ledgers without PAN for a no-PAN deduction), `PurchaseAccountingInvoiceAlterationTests.An_invoice_stamped_on_both_legs_by_an_earlier_build_opens_and_keeps_one_stamp`. The Supplier Payment Advice reads `TdsAssessments` too, for consistency only: it reads payment vouchers, which never carried the party's copy. |

## 2BB. ADDED 2026-12-20 — WAVE 18 TRACK `na`: FILED GST FIGURES — A BRANCH'S STATE (T2-209), A 0% ITEM (T2-208), A SERVICE LEDGER ON AN ITEM INVOICE (T2-210) (census 6.8, 6.12, 6.14, 6.15, 6.23; IV-538..IV-542)

> **This track's block is IV-538..IV-547**; IV-543..IV-547 are unused. No schema change.
>
> **Ground, opened BY CONTENT 2026-12-20.** Vendor, `help.tallysolutions.com/tally-prime/gst-regular-sales/gst-sales-tally/`
> (last updated November 22, 2026): **"If you have multiple registrations, press F3 (Company/Tax Registration)"** "and
> select the registration under which you want to create the voucher." and **"The Place of supply of the consignee
> determines whether the sale is treated as a local (intra-state)"** "or interstate (inter-state) transaction." It does not
> say whose State the place of supply is compared with. The law does: CGST Act s.25(4)
> (`taxinformation.cbic.gov.in`, section 25), a person with more than one registration shall, **"in respect of each such
> registration, be treated as distinct persons"**. For Table 12: CBIC's CGST Rules Part B forms (01-06-2021), FORM
> GSTR-1 Table 12 *"HSN-wise summary of outward supplies"*, whose columns include the rate of tax and whose instruction 16
> reads "Summary of supplies effected against a particular HSN code"; the GSTR-9 instruction says Table 12 "may be used for
> filling up details in Table 17". The vendor's GSTR-1 page says of its HSN/SAC Summary: "displays the tax details for all
> the HSNs/SACs used in your transactions."

### IV-538 · **A document is taxed, filed and printed from the State of the registration it is recorded under** (wave 18, track na; T2-209, closes the defect `IV-520` exposed)

| | |
|---|---|
| **Severity** | **HIGH (closed). Class: wrong tax POSTED and a wrong filed field. Area: GST / ENT.** |
| **What TallyPrime does** | F3 chooses the registration the voucher is created under (above). |
| **What we ship** | F3 only stamped the voucher; posting and every reader compared the party with the company's FIRST registration. 🔴 **Measured by keys on the base commit: a Gujarat branch's sale of 1,234.11 to a Gujarat buyer POSTED IGST 222.14.** It now posts CGST 111.07 + SGST 111.07, and the same buyer billed from Maharashtra still gets IGST. One rule, `GstReportSupport.RoutingOf`, now takes the registration as a required argument. It is read by item, accounting and reverse-charge posting, the TCS base, GSTR-1's place of supply, the printed invoice (place of supply, our GSTIN and State), INV-01 (seller GSTIN and State), the e-Way Bill (threshold test, ship-from, EWB-01 from-GSTIN and State) and the annual computation. Picking F3 after the lines are keyed re-derives the tax on screen at once. **Found beside it and fixed:** a branch's GSTR-3B JSON carried the first registration's GSTIN. A company with one registration files and prints byte-identical documents. |
| **Tests** | `BranchRegistrationRoutingTests` (real keys, a reloaded book, JSON bytes, the printed model), `OneRegistrationFiledOutputTests` (hashes taken on the base commit). Mutations M1 to M8b (log `Apex-Review-Artifacts/w18/na-mutations.log`) each redden. |

### IV-539 · **What a branch document still takes from the first registration, and branch sales taxed wrongly before this** (wave 18, track na)

| | |
|---|---|
| **Severity** | **MEDIUM. Class: known gaps, ours. Area: GST.** |
| **What we ship** | (1) The registration master holds no address, so a branch's invoice prints, and its EWB-01 states, the **company's** address and PIN beside the branch's GSTIN and State. The portal may refuse a PIN from another State. It needs storage. (2) **A branch sale an earlier build posted with IGST to a local buyer stays as posted.** GSTR-1 files it with an empty place of supply, because IGST in the branch's own State has none, and altering it is refused with the existing message (raise a credit note and a fresh invoice). (3) POS billing and the job-work challan have no F3 choice, so they use the first registration. |
| **Tests** | (2) `BranchRegistrationRoutingTests.Altering_a_branch_sale_keeps_its_heads_and_a_wrongly_taxed_older_one_is_refused`. |

### IV-540 · **An item taxable at 0% is in no posted rate group** (wave 18, track na; T2-208)

| | |
|---|---|
| **Severity** | **HIGH (closed). Class: wrong filed figures. Area: GST.** |
| **What the sources say** | Table 12 states value, rate and tax per HSN. Neither source says how a 0% line is shown. |
| **What we ship** | Measured before, Pump 50,001.03 at 18% beside Salt 20,000.05 at 0%: Table 12 filed IGST **2,571.45** on Salt and 6,428.74 on Pump; **INV-01 stated GstRt 18 and the same 2,571.45 on Salt** (not measured until now); EWB-01 stated `igstRate` 18 on it. Beside two posted rates the 0% value was missing from Table 12. Now the whole 9,000.19 is Pump's in all three, and Salt stands at rate 0 with its value. One rule, `ItemInvoiceTaxSplit`, is read by all three. **It is not treated as exempt** (`IsNonTaxableStockLine` is unchanged). **Ours:** the posted taxable value decides membership, so an item set to 0% *after* posting keeps the tax it was sold with, and an invoice whose every line now reads 0% keeps its tax on those lines. With two posted rates that check is not made, and an item set to 0% afterwards leaves its old rate's tax off Table 12, as it did before. |
| **Tests** | `MixedItemInvoiceFiledFiguresTests` (JSON bytes off a reloaded book; the first case by real keys). Mutations M9, M10, M15, M16 and M20 each redden. |

### IV-541 · **A service ledger beside stock has its own SAC row** (wave 18, track na; T2-210, closes `IV-525` (6))

| | |
|---|---|
| **Severity** | **MEDIUM (closed). Class: filed omission. Area: GST.** |
| **What we ship** | A service ledger (freight, packing) on an item invoice is a Table 12 row under its own SAC with its own value and tax, so Table 17 foots to Tables 4 and 5, and an INV-01 line of its own, so `TotInvVal` is what the party owes (1,515.31; it read 1,465.26). An **exempt** one is in GSTR-1's exempt figure, GSTR-3B 3.1(c) and GSTR-9 Table 5; it was on no return. 🔴 **Worse than filed, also closed:** when the sales ledger had no GST block, the freight's was read for the **goods** — 1,234.11 of pumps filed under SAC 996511, and an exempt training ledger made a taxed sale of 1,000.01 exempt. An item invoice's value ledger is now the one carrying the stock. **Ours:** a taxable service ledger is listed only when the posted taxable value includes it; one that bore no tax is in no taxable figure and stays off Table 12 too. *Included in HSN/SAC Summary* now tests the value as well as the tax, so that voucher reads *Incomplete: Part of the value is not on the HSN/SAC summary*. Cess stays on the goods. |
| **Tests** | `MixedItemInvoiceFiledFiguresTests`; `GstAnnualComputationSectionsTests` (its incomplete case now uses a ledger with no SAC). Mutations M11 to M14 and M17 to M19 each redden. |

### IV-542 · **Found by this track and not changed** (wave 18, track na)

| | |
|---|---|
| **Severity** | **HIGH for (1) and (2) (a filed omission; tax not charged), LOW for (3). Class: known gaps. Area: GST / ENT / PRT.** |
| **What TallyPrime does** | On (2), `help.tallysolutions.com/tcs-transactions-tally/` (last updated November 18, 2026, opened by content 2026-12-20): "Use additional ledgers when you need to record items such as discounts or freight charges and calculate GST and TCS on them." |
| **What we ship** | (1) **The value of a 0% item beside a taxed one is in neither GSTR-3B 3.1(a) nor 3.1(c)**, so not in GSTR-9 Table 4 or 5: on the book of `IV-540`, 3.1(a) 50,001.03, 3.1(c) 0.00 and GSTR-9C 5R **20,000.05**. An invoice of 0% items alone does reach 3.1(c). Which box it belongs in is a decision on a filed figure, so it is reported, not taken. Table 17 is above Tables 4 + 5 by that value. (2) **The item-invoice screen charges no GST on a voucher class's additional ledger** even when that ledger declares a rate (read in `ComputeItemInvoiceGst`, which walks the item lines only). So from the keyboard a service ledger on an item invoice bears no tax, and the taxed shape of `IV-541` reaches a book by import. (3) An item invoice carrying a service ledger is refused the invoice print, which has no line for it, and prints as a plain voucher. |
| **Tests** | n/a (record). |

## 3. Grouped by area

> 🔴 **▶ 2026-10-13 (second entry, same day) — NOR ARE THE THREE v66 ENTRIES (`IV-82` … `IV-84`, §2F).** Where
> they would sit: **ENT** gains `IV-82` (the unwired deletion half of the insertion/deletion switch) and `IV-83`
> (the alteration registration lock); **ENT** also gains `IV-84` (F3 scoped to the accounting voucher screen).
> So the per-area counts below understate by **eleven** entries now, not eight. Stated rather than quietly
> patched, for the reason the note immediately below gives.
>
> 🔴 **▶ 2026-10-13 — THE EIGHT PHASE-0 ENTRIES (`IV-74` … `IV-81`, §2E) ARE **NOT** IN THE GROUPINGS BELOW,
> AND THE PER-AREA COUNTS IN THE HEADINGS ARE THEREFORE UNDERSTATED. STATED RATHER THAN QUIETLY PATCHED,
> because §7 of this document is *"Coverage, counted rather than claimed"* and an uncounted claim here is the
> exact defect it exists to catch.** Where they would sit: **MST** gains `IV-74` (unit composition lock),
> `IV-75` (base currency), `IV-76` (GST block reduction), `IV-77` (batch master) and `IV-80` (godown F12 gates)
> — i.e. **MST goes from 3 to 8**; **ENT** gains `IV-78` (Applicable Upto) and `IV-81` (the mis-labelled F10,
> which is a *retraction* rather than a divergence); **RPT** gains `IV-79` (Day Book Dr/Cr). ⚠️ **Read §2E
> directly until these tables are re-derived — and note that `IV-81` should be counted NOWHERE, because it
> records that we MATCH the vendor.**

### TAX — tax & money (7)
Wrong figures on documents the customer files, pays or is paid on.

| # | Sev | Item |
|---|---|---|
| IV-1 | CRITICAL | GST rate hierarchy runs backwards; the Group, Stock Group and Company levels now EXIST as masters (v51, `e49b88e`) but no resolver reads them — corrected 2026-08-16 |
| IV-2 | CRITICAL | §194Q TDS on the whole purchase value, not the excess over ₹50 lakh |
| IV-7 | CRITICAL | Interest "Always" accrues only on the opening balance |
| IV-8 | CRITICAL | Interest "Per" divisors annualised; Calendar Month multiplied by twelve |
| IV-14 | HIGH | CGST and SGST deliberately differ by one paisa |
| IV-15 | HIGH | e-invoice number guard not FY-scoped; FY restart deferred on a circular rationale |
| IV-22 | MEDIUM | Invoice round-off hardcoded to the rupee, and never switched on |

**Pattern:** six of the seven are places where **our own invariant beat a published rule** — most-granular-wins, a threshold as a pure gate, an annualised divisor, CGST+SGST == IGST, a rupee-only round-off. IV-15 is the exception: a guard stricter than the statute it enforces.

### VAL — valuation & inventory (5)

| # | Sev | Item |
|---|---|---|
| IV-6 | CRITICAL | "Last Sale Cost" values closing stock at selling price; four Tally methods missing |
| IV-9 | HIGH | Negative stock is an unrelaxable hard block where Tally warns |
| IV-10 | HIGH | Reorder Status never nets Sales Orders Due |
| IV-11 | HIGH | Rateless-inward fallback chain contaminates FIFO/LIFO with the running average |
| IV-33 | LOW | By-value additional-cost pool silently becomes a by-quantity spread |

**Pattern:** the corpus is **completely silent on costing** (0 hits for FIFO, LIFO, "costing method", "Average Cost" across all ten PDFs), so every valuation rule in the product was authored rather than cloned. That is the single largest unsourced surface in the codebase, and IV-6 and IV-11 are what came of it.

### ENT — entry & navigation (17)

| # | Sev | Item |
|---|---|---|
| IV-3 | CRITICAL | A saved voucher can never be altered |
| IV-4 | CRITICAL | Nothing can delete a voucher, ledger, group or company |
| IV-5 | CRITICAL | Ctrl+B posts real, irreversible receipt/payment vouchers |
| IV-13 | HIGH | No Voucher No. field; Manual and None unreachable |
| IV-16 | HIGH | Alt+X inverted |
| IV-17 | HIGH | 2-digit years resolve on the 1930–2029 pivot |
| IV-18 | HIGH | Alt+G Go To does not exist |
| IV-20 | MEDIUM | Entry mode: wrong default, never remembered |
| IV-24 | MEDIUM | `max+1` numbering: gaps, not date-ordered |
| IV-25 | MEDIUM | Three of five numbering methods |
| IV-27 | MEDIUM | No Accept? Yes/No on vouchers |
| IV-28 | MEDIUM | Ctrl+R, Alt+R, Ctrl+F squatted app-wide |
| IV-29 | MEDIUM | Gateway sections and vocabulary; no "Alter" row |
| IV-30 | MEDIUM | Bare-letter hotkeys auto-assigned by position |
| IV-31 | MEDIUM | Seven non-keys painted in the accelerator colour |
| IV-32 | LOW | Alt+2, Ctrl+U, Alt+U, Ctrl+N absent |
| IV-34 | LOW | Ctrl+F7 attributed without a locator |

**Pattern:** **five of the six voucher-lifecycle gestures TallyPrime defines are wrong or missing** — alter (IV-3), delete (IV-4), cancel (IV-16), number (IV-13), accept (IV-27); only save (Ctrl+A) is faithful. The engine implements four of them correctly and documents them by their Tally key; the UI calls none of them.

### MST — masters (3)

| # | Sev | Item |
|---|---|---|
| IV-12 | HIGH | A top-level (Primary) account group cannot be created |
| IV-21 | MEDIUM | No Alt+H Multi-Masters |
| IV-26 | MEDIUM | Predefined groups cannot be renamed |

**Pattern:** all three bite **at migration**, on day one, before the customer has posted a single voucher — together with D4 (no Opening Balance field) they make the first hour with the product the worst hour.

### RPT — reports (3)

| # | Sev | Item |
|---|---|---|
| IV-19 | HIGH | Drill-down stops at two screens |
| IV-23 | MEDIUM | Ageing buckets are ours; no age-by-bill-date |
| IV-35 | LOW | Uncited blank-at-zero across 100 call sites |

**This area is under-counted.** See §6 — report layouts, column sets and printing had almost no direct examination.

---

## 4. Ranked by customer impact — the top ten

The full ranking is the register order in §2. The ten to schedule first:

| Rank | # | Why it is here |
|---|---|---|
| 1 | **IV-1** | Wrong GST on every invoice for the normal Tally setup, in both directions, filed onward into GSTR-1 and 3B — and a hard block for anyone who sets rates on a Stock Group. |
| 2 | **IV-2** | 6× over-deduction of TDS. The supplier is short-paid and the 26Q cannot be reconciled to their 26AS. Our own TCS service already has the right rule. |
| 3 | **IV-3** | No voucher can ever be corrected. Every mistake — including every mistake the rows above cause — is permanent. |
| 4 | **IV-4** | Nothing can be deleted. Compounds IV-3; the operator's reflex produces silence, which reads as a broken product. |
| 5 | **IV-5** | A Tally reflex (Ctrl+B) silently posts irreversible full-value cash receipts against debtors. Given IV-3 and IV-4, unfixable by the customer. |
| 6 | **IV-6** | Closing stock at selling price: Balance Sheet, COGS and profit all wrong, and the error is in every prior period's accounts too. |
| 7 | **IV-7** | Interest under "Always" is silently not billed on anything invoiced inside the period, and the accrual is lost, not deferred. |
| 8 | **IV-8** | The same report's divisors are off by up to 12×, and February and January give different interest on identical facts. |
| 9 | **IV-9** | The commonest Indian trading sequence (sell now, book the purchase bill later) is impossible, and one such situation can make the whole company unpostable. |
| 10 | **IV-10** | Committed sales orders are invisible to reordering, so the buyer under-orders or does not order at all — a stockout the report exists to prevent. |

**Cheapest-first note for sequencing.** Four of the thirty-five are **wiring gaps, not design gaps** — the correct behaviour already exists in `Apex.Ledger` and is documented there by its Tally key, and no UI calls it: **IV-4** (`LedgerService.Delete`), **IV-16** (`LedgerService.Cancel`), **IV-22** (`applyInvoiceRoundOff`), **IV-25/IV-13** (`Manual`/`None` in `NumberingMethod`). They are disproportionately cheap for their rank.

---

## 5. Considered, and still right — do not re-open these

Recorded so that a future session does not "restore fidelity" by undoing a good decision, or re-audit something already settled.

> ### † 2026-08-15 — §5 SWEEP: no claim here is false on the merits, but TWO LOCATORS DO NOT RESOLVE
>
> **🔴 Two citations point at code that is not there and cannot be re-derived from the text — treat both claims
> as UNSUPPORTED until someone re-locates them:**
> - **§5.4 `InterestParameters.cs:225-231`** ("interest On-balance and Applicability semantics").
>   `src/Apex.Ledger/Domain/InterestParameters.cs` is **117 lines long**, so the range is past EOF.
>   `OnBalance`/`Applicability` are at `:37`, `:40`, `:62-63`, `:77-78`; the nearest plausible re-read,
>   `InterestCalculation.cs:225-231`, is the running-balance walk and is about something else.
>   **This is the weakest citation in the document.**
> - **§5.1 `MainWindowViewModel.cs:6314`** (the fourth of four F10 locators). `:6314` is
>   `case "Ledgers without PAN": OpenReport(ReportKind.LedgersWithoutPan); break;` — unrelated. There is **no**
>   `"F10"` hint string anywhere in that file; the only textual hits are the comments at `:1071-1072` and the
>   `"Other Vouchers"` rows at `:1012-1013`, `:1129-1130`. **The other three locators (`:1071`, `:1136`, `:3527`)
>   are exact, so §5.1's conclusion stands** — only the fourth pointer is bad.
>
> **🔴 One §5.4 parenthetical is now STALE:** the reorder entry says *"only the report **arithmetic** diverges,
> IV-10"*. **IV-10 is FIXED** (`7e0457b`); `ReorderStatus.cs:117-120` now nets Sales Orders Due. The master-model
> half remains faithful — which is what §5.4 was asserting — but the pointer to an open IV-10 is wrong.
> **Same entry, two further errors:** the file is at **`src/Apex.Ledger/Reports/ReorderStatus.cs`**, not
> `Services/`, and the cited `:114-154` now lands on the new Nett-Available arithmetic. The Item > Group >
> Category specificity resolver is at **`:141-146`**; Simple/Advance at **`:38-40`** and **`:171-174`**.
>
> **Locator drift, claims unaffected:** §5.2 `VoucherEntryViewModel.cs:2618` (`Accept()`) → **`:2766`** ·
> §5.3 `VoucherValidator.cs:313` ("within each cost category independently") → **`:339`**, and `:374-377`
> (the short-category machinery) → **`:378-387`** · §5.4 `LedgerMasterViewModel.cs:496` (party ledgers default to
> bill-by-bill) → **`:563`** · §5.4 `MainWindowViewModel.cs:5804-5842` (`IsAltering`) → **`:5846-5881`** ·
> §5.4 `MainWindow.axaml.cs:316-343` (Alt+C in both Tally meanings) → **`:357-369`** and **`:371-384`** ·
> §5.4 `InterestParameters.cs:82-104` → the range's tail is right but its head is not; the rounding doc is at
> `:88` and the Upward/Downward arms at `:103-104`.
> **Verified unchanged and exact:** `ApexDate.cs:11-13`, `:16-20`, `:25` · `docs/ca-audit-backlog.md:1472-1474` ·
> `docs/tally-gap-decisions.md:615` (X6) · `BillAllocation.EffectiveDueDate:68-69` · `TcsService.cs:139-146` ·
> `GstService.cs:326-338` · `PriceResolver.cs:36-54` · `AdditionalCostApportionment.cs:142-160`.
>
> **⚠️ Every "SHORTKEY item N" corroboration — §5.4's Ctrl+H item 65 included — must now be read under the
> outright rejection at `docs/w0-2-company-screen-grounding.md:52-76`.** Ctrl+H survives because TallyHelp's
> payments-and-receipts page carries it independently; nothing in §5 rests on SHORTKEY alone.

### 5.1 One item was reclassified: it is not a divergence at all

**F10 = Other Vouchers is TALLY-FAITHFUL.** `docs/tally-gap-decisions.md:615` (X6) instructs that F10 = Other Vouchers be recorded as an "accepted, documented divergence from TallyPrime". **It is not a divergence.** On the voucher-entry screen TallyPrime's F10 is exactly this: TallyHelp documents navigation as F10 > Accounting Vouchers, F10 > Inventory Vouchers, F10 > Order Vouchers, F10 > Payroll Vouchers — and locates Ctrl+F7 (Physical Stock) at "F10 > Inventory Vouchers". F10's *other* meaning, "to view the list of all vouchers or masters", belongs to the Gateway/report context. Our binding (`MainWindowViewModel.cs:1071`, `:1136`, `:3527`, `:6314`) is faithful.
**Action:** reword X6 to keep only the Miller-column navigation as a divergence, and record F10 as **faithful and cited** (`help.tallysolutions.com/tally-prime/keyboard-shortcuts/keyboard-shortcuts-tally-prime/`). **One genuine sub-gap remains and is small:** F10's Gateway-context meaning (list all vouchers/masters) is not implemented — an addition, not a conflict.
*Cost of leaving X6 as written: a faithful behaviour filed as a divergence invites a future session to remove it, and consumes review attention at every acceptance round — exactly what X6 was written to prevent.*

### 5.2 Deliberate deviations that are better than the reference

- **`dd-MMM-yyyy` instead of Tally's `dd-MMM-yy`.** `ApexDate.Canonical` (`src/Apex.Desktop/Services/ApexDate.cs:25`), documented at `:11-13` as "chosen over Tally's `dd-MMM-yy` to remove year ambiguity in an accounting app", with the trade-off put to the user explicitly at `docs/ca-audit-backlog.md:1472-1474`. The corpus does show Tally rendering 2-digit years (SG lines 5008, 5725; GSTN line 962), so the deviation is real — **and a 4-digit year is a strict improvement.** The day-first parsing decision beneath it (`:16-20`, no ambient-culture `MM/dd` fallback) is careful work with 12 tests behind it. **IV-17 is about the input pivot, not this display choice. Leave the display choice alone.**
- **Miller-column cascade navigation.** The largest thing in the app with no TallyPrime analogue (TallyPrime is single-window with a path line). It is a **standing user decision, approved 2026-07-03**, applying to all future features. Recorded here so the omission from the register is visibly deliberate, not an oversight.
- **FY-gated dual statute vocabulary.** `StatuteVocabulary.IsAct2025(fyStartYear) => fyStartYear >= 2026` is a deliberate deviation from a blanket rename — **a blanket rename would have falsified prior-year certificates.**
- **TallyPrime is the yardstick; Tally 7.2 is a checklist only** (decision D1). All ten licensed PDFs are TallyPrime documents, there is no 7.2 primary material in the corpus, and the 7.2 behaviours a user might miss (Ctrl+V/Alt+I mode keys, Credit Note on Ctrl+F8) are things TallyPrime **deliberately removed**.
- **The greyed Accept button.** `IsEnabled="{Binding CanAccept}"` on five entry surfaces has no TallyPrime analogue (Tally's Accept is a form field and cannot be greyed) — but **Ctrl+A is not gated by `CanAccept`**: it calls `VoucherEntryViewModel.Accept()` (`:2563`), which validates and narrates a specific message. The keyboard operator is never silently stuck, so this is cosmetic, not a dead end. **Deliberately not raised.**

### 5.3 Already found, fixed and logged — closed

- **Cost allocation across cost categories.** `VoucherValidator.cs:313` now validates "within each cost category independently" and `:374-377` names the short category. The corpus's own worked example (₹5,000 to Branch→Kolkata **and** Department→Marketing, SG pp.101-102) now posts, and GAP-2 (`aed9a50`) carries legacy-book rehydration. **Nothing left to do.**
- **The bill-reference default.** Commit `9608567` reversed an F12 default that "defaulted it to No with a comment asserting that matched TallyPrime — it was backwards", citing TallyPrime's Manage Outstanding Receivables and SG p.92. **The post-fix comments are the strongest in the codebase**: both sources cited, the previous wrong comment recorded so it cannot come back, and the Purchase-with-no-supplier-invoice-number fallback explicitly labelled "INFERENCE (not sourced)". **This is the model for how the rest of §2 should be closed.**
- **The AverageCost tautology** is already self-convicted in `memory.md` (2026-07-27) and the deferral was reversed on evidence. No second literal instance of the echo-oracle pattern was found; **IV-15 is its nearest relative** (a rationale resting on our own uniqueness key rather than on the IRP's) but is circular reasoning, a different mechanism.

### 5.4 Verified faithful this session — do not re-audit

**Masters and defaults.** Cost Category "Allocate Revenue Items = Yes / Non-Revenue = No" (SG p.100, BOOK p.99, GSTN line 2003) · Employee Category carrying the same two flags (BOOK p.323) · the **28 predefined groups** count (SG p.66, BOOK line 539) · "Method of voucher numbering = Automatic" on the seeded types (four corpus files) · party ledgers defaulting to bill-by-bill (`LedgerMasterViewModel.cs:496`; ten corpus walkthroughs) · master alteration reusing the creation form pre-filled with Ctrl+A running whichever verb it was opened for (`MainWindowViewModel.ActivateSelected`).

**Money rules.** Bill due-date derivation (`BillAllocation.EffectiveDueDate:68-69`; one narrow gap — Tally's credit period accepts Days/Weeks/Months, ours is an int of days) · interest rounding methods Downward/Normal/Upward (`InterestParameters.cs:82-104`, matching BOOK p.118 clause for clause) · interest On-balance and Applicability semantics (`:225-231`) · **TCS §206C(1H) chargeable base** (`TcsService.cs:139-146` — correct, and the contrast that convicts IV-2) · place-of-supply default for an unrecorded party state (`GstService.cs:326-338`, statutory §10(1)(b) proviso, and it **corrects** an earlier project ruling that had it backwards) · price-list slab resolution (`PriceResolver.cs:36-54`) · the reorder **master** model — Item > Group > Category specificity and Simple/Advance (`ReorderStatus.cs:114-154`, BOOK pp.158-162; only the report *arithmetic* diverges, IV-10) · additional-cost apportionment **weights** (`:142-160`) · FY boundary 1 April – 31 March · compensation-cess valuation modes.

**Shortcuts that are right, for the right reason.** Ctrl+A accept/save on ~40 screens · **Ctrl+H Change Mode** (SHORTKEY item 65 + TallyHelp) · Ctrl+T Post-Dated · Ctrl+L Optional · Alt+F1 detailed/condensed · Alt+F12 report filter · F12 report configuration · F11 Company Features · F4–F9 voucher keys with **F4 = Contra** · Alt+F5 Debit Note / Alt+F6 Credit Note · **Alt+C in both its Tally meanings**, correctly prioritised by focus context (`MainWindow.axaml.cs:316-343`) · Alt+N Auto Columns · **Alt+A "Add Voucher" on the Day Book** (BOOK p.431) · spacebar row select/deselect with arrow highlight (BOOK p.432).

---

## 6. UNVERIFIED — open questions, not findings

**Nothing in this section is claimed as a defect.** Each is a place where the Tally-side fact could not be settled from the licensed corpus or from official documentation. Several **block** a fix in §2 and are listed against it.

> **† 2026-08-15 — four of these now have a formal home, and one is being acted on.** The blocking measurements
> are scheduled as named test books in `docs/tallyprime-valuation-test-books.md` and listed under
> **"BLOCKED ON THE USER"** in `docs/NEXT_SESSION_KICKOFF.md:213-224`:
> **U-2 ⇒ T8** (₹44,000 at 10%, Per = 30-Day Month, 30-day window — ₹4,400 ⇒ per period, ~₹366 ⇒ per annum).
> **The `DaysInMonth × 12` arm is live in `c408037` DELIBERATELY, pending T8** — see the gate at
> `InterestCalculation.cs:157-183` and the † note on IV-8. **U-3 / rateless-inward and the valuation questions
> ⇒ T1/T2/T3/T4**, of which **T3 falsifies the whole Average Cost design** and **T4 is the question that stopped
> the negative-stock work eight times**. ⚠️ **T7 as written cannot discriminate its own model** — item-level
> stateless predicts ₹3,504.55, which is not among its two offered answers; a third option must be added before
> it is run. **U-11 (the 2-digit-year pivot), U-12 (the bare-letter hotkeys), U-5, U-6 and U-9 have NOT been
> scheduled** and remain exactly as written below.

| U | Question | Evidence today | What would settle it | Blocks |
|---|---|---|---|---|
| **U-1** | **What TallyPrime's own date format actually is.** `ApexDate.cs:12` cites "Tally's `dd-MMM-yy`" as the thing we deliberately deviate from (§5.2). | The corpus contains **no statement** of Tally's date format anywhere — only four rendered 2-digit dates (SG lines 5008, 5725; GSTN line 962), which is thin but consistent. | A TallyPrime date field or report header, or a help page stating the format. | nothing — the deviation is **right either way** (§5.2). Recorded only so nobody later reads it as an accident. |
| **U-2** | Does Tally's interest "Per" quote the rate **per period or per annum**? | BOOK p.117 defines each style by its day count and p.116's illustration uses 10% **per month**. Suggestive, not conclusive. TallyHelp's interest pages give no divisor. | One interest report in a real TallyPrime: ₹44,000 balance, Rate 10%, Per = 30-Day Month, 30-day window. ₹4,400 ⇒ per-period; ~₹366 ⇒ per-annum. | **IV-8** (the Calendar-Month × 12 half is wrong under **either** answer) |
| **U-3** | Does TallyPrime have **any fallback for a rateless inward**? | No help page, no corpus page. The published "At Zero Cost" method is suggestive, not proof. | A Stock Journal in real TallyPrime whose destination line carries no rate, on a FIFO item, read back through Stock Summary. | **IV-11** (the cross-method contamination half is proven without this) |
| **U-4** | Is TDS **caught up on prior below-threshold transactions** once a cumulative threshold is crossed? | TallyHelp's §194Q page shows the excess model; the general TDS page mentions a threshold-crossed notification and a 26Q "Under Exemption Limit" section, but neither states catch-up. | Three ₹20,000 §194J bills in real TallyPrime (₹50,000 threshold): does the third deduct on ₹20,000, ₹60,000 or ₹10,000? | scoping of **IV-2** |
| **U-5** | Tally's behaviour when a **by-value additional-cost basis is zero**. | No source found on either side. | A rateless-destination transfer with a by-value expense ledger, in real TallyPrime. | **IV-33** |
| **U-6** | Tally's exact **"Order to be Placed" formula when shortfall exceeds MOQ**. | Help states only the less-than case ("When the Shortfall is less than the Min Order Quantity, the Min Order Quantity appears"). Nett Available and Shortfall **are** documented. | The Reorder Status report in real TallyPrime with shortfall > MOQ. | the `max(shortfall, MOQ)` half of **IV-10** |
| **U-7** | **Manufacturing Journal cost absorption.** `ManufacturingJournalService` values the finished good at Σ component + Σ additional − Σ carve-outs (`:205-235`), additional cost never touching P&L (`:14-19`). | The corpus's manufacturing chapter is job-work only (BOOK lines 3039-3330) and states no formula; no help page found. | A real Manufacturing Journal with additional-cost ledgers and a by-product line, checked against Stock Summary **and** P&L. | — |
| **U-8** | **Forex revaluation rate and opening balances.** `ForexGainLoss.Revalue` (`:132-167`) uses the Standard rate; `ForexPosition` (`:97-98`) deliberately excludes openings, so a foreign-currency opening is never revalued. | Tally's currency master carries Standard, Selling and Buying rates; which revalues a debtor vs a creditor, and whether openings revalue, is not stated in the corpus and no help page was found. | An unadjusted-forex-gain/loss run in real TallyPrime with distinct Std/Selling/Buying rates and a forex opening. | — |
| **U-9** | Does Tally's **Manual voucher number accept alphanumerics**? | The numbering page says "users enter each voucher number individually" without stating the character set. Corpus support is indirect: SG's illustration carries "Voucher No. M/15/7" (exercise source-data, not a field instruction). | Set a voucher type to Manual, type "M/15/7", see whether it saves. | the int-vs-string half of **IV-13** (the read-only half needs nothing) |
| **U-10** | Does Tally's **Automatic numbering sequence by voucher date**? | The delete case is cited exactly. The **back-dated-insert** case is inferred from what "renumber" must mean to keep a contiguous series. | Enter three dated vouchers, then a fourth dated between the first two; read the numbers. | the date-ordering half of **IV-24** |
| **U-11** | **Tally's 2-digit-year pivot.** Also unresolved: its day-only/partial-date completion, and its rejection UX (block, beep or revert). | Genuinely not found in the corpus or the official pages; `docs/ca-audit-backlog.md:1281` reached the same conclusion independently. | Type "31/12/30" into a Tally date field and read the rendered year. | grounding for **IV-17** — but **IV-17 is a defect on any plausible pivot**; 1930 is not a date any user means |
| **U-12** | **The bare-letter menu hotkeys, entirely** — bare letter or Alt+letter; genuinely red or a theme accent; Tally's collision rule and whether its letters are stable. | The official page documenting only F/Alt/Ctrl is **silence, not a denial**. No claim is made that Tally lacks the feature. | Open a real TallyPrime, press a bare letter on a Gateway menu, photograph it. | the fidelity target of **IV-30** (whose order-dependence claim needs no Tally fact) |
| **U-13** | Does TallyPrime raise **"Quit? Yes or No" before discarding a part-keyed voucher on Escape**? We pop the column and discard silently (`MainWindow.axaml.cs:847-849`); the code comments there record **two separately measured work-loss incidents** where a single Escape destroyed a half-typed ledger. | The corpus never mentions it; help documents Esc only as "To go back to the previous screen" / "To remove inputs". | Open a real TallyPrime voucher, type into one field, press Esc. | not raised as a defect — deliberately, on an inference |
| **U-14** | **Ctrl+F1 as report configuration.** Named in a lens brief; no binding found in the help shortcut table or the corpus. F12 is TallyPrime's report-configuration key and we match it. | — | The shortcut table. | **premise unconfirmed** — nothing was raised from it |
| **U-15** | Where **"Track additional costs of purchase"** lives — voucher type or F11. Ours is a voucher-type flag (`VoucherType.TrackAdditionalCosts`). | Not verified either way. | The TallyPrime voucher-type master and F11. | — |
| **U-16** | The exact contents of TallyPrime's **"Statements of Accounts"** submenu. | The corpus proves "Display More Reports" is the single door, **not** the submenu contents. "Ratio Analysis" has **zero occurrences across all ten PDFs**, so the corpus cannot place it on the Gateway. | The Display More Reports menu in a live TallyPrime. | the weakest sub-claim of **IV-29** |
| **U-17** | ~~Whether TallyPrime's **Save View** matches ours in scope or gesture (`Screen.SaveView`, `Screen.SavedViews`).~~ 🔴 **CLOSED 2026-09-24 — THE GESTURE HALF IS ANSWERED AND THE ROW IS STRUCK RATHER THAN DELETED.** `help.tallysolutions.com/use-save-view-feature-in-tallyprime/`, opened **by content**, states every gesture: save is **`Ctrl+L` (Save View)**, recall is *"press **Ctrl+H** (Change View), and select the view under **Saved Views**"*, the same menu carries **Delete Saved Views** and **Show Original View**, and a delete is confirmed by *"Press **Enter** or **Y** to confirm deletion."* All five are now shipped and tested. **What remains open is the SCOPE half only**: which report configuration a vendor view actually captures, and whether a view can be set as a report's default (the vendor's *Set/Alter Default View* and *Show Original View* imply a default-view concept this build does not have). | ~~Corpus silent; not chased on the web.~~ **Chased on the web and answered for gestures.** The corpus is gone (ruling 14); the vendor page is now the ground truth. | A real TallyPrime: save a view, alter one F12 knob, recall it, and read which knobs came back. | the gesture half grounds the report-chord slice; the scope half is why census **11.16** is PARTIAL, and it is the premise of **IV-71** / **IV-72** |
| **U-18** | BOOK pp.431-432's shortcut table is **column-misaligned**; pairings were read by offset and cross-checked against the web page. Four survived both and are used (IV-32); several ambiguous rows were dropped. | — | A clean extraction or a page image. | confidence in **IV-32**'s citation, not its claim |
| **U-19** | Does a **zero *balance*** in a TallyPrime report column print blank or 0.00? The zero-valued **invoice line** is corpus-supported; the zero balance is a different claim. | — | A Trial Balance or Ledger page showing a nil-balance row, or the report-configuration page on suppressing zero balances (if Tally has a "Show zero balance" toggle, the blank is **configurable**, not intrinsic). | **IV-35** |
| **U-20** | Uncited "Tally-faithful" comments too small to rank, listed so they are not lost: `PayHeadMasterViewModel.cs:596` (attendance/production link a conscious choice) · `LedgerMasterViewModel.cs:353` ("Tally's mailing block does not sit behind an F11 flag" — note the corpus says the **opposite** about a neighbouring field: BOOK lines 3952/4305, "If Maintain Bill by Bill Option not show in ledger screen then press **F12** & Enable") · `VoucherPrintProjector.cs:776` + `LedgerMasterViewModel.cs:358` ("Mailing Name (auto, editable)" — confirmed for the **Company** master at SG p.62, **not** for the **ledger** master where the code applies it) · `MainWindow.axaml:2891-2895` (the batch knob "On by default", justified by making a corpus walkthrough work, which is not evidence of Tally's shipped state) · `JobWorkService.cs:39` (Material In/Out flags "matching TallyHelp's semantics", cited by name only, no URL; job work is outside the corpus entirely) · `StockValuationMethod.cs:7` (a new item defaults to Average Cost — correctly attributed to **DP-1, user-approved**, so not a false claim, but the corpus has zero occurrences of "costing method"). | — | Per-item, as noted. | — |

---

## 7. Coverage — read this before treating any count as a count

**This register is a floor, not a census.** The previous register in this project (`docs/tally-fidelity-defects.md` §3) said the same thing of itself, and saying so is what made it useful. Thirty-five is the number of items **four lenses found in the surfaces they looked at**, not the number that exists.

> **† 2026-08-15 — §7's unmeasured list is now PARTLY CLOSED, by a document written after this one.**
> `docs/full-clone-census.md` (2026-08-10) took a denominator over the whole product — **the split is in census
> §1.2, summed from the named list in §1.2a, and is deliberately not restated here** — and its §6 item 10
> states which of §7's rows it closed:
> **printing and print layouts (structurally, not fidelity-wise), report layouts (existence only), company
> creation and F11/F12, backup/restore, import/export, POS, banking, security.** **Still genuinely unmeasured:
> GST return *content*, payroll *entry-surface* fidelity, budgets, scenarios, forex, manufacturing, job work,
> multi-currency.** The census's own headline is the one to carry forward, and it is harsher than §7's:
> **only the capabilities enumerated in census §1.3 have ever had their behaviour compared to a source; the
> rest have not** — a `PRESENT`
> row means *reachable*, not *correct*. **⚠️ 2026-08-17 — this note was written reading *"only 8 of 115 …
> ~107 have not"*, and those figures have since moved. The digits are removed rather than re-copied: census
> §1.3 is the single derivation, it carries an as-of date, and this branch has three times corrected that
> figure and left live copies behind.**
> **⚠️ 2026-08-18 — THE DENOMINATOR ITSELF THEN MOVED, and the capability split above went the same way for the
> same reason.** This note read *"~115 capabilities: 42 complete, 44 partial, 21 absent, 8 undetermined"*: the
> **2026-08-10 snapshot at HEAD `468a96e`**, which census §1.2 now retains in place under a *(superseded)*
> heading because notes like this one still quote it. **The new figure is not a typo for the old one** —
> census §1.2b keeps the three causes apart: mostly **granularity** (capabilities written out at §1.1 rule 1's
> menu-row/F11-toggle granularity for the first time, with report families **still compressed**, so this is not
> "expand everything"), an **absent column that was provably too small** (zero absent allowed in four whole
> areas against evidenced zero-hit searches), and least of all **work shipped since**. As above, the digits are
> not re-copied here: **§1.2a is the list, §1.2 is its column sum, §1.3's anchor block holds the fidelity
> figures, and a copy that disagrees with them is the defect.** **Method limit 1 below ("no build and no test was run") still applies to
> this register and applied again to the 2026-08-15 re-verification: every claim here is read from source.**

### What was actually examined

- **Every occurrence of "Tally"/"TallyPrime" in `src/`** — 141 hits across 67 files, plus the `.axaml` comments — and all 241 comment lines asserting a default. This is the one dimension with genuinely complete coverage.
- **The money engines, read line by line:** `GstService`, `TdsService`, `TcsService`, `StockValuationService`, `AdditionalCostApportionment`, `InterestCalculation`, `Outstandings`, `ReorderStatus`, `PriceResolver`, `BillSettlementService`.
- **The voucher lifecycle:** `LedgerService`, `InventoryPostingService`, `VoucherValidator`, `VoucherNumberFormatter`, `EInvoiceService`, `Company` (e-invoice records).
- **The whole ~700-line key dispatcher** in `MainWindow.axaml.cs`, the button-bar and status-bar templates, `MainWindowViewModel`'s menu construction, and the master-alteration machinery.
- **Masters:** `GroupService`, `MasterAlterationRules`, `LedgerMasterViewModel`, and the sibling master ViewModels' Under pickers.
- **Dates:** `ApexDate` and its ladder, plus `BatchMasterViewModel`'s consumption of it.
- **Project record:** `plan.md`, `memory.md`, `docs/tally-fidelity-defects.md` (all 19 rows), `docs/tally-gap-decisions.md`, `docs/voucher-entry-specification.md`, `docs/ca-audit-backlog.md`, `docs/phase3-inventory-requirements.md`.

### What had little or NO direct examination

Treat every one of these as **unmeasured**, not as clean:

| Surface | Coverage |
|---|---|
| **Printing and print layouts** | Touched only where `VoucherPrintProjector` consumed something else (IV-22, IV-35). **No print layout, no column set, no page furniture was compared to Tally.** |
| **Report layouts generally** | Only Outstandings, Reorder Status and Interest were read for *arithmetic*. Column sets, ordering, totals rows, condensed/detailed behaviour and F12 report options across ~50 report screens: **unexamined**. IV-19 was found by reading the *drill dispatcher*, not the reports. |
| **GST returns** | GSTR-1/3B/4/9/9C, CMP-08, QRMP, ITC set-off, GSTR-2B reconciliation, e-Way bill: **content correctness never examined.** Only their *absence from the drill contract* (IV-19) is recorded. IV-1 and IV-14 reach these returns, so the returns are known to be affected — but not audited. |
| **Payroll** | Pay-head taxonomy, PF/ESI/PT/gratuity/bonus computation, attendance, payslips: **essentially untouched.** One uncited comment (U-20) is the entire payroll finding. Note the standing open user decision on the **unverified 4% cess** for TY2026-27 — a live payroll deduction — which is outside this register and still unresolved. |
| **Company creation, F11/F12 company features** | **Company creation and alteration WERE examined against the corpus on 2026-08-16/17** — see `docs/full-clone-census.md` §1.3 row 9, which is PARTIAL and enumerates its unsourced half, and `docs/w0-2-company-screen-grounding.md` §9 items 12-23. **F11/F12 company features remain not examined**, and F11 still appears here only as a Gateway-row placement question (IV-29) — plus one recorded departure: the corpus and the feature catalog both say a save hands off to the Company Features screen, and we go to the Gateway (grounding §9 item 21). |
| **Backup / restore, import / export, data migration** | **Not examined.** |
| **POS, budgets, scenarios, banking/BRS, forex, manufacturing journal, job work** | Read only far enough to record U-7, U-8 and U-15 as open questions. **No fidelity comparison was made.** |
| **Security, users, audit trail, multi-user** | ~~**Not examined at all.**~~ 🔴 **PARTLY SUPERSEDED 2026-09-07.** **Users and security levels (census 16.2) WERE examined** against `help.tallysolutions.com/manage-users-in-tallyprime/` and the data-security FAQ, and shipped — see **IV-65** for the two divergences and the irrecoverable-lockout consequence. **Company data encryption (16.1), Change User, and multi-user remain not examined**; the audit trail (16.4) is PARTIAL with its "who" still open. |
| **Multi-currency beyond `ForexGainLoss`** | **Not examined.** |

### Method limits that apply to every row above

1. **No build and no test was run** (a gate was live in sibling worktrees). **Every code claim is read from source, not executed.** The `TwoDigitYearMax` consequence in IV-17 in particular is derived from documented framework behaviour plus the ladder contents; a single xunit theory row would confirm it in seconds.
2. **No live TallyPrime was observed.** Every Tally-side fact is from the licensed corpus or from `help.tallysolutions.com`/GST-portal pages. **Twenty open questions in §6 need a real TallyPrime**, and four of them block a fix.
3. **The corpus cannot settle whole domains.** Verified negative results: **0 hits** across all ten PDFs for FIFO, LIFO, "costing method", "Average Cost", "Last Purchase", "Market Valuation", "ageing"/"aging" as a receivables report, "negative stock"/"allow negative", "restart numbering"/"starting number", "Ratio Analysis", and any report-side bill-settlement gesture. **The corpus is exam material.** Where it is silent, the only sources are official pages — and five of them (the stock-valuation, GST-hierarchy, §194Q, round-off and reorder pages) are load-bearing for six CRITICAL/HIGH rows.
4. **`SHORTKEY` (`659947760-Tally-Prime-Short-Key.pdf`) is machine-untrustworthy** — its voucher-key block is shifted by one and it contains plainly wrong rows ("F11 Switch Company", "Ctrl+A Zoom"). It is used only as corroboration; **nothing in this register rests on it alone.**
5. **`C:\Users\dkpho\Downloads\Tally7.2` was not opened, listed or launched** — and per decision D1 it would not be evidence if it had been.

### What that means for scheduling

The **eleven Class-A rows are the ones that are certainly there and certainly wrong.** The unmeasured surfaces above are the ones most likely to hold the *next* eleven — and printing, GST returns and payroll are the three that reach the customer's counterparties, their tax filings and their staff's pay respectively. **A sweep of those three, with the same four lenses, is the obvious next piece of work.**

---

*No code was modified, no build was run, no test was run and no git operation was performed in producing this
register. The four hunt outputs it merges are in the session scratchpad.*

*† **Re-verified 2026-08-15** against HEAD `c56e5c3`. All 35 rows plus §5 were re-opened file-by-file; four rows
(IV-5, IV-7, IV-9, IV-10) were found FIXED IN CODE, three (IV-4, IV-8, IV-20) half-fixed, and ~30 carried drifted
citations, all corrected in place and marked **†**. The corpus was re-extracted with `pdftotext -layout` for the
IV-1 sourcing correction only. **Again: no code was modified, no build was run, no test was run and no git
operation was performed.** Corrections owed to `plan.md` and `memory.md` were collected and handed back rather
than applied — those two files were owned by other work at the time.*
