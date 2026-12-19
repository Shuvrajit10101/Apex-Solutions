using Apex.Ledger.Domain;

namespace Apex.Ledger.Reports;

/// <summary>
/// One Memorandum Register row (catalog §16 Exception Reports — "Memo"; RQ-5 part 2): a Memorandum voucher
/// (a non-accounting suspense memo) within the reporting period.
/// </summary>
public sealed record MemorandumRegisterRow(
    Guid VoucherId,
    DateOnly Date,
    int Number,
    string? PartyOrParticulars,
    Money Amount,
    string FormattedNumber = "");

/// <summary>
/// The Memorandum Register exception report (catalog §16; RQ-5 part 2). Lists every voucher whose type derives
/// from <see cref="VoucherBaseType.Memorandum"/> dated within <c>[from, to]</c> — the suspense memos that never
/// touch the real books (<see cref="LedgerBalances.IsProvisionalBaseType"/>). Cancelled memos are excluded.
/// Each row's amount is the voucher's debit total (= credit total for a balanced memo). Rows are chronological
/// (then by number within a date); <see cref="Total"/> sums the row amounts. A <b>pure</b> projection — no UI,
/// no DB.
/// </summary>
public sealed record MemorandumRegister(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<MemorandumRegisterRow> Rows,
    Money Total)
{
    /// <summary>Builds the Memorandum Register for the period <c>[from, to]</c>.</summary>
    public static MemorandumRegister Build(Company company, DateOnly from, DateOnly to)
        => Build(company, from, to, MemorandumScope.Live);

    /// <summary>
    /// Builds the register over one <paramref name="scope"/> — the live memoranda (the register itself), or one of
    /// the two Ctrl+J exception lists the vendor attests on it (wave 16 lb, census 4.17 / T2-198;
    /// <c>help.tallysolutions.com/memorandum-voucher/</c>, last updated 2026-10-22: <i>"To view the list of
    /// cancelled vouchers and post-dated vouchers, press Ctrl+J (Exception Reports)."</i>). A cancelled memo's
    /// amount is still its debit total: cancelling keeps the lines, it only takes the voucher out of every figure.
    /// </summary>
    public static MemorandumRegister Build(Company company, DateOnly from, DateOnly to, MemorandumScope scope)
    {
        ArgumentNullException.ThrowIfNull(company);
        var rows = new List<MemorandumRegisterRow>();
        var total = Money.Zero;

        foreach (var v in Memoranda(company, from, to, scope))
        {
            string? particulars = v.PartyId is Guid pid ? company.FindLedger(pid)?.Name : null;
            particulars ??= v.Narration;

            rows.Add(new MemorandumRegisterRow(v.Id, v.Date, v.Number, particulars, v.TotalDebit,
                company.FormatVoucherNumber(v)));
            total += v.TotalDebit;
        }

        rows.Sort((a, b) =>
        {
            var byDate = a.Date.CompareTo(b.Date);
            return byDate != 0 ? byDate : a.Number.CompareTo(b.Number);
        });
        return new MemorandumRegister(from, to, rows, total);
    }

    /// <summary>The memoranda of <paramref name="scope"/> dated within <c>[from, to]</c>, in book order.</summary>
    private static IEnumerable<Voucher> Memoranda(Company company, DateOnly from, DateOnly to, MemorandumScope scope)
    {
        foreach (var v in company.Vouchers)
        {
            var admitted = scope switch
            {
                MemorandumScope.Cancelled => v.Cancelled,
                MemorandumScope.PostDated => !v.Cancelled && v.PostDated,
                _ => !v.Cancelled,
            };
            if (!admitted) continue;
            if (v.Date < from || v.Date > to) continue;
            if (company.FindVoucherType(v.TypeId)?.BaseType != VoucherBaseType.Memorandum) continue;
            yield return v;
        }
    }

    /// <summary>
    /// The <b>Columnar</b> view (wave 16 lb, T2-198; vendor: <i>"To view the Voucher Register in column-based
    /// format, press F8 (Columnar)"</i>): one row per live memorandum of the period, chronological, with that
    /// memo's NET amount on each ledger it touches (signed Dr = + / Cr = −). <see cref="MemorandumColumnar.Ledgers"/>
    /// lists every ledger the period's memoranda touch, in order of first appearance — the column order. The
    /// vendor page names the format but not its columns; which columns are shown is ours (IV-471).
    /// </summary>
    public static MemorandumColumnar BuildColumnar(Company company, DateOnly from, DateOnly to)
    {
        var register = Build(company, from, to);
        var ledgers = new List<MemorandumLedgerColumn>();
        var seen = new HashSet<Guid>();
        var rows = new List<MemorandumColumnarRow>(register.Rows.Count);
        foreach (var r in register.Rows)
        {
            var v = company.FindVoucher(r.VoucherId)!;
            var net = new Dictionary<Guid, decimal>();
            foreach (var l in v.Lines)
            {
                var signed = l.Side == DrCr.Debit ? l.Amount.Amount : -l.Amount.Amount;
                net[l.LedgerId] = net.TryGetValue(l.LedgerId, out var n) ? n + signed : signed;
                if (seen.Add(l.LedgerId))
                    ledgers.Add(new MemorandumLedgerColumn(l.LedgerId, company.FindLedger(l.LedgerId)?.Name ?? "(unknown ledger)"));
            }
            rows.Add(new MemorandumColumnarRow(r, net));
        }
        return new MemorandumColumnar(from, to, ledgers, rows, register.Total);
    }

    /// <summary>
    /// The <b>Extract</b> view (wave 16 lb, T2-198; vendor: <i>"To view the extract of all Memorandum vouchers,
    /// press Ctrl+H and select Extract"</i>): one row per ledger the period's live memoranda touch, with the GROSS
    /// debit and GROSS credit posted to it across them, in order of first appearance. Because every memo balances,
    /// Σ Debit = Σ Credit = the register's <see cref="Total"/>, so the extract ties to the register it summarises.
    /// The vendor names the view but not its columns; Debit / Credit per ledger is ours (IV-472).
    /// </summary>
    public static IReadOnlyList<MemorandumExtractRow> BuildExtract(Company company, DateOnly from, DateOnly to)
    {
        var register = Build(company, from, to);
        var order = new List<Guid>();
        var dr = new Dictionary<Guid, decimal>();
        var cr = new Dictionary<Guid, decimal>();
        foreach (var r in register.Rows)
        {
            foreach (var l in company.FindVoucher(r.VoucherId)!.Lines)
            {
                if (!dr.ContainsKey(l.LedgerId)) { order.Add(l.LedgerId); dr[l.LedgerId] = 0m; cr[l.LedgerId] = 0m; }
                if (l.Side == DrCr.Debit) dr[l.LedgerId] += l.Amount.Amount;
                else cr[l.LedgerId] += l.Amount.Amount;
            }
        }
        var rows = new List<MemorandumExtractRow>(order.Count);
        foreach (var id in order)
            rows.Add(new MemorandumExtractRow(id, company.FindLedger(id)?.Name ?? "(unknown ledger)",
                new Money(dr[id]), new Money(cr[id])));
        return rows;
    }
}

