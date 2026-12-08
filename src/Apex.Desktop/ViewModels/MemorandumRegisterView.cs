namespace Apex.Desktop.ViewModels;

/// <summary>
/// The views of the Memorandum Register (census 4.17, wave 16 track lb, T2-198). Vendor, TallyPrime,
/// <c>help.tallysolutions.com/memorandum-voucher/</c> (last updated 2026-10-22), opened by content:
/// <i>"To view the Voucher Register in column-based format, press F8 (Columnar) and enable the options you want to
/// view."</i>, <i>"Alternatively, press Ctrl+H (Change View) and select Columnar."</i>, <i>"To view the extract of
/// all Memorandum vouchers, press Ctrl+H and select Extract."</i> and <i>"To view the list of cancelled vouchers and
/// post-dated vouchers, press Ctrl+J (Exception Reports)."</i>
/// </summary>
public enum MemorandumRegisterView
{
    /// <summary>The register as it opens: month-wise, drilling to the voucher list (IV-448).</summary>
    Register,

    /// <summary>F8 / Ctrl+H &gt; Columnar: one row per memo, a column per ledger it touches (IV-471).</summary>
    Columnar,

    /// <summary>Ctrl+H &gt; Extract: one row per ledger, gross debit and credit (IV-472).</summary>
    Extract,

    /// <summary>Ctrl+J &gt; Cancelled Vouchers: the cancelled memoranda.</summary>
    Cancelled,

    /// <summary>Ctrl+J &gt; Post-Dated Vouchers: the live memoranda marked post-dated.</summary>
    PostDated,
}
