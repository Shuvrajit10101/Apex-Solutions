using Apex.Ledger.Domain;

namespace Apex.Ledger.Reports;

/// <summary>
/// The vendor's four values of <b>Type of Column</b> on the <i>Columnar Register Alteration</i> screen
/// (<c>help.tallysolutions.com/tally-prime/sales-process/how-to-work-with-sales-register-in-tallyprime/</c>, last
/// updated 2026-11-04, opened by content 2026-12-20).
/// </summary>
public enum MemorandumColumnType
{
    /// <summary>"All items (automatic columns): Displays each ledger account in a separate column."</summary>
    AllItemsAutomatic,

    /// <summary>"All items (in one column): Displays all ledger accounts in a single column."</summary>
    AllItemsInOneColumn,

    /// <summary>"Group: Displays ledger accounts belonging to a selected group in one column."</summary>
    Group,

    /// <summary>"Ledger: Displays a specific ledger account, in a separate column."</summary>
    Ledger,
}

/// <summary>One <i>Type of Column</i> / <i>Name of Account</i> pair; <paramref name="AccountId"/> is the group or the
/// ledger and is unused for the two "All items" types.</summary>
public sealed record MemorandumColumnChoice(MemorandumColumnType Type, Guid AccountId = default);

/// <summary>
/// What the operator asked the Memorandum Register's Columnar view to show (census 4.17, wave 17 track md, T2-198):
/// the show-detail switches and the account columns. Never persisted; it lives as long as the open report (IV-528).
/// </summary>
public sealed record MemorandumColumnarOptions(
    bool ShowPartyName,
    bool ShowPartyAddress,
    bool ShowPartyGstin,
    bool ShowPartyPan,
    bool ShowNarration,
    IReadOnlyList<MemorandumColumnChoice> Columns)
{
    /// <summary>No detail switched on, one column per ledger: what F8 proposes the first time.</summary>
    public static MemorandumColumnarOptions Default { get; } = new(false, false, false, false, false,
        new[] { new MemorandumColumnChoice(MemorandumColumnType.AllItemsAutomatic) });

    /// <summary>True for "All items (in one column)".</summary>
    public bool IsOneColumn => Columns.Count > 0 && Columns[0].Type == MemorandumColumnType.AllItemsInOneColumn;
}

/// <summary>One ledger of a memo in the one-column form: the gross amount on one side.</summary>
public sealed record MemorandumColumnarEntry(string LedgerName, DrCr Side, Money Amount);

/// <summary>
/// One memorandum of the <see cref="MemorandumColumnar"/> view. <see cref="Signed"/> has one net amount per account
/// column (Dr = + / Cr = −) and <b>sums to zero</b>, because the columns partition the memo's ledgers.
/// <see cref="Entries"/> is the one-column form (empty otherwise): its debits, and its credits, each sum to the
/// memo's amount.
/// </summary>
public sealed record MemorandumColumnarRow(
    MemorandumRegisterRow Voucher,
    IReadOnlyList<decimal> Signed,
    IReadOnlyList<MemorandumColumnarEntry> Entries,
    Domain.Ledger? Party,
    string? Narration);

/// <summary>The Columnar view of the Memorandum Register: one caption per account column, in column order.</summary>
public sealed record MemorandumColumnar(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<string> Columns,
    IReadOnlyList<MemorandumColumnarRow> Rows,
    Money Total);

/// <summary>Builds the Columnar view. A pure projection.</summary>
public static class MemorandumColumnarBuilder
{
    /// <summary>Caption of the column that carries every ledger the chosen Group / Ledger columns leave out. It
    /// exists so each row still foots (ours, IV-529); it is absent when nothing is left out.</summary>
    public const string OtherLedgersCaption = "Other Ledgers";

    /// <summary>Appended to a group's caption when some of its ledgers are shown in a more specific chosen column, so
    /// the figure is not read as the whole group (ours, IV-529).</summary>
    public const string RestOfGroupSuffix = " (others)";

    /// <summary>
    /// One row per live memorandum of the period, chronological. Every ledger goes into exactly ONE column: its own
    /// Ledger column if chosen, else its nearest chosen ancestor Group, else <see cref="OtherLedgersCaption"/>.
    /// </summary>
    public static MemorandumColumnar Build(Company company, DateOnly from, DateOnly to, MemorandumColumnarOptions options)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(options);
        var register = MemorandumRegister.Build(company, from, to);
        var vouchers = register.Rows.Select(r => (Row: r, Voucher: company.FindVoucher(r.VoucherId)!)).ToList();
        var touched = vouchers.SelectMany(v => v.Voucher.Lines).Select(l => l.LedgerId).Distinct().ToList();