/// <summary>Which memoranda a <see cref="MemorandumRegister"/> lists (wave 16 lb, T2-198).</summary>
public enum MemorandumScope
{
    /// <summary>Every memorandum that is not cancelled — the register itself (post-dated ones included).</summary>
    Live,

    /// <summary>The cancelled memoranda (Ctrl+J Exception Reports).</summary>
    Cancelled,

    /// <summary>The live memoranda marked post-dated (Ctrl+J Exception Reports).</summary>
    PostDated,
}

/// <summary>One ledger column of the <see cref="MemorandumColumnar"/> view.</summary>
public sealed record MemorandumLedgerColumn(Guid LedgerId, string Name);

/// <summary>One memorandum of the <see cref="MemorandumColumnar"/> view and its net signed amount per ledger
/// (Dr = + / Cr = −; a ledger the memo does not touch is absent).</summary>
public sealed record MemorandumColumnarRow(MemorandumRegisterRow Voucher, IReadOnlyDictionary<Guid, decimal> SignedByLedger);

/// <summary>The Columnar view of the Memorandum Register (wave 16 lb, T2-198).</summary>
public sealed record MemorandumColumnar(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<MemorandumLedgerColumn> Ledgers,
    IReadOnlyList<MemorandumColumnarRow> Rows,
    Money Total);

/// <summary>One ledger of the Extract view: the gross debit and gross credit the period's memoranda post to it.</summary>
public sealed record MemorandumExtractRow(Guid LedgerId, string LedgerName, Money Debit, Money Credit);