        var captions = new List<string>();
        var columnOf = new Dictionary<Guid, int>();
        if (options.IsOneColumn)
        {
            // No account columns: the ledgers are listed, not spread.
        }
        else if (options.Columns.Count == 0 || options.Columns[0].Type == MemorandumColumnType.AllItemsAutomatic)
        {
            foreach (var id in touched)
            {
                columnOf[id] = captions.Count;
                captions.Add(NameOf(company, id));
            }
        }
        else
        {
            var ledgerColumns = new Dictionary<Guid, int>();
            var groupColumns = new Dictionary<Guid, int>();
            foreach (var choice in options.Columns)
            {
                if (choice.Type == MemorandumColumnType.Ledger && company.FindLedger(choice.AccountId) is { } ledger
                    && ledgerColumns.TryAdd(ledger.Id, captions.Count))
                    captions.Add(ledger.Name);
                else if (choice.Type == MemorandumColumnType.Group && company.FindGroup(choice.AccountId) is { } group
                    && groupColumns.TryAdd(group.Id, captions.Count))
                    captions.Add(group.Name);
            }

            var chosen = captions.Count;
            foreach (var id in touched)
            {
                var ancestors = ChosenAncestors(company, id, groupColumns).ToList();
                if (ledgerColumns.TryGetValue(id, out var own)) columnOf[id] = own;
                else if (ancestors.Count > 0) { columnOf[id] = ancestors[0]; ancestors.RemoveAt(0); }
                else
                {
                    if (captions.Count == chosen) captions.Add(OtherLedgersCaption);
                    columnOf[id] = chosen;
                }

                // The groups this ledger belongs to but is not shown under no longer show the whole group.
                foreach (var g in ancestors)
                    if (!captions[g].EndsWith(RestOfGroupSuffix, StringComparison.Ordinal))
                        captions[g] += RestOfGroupSuffix;
            }
        }

        var rows = new List<MemorandumColumnarRow>(vouchers.Count);
        foreach (var (row, v) in vouchers)
        {
            var signed = new decimal[captions.Count];
            if (captions.Count > 0)
                foreach (var l in v.Lines)
                    signed[columnOf[l.LedgerId]] += l.Side == DrCr.Debit ? l.Amount.Amount : -l.Amount.Amount;

            var entries = options.IsOneColumn
                ? v.Lines.GroupBy(l => (l.LedgerId, l.Side))
                    .Select(g => new MemorandumColumnarEntry(NameOf(company, g.Key.LedgerId), g.Key.Side,
                        new Money(g.Sum(l => l.Amount.Amount)))).ToArray()
                : Array.Empty<MemorandumColumnarEntry>();
            rows.Add(new MemorandumColumnarRow(row, signed, entries, PartyOf(company, v), v.Narration));
        }
        return new MemorandumColumnar(from, to, captions, rows, register.Total);
    }

    /// <summary>The memo's party: the one it records, else the first ledger it touches under Sundry Debtors or Sundry
    /// Creditors (a memo keyed on the plain grid records none). Ours, IV-528.</summary>
    public static Domain.Ledger? PartyOf(Company company, Voucher memo)
    {
        if (memo.PartyId is Guid pid && company.FindLedger(pid) is { } recorded) return recorded;
        var parties = new[] { "Sundry Debtors", "Sundry Creditors" }
            .Select(company.FindGroupByName).OfType<Group>().ToList();
        return memo.Lines.Select(l => company.FindLedger(l.LedgerId)).OfType<Domain.Ledger>()
            .FirstOrDefault(l => parties.Any(g => ClassificationRules.LedgerIsUnderGroup(l, g.Id, company)));
    }

    private static string NameOf(Company company, Guid ledgerId) =>
        company.FindLedger(ledgerId)?.Name ?? "(unknown ledger)";

    /// <summary>The chosen group columns <paramref name="ledgerId"/> sits under, nearest first.</summary>
    private static IEnumerable<int> ChosenAncestors(Company company, Guid ledgerId, Dictionary<Guid, int> groupColumns)
    {
        var group = company.FindLedger(ledgerId) is { } l ? company.FindGroup(l.GroupId) : null;
        for (var guard = 0; group is not null && guard < 1024; guard++)
        {
            if (groupColumns.TryGetValue(group.Id, out var at)) yield return at;
            group = group.ParentId is Guid pid ? company.FindGroup(pid) : null;
        }
    }
}
