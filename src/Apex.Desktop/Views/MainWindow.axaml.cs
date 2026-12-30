using System;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;

namespace Apex.Desktop.Views;

public partial class MainWindow : Window
{
    private INotifyCollectionChanged? _watchedColumns;

    /// <summary>
    /// The file/folder chooser this window uses for every data path (census row 13.10 / T1-20). Defaults to the
    /// real OS dialogs; the headless tests swap in a fake, because a real dialog cannot open in a test and a
    /// chooser no test can reach is a chooser nobody can prove is reachable.
    /// </summary>
    internal IFilePathPicker FilePathPicker { get; set; }

    /// <summary>The size declared in XAML, captured before anything can override it — see
    /// <see cref="OnOpened"/>, which only fits the window to the screen if this is still the size in force.</summary>
    private readonly double _xamlWidth;
    private readonly double _xamlHeight;

    public MainWindow()
    {
        InitializeComponent();
        FilePathPicker = new StorageProviderFilePathPicker(this);
        _xamlWidth = Width;
        _xamlHeight = Height;
        // Handle keys at the tunnelling stage so arrow/Enter/Esc work regardless of focus.
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => { HookCascadeAutoScroll(); HookWorkingDateFocus(); };
        HookCascadeAutoScroll();
        HookWorkingDateFocus();
    }

    /// <summary>
    /// Fits the DEFAULT window size to the screen's work area on first open.
    /// <para><b>The defect.</b> The XAML opens the shell at 1440x900 DIP with no startup fitting. A
    /// 1366x768 panel has a work area of roughly 1366x720 DIP at 100% scaling, so the app opened ~74 DIP
    /// wider and ~180 DIP taller than the screen could show — the button bar along the bottom edge sat
    /// off-screen on first launch, before DPI scaling enters the picture at all. A window edge past the
    /// screen edge is not scrollable content; it is simply unreachable, so there was no cue and no gesture
    /// that recovered it. (Measured: at 1366x768 @125% the DIP work area is 1092.8x576, which is why
    /// <c>MinWidth</c> also had to come down from 1120 to 1024 — at 1120 the app's own minimum exceeded
    /// the entire desktop width and Avalonia clamped the window LARGER than the screen.)</para>
    /// <para><b>Why it is gated on the XAML default.</b> Any caller that chose an explicit size — every
    /// headless layout test does, at sizes up to 1920x1080 — must keep exactly the size it asked for, or
    /// the whole measurement suite would silently be re-sized by the screen the runner happens to have.
    /// So the fit applies only while <see cref="Window.Width"/>/<see cref="Window.Height"/> still hold the
    /// values captured from XAML in the constructor.</para>
    /// </summary>
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        FitDefaultSizeToWorkArea();
    }

    private void FitDefaultSizeToWorkArea()
    {
        try
        {
            var screen = Screens?.ScreenFromWindow(this) ?? Screens?.Primary;
            var work = screen?.WorkingArea;
            if (work is not { Width: > 0, Height: > 0 }) return;

            var fitted = FitToWorkArea(
                new Size(Width, Height),
                new Size(_xamlWidth, _xamlHeight),
                // WorkingArea is in PHYSICAL pixels; the window is sized in DIPs. DIP = physical / scale.
                new Size(work.Value.Width, work.Value.Height),
                screen!.Scaling,
                new Size(MinWidth, MinHeight));

            if (fitted.Width < Width) Width = fitted.Width;
            if (fitted.Height < Height) Height = fitted.Height;
        }
        catch
        {
            // No screen information (headless, or a platform that does not report a work area) — keep the
            // declared size. Fitting is an improvement, never a precondition.
        }
    }

    /// <summary>
    /// The whole decision behind <see cref="FitDefaultSizeToWorkArea"/>, as a pure function so it can be
    /// locked by tests. A headless test platform reports no screen work area, so the calling method returns
    /// early there and CANNOT demonstrate this logic — testing the effect through a real window would be a
    /// vacuous test that passes whether or not the guard exists.
    /// </summary>
    /// <param name="current">The window's current size.</param>
    /// <param name="xamlDefault">The size declared in XAML, captured in the constructor.</param>
    /// <param name="workArea">The screen work area, in PHYSICAL pixels.</param>
    /// <param name="scaling">The screen's DIP scale factor (physical pixels per DIP).</param>
    /// <param name="minimum">The window's declared <c>MinWidth</c>/<c>MinHeight</c>, in DIPs.</param>
    /// <returns>The size the window should take — never larger than <paramref name="current"/>.</returns>
    internal static Size FitToWorkArea(Size current, Size xamlDefault, Size workArea, double scaling, Size minimum)
    {
        // A caller picked its own size (every headless layout test does, at widths up to 1920) — never
        // second-guess it. Without this the whole measurement suite would silently be re-sized by whatever
        // screen the runner happens to have.
        if (current.Width != xamlDefault.Width || current.Height != xamlDefault.Height) return current;

        var scale = scaling > 0 ? scaling : 1.0;

        // Only ever SHRINK to fit, and never below the declared minimum — MinWidth/MinHeight stay the floor,
        // so a desktop smaller than the minimum still clamps up (and is out of support scope).
        return new Size(
            Math.Max(minimum.Width, Math.Min(current.Width, workArea.Width / scale)),
            Math.Max(minimum.Height, Math.Min(current.Height, workArea.Height / scale)));
    }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private MainWindowViewModel? _watchedVm;

    /// <summary>
    /// Subscribes to the shell's "F2 — set the date" request (WI-5 4c). The view's only job is to move the
    /// caret into the open entry screen's working-date box; parsing and canonical echo belong to the view model.
    /// </summary>
    private void HookWorkingDateFocus()
    {
        if (_watchedVm is not null)
        {
            _watchedVm.WorkingDateEditRequested -= OnWorkingDateEditRequested;
            _watchedVm.NamedFocusRequested -= OnNamedFocusRequested;
        }

        _watchedVm = Vm;
        if (_watchedVm is not null)
        {
            _watchedVm.WorkingDateEditRequested += OnWorkingDateEditRequested;
            _watchedVm.NamedFocusRequested += OnNamedFocusRequested;
        }
    }

    /// <summary>T2-187 / T2-188 (wave 15, track kb) — puts the caret in the visible, enabled control the shell named,
    /// on the Loaded pass (the inline panel that holds it has only just become visible).</summary>
    private void OnNamedFocusRequested(object? sender, string name)
        => Dispatcher.UIThread.Post(() =>
        {
            var target = this.GetVisualDescendants().OfType<Control>()
                .FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible && c.IsEffectivelyEnabled);
            if (target is null) return;
            target.Focus();
            if (target is TextBox box) box.SelectAll();
        }, DispatcherPriority.Loaded);

    private void OnWorkingDateEditRequested(object? sender, EventArgs e)
        // Defer to the next layout pass: F2 may have opened/switched the page, so the target box can still be
        // materialising when the request is raised.
        => Dispatcher.UIThread.Post(FocusWorkingDateBox, DispatcherPriority.Loaded);

    /// <summary>
    /// Focuses (and selects) the visible working-date TextBox of the open entry screen — the boxes tagged
    /// <c>Classes="working-date"</c> in the XAML. Selecting the text means the operator can simply type the new
    /// date over it, which is what F2 does in the reference product. No calendar is opened: the app has zero
    /// DatePicker controls by design and this keeps F2 keyboard-only.
    /// </summary>
    private void FocusWorkingDateBox()
    {
        foreach (var box in this.GetVisualDescendants().OfType<TextBox>())
        {
            if (!box.Classes.Contains("working-date")) continue;
            if (!box.IsEffectivelyVisible || !box.IsEffectivelyEnabled) continue;

            box.Focus();
            box.SelectAll();
            return;
        }
    }

    /// <summary>
    /// Keeps the newly-active (rightmost) cascade column in view: whenever a column is added/removed we
    /// scroll the horizontal cascade viewport to its far right so the focused column is never left
    /// clipped behind the viewport edge (macOS-Finder column-view behaviour).
    /// </summary>
    private void HookCascadeAutoScroll()
    {
        if (_watchedColumns is not null)
            _watchedColumns.CollectionChanged -= OnColumnsChanged;

        _watchedColumns = Vm?.Columns;
        if (_watchedColumns is not null)
            _watchedColumns.CollectionChanged += OnColumnsChanged;
    }

    private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        // Defer to the next layout pass so the new column has a measured width to scroll to, then move
        // the horizontal offset to the far right (the active column is always the rightmost).
        => Dispatcher.UIThread.Post(ScrollCascadeToActiveColumn, DispatcherPriority.Loaded);

    private void ScrollCascadeToActiveColumn()
    {
        var scroller = CascadeScroller;
        if (scroller is null) return;
        var maxX = System.Math.Max(0, scroller.Extent.Width - scroller.Viewport.Width);
        scroller.Offset = new Avalonia.Vector(maxX, scroller.Offset.Y);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var vm = Vm;
        if (vm is null) return;

        // Wave 20 qd review — a delete, F5, F10 or Ctrl+J rebuilds the chart's rows and can put the highlight on a row
        // off the pane, where the next Spacebar would tick a master nobody can see. Posted, so it runs after whatever
        // this key does and after the new rows have been laid out.
        if (vm.ChartOfAccounts is not null)
            Dispatcher.UIThread.Post(() => ScrollChartHighlightIntoView(vm), DispatcherPriority.Loaded);

        // ┌──────────────────────────────────────────────────────────────────────────────────────────────────┐
        // │ W2-14 (census 14.1) — GO TO (Alt+G), and the keys that belong to it while it is up.              │
        // └──────────────────────────────────────────────────────────────────────────────────────────────────┘
        // Grounding: help.tallysolutions.com's shortcut table — Alt+G, "To primarily open a report, and create
        // masters and vouchers in the flow of work". Alt+G was measured FREE before this arm was written (zero
        // `Key.G` hits anywhere in src/Apex.Desktop), so unlike the Insert-Voucher / Company-menu / More-Details
        // chords it needed no ruling and displaces nothing.
        //
        // This block sits at the VERY TOP of the chain deliberately, and in two halves:
        //   • Alt+G opens the overlay from ANYWHERE — that is the whole feature ("without having to move out of
        //     the screen you have already opened"), so it must not be filtered by any screen guard below.
        //   • While the overlay IS up it OWNS Up / Down / Enter / Escape. Without that, Down would arrow the
        //     cascade column hidden behind the overlay and Enter would drill it — the operator would be driving
        //     a menu they cannot see. Every other key (the letters they are typing) falls through to the search
        //     box, which is focused.
        if (e.Key == Key.G && e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            vm.ToggleGoTo();          // the identical door the button bar's "Alt+G · Go To" badge runs
            RestoreOverlayCaretAfterGoTo(vm);
            e.Handled = true;
            return;
        }

        if (vm.IsGoToOpen)
        {
            switch (e.Key)
            {
                case Key.Down: vm.GoTo!.MoveDown(); ScrollGoToSelectionIntoView(); e.Handled = true; return;
                case Key.Up: vm.GoTo!.MoveUp(); ScrollGoToSelectionIntoView(); e.Handled = true; return;
                case Key.Enter: vm.ActivateGoTo(); e.Handled = true; return;
                case Key.Escape: vm.CloseGoTo(); RestoreOverlayCaretAfterGoTo(vm); e.Handled = true; return;
            }
        }

        // Census 4.17 clause (1) — the CONVERT MEMORANDUM chooser owns Up / Down / Enter / Escape while it is up,
        // for Go To's reason above: without it Down would arrow the register hidden behind the overlay and Enter
        // would drill it. Every other key reaches the focused amount box. Sits AFTER the Go To block so an Alt+G
        // raised over the chooser owns the keys until it closes. The overlay and these keys are OURS (IV-428): the
        // vendor names no key for the conversion.
        if (vm.IsConvertMemorandumOpen && !vm.IsGoToOpen)
        {
            switch (e.Key)
            {
                // T2-189 F4 (wave 15, kc): the type list sits in a 260px ScrollViewer and its rows are never
                // focused (the caret stays in the amount box), so nothing brought the highlight into view — with 20
                // targets Down x30 left it at y=383 in a 260px viewport. Go To's twin fix, for Go To's reason.
                case Key.Down: vm.ConvertMemo!.MoveDown(); ScrollConvertMemoSelectionIntoView(); e.Handled = true; return;
                case Key.Up: vm.ConvertMemo!.MoveUp(); ScrollConvertMemoSelectionIntoView(); e.Handled = true; return;
                case Key.Enter: vm.ConfirmConvertMemorandumChoice(); e.Handled = true; return;
                case Key.Escape: vm.CloseConvertMemorandum(); e.Handled = true; return;
            }
        }

        // Census 4.17 (T2-198) — the COLUMNAR OPTIONS step owns the keyboard while it is up. Typing reaches its account
        // box; every other key stops here, so nothing acts on the register hidden behind it. Alt+F4 stays the
        // system's. The keys are OURS (IV-528): the vendor names the step and its options, not how it is driven.
        if (vm.IsColumnarOptionsOpen && !vm.IsGoToOpen)
        {
            OnColumnarOptionsKey(vm, e);
            return;
        }

        // WI-3: Ctrl+Enter on a master LIST row opens that master for ALTERATION. This must sit ahead of every
        // other Enter arm below — the plain-Enter drill immediately after ignores modifiers, and the
        // IsMasterAcceptScreen arm in the switch would otherwise raise "Accept Stock Item? (Y/N)" instead. The VM
        // returns false on any screen without a highlighted alterable row, so Ctrl+Enter is untouched elsewhere.
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.AlterHighlightedStockItemRow())
        {
            e.Handled = true;
            return;
        }

        // census 3.13 — THE SAME CHORD, THE SAME RULE, on the Stock Group master's existing-groups list. The
        // Stock Group master had no alteration route at all; a GST rung the rate walk reads at transaction time
        // and that an operator could set once and never correct is what made adding one part of the row.
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.AlterHighlightedStockGroupRow())
        {
            e.Handled = true;
            return;
        }

        // 7.16 — THE SAME CHORD, THE SAME RULE, on the payroll masters' existing-lists. ONE arm for every kind
        // that has the capability: the VM resolves which payroll master is open and returns false on every other
        // screen, so this is inert everywhere else and cannot diverge kind-by-kind (which is exactly how the
        // row's defect was shaped — a capability missing across all eight master kinds rather than eight
        // separate oversights). NOTE: four of the eight kinds are wired today; this arm is one arm for however
        // many the VM resolves, not a claim that all eight are done. See MainWindowViewModel.PayrollMasterScreen.
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.AlterHighlightedPayrollMasterRow())
        {
            e.Handled = true;
            return;
        }

        // W2-03 (census 2.4) — THE SAME CHORD, THE SAME RULE, on the Voucher Type master's existing-list. Its own
        // arm because ForAlter is a static factory per master type; every other verb on that list (arrows, Alt+D,
        // refresh) is genuinely shared through IMasterListScreen rather than duplicated.
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.AlterHighlightedVoucherTypeRow())
        {
            e.Handled = true;
            return;
        }

        // W29 U1 (census 2.7, 2.8, 3.2, 3.5, 3.7) — THE SAME CHORD, THE SAME RULE, on the Godown, Unit, Stock
        // Category, Cost Category and Cost Centre masters' existing-lists. ONE arm for all five: the VM resolves
        // which of them is open and returns false on every other screen, so this is inert everywhere else.
        //
        // W33 C3 adds the PRICE LEVEL (census 3.10) and the CURRENCY (census 2.11) to that same switch — SEVEN
        // screens now, through this one unchanged line, which is the point of resolving by VM rather than by key
        // handler. The currency case is also the one that can return true WITHOUT opening a screen: the base
        // currency is refused with a notice naming Alter Company, so the chord is consumed rather than falling
        // through to an arm below and acting on whatever page sits underneath.
        //
        // 🔴 ORDER IS LOAD-BEARING AND IT IS BELOW THE STOCK-GROUP ARM ON PURPOSE. Census 3.13 already wired
        // Ctrl+Enter on Screen.StockGroupMaster, so that screen is handled by the arm at the top of this block and
        // AlterHighlightedMasterListRow deliberately has no case for it. Two arms racing for one screen is exactly
        // how a master silently ends up gated differently from its siblings, so the absence is documented on the
        // VM method rather than left for a reader to rediscover.
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.AlterHighlightedMasterListRow())
        {
            e.Handled = true;
            return;
        }

        // ┌──────────────────────────────────────────────────────────────────────────────────────────────────┐
        // │ Ctrl+Enter OPENS THE HIGHLIGHTED POSTED VOUCHER FOR ALTERATION. (Phase 10.11 S5d / VL-1.)        │
        // └──────────────────────────────────────────────────────────────────────────────────────────────────┘
        // WHAT THIS CLOSES. `VoucherEntryViewModel.ForAlter` shipped with ZERO production callers — every caller
        // lived in tests/Apex.Desktop.Tests — so no operator could reach voucher alteration by any sequence of
        // keys. That is the SAME defect `StockItemAlterReachabilityTests` was written for one file away, and it
        // shipped a second time in a codebase that already contained the test proving the shape. The standing
        // lock against a third is `ViewModelAlterEntryPointReachabilityTests`, which derives its set rather than
        // listing it.
        //
        // FIDELITY (R7) — TWO RECORDS, KEPT APART because conflating them is the defect lenses caught on S3 AND
        // S5a. (A) The chord is a DELIBERATE WIDENING OF AN ATTESTED BEHAVIOUR: the corpus gives Ctrl+Enter as
        // "To alter a master during voucher entry or from drilldown of a report" (Book PDF p.436 [printed p.432],
        // `-raw`) — an alteration key, from a drill-down, for a MASTER; we widen it to a VOUCHER from the same
        // place. (B) NOT using plain Enter is a DELIBERATE DIVERGENCE FROM AN ATTESTED BEHAVIOUR: the corpus
        // reaches voucher alteration with plain Enter on a register row ("Select Month & Show/Edit Entry", Book
        // PDF pp.32, 34, 37, 42, 47, 49, 64, 71) and has no separate read-only voucher screen — we keep plain
        // Enter for the read-only VoucherDetail column, USER DECISION 1 / VL-1. Neither is corpus silence.
        // 🔴 Ctrl+B STAYS RESERVED AND UNBOUND. Nothing here claims it.
        //
        // ORDER IS LOAD-BEARING, in both directions:
        //   • BELOW the stock-item arm above, which owns Ctrl+Enter on Screen.StockItemMaster and returns false
        //     everywhere else. The two surfaces are disjoint, so the order is a reading convenience — but it also
        //     means master alteration keeps the chord it already had if a screen ever carries both.
        //   • ABOVE the `vm.DrillSelectedRow()` arm immediately below, and THAT is a real behaviour change: that
        //     arm tests `e.Key == Key.Enter` with NO modifier test at all, so before this block Ctrl+Enter on a
        //     Day-Book row DRILLED, identically to plain Enter. Plain Enter still drills — the read-only column
        //     is USER DECISION 1's half — and Ctrl+Enter now alters.
        //
        // EVERY GUARD, inherited from the S3/S4 reviews rather than re-derived:
        //   • `vm.IsVoucherAlterTargetPage` — the live report page, the register drill, the voucher-detail
        //     column: EXACTLY the three voucher arms of `IsDeleteTargetPage`, so Alt+D and Ctrl+Enter can never
        //     disagree about which voucher the highlight means. It uses `IsLiveReportPage`, NOT
        //     `IsReportContext`: the latter is deliberately TRUE while an F12 config, an Alt+F12 sort/filter, an
        //     Alt+A picker, an Alt+K saved-views panel or a Print Preview column is stacked over the report with
        //     the row still highlighted behind it. S3 measured that hole on five screens; it is not re-opened.
        //     🔴 HONESTLY LABELLED, because the mutation was run and it did NOT say what this comment first
        //     claimed: swapping this clause for `vm.IsReportContext` does NOT let a stacked column alter the row
        //     behind it — `RequestAlterHighlightedVoucher`'s own `CurrentScreen` switch has no `ReportConfig`
        //     arm and refuses it a second time. For THAT case the two guards are redundant and the view model is
        //     what decides. This clause is still load-bearing, measurably, in the other direction: under that
        //     same mutation the register drill and the voucher-detail column stop working entirely (both are
        //     excluded from `IsReportContext` by construction), so the chord loses two of its three surfaces.
        //     Read it as the readable statement of scope plus a cheap pre-filter — not as the thing standing
        //     between an operator and S3's hole.
        //   • `e.KeyModifiers == KeyModifiers.Control` — an EXACT match, not `HasFlag`. Ctrl+Alt+Enter,
        //     Ctrl+Shift+Enter and Ctrl+Win+Enter are different chords. Same doctrine as the Alt+X and Alt+D arms
        //     below and the bare-letter quick-jumps far beneath them. (The stock-item arm above keeps its own
        //     `HasFlag` spelling; tightening it is not this slice's change to make.)
        //   • `!IsTyping(e)` / `!IsPickerOpen(e)` — DEFENCE IN DEPTH, and labelled honestly. The three surfaces
        //     this arm is scoped to carry no TextBox that takes focus today, and the report page's three
        //     ComboBoxes are invisible on the report kinds that have voucher rows — so on the surfaces reachable
        //     at this commit neither clause can change the outcome, and neither is independently pinnable. They
        //     are kept, not deleted, for the same reason the Alt+X pair is: this arm puts a POSTED voucher into
        //     an editable form, and the report page is one inline filter box away from making them load-bearing.
        //     Do NOT write a test claiming to pin them — it would be pinning the screen gate.
        // The view model does the REST of the gating (a row must be highlighted, it must resolve to a real
        // voucher, no confirmation may already be up, and `ForAlter`'s eligibility predicate must accept the
        // shape — 13 of 33 enumerated shapes REFUSE, and the refusal is shown on the notice bar, never swallowed).
        //
        // 🔴 `e.Handled` IS NOT UNCONDITIONAL HERE, and that is the one place this arm deliberately departs from
        // Alt+X and Alt+D. Its outcome is three-valued (see `VoucherAlterationRequest`):
        //   • Opened / Refused → CONSUMED. A refusal is terminal because the sentence has just been written to
        //     the notice bar and `OnCurrentScreenChanged` clears that bar on any change of screen — falling
        //     through to the drill below would open the voucher-detail column and wipe the explanation on the way
        //     past, which is exactly the "invisible failed operation" defect S3's review found, by another route.
        //   • NoVoucherHere → NOT consumed, so the keystroke continues to `DrillSelectedRow` below. That arm
        //     tests `e.Key == Key.Enter` with no modifier test, so Ctrl+Enter on a Trial Balance ledger row (or
        //     any header/total row) drills TODAY; swallowing it would take a working behaviour away in exchange
        //     for a dead key.
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control
            && vm.IsVoucherAlterTargetPage && !IsTyping(e) && !IsPickerOpen(e)
            && vm.RequestAlterHighlightedVoucher() is not VoucherAlterationRequest.NoVoucherHere)
        {
            e.Handled = true;
            return;
        }

        // ┌──────────────────────────────────────────────────────────────────────────────────────────────────┐
        // │ W2-15 (census row 5.4) — Alt+2 DUPLICATES the highlighted posted voucher.                        │
        // └──────────────────────────────────────────────────────────────────────────────────────────────────┘
        // FIDELITY (R7; RULING 14 — the tally/ corpus is gone, so this is grounded on the vendor's own help).
        // help.tallysolutions.com/day-book-tally/ names the Day-Book verb and its chord verbatim: "Press Alt+2
        // (Duplicate Vch)". This is a FREE ADDITION, not a re-assignment: `Key.D2` — indeed every `Key.D<digit>`
        // — had ZERO hits anywhere in src/ before this line, so nothing in the open U-6 chord ruling is disturbed
        // and no existing binding is displaced.
        //
        // 🔴 ITS SIBLING IS NOT BUILT, and that is stated here rather than left as a gap for someone to "fix".
        // The vendor's Insert Voucher ("Select the entry above which you want to insert the transaction, press
        // Alt+I (Insert Vch)") is NOT bound, for two independent reasons: Alt+I is already spent on the POS
        // tender-mode toggle further down this file, and the only behaviour that distinguishes Insert from the
        // shipped Alt+A "Add voucher in a report" — which already seeds the new voucher with the highlighted
        // row's date — is that inserting between two vouchers renumbers every later voucher of that type. That
        // rewrites document numbers on already-issued documents, which is precisely what the IRN and challan
        // freezes in `VoucherAlterationEligibility` exist to prevent. It needs a user ruling, not a keystroke.
        //
        // SCOPE, ORDER AND CONSUMPTION are the Ctrl+Enter arm's, deliberately and for its reasons:
        //   • `vm.IsVoucherAlterTargetPage` — the SAME three surfaces (live report page, register drill,
        //     voucher-detail column), so Duplicate and Alter can never disagree about which document the
        //     highlight means. `RequestDuplicateHighlightedVoucher`'s own `CurrentScreen` switch is the thing
        //     that actually decides, exactly as it is for Ctrl+Enter.
        //   • `e.KeyModifiers == KeyModifiers.Alt` — an EXACT match, not `HasFlag`: Ctrl+Alt+2 and Alt+Shift+2
        //     are different chords, and on several layouts Alt+Shift+2 is the at-sign. (Spelled out rather than
        //     quoted: CompanyCaptureReachTests.BlankComments scans this file for a verbatim-string opener, and a
        //     quoted at-sign directly after a double quote reads as exactly that.)
        //   • `!IsTyping(e)` / `!IsPickerOpen(e)` — defence in depth, labelled as honestly as the arm above
        //     labels its own: on the three surfaces reachable at this commit neither clause can change the
        //     outcome, and neither is independently pinnable. Do not write a test claiming to pin them.
        //   • `e.Handled` is NOT unconditional, for the identical three-valued reason: Opened/Refused are
        //     consumed (a refusal has just been written to the notice bar, which `OnCurrentScreenChanged` would
        //     wipe), NoVoucherHere is not (nothing was chosen, so nothing is claimed).
        // Placed ABOVE the bare-`Key.D2` region of the file — there is none — and above the Alt-letter block far
        // below, which switches on letters only and would never see a digit.
        if (e.Key == Key.D2 && e.KeyModifiers == KeyModifiers.Alt
            && vm.IsVoucherAlterTargetPage && !IsTyping(e) && !IsPickerOpen(e)
            && vm.RequestDuplicateHighlightedVoucher() is not VoucherAlterationRequest.NoVoucherHere)
        {
            e.Handled = true;
            return;
        }

        // RQ-7 keyboard drill (defect-1): Enter must drill the highlighted drillable report/drill row BEFORE
        // the Window's generic Enter handling (which drives cascade navigation via ActivateSelected) consumes
        // it. This tunnel handler is on the Window, so it fires ahead of the report ListBox's own bubble
        // KeyDown; the VM drills the ACTIVE pane's two-way-bound SelectedRow (focus-independent). A no-op on a
        // non-drillable row / non-report screen, so Enter stays a safe no-op there. Double-click still drills.
        if (e.Key == Key.Enter && vm.DrillSelectedRow())
        {
            e.Handled = true;
            return;
        }

        // 🔴 CENSUS 12.5 — Ctrl+A INSIDE THE PRINTER COLUMN'S "Number of copies" BOX IS SELECT ALL, NOT SPOOL.
        //
        // The Ctrl+A block below carries no `IsTyping` guard at all, and on every screen it already shipped for
        // that is deliberate (Ctrl+A accepts a voucher from inside its own fields — that is the accept chord's
        // whole point). The Printer column is the one arm where it is wrong: Ctrl+A is the universal Select All
        // of the text box the caret is in, the copies box is the only field on the column, and the action the
        // unguarded arm fires puts INK ON PAPER. There is no undo for a spooled job.
        //
        // Scoped to `Screen.Printer` on purpose, and returning WITHOUT setting `e.Handled`, so the TextBox
        // receives the keystroke and does its ordinary Select All. Widening the guard to the whole block would
        // silently change the accept chord on ~157 screens that have relied on it since Phase 1.
        if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.Printer && IsTyping(e))
        {
            return;
        }

        // Census 3.9 — Ctrl+C (Copy BoM) on the Stock Item Components (BOM) screen. Vendor, verbatim: "In the Stock
        // Item Components (BOM) screen, press Ctrl+C (Copy BoM)." (help.tallysolutions.com/tally-prime/
        // inventory-in-manufacturing/manage-inventory-in-manufacturing-tally/, opened BY CONTENT 2026-10-29).
        // 🔴 MEASURED FREE BEFORE IT WAS TAKEN: every other `Key.C` arm in this handler carries Alt or is an EXACT
        // bare-C match, and ShellChordTable holds no C chord, so nothing is shadowed. Matched EXACTLY (== Control) so
        // Ctrl+Alt+C / Ctrl+Shift+C keep falling through. It fires from inside the screen's text boxes too, which
        // takes the clipboard copy of a typed value on THIS screen only (IV-265); !IsPickerOpen leaves an open
        // dropdown alone.
        if (e.Key == Key.C && e.KeyModifiers == KeyModifiers.Control
            && vm.CurrentScreen == Screen.BomMaster && !IsPickerOpen(e))
        {
            vm.OpenCopyBom();
            e.Handled = true;
            return;
        }

        // Ctrl+A saves/accepts (accept shortcut) — apply the F12 report config, else create company /
        // accept voucher / create ledger.
        if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (vm.CurrentScreen == Screen.ReportConfig)
                vm.ApplyReportConfig();
            // W2-13a: Ctrl+A on the Ctrl+B panel applies the Scale Factor and pops back to the re-scaled report.
            else if (vm.CurrentScreen == Screen.BasisOfValues)
                vm.ApplyBasisOfValues();
            // Census 11.13 (IV-305): Ctrl+A on the F6 ageing criteria accepts them, as Enter does.
            else if (vm.CurrentScreen == Screen.AgeingCriteria)
                vm.ApplyAgeingCriteria();
            // Census 2.13: Ctrl+A on the Ctrl+J panel applies the chosen view and pops back to the filtered tree.
            else if (vm.CurrentScreen == Screen.ExceptionReports)
                vm.ApplyExceptionReports();
            else if (vm.CurrentScreen == Screen.ChartPeriod)
                vm.ApplyChartPeriod();
            else if (vm.CurrentScreen == Screen.ReportSortFilter)
                vm.ApplyReportSortFilter();
            else if (vm.CurrentScreen == Screen.AddComparisonColumn)
                vm.ApplyAddComparisonColumn();
            else if (vm.CurrentScreen == Screen.AutoColumns)
                vm.ApplyAutoColumns();
            else if (vm.CurrentScreen == Screen.SaveView)
                vm.ApplySaveView();
            // 🔴 TakeSavedViewsRow, NOT OpenSelectedSavedView. The Saved-Views panel is reached by TWO Ctrl+H
            // rows — "Saved Views" and "Delete Saved Views" — so the accept chord has to mean what the row the
            // operator chose means. Before this, Ctrl+A always OPENED, bare Enter had no case at all in
            // ActivateSelected, and Delete's only door in the whole product was a mouse Click handler
            // (OnDeleteSavedViewClick) — so the Delete row led to a verb no keyboard could reach. Both chords
            // now route here. See MainWindowViewModel.TakeSavedViewsRow for the vendor's two-press confirm.
            else if (vm.CurrentScreen == Screen.SavedViews)
                vm.TakeSavedViewsRow();
            // Ctrl+G "Switch To" (census 14.2): Ctrl+A is the accept every other column in this shell
            // advertises, so the panel answers it as well as Enter. Without this arm Ctrl+A on the panel would
            // fall through to the voucher/company accept below and act on whatever page happens to be sitting
            // underneath — a keystroke landing on the wrong screen.
            else if (vm.CurrentScreen == Screen.SwitchTo)
                vm.TakeSwitchToDestination();
            // Ctrl+I "More Details" (census 14.4): same reasoning as Switch To directly above — without this
            // arm, Ctrl+A on the panel would fall through to the VOUCHER ACCEPT below and post the very
            // voucher the operator was still adding a field to.
            else if (vm.CurrentScreen == Screen.MoreDetails)
                vm.TakeMoreDetailsRow();
            // Census 1.8 — Ctrl+A on the F1 (Help) > Settings page APPLIES the settings. Same reasoning as the
            // Switch To and More Details arms above: without it Ctrl+A would fall through to the voucher/company
            // accept below and act on whatever page the settings column was opened over.
            else if (vm.CurrentScreen == Screen.AppSettings)
                vm.ApplyAppSettings();
            else if (vm.CurrentScreen == Screen.PrintConfig)
                vm.ApplyPrintConfig();
            else if (vm.CurrentScreen == Screen.Export)
                vm.ApplyExport();
            else if (vm.CurrentScreen == Screen.ExportData)
                vm.ApplyExportData();
            else if (vm.CurrentScreen == Screen.ImportData)
                vm.ApplyImport();
            // Data -> Backup / Restore (the R-7 carve-out). On the Restore panel Ctrl+A is the DESTRUCTIVE step,
            // and the VM refuses it unless the archive has been examined AND the confirmation is ticked (NFR-8).
            else if (vm.CurrentScreen == Screen.BackupCompany)
                vm.ApplyBackup();
            else if (vm.CurrentScreen == Screen.RestoreCompany)
                vm.ApplyRestore();
            // Data -> Split (census row 16.5). Verify writes nothing; Split writes NEW company files and never
            // the source, so Ctrl+A is safe on both — the destructive-confirmation shape the Restore panel needs
            // has nothing to guard here.
            else if (vm.CurrentScreen == Screen.VerifyData)
                vm.ApplyVerifyData();
            else if (vm.CurrentScreen == Screen.SplitCompany)
                vm.ApplySplitCompany();
            // Census 12.5 — on the Printer column Ctrl+A SPOOLS the job. Fire-and-forget: the panel reports the
            // outcome on its own status line, and blocking the UI thread on a spooler would freeze the shell.
            else if (vm.CurrentScreen == Screen.Printer)
                _ = vm.PrintCurrentJobAsync();
            else if (vm.CurrentScreen == Screen.PrintPreview)
                SavePrintPreviewToDocuments(vm);
            // W2-32 (census 12.6): Ctrl+A on the Multi-Account Printing panel PRINTS the selected accounts —
            // the same accept-shortcut every other panel in this switch uses for its own primary action.
            else if (vm.CurrentScreen == Screen.MultiAccountPrint)
                vm.PrintMultiAccountJob();
            // Census 12.6 (multi-voucher half): Ctrl+A on the Multi-Voucher Printing panel prints the chosen
            // RANGE of vouchers — the same accept-shortcut every other panel in this switch uses.
            else if (vm.CurrentScreen == Screen.MultiVoucherPrint)
                vm.PrintMultiVoucherJob();
            // Census 12.7's export arm: Ctrl+A on the multi-account Export column WRITES the files. It needs
            // its own arm because ApplyExport() above dereferences ExportPanel, which is null on this screen -
            // sharing Screen.Export would have made Ctrl+A a silent no-op here.
            else if (vm.CurrentScreen == Screen.MultiAccountExport)
                vm.ApplyMultiAccountExport();
            else if (vm.CurrentScreen == Screen.EmailCompose)
                SaveEmailToDocuments(vm);
            // Ctrl+A on the WhatsApp share column writes the document — step ONE of the two-step share. Alt+O
            // (step two) refuses until this has succeeded, so the file the message names always exists.
            else if (vm.CurrentScreen == Screen.WhatsAppShare)
                SaveWhatsAppDocumentToDocuments(vm);
            else if (vm.CurrentScreen == Screen.SmtpSettings)
                vm.SaveSmtpSettings();
            // Census 16.2 — Ctrl+A on either Security Control screen persists the company, the same accelerator
            // both screens advertise on their Save buttons. No dead shortcut.
            else if (vm.CurrentScreen == Screen.SecurityUsers)
                vm.SaveSecurityUsers();
            else if (vm.CurrentScreen == Screen.PasswordPolicy)
                vm.SavePasswordPolicy();
            // 🔴 Census 16.1 — Ctrl+A on the Data Vault sets or changes the passphrase, and on the passphrase
            // prompt it OPENS the vaulted company. Same accelerator, same meaning as everywhere else on this
            // list: "accept what is on this screen". Both are advertised on the screens' own buttons.
            else if (vm.CurrentScreen == Screen.DataVault)
                vm.ApplyDataVault();
            else if (vm.CurrentScreen == Screen.CompanyUnlock)
                vm.UnlockCompany();
            // Phase 7 slice 7: Ctrl+A on a TDS/TCS certificate / control-chart page EXPORTS the deterministic,
            // de-branded PDF (the accelerator every one of those pages advertises) — no dead shortcut.
            else if (vm.CurrentScreen == Screen.Form16A)
                vm.Form16A?.ExportPdf();
            else if (vm.CurrentScreen == Screen.Form27D)
                vm.Form27D?.ExportPdf();
            else if (vm.CurrentScreen == Screen.Form27A)
                vm.Form27A?.ExportPdf();
            else
            {
                var fromCopyBom = vm.CurrentScreen == Screen.CopyBomDetails;
                vm.ActivateSelected();
                AfterCopyBomApplied(vm, fromCopyBom);
            }
            e.Handled = true;
            return;
        }

        // WI-11 — the "Accept? (Y/N)" confirmation. ORDER IS LOAD-BEARING, in both directions:
        //   • It sits AFTER the Ctrl+A arm above, so the accept-as-is shortcut still reaches its own handler and
        //     saves WITHOUT the prompt (the ~40 Ctrl+A screens are untouched, and Ctrl+A while the prompt happens
        //     to be up simply accepts, as the reference product does).
        //   • It sits BEFORE the bare-Y (Gateway → Export Data), Alt+Y (Data → Backup / Restore, :633) and
        //     Alt+N (Auto Columns) arms further down, and it CONSUMES all four shapes while the confirmation
        //     is up: bare Y/N answer it, Alt+Y/Alt+N are inert (see the S1 block below). Nothing reaches a
        //     backup panel, an Export-Data panel or an Auto-Columns chooser over a live confirmation.
        // The whole arm is SCOPED to vm.IsAcceptPromptOpen, which is false everywhere else — so Y and N keep
        // their existing meanings across the rest of the app.
        //
        // V8 — USER DECISION: the !IsPickerOpen(e) guard fixes the stray-Y-saves bug. With the accept prompt AND
        // a dropdown BOTH open, a bare Y used to reach ConfirmMasterAccept here and SAVE the master (measured:
        // promptOpen=True dropdownOpen=True, ledgers 38 -> 39) — a Y the operator meant as type-ahead into the
        // dropdown silently committed the ledger. This arm now YIELDS while a dropdown is open, so Y/N/Escape
        // reach the dropdown, not the confirm. The same guard is on the navigation Escape arm below, so with
        // both open the FIRST Escape closes the DROPDOWN (both arms yield; the ComboBox closes itself) and only a
        // SECOND Escape — no dropdown left — reaches DismissMasterAccept. The prompt is never stranded: once the
        // dropdown closes, IsPickerOpen is false and Y/N/Escape answer the prompt again exactly as before
        // (Y_with_prompt_and_dropdown_open_does_not_save_but_saves_once_the_dropdown_closes,
        // Escape_with_prompt_and_dropdown_open_closes_dropdown_first_then_dismisses_the_prompt).
        //
        // S1 (Phase 10.11) — THE SECOND MODIFIER HOLE, and the more dangerous of the two. This arm excluded
        // Control but not Alt, so with the prompt up a stray Alt+Y — the Data / Backup-Restore accelerator,
        // live on every screen a company is open on (its arm is further down this chain, so this one won) —
        // reached ConfirmMasterAccept and SAVED the master. Measured: prompt open on Ledger Creation, Alt+Y,
        // and "Bharat Motors" was in company.Ledgers. The operator asked for a menu and silently committed a
        // record. It matters far beyond WI-11: this one prompt is the confirmation channel a later slice in
        // this phase hangs DELETE on, so the same hole would have let Alt+Y confirm a deletion nobody answered.
        //
        // SCOPE — exactly Y and N, exactly Alt, and CONSUMED RATHER THAN YIELDED. Alt+Y/Alt+N must not answer
        // the confirmation; they must also not be handed onward, and the difference is the whole review fix.
        //
        // WHY NOT YIELD (measured, and the first cut of this slice got it wrong). Narrowing with
        // `case Key.Y when !altHeld` made Alt+Y fall through to its owner at :633 →
        // ShowDataMenu → SelectRootItem → TrimColumnsAfter(0) → OpenSubmenuColumn → ClearSubScreens, which
        // NULLS LedgerMaster/StockItemMaster/VoucherEntry. So the fix stopped the unconfirmed SAVE and bought
        // an unconfirmed DESTROY in its place: prompt up on Ledger Creation, Alt+Y, and the ledger was indeed
        // not created — but the typed name, the chosen group and the opening balance were gone, with the
        // operator dumped on Backup / Restore and no message. Worse under Alt+C create-on-the-fly, where the
        // create column sits OVER a live voucher: TrimColumnsAfter(0) takes the VOUCHER column too, so a
        // half-keyed invoice dies to a menu chord. That is the D2 work-loss class this arm already exempts
        // Escape for — the reasoning was applied to Escape and, first time round, not to Y.
        //
        // So while a confirmation is up the prompt is MODAL against Alt+letter chords: Alt+Y and Alt+N change
        // nothing at all and leave the question on screen. Two presses, exactly the doctrine already settled
        // for Escape — answer N/Esc, then press Alt+Y. Nothing is saved, nothing is discarded, and the
        // outcome no longer depends on where the caret happens to be (the :633 owner requires !IsTyping(e),
        // so a yield gave one answer with focus in the Name box and another with focus anywhere else).
        // The prompt is never stranded: it is answerable immediately, and any real navigation resets it via
        // OnCurrentScreenChanged → ResetMasterAcceptPrompt.
        //
        // ESCAPE IS DELIBERATELY NOT NARROWED. It is not a letter and owns no Alt accelerator, and the arm it
        // would fall through to is `case Key.Escape when !IsPickerOpen(e)` → Back(), which POPS the column and
        // discards the half-typed master — the same D2 work-loss class. Alt+Escape therefore still ANSWERS
        // the prompt (dismiss, master intact), and a test pins that.
        if (vm.IsAcceptPromptOpen && !e.KeyModifiers.HasFlag(KeyModifiers.Control) && !IsPickerOpen(e))
        {
            var altHeld = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            switch (e.Key)
            {
                // Alt+Y / Alt+N: consumed and INERT. Guarded cases must precede their unguarded twins below.
                case Key.Y when altHeld:
                case Key.N when altHeld: e.Handled = true; return;
                case Key.Y: vm.ConfirmMasterAccept(); e.Handled = true; return;
                case Key.N: vm.DismissMasterAccept(); e.Handled = true; return;
                case Key.Escape: vm.DismissMasterAccept(); e.Handled = true; return;
            }
        }

        // ============================================================ THE SHELL CHORD TABLE
        //
        // ShellChordTable is consulted ONCE, here, and nothing already in the chain below moves. The position
        // is chosen, not convenient:
        //   • AFTER the master-accept prompt, so a pending "accept this master?" question still owns the
        //     keyboard — the D2 work-loss class that arm exists for is untouched.
        //   • BEFORE the ~55 legacy arms, so the table is where a chord is DECIDED rather than one more
        //     candidate among them, which is the property that makes re-pointing a chord a one-line edit.
        //
        // 🔴 It is safe for exactly these chords because of what they are NOT. The two guards the chain relies
        // on above the legacy arms are this accept prompt (already answered) and the open-dropdown guard
        // (IsPickerOpen), which protects Up / Down / Enter / Left / Escape. Every chord in the table is a
        // MODIFIER chord on a letter or an F-key, so none of those five, and none competes with type-ahead or
        // with a focused TextBox.
        //
        // 🔴 Modifiers are matched EXACTLY (== in ShellChordTable.Match), never with HasFlag. That is what
        // makes claiming Alt+F3 and Ctrl+F3 a NARROWING rather than a theft: bare F3 does not match either
        // entry and still falls through to `case Key.F3:` in the trailing switch, where it always went. Before
        // this table those two chords had no arm of their own anywhere — no F3 case exists in the Control block
        // or the Alt block — so they fell into that unguarded bare-F3 arm and silently fired the button bar's
        // F3 action. Nothing documented that alias; it was an accident, and this is where it ends.
        if (ShellChordTable.Match(vm, e.Key, e.KeyModifiers) is { } chord)
        {
            chord.Fire(vm);
            e.Handled = true;
            return;
        }

        // ------------------------------------------------------------ Ctrl+G "Switch To" panel (census 14.2)
        //
        // The panel OWNS the keyboard while it is up, and that is the feature: a bare letter TYPES INTO ITS
        // PREFIX FILTER instead of activating a menu hotkey or jumping a type-ahead cursor. Placed immediately
        // after the table and before every bare-letter arm below, because those arms would otherwise eat the
        // very characters the operator is filtering with.
        //
        // 🔴 `!vm.IsGoToOpen` IS NOT BELT-AND-BRACES. Go To is a floating overlay drawn OVER this column, and its
        // own arm at the top of this chain owns only Up/Down/Enter/Escape — every printable character falls
        // through to here. Without this clause, a Go To raised over an open Switch To column swallowed the
        // operator's typing into the list they could not see, leaving the search box they were looking at empty.
        // The other direction (Ctrl+G with Go To up) is closed in the view model, which dismisses Go To rather
        // than opening underneath it — see MainWindowViewModel.OpenSwitchTo.
        if (vm.CurrentScreen == Screen.SwitchTo && vm.SwitchTo is not null && !vm.IsGoToOpen)
        {
            switch (e.Key)
            {
                // The scroll calls are the keyboard-first contract, not decoration: ~99 destinations at 26px
                // overflow the column many times over and these rows are never focused, so the viewport does not
                // follow the cursor by itself. Go To's arm carries the identical call for the identical reason.
                case Key.Down: vm.SwitchToMoveDown(); ScrollSwitchToSelectionIntoView(); e.Handled = true; return;
                case Key.Up: vm.SwitchToMoveUp(); ScrollSwitchToSelectionIntoView(); e.Handled = true; return;
                case Key.Enter: vm.TakeSwitchToDestination(); e.Handled = true; return;
                case Key.Back: vm.SwitchToBackspace(); PostScrollSwitchToSelectionIntoView(); e.Handled = true; return;
            }

            // Escape is deliberately NOT handled here: it falls through to `case Key.Escape` → vm.Back(), which
            // pops the column and clears the panel. One way out, the same one every other column has.
            //
            // The printable character comes from e.KeySymbol rather than being reconstructed from e.Key, so the
            // filter is fed what the operator's own keyboard layout produced. e.Key would give "Key.Z" on a
            // French AZERTY 'w' and would need a hand-written map of every layout to fix — the kind of
            // platform assumption this project keeps catching on CI.
            if (e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift
                && e.KeySymbol is { Length: 1 } symbol && !char.IsControl(symbol[0]))
            {
                vm.SwitchToType(symbol[0]);
                PostScrollSwitchToSelectionIntoView();
                e.Handled = true;
                return;
            }
        }

        // ── More Details (Ctrl+I, census 14.4) — the open panel owns Up / Down / Enter ────────────────────
        // Placed beside Switch To because it is the same column shape, but it owns FAR less of the keyboard:
        // there is no prefix filter here, so printable characters are deliberately NOT claimed and fall
        // through to the arms below exactly as they do with no panel open.
        //
        // 🔴 THIS BLOCK MUST STAY ABOVE THE VOUCHER-ENTRY ARMS, and that is a correctness constraint rather
        // than a tidiness one: the voucher this panel is drawn over is STILL BOUND underneath (its column
        // survives in Columns, which is what lets Escape return to it intact). An un-claimed Enter would
        // therefore reach the live entry screen and act on the voucher the operator is only inspecting.
        //
        // Escape is deliberately NOT handled here: it falls through to `case Key.Escape` -> vm.Back(), which
        // pops the column, clears the panel and re-binds the voucher beneath. One way out, the same one every
        // other column in this shell has.
        if (vm.CurrentScreen == Screen.MoreDetails && vm.MoreDetails is not null && !vm.IsGoToOpen)
        {
            switch (e.Key)
            {
                case Key.Down: vm.MoreDetailsMoveDown(); e.Handled = true; return;
                case Key.Up: vm.MoreDetailsMoveUp(); e.Handled = true; return;
                case Key.Enter: vm.TakeMoreDetailsRow(); e.Handled = true; return;
            }
        }

        // ── F6 ageing criteria (census 11.13 / 11.9, T2-24; IV-305) — Enter accepts ─────────────────────────────
        // Vendor (help.tallysolutions.com/tally-prime/analysis-verification/outstandings-tally/, by content
        // 2026-11-02): "Specify the required ageing criteria and press Enter." Bare Enter only, from any box on the
        // panel; Tab walks the From / To boxes; Ctrl+A accepts too (the arm further down, the house panel chord).
        // Escape is deliberately NOT handled here: it falls through to `case Key.Escape` -> vm.Back(), which pops the
        // column and leaves the basis and windows as they were.
        if (vm.CurrentScreen == Screen.AgeingCriteria && vm.AgeingCriteria is not null && !vm.IsGoToOpen
            && e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            vm.ApplyAgeingCriteria();
            e.Handled = true;
            return;
        }

        // Ctrl+R opens the GST Rate Setup (dated GST 2.0 rate + cess bulk maintenance; Phase 9 slice 1) — the
        // advertised accelerator for that screen. Scoped to a GST-enabled company so it never fires otherwise.
        if (e.Key == Key.R && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && vm.Company is { GstEnabled: true })
        {
            vm.ShowGstRateSetup();
            e.Handled = true;
            return;
        }

        // Reorder Levels master (RQ-53): Alt+S toggles the reorder level Simple⇄Advanced; Alt+V toggles the
        // minimum-order-qty Simple⇄Advanced. Scoped to that screen so they never collide elsewhere.
        if (vm.CurrentScreen == Screen.ReorderLevelsMaster && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (e.Key == Key.S) { vm.ReorderLevels?.ToggleReorderAdvanced(); e.Handled = true; return; }
            if (e.Key == Key.V) { vm.ReorderLevels?.ToggleMinQtyAdvanced(); e.Handled = true; return; }
        }

        // ┌──────────────────────────────────────────────────────────────────────────────────────────────────┐
        // │ Alt+X IS VOUCHER CANCELLATION — it is NOT "abandon the screen I am on". (Phase 10.11 S3 / VL-3.)  │
        // └──────────────────────────────────────────────────────────────────────────────────────────────────┘
        // WHAT STOOD HERE BEFORE, and why it went. An arm bound Alt+X app-wide to `vm.CancelVoucher()` — the
        // ABANDON-THE-ENTRY-SCREEN verb (now `vm.AbandonEntry()`), which discards a half-keyed voucher or master
        // and pops its column. Two things were wrong with it:
        //   • It squatted the accelerator the reference product spends on CANCELLING A POSTED VOUCHER, so the one
        //     key an operator would reach for to cancel a posted entry instead threw away whatever was on screen.
        //   • It was UNDER-GUARDED: it tested only for the Alt modifier — no `!IsPickerOpen`, no `!IsTyping`, no
        //     Ctrl exclusion and no screen scope — so it fired from inside an open dropdown and from a text field,
        //     and Ctrl+Alt+X abandoned the screen too.
        // Nothing is orphaned by its removal: Escape reaches `vm.Back()` at the switch far below (which pops the
        // page column and tears the entry VM down through `ClearSubScreens`), Left does the same, and the six
        // on-screen "Cancel" buttons still call `vm.AbandonEntry()` directly.
        //
        // THE NEW ARM, and every guard on it:
        //   • `vm.IsLiveReportPage` — THE REPORT MUST BE THE ACTIVE COLUMN, not merely bound. Cancel acts on a
        //     POSTED voucher highlighted in a report (the Day Book is the one that carries voucher rows today),
        //     never on an entry screen and never from a column STACKED OVER the report.
        //     🔴 THIS GUARD WAS `vm.IsReportContext` AND THAT WAS A HOLE, measured: `IsReportContext` is
        //     `Reports is not null && CurrentScreen is not (LedgerVouchers or VoucherDetail)`, and its own
        //     doc-comment says it is built to STAY TRUE while an F12 config panel is open — it was written for
        //     report-PARAMETER shortcuts that must survive a config column, not for a destructive verb. It stayed
        //     true, with the Day Book row still highlighted underneath, on FIVE screens the operator is actually
        //     standing in: `ReportConfig` (F12), `ReportSortFilter` (Alt+F12), `AddVoucherPicker` (Alt+A),
        //     `SavedViews` (Alt+K) and `PrintPreview` (P) — every one of which leaves `Reports` deliberately bound
        //     beneath it so Esc returns to the same live report. Alt+X from inside any of them raised the
        //     confirmation for the voucher BEHIND the column, and one Y killed it. `IsPickerOpen` cannot see that:
        //     it looks for an open ComboBox popup, not for a Miller column. `IsReportContext` keeps its own job
        //     (the parameter shortcuts below); this arm asks the narrower question it actually needs.
        //     Note the SCOPE is OUR decision, not fidelity: the corpus scopes Alt+X to "Vouchers & Reports"
        //     (Book p.437), and we ship the narrower half deliberately because no alteration/entry-screen cancel
        //     exists yet (S5).
        //   • `!IsTyping(e)` / `!IsPickerOpen(e)` — DEFENCE IN DEPTH, and honestly labelled as such. Every text
        //     field and every picker that today sits over a report lives in one of the five columns the screen
        //     gate above now refuses, so neither predicate can change the outcome on any surface reachable at
        //     this commit, and neither is independently pinnable — the report page template itself carries no
        //     TextBox, and its three ComboBoxes (scenario, payroll month, payroll employee) are invisible on the
        //     only report kind that has voucher rows. MEASURED, not assumed: dropping BOTH clauses leaves the whole
        //     Desktop suite green at 2231/2231. They are kept, not deleted, because the report page is one inline
        //     filter box away from making them load-bearing again and this is the one destructive accelerator in
        //     the app. Do NOT write a test claiming to pin them: it would be pinning the screen gate. (Same
        //     category as `RequestCancelHighlightedVoucher`'s null gate — legitimate defence with an honest label,
        //     as opposed to a guard whose comment claims a mechanism it cannot deliver.)
        //   • `e.KeyModifiers == KeyModifiers.Alt` — an EXACT match, not `HasFlag`. Ctrl+Alt+X is a different
        //     chord, and so are Alt+Shift+X and Alt+Win+X: `HasFlag(Alt)` + a Ctrl exclusion admitted both, which
        //     made the one destructive accelerator in the app the loosest match in this chain. The doctrine is
        //     already written ~740 lines below for the bare-letter quick-jumps ("It deliberately excludes Shift as
        //     well … admitting Shift would leave the same class of hole open on the next chord anyone binds") and
        //     it applies here with more force, not less.
        // The view model does the REST of the gating (a row must be highlighted, it must carry a voucher, the
        // voucher must not already be cancelled, no confirmation may already be up, and no live IRN/EWB may be
        // stranded by it); this arm only decides that the keystroke is ours.
        // `e.Handled` marks the keystroke CONSUMED so it does not bubble past this window handler to any control
        // beneath — the `return` on the next line is what stops the later arms in this chain, so the two are not
        // the same thing and the flag is not redundant. It is set unconditionally once the guards pass, so a
        // report with no highlighted voucher row is a quiet no-op rather than a live key. Pinned by
        // `AltX_on_a_report_row_comes_back_Handled`.
        if (e.Key == Key.X && e.KeyModifiers == KeyModifiers.Alt
            && vm.IsLiveReportPage && !IsTyping(e) && !IsPickerOpen(e))
        {
            vm.RequestCancelHighlightedVoucher();
            e.Handled = true;
            return;
        }

        // Bare C on the Memorandum Register CONVERTS the highlighted memorandum into a real voucher (census 4.17 /
        // T2-9). It raises the Y/N confirmation; it never converts on the keystroke — the verb posts money onto the
        // books and removes the memo, so it is gated exactly as the Alt+X above it is.
        //
        // 🔴 THIS CHORD IS OURS, NOT THE VENDOR'S, AND IT IS SCOPED TO ONE REPORT SO IT CANNOT SHADOW ANYTHING.
        // The vendor attests the CAPABILITY ("You can alter and convert a Memo voucher into a regular voucher")
        // but names no keystroke for it on any page, and its TallyPrime shortcut table has no entry for it — so it
        // is deliberately kept OUT of ShellChordTable, whose stated contract is that every chord in it is quoted
        // from the vendor and "where the vendor is silent the chord is absent". It ships here instead, as a
        // page-scoped arm and a labelled divergence, the same shape as the BankStatementImport block further down
        // (bare `R` = "Mark as Regular"), which is this file's own precedent for a page-scoped bare letter.
        //
        // 🔴 BARE `C` WAS MEASURED FREE BEFORE IT WAS TAKEN, not assumed. Every `Key.C` arm in this handler carries
        // Alt (the comparison-column arm, the dashboard tile arm and the global Create-Ledger arm), and the
        // bare-letter quick-jump arm is gated on `vm.IsMenuScreen`, which a report is not. `== KeyModifiers.None`
        // matches the quick-jump arm's own predicate so "bare letter" means one thing in both places, and
        // deliberately excludes Shift. `!IsTyping` keeps it out of the report's own filter/search boxes and
        // `!IsPickerOpen` off an open dropdown — the identical guard trio the Alt+X, Alt+A and Alt+S report arms
        // around it carry. The arm sits BELOW the accept-prompt block, so while a confirmation is up a bare C is
        // not a second question.
        if (e.Key == Key.C && e.KeyModifiers == KeyModifiers.None
            && vm.IsMemorandumRegisterReport && !IsTyping(e) && !IsPickerOpen(e))
        {
            // T2-189 F4: the chooser opens with the highlight on the Journal series, which on a book with many
            // series can sit below the 260px fold — posted, because the rows have no containers until layout.
            if (vm.RequestConvertHighlightedMemorandum())
                Dispatcher.UIThread.Post(ScrollConvertMemoSelectionIntoView, DispatcherPriority.Loaded);
            e.Handled = true;
            return;
        }

        // Alt+A on the Cheque Register's leaf list is the vendor's "Alter Status" (census 8.5;
        // help.tallysolutions.com/cheque-register/). It cycles the highlighted leaf Available → Blank →
        // Cancelled → Available and saves.
        // 🔴 THIS ARM IS WHAT MAKES THE OPERATOR-SET STATUSES REACHABLE AT ALL. Without it `cheque_status_overrides`
        // has storage, the register has three buckets that read them, and NOTHING an operator can press ever
        // writes one — the "capability no user can reach" shape this project has filed three times. The exact
        // `== KeyModifiers.Alt` match (not HasFlag) keeps Ctrl+Alt+A and Alt+Shift+A off this arm, matching the
        // Alt+X and Alt+D arms above and below it.
        if (e.Key == Key.A && e.KeyModifiers == KeyModifiers.Alt
            && vm.IsChequeRegisterDetailReport && !IsTyping(e) && !IsPickerOpen(e))
        {
            vm.ReportAlterChequeStatus();
            e.Handled = true;
            return;
        }

        // Alt+S on either Declaration Forms register is the vendor's "Set/Alter Form No" (census 15.6;
        // help.tallysolutions.com/tally-prime/reports/forms-receivables-tally/ — "Alt+S activates Set/Alter Form
        // No to enter or modify the three form-related fields"). It opens the editor over the highlighted
        // transaction.
        // 🔴 THIS ARM IS THE ONLY WAY A CST DECLARATION FORM IS EVER WRITTEN IN THIS BUILD. Without it the four
        // vouchers.cst_form_* columns have storage and two reports that read them and nothing that fills one in.
        // The `== KeyModifiers.Alt` exact match (not HasFlag) keeps Ctrl+Alt+S and Alt+Shift+S off this arm,
        // matching the Alt+A arm above; !IsTyping keeps it out of the editor's own text boxes, which matters
        // MORE here than on Alt+A because this editor HAS text boxes and re-opening it mid-edit would discard
        // what the operator had keyed.
        if (e.Key == Key.S && e.KeyModifiers == KeyModifiers.Alt
            && vm.IsCstFormsReport && !IsTyping(e) && !IsPickerOpen(e))
        {
            vm.ReportBeginSetCstForm();
            e.Handled = true;
            return;
        }

        // ┌──────────────────────────────────────────────────────────────────────────────────────────────────┐
        // │ Alt+D DELETES THE HIGHLIGHTED VOUCHER OR MASTER. (Phase 10.11 S4 / VL-2.)                        │
        // └──────────────────────────────────────────────────────────────────────────────────────────────────┘
        // This is the arm that makes `LedgerService.Delete` REACHABLE for the first time in the project's life —
        // it has existed since Phase 1 with no caller — so every consequence of removing a posted voucher arrives
        // with this eight-line block. Both of them are guarded in `MasterDeletionRules`, which the view model calls
        // BEFORE it puts the question up: the referential guard (refuse with the COUNT of documents that point at
        // the voucher by Guid) and the numbering guard (refuse a FILED statutory document and offer Cancel,
        // because `NextNumber` is `max+1` BY SCAN and deleting the highest number hands it to the next entry).
        //
        // ORDER: it sits directly beside the Alt+X arm because the two verbs are siblings and must be read
        // together, and ABOVE the RQ-4 comparative Alt-letter arm (which claims C and N only) and the bare-letter
        // quick-jump switch ~600 lines below (`Key.D` → Day Book). The quick-jump cannot collide: slice S1
        // narrowed `CanQuickJump` to `e.KeyModifiers == KeyModifiers.None`, which is the guard that made Alt+D
        // available to bind at all. Do not loosen it.
        //
        // EVERY GUARD ON THIS ARM, and each one is inherited from the S3 review rather than re-derived:
        //   • `vm.IsDeleteTargetPage` — the five surfaces §6.4 item 6 names, and it uses `IsLiveReportPage`
        //     (NOT `IsReportContext`) for the report clause. `IsReportContext` is deliberately TRUE while an F12
        //     config, an Alt+F12 sort/filter, an Alt+A picker, an Alt+K saved-views panel or a Print Preview
        //     column is stacked over the report, with the Day Book row still highlighted behind it — a
        //     destructive verb written on it fires for the row BEHIND the column the operator is standing in.
        //     That was a measured hole in S3's first cut; it is not re-opened here.
        //   • `e.KeyModifiers == KeyModifiers.Alt` — an EXACT match, not `HasFlag`. Ctrl+Alt+D, Alt+Shift+D and
        //     Alt+Win+D are different chords, and admitting them would make the app's SECOND destructive
        //     accelerator its loosest match. Same doctrine as Alt+X above and the bare-letter jumps below.
        //   • `!IsTyping(e)` / `!IsPickerOpen(e)` — DEFENCE IN DEPTH, labelled honestly. On the report page and
        //     the two drill columns nothing focusable takes text today, so on those three surfaces neither clause
        //     can change the outcome. On the OTHER TWO they are load-bearing and not merely defensive: the Chart
        //     of Accounts and the Stock Item master are master screens with real TextBoxes and real pickers, and
        //     the Stock Item master's Name/Alias fields are where an operator's caret sits while they type. A
        //     bare `Alt+D` from inside a half-typed item name must not delete the item highlighted in the list
        //     behind the form. `Alt_D_while_typing_in_the_stock_item_name_does_not_delete` pins exactly that, so
        //     unlike S3's pair these clauses ARE independently falsifiable and are tested as such.
        // The view model does the rest of the gating (a row must be highlighted, it must resolve to a real
        // voucher/master, no confirmation may already be up, and the S4 guards must accept it). `e.Handled` is set
        // unconditionally once the guards pass, so a surface with nothing highlighted is a quiet no-op rather than
        // a live key that falls through to the Day Book jump.
        // ┌──────────────────────────────────────────────────────────────────────────────────────────────────┐
        // │ Census row 1.4 — Alt+D on the COMPANY ALTERATION screen DELETES THE OPEN COMPANY.                │
        // └──────────────────────────────────────────────────────────────────────────────────────────────────┘
        // FIDELITY (R7; RULING 14 — the tally/ corpus is gone, so this is the vendor's own help).
        // help.tallysolutions.com/…/set-up-company-tally/ gives screen and chord together: "Alt+K (Company) >
        // Alter. In the Company Alteration screen, press Alt+D." Only the route to the screen is ours
        // (Gateway → Masters → Alter Company) — the Alt+K top menu is not built and its chord is inside open
        // ruling U-6. `CompanyStorage.Delete` had ZERO callers before this arm: it was written, careful and
        // unreachable, which is why row 1.4 could not be claimed until a key reached it.
        //
        // IT SITS ABOVE THE MASTER Alt+D ARM AND IS DISJOINT FROM IT. `vm.IsDeleteTargetPage` excludes
        // Screen.AlterCompany, so neither arm can ever swallow the other's surface; they are adjacent because the
        // two must be read together, and `AltD_elsewhere_still_deletes_the_master_not_the_company` pins that the
        // master meaning is untouched. The bare-letter D quick-jump (Day Book) cannot collide either — slice S1
        // narrowed `CanQuickJump` to `KeyModifiers.None`.
        //
        // 🔴 NO `IsTyping` GUARD, AND THAT DIFFERS FROM THE ARM BELOW ON PURPOSE. The master arm guards it because
        // its caret sits in a form standing OVER A LIST, so a bare Alt+D mid-word would delete the row behind. The
        // Company Alteration screen has no list behind it — its subject IS the company — so the chord can only
        // mean one thing wherever the caret is, while guarding it would make an attested chord dead in ordinary
        // use, since the operator is on this screen precisely to type in its fields. `IsPickerOpen` is omitted for
        // the same reason and one more: the State picker claims no Alt chord, so the clause could not change an
        // outcome and would be a guard no test can fail. The Y/N confirmation is the guard here, and the view
        // model re-checks the screen and refuses while a question is already up.
        //
        // `e.Handled` is set unconditionally once the surface matches, so an Alt+D on this screen never falls
        // through to the Day Book jump — the same doctrine as the arm below.
        if (e.Key == Key.D && e.KeyModifiers == KeyModifiers.Alt
            && vm.CurrentScreen == Screen.AlterCompany)
        {
            vm.RequestDeleteOpenCompany();
            e.Handled = true;
            return;
        }

        // 🔴 Census 16.1 — Alt+D on the DATA VAULT screen takes the company OUT of the vault. Same shape and
        // same reasoning as the Company Alteration arm directly above: this screen has no list behind it (its
        // subject IS the open company), so the chord can only mean one thing wherever the caret sits, and
        // guarding it on !IsTyping would make it dead in ordinary use — the operator is on this screen to type
        // the current passphrase into a field, which is exactly what removal requires. It sits ABOVE the master
        // Alt+D arm and is disjoint from it: `IsDeleteTargetPage` does not include Screen.DataVault, so neither
        // arm can swallow the other's surface. Removal refuses without the correct current passphrase, which is
        // the guard that matters here — an accidental Alt+D with an empty field cannot decrypt anything.
        if (e.Key == Key.D && e.KeyModifiers == KeyModifiers.Alt
            && vm.CurrentScreen == Screen.DataVault)
        {
            vm.RemoveDataVault();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.D && e.KeyModifiers == KeyModifiers.Alt
            && vm.IsDeleteTargetPage && !IsTyping(e) && !IsPickerOpen(e))
        {
            vm.RequestDeleteHighlighted();
            e.Handled = true;
            return;
        }

        // 🔴 Census 3.11 — Alt+Shift+D on the PRICE LIST master withdraws the WHOLE price list for the (level,
        // item) pair the screen is scoped to: every dated version, not the one highlighted.
        //
        // IT CANNOT COLLIDE WITH THE ARM DIRECTLY ABOVE and that is a property of the code, not a hope: that arm
        // matches `e.KeyModifiers == KeyModifiers.Alt` EXACTLY (not HasFlag) and its own comment already names
        // Alt+Shift+D as a chord it deliberately excludes. This arm requires Alt|Shift just as exactly, so the
        // two are disjoint by construction and Alt+D keeps its existing meaning on this screen untouched.
        //
        // The !IsTyping / !IsPickerOpen guards are the master arm's and are load-bearing for the same reason: the
        // Price List screen is a form full of TextBoxes and two pickers standing OVER the version history, and a
        // destructive chord typed mid-figure must not act on the pair behind the form. Everything that depends on
        // DATA is decided in the view model (no company, a question already up, mid-alteration, no pair, an empty
        // history), so an on-screen route added later cannot diverge from this accelerator. `e.Handled` is set
        // unconditionally once the surface matches, so the chord never falls through.
        if (e.Key == Key.D && e.KeyModifiers == (KeyModifiers.Alt | KeyModifiers.Shift)
            && vm.CurrentScreen == Screen.PriceListsMaster && !IsTyping(e) && !IsPickerOpen(e))
        {
            vm.RequestDeleteWholePriceList();
            e.Handled = true;
            return;
        }

        // RQ-4 comparative shortcuts take priority while a report is the active page: Alt+C opens the "Add
        // Comparison Column" panel, Alt+N opens the "Auto Columns" chooser. Checked BEFORE the global Alt+C
        // (Create Ledger) so on a report page Alt+C compares columns rather than creating a ledger. Only fires
        // on a comparative-capable report (TB / BS / P&L / Stock Summary); otherwise it falls through.
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.IsReportContext && vm.Reports is { SupportsComparative: true })
        {
            switch (e.Key)
            {
                case Key.C: vm.OpenAddComparisonColumn(); e.Handled = true; return;
                case Key.N: vm.OpenAutoColumns(); e.Handled = true; return;
            }
        }

        // Alt+C on an open graphical dashboard (census row 14.3) — opens the tile-configuration column for the
        // highlighted tile. Alt+C is the chord the reference product puts this verb on, so this arm is cloned,
        // not chosen.
        //
        // 🔴 ORDER IS LOAD-BEARING AND THIS ARM IS THE THIRD CLAIMANT OF Alt+C. It must sit BELOW the RQ-4
        // comparative-column arm above (which is scoped to a report and keeps its Alt+C) and ABOVE the
        // ledger-creation arm below (which is UNSCOPED — it matches Alt+C whenever a company is open, so
        // anything placed after it never runs). The dashboard is not a report and not a voucher, so without
        // this arm Alt+C on a dashboard would silently open the Ledger-creation master instead — a chord
        // advertising one verb and performing another, which is register row IV-1's exact shape.
        if (e.Key == Key.C && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && vm.CurrentScreen == Screen.Dashboard)
        {
            vm.OpenDashboardTileConfig();
            e.Handled = true;
            return;
        }

        // Alt+C opens the Ledger-creation master whenever a company is open.
        // WI-1 — on a voucher-entry screen it is CONTEXT-AWARE: the focused picker's tagged field id (resolved by
        // walking up from the key source; see CreateField) selects WHICH master screen opens, and its DataContext
        // is the row the new master is written back into. An untagged field yields (null, null), which the view
        // model treats as inert on a voucher and as the historic Ledger/Stock-Item behaviour elsewhere.
        // ORDER: this stays BELOW the RQ-4 comparative arm above (a report's Alt+C still adds a comparison
        // column) and ABOVE nothing that claims Alt+C — no other arm in this chain matches C with Alt.
        if (e.Key == Key.C && e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            var (fieldId, caller) = CreateField.Focused(e);
            vm.CreateLedgerShortcut(fieldId, caller);
            e.Handled = true;
            return;
        }

        // ┌──────────────────────────────────────────────────────────────────────────────────────────────────┐
        // │ Ctrl+B IS FREE AND RESERVED — DO NOT BIND IT. (Phase 10.11 S2 / VL-4 / register row IV-5.)        │
        // └──────────────────────────────────────────────────────────────────────────────────────────────────┘
        // A "Bill Settlement" arm stood HERE, bound app-wide and unconditionally — it handled and returned
        // REGARDLESS OF SCREEN — and called vm.SettleBills(), which POSTED a real Receipt or Payment for every
        // spacebar-selected bill: always the bill's FULL pending amount, always through a ledger literally named
        // "Cash", dated at the report's as-of, with no preview, no confirmation and no undo.
        //
        // In TallyPrime Ctrl+B is "BASIS OF VALUES" — a report option that re-bases how figures are COMPUTED AND
        // PRESENTED, and it WRITES NOTHING TO THE BOOKS [TallyHelp keyboard-shortcuts, Reports: "Ctrl+B — To view
        // values in different ways in a report — Right button"]. TallyPrime's Bills Outstanding has no settlement
        // action of any kind; a bill is settled by keying a Receipt/Payment and choosing Against Reference from
        // the List of Pending Bills [CORPUS-SG p.92 §5.5]. So an operator pressing Ctrl+B on Bills Receivable to
        // change how figures DISPLAY instead posted a batch of receipt vouchers against their debtors — and the
        // trap was armed by a correct Tally reflex (Spacebar = select line in report) and sprung by a second one.
        //
        // Settlement now lives on Alt+A, scoped to the Outstandings screen (see that arm further down).
        //
        // BASIS OF VALUES ITSELF IS NOT BUILT — it is named debt, not an oversight. A later slice needs
        // ReportsViewModel to grow a re-basis (scale factor, stock valuation method, type of voucher entries) on
        // the OpenReportConfig cascade pattern; THAT slice reclaims Ctrl+B from this reservation. Until then the
        // key must reach nothing, so it stays unbound rather than being squatted by an unrelated feature.
        // NOTE for whoever binds it: with no arm here, Ctrl+B falls through to the bare-letter report quick-jump
        // switch far below (Key.B → Balance Sheet). That is harmless ONLY because slice S1 narrowed CanQuickJump
        // to `e.KeyModifiers == KeyModifiers.None`; do not loosen that guard.

        // Alt+R opens the Challan Reconciliation report (Phase 7 slice 3) — deposits vs deductions per section.
        // Gated internally on TDS being enabled (a no-op otherwise), so a non-TDS company is unaffected (ER-13).
        // Not while typing in a field, and not with Ctrl held.
        //
        // 🔴 W-Y4 RE-POINTED THIS ARM, AND IT IS THE HALF OF A RE-HOME THAT GETS FORGOTTEN. The menu row and this
        // accelerator are TWO doors onto the same report; re-pointing the menu row alone leaves Alt+R opening the
        // superseded page, so the operator reaches a surface with the chords dead depending on which door they
        // used. That is the "one shipped report nobody can reach" failure in its other direction, and the only
        // guard against it is grepping every route before deleting anything.
        if (e.Key == Key.R && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control) && !IsTyping(e))
        {
            vm.OpenTdsChallanReconciliationReport();
            e.Handled = true;
            return;
        }

        // Ctrl+F opens the TDS Stat Payment (deposit) page (the Payment "Ctrl+F"; Phase 7 slice 3) — the accelerator
        // the menu item advertises. Gated internally on TDS being enabled (a no-op otherwise), and not while typing in
        // a field, so a non-TDS company is unaffected (ER-13).
        if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !IsTyping(e))
        {
            vm.ShowTdsStatPayment();
            e.Handled = true;
            return;
        }

        // Ctrl+F4 opens the Payroll voucher (Transactions → Vouchers → Payroll → Payroll; Phase 8 slice 3; RQ-7) —
        // the advertised Payroll accelerator. Intercepted here (before the bare F4 = Contra case) so Ctrl+F4 never
        // misfires as Contra; a no-op unless Payroll is enabled, so a non-payroll company is unaffected (ER-13).
        if (e.Key == Key.F4 && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Alt) && vm.Company is { PayrollEnabled: true } && !IsTyping(e))
        {
            vm.ShowPayrollVoucher();
            e.Handled = true;
            return;
        }

        // Alt+B on a screen that carries a DATA PATH opens the OS file/folder chooser for it (census row 13.10 /
        // T1-20 — every path used to be a typed string or a silent default to Documents, so restoring from a
        // backup meant typing the archive path from memory).
        //
        // 🔴 WHY NOT Ctrl+B: Ctrl+B is the vendor's "Basis of Values" and is RESERVED UNBOUND above. Do not move
        // this here. Alt+B is already this codebase's screen-scoped convention (six arms below, each scoped to its
        // own screen), and the browse screens are disjoint from every one of them, so nothing collides.
        //
        // 🔴 WHY NO !IsTyping GUARD: the caret is normally IN the path TextBox when the operator wants the
        // chooser — that is the whole point of the feature. Alt+letter emits no character, so allowing it while
        // typing costs nothing. Scoped by BrowseRequest() returning null on every screen with no path, so this is
        // a safe no-op app-wide.
        // ┌──────────────────────────────────────────────────────────────────────────────────────────────────┐
        // │ 🔴 Alt+B — ZERO OPENING BALANCE, on the Multi Ledger Alteration grid. (WBB-1 / census row 2.12.) │
        // └──────────────────────────────────────────────────────────────────────────────────────────────────┘
        // Vendor, verbatim (help.tallysolutions.com/tally-prime/charts-of-accounts-tally/, opened by content
        // 2026-10-13, in the Alter Multiple Masters section): "To remove the opening balances from all the
        // ledgers, press Alt+B (Zero Opening Balance)."
        //
        // It STAGES the change in the grid; nothing is written until Ctrl+A, like every other edit on that screen.
        // Placed FIRST among this file's Alt+B arms deliberately, so the scoping is decided here rather than
        // depending on the arm below returning null — though it does: BrowseRequest() switches on specific
        // screens and MultiMasterCreate is not one of them, so the browse arm was never going to claim this key
        // T2-253 (wave 21): the same arm now serves the Multi STOCK ITEM Alteration grid, where the vendor
        // documents the same chord (help.tallysolutions.com/stock-items-faq/, "How to remove the opening balances
        // of all stock items?": Alt+B, labelled "(Zero Opening Balance)", then accept the screen).
        // here. ZeroOpeningBalances() is itself gated on ShowsZeroOpeningBalance (the ledger grid in ALTER mode
        // only), so the chord is a no-op on the create grid and on the other four families; `e.Handled` follows
        // that gate rather than being set unconditionally, so Alt+B keeps falling through everywhere it used to.
        if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.MultiMasterCreate
            && vm.MultiMasterCreate is { ShowsZeroOpeningBalance: true } grid)
        {
            grid.ZeroOpeningBalances();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.BrowseRequest() is not null)
        {
            _ = BrowseForPathAsync(vm);
            e.Handled = true;
            return;
        }

        // Alt+B on the Form 26Q return (Phase 7 slice 4) SAVES the FVU flat file and RETURNS to the menu. Scoped to
        // the Form 26Q screen so it never collides with the inventory-voucher Alt+B (batch allocation) below; not
        // while typing in a field.
        if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.Form26Q && !IsTyping(e))
        {
            vm.SaveReturnForm26Q();
            e.Handled = true;
            return;
        }

        // Alt+B on the Form 27EQ return (Phase 7 slice 6) SAVES the FVU flat file and RETURNS to the menu — the TCS
        // mirror of the Form 26Q Alt+B above. Scoped to the Form 27EQ screen so it never collides with the
        // inventory-voucher Alt+B (batch allocation) below; not while typing in a field.
        if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.Form27EQ && !IsTyping(e))
        {
            vm.SaveReturnForm27EQ();
            e.Handled = true;
            return;
        }

        // Alt+B on the PF ECR / Challan report (Phase 8 slice 4) SAVES the ECR 2.0 flat file and RETURNS to the
        // menu — the PF mirror of the Form 26Q / 27EQ Alt+B above. Scoped to the PF ECR screen so it never collides
        // with the inventory-voucher Alt+B (batch allocation) below; not while typing in a field.
        if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.PfEcrReport && !IsTyping(e))
        {
            vm.SaveReturnPfEcr();
            e.Handled = true;
            return;
        }

        // Alt+B on the PT Deduction Register report (Phase 8 slice 6) SAVES the register CSV and RETURNS to the menu —
        // the PT mirror of the PF ECR / ESI Alt+B above. Scoped to the PT register screen so it never collides with
        // the inventory-voucher Alt+B (batch allocation) below; not while typing in a field.
        if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.ProfessionalTaxRegister && !IsTyping(e))
        {
            vm.SaveReturnProfessionalTax();
            e.Handled = true;
            return;
        }

        // Alt+B on the Kerala Flood Cess return (census row 6.26) SAVES the return CSV and RETURNS to the menu — the
        // same shape as the PF ECR / ESI / PT Alt+B above. Scoped to that screen so it never collides with the
        // inventory-voucher Alt+B (batch allocation) below; not while typing in a field.
        if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.KeralaFloodCessReturn && !IsTyping(e))
        {
            vm.SaveReturnKeralaFloodCess();
            e.Handled = true;
            return;
        }

        // Alt+B on a TDS/TCS certificate / control-chart page (Phase 7 slice 7) SAVES the PDF and RETURNS to the
        // menu — the mirror of the Form 26Q / 27EQ Alt+B above. Scoped to each certificate screen so it never
        // collides with the inventory-voucher Alt+B (batch allocation) below; not while typing in a field.
        if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control) && !IsTyping(e)
            && vm.CurrentScreen is Screen.Form16A or Screen.Form27D or Screen.Form27A)
        {
            switch (vm.CurrentScreen)
            {
                case Screen.Form16A: vm.SaveReturnForm16A(); break;
                case Screen.Form27D: vm.SaveReturnForm27D(); break;
                case Screen.Form27A: vm.SaveReturnForm27A(); break;
            }
            e.Handled = true;
            return;
        }

        // Alt+B (NFR-2 / RQ-3) opens the batch-allocation sub-screen for a batch-tracked inventory-voucher line —
        // the keyboard equivalent of the "⧉" affordance the tooltip advertises. Resolves the focused line from the
        // key source (so Alt+B on a specific row targets it), falling back to the first eligible line on the
        // screen. Placed before the general Alt letter shortcuts so it never falls through; a safe no-op when no
        // line currently qualifies (company flag off / non-batch item / no godown / qty 0).
        if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.InventoryVoucherEntry
            && vm.InventoryVoucherEntry is { } entry)
        {
            var focused = FocusedInventoryLine(e);
            if (focused is not null && entry.LineWantsBatchAllocation(focused))
                entry.RequestBatchAllocation(focused);
            else
                entry.RequestBatchAllocationForFirstEligibleLine();
            e.Handled = true;
            return;
        }

        // G-5 — the SAME Alt+B on a Purchase/Sales ITEM INVOICE (BOOK pp.130-132 walks batch entry through F9
        // then F8). One key, one meaning, on every screen that carries batch-tracked item lines. Same resolution
        // rule: the focused row if it qualifies, else the first eligible line; a safe no-op when none does.
        if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.VoucherEntry
            && vm.VoucherEntry is { } invoice)
        {
            var focused = FocusedInventoryLine(e);
            if (focused is not null && invoice.LineWantsBatchAllocation(focused))
                invoice.RequestBatchAllocation(focused);
            else
                invoice.RequestBatchAllocationForFirstEligibleLine();
            e.Handled = true;
            return;
        }

        // 🔴 Ctrl+U — the Nature-of-Payment master's SECONDARY action ("Add missing predefined sections").
        // SCOPED TO THE ONE SCREEN BY NAME, and deliberately so: Ctrl+U is otherwise unbound anywhere in this
        // handler, and binding it globally would put a persisting mutation on a free chord across ~157 screens.
        // Placed ahead of the general Ctrl+<letter> arms below because it must not fall through to any of them.
        // It is the only route by which a book created BEFORE a section was added to SeedTdsTcsRates can ever
        // acquire that section — see NatureOfPaymentMasterViewModel.AddMissingPredefined.
        if (e.Key == Key.U && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.NatureOfPaymentMaster)
        {
            vm.NatureOfPaymentMaster?.AddMissingPredefined();
            e.Handled = true;
            return;
        }

        // Ctrl+T toggles the in-progress voucher as post-dated (post-dated cheque handling).
        if (e.Key == Key.T && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            vm.TogglePostDated();
            e.Handled = true;
            return;
        }

        // 🔴 Ctrl+L ON A REPORT IS THE VENDOR'S **SAVE VIEW**, AND IT MUST BE TESTED BEFORE THE OPTIONAL TOGGLE
        // IMMEDIATELY BELOW. Vendor, verbatim (help.tallysolutions.com/use-save-view-feature-in-tallyprime/):
        // "Press Ctrl+L (Save View) to save the report with the specific configurations."
        //
        // WHAT WAS MEASURED HERE BEFORE THIS ARM EXISTED: the Optional toggle below consumed Ctrl+L
        // UNCONDITIONALLY (`e.Handled = true` on every screen in the product), and `ToggleOptional()` then
        // no-ops off Screen.VoucherEntry. So on all 82 report kinds the vendor's Save View chord was SWALLOWED
        // and did nothing — the worst shape a chord can have, because the key is gone and nothing says so.
        //
        // 🔴 THE ARM BELOW IS NOT NARROWED, AND THAT IS DELIBERATE. Breaking a shipped voucher chord to fix a
        // report chord would be a straight regression, and this project has shipped exactly that kind of
        // regression under a fully green gate before. Nothing about the voucher's Ctrl+L changes: this arm is
        // ADDITIVE and its guard is disjoint from the screen ToggleOptional acts on.
        // ReportChordFidelityTests pins both halves.
        // The `Company is not null` clause mirrors OpenSaveView's OWN refusal, so the key is never consumed on a
        // screen where the verb would silently decline — the same rule the Ctrl+B and Ctrl+J arms below follow.
        //
        // 🔴 W45 REVIEW (2026-10-09) — THE `Screen.VoucherEntry` EXCLUSION IS NOT BELT-AND-BRACES; IT IS THE
        // CLAUSE THIS ARM WAS MISSING. The comment here used to argue the exclusion was unnecessary because
        // "`IsReportContext` requires a non-null `Reports`, and opening a voucher runs `ClearSubScreens`, which
        // nulls it — so on Screen.VoucherEntry this arm cannot match". THAT PREMISE IS FALSE FOR VOUCHER
        // ALTERATION. `MainWindowViewModel.ShowVoucherAlteration` arrives through `OpenDrillColumn`, which
        // deliberately does NOT call `ClearSubScreens` (the Miller cascade keeps the Day Book alive underneath),
        // so `Reports` stays bound, `CurrentScreen` becomes `Screen.VoucherEntry`, and `IsReportContext` is TRUE.
        // MEASURED on the alteration opened by real Ctrl+Enter from the Day Book: Ctrl+L matched HERE, pushed
        // `Screen.SaveView`, and `ToggleOptional` never ran — while the button bar directly above the screen was
        // painting "Ctrl+L  Optional". So the vendor's own regularise route — *"you can regularise the
        // transaction by opening it and pressing Ctrl+L (Regular)"*
        // (help.tallysolutions.com/tally-prime/accounting/accounting-entry-tally/, opened by content 2026-10-09)
        // — was unreachable from the keyboard on the one screen it exists for.
        // The exclusion cannot regress the report chord: a report screen is never `Screen.VoucherEntry`.
        if (e.Key == Key.L && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && vm.CurrentScreen is not Screen.VoucherEntry
            && vm.IsReportContext && vm.Company is not null)
        {
            vm.OpenSaveView();
            e.Handled = true;
            return;
        }

        // Ctrl+L toggles the in-progress voucher as Optional (a provisional, scenario-only entry).
        if (e.Key == Key.L && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            vm.ToggleOptional();
            e.Handled = true;
            return;
        }

        // ── Ctrl+I IS NO LONGER THE ITEM-INVOICE TOGGLE ──────────────────────────────────────────────────
        // 🔴 USER RULING 17 (2026-09-06) SETTLED THE CHORD THIS ARM USED TO HOLD. Ctrl+I is the vendor's
        // More Details ("To add more details to a master or voucher for the current instance",
        // help.tallysolutions.com/tally-prime/keyboard-shortcuts-tally/) and census row 14.4 had been blocked
        // on the open chord ruling U-6 for the whole campaign. The ruling releases Ctrl+I to More Details and
        // re-homes the item-invoice toggle onto Ctrl+H, WITH NO Ctrl+I ALIAS — the user chose that explicitly
        // so that nothing is ambiguous. There is therefore deliberately NO `Key.I + Control` arm here any
        // more; the chord is claimed by ShellChordTable ("Ctrl+I", More Details), which this method consults
        // near the top, well above this point.
        //
        // 🔴 AND THE COLLISION THE RE-HOMING WALKED INTO, RECORDED SO IT IS NOT RE-DISCOVERED. Ctrl+H WAS NOT
        // FREE. It is the incumbent "Change Mode" arm immediately below — the vendor's ONE mode-change key.
        // Nothing was displaced to make room, because the incumbent is a STRICT SUPERSET of the verb that
        // moved: ChangeMode() cycles As Voucher → Item Invoice → Accounting Invoice, so it already reaches
        // item-invoice mode on exactly the Purchase/Sales screens where the old two-way Ctrl+I toggle worked,
        // under a WIDER gate (IsChangeModeEntry ⊇ IsInvoiceableEntry). "The toggle answers to Ctrl+H only" is
        // satisfied by the key that was already there. What did NOT happen — and must not happen later — is
        // Change Mode being pushed onto some third chord to make Ctrl+H "free" for the toggle; that would
        // break a shipped vendor-attested binding to re-seat an Apex invention the vendor never attested.
        //
        // What the old arm's own remarks called the cost of releasing Ctrl+I — that ToggleItemInvoice()'s only
        // surviving door would be a mouse Click handler — is answered the same way: the CAPABILITY (get this
        // voucher into item-invoice mode) keeps a keyboard door on Ctrl+H. Only the two-way toggle's distinct
        // cycling shape is gone, and that shape was the un-attested part. The Click handler on the "Item
        // Invoice (Ctrl+H)" checkbox still calls ToggleItemInvoice() directly, so the mouse affordance is
        // unchanged and the caption now names a key that really does reach it.

        // Ctrl+H "Change Mode" cycles a Purchase/Sales voucher through the three entry modes
        // As Voucher → Item Invoice → Accounting Invoice → As Voucher. Consumed (e.Handled) ONLY on an invoiceable
        // entry (Purchase/Sales) so the key is not swallowed app-wide; a no-op — and unhandled, falling through —
        // everywhere else. Additive: it consumes a key the keystroke arbiter does not otherwise route, and touches no
        // dropdown/Tab/arrow ownership, so the b8c617e arbitration and the numbering config are untouched.
        // G-6 widened the gate from IsInvoiceableEntry (Purchase/Sales only) to IsChangeModeEntry, which also admits
        // Contra/Payment/Receipt so Ctrl+H reaches Single Entry on the three vouchers that have it.
        if (e.Key == Key.H && e.KeyModifiers.HasFlag(KeyModifiers.Control) && vm.IsChangeModeEntry)
        {
            vm.ChangeMode();
            e.Handled = true;
            return;
        }

        // 🔴 Ctrl+H ON A REPORT IS THE VENDOR'S **CHANGE VIEW** MENU (census row 11.16). Vendor, verbatim
        // (help.tallysolutions.com/use-save-view-feature-in-tallyprime/): a saved view is recalled by "press
        // Ctrl+H (Change View), and select the view", and the same menu carries "Ctrl+H (Change View) > Delete
        // Saved Views" and "Ctrl+H (Change View) > Show Original View".
        //
        // 🔴 IT DISPLACES NOTHING. The Change Mode arm IMMEDIATELY ABOVE keeps the chord wherever it had it, and
        // it is tested FIRST — the position is the guarantee, not the guard. The two predicates are disjoint in
        // any case: `IsChangeModeEntry` is a VOUCHER predicate and `IsReportContext` requires a non-null
        // `Reports`, which opening a voucher nulls via ClearSubScreens. Ruling 17 put the item-invoice toggle on
        // Ctrl+H and the ShellChordTable remarks warn against ever "freeing" that chord; this arm does not touch
        // it — it claims Ctrl+H only where the shipped arm declines, which before this slice was NOWHERE, i.e.
        // on a report Ctrl+H fell through and did nothing at all.
        if (e.Key == Key.H && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && vm.IsReportContext && vm.Company is not null)
        {
            vm.OpenChangeViewMenu();
            e.Handled = true;
            return;
        }

        // ┌──────────────────────────────────────────────────────────────────────────────────────────────────┐
        // │ 🔴 Alt+H — MULTI-MASTERS. (WBB-1 / census row 2.12.)                                             │
        // └──────────────────────────────────────────────────────────────────────────────────────────────────┘
        // THE VENDOR'S OWN DOOR TO THE MULTI-MASTER GRIDS, AND CENSUS ROW 2.12 RECORDED IT AS UNBOUND — which it
        // was: before this arm the only Key.H arms in this file were the two Ctrl+H arms immediately above, so
        // Alt+H fell through and did nothing at all. Vendor, verbatim
        // (help.tallysolutions.com/tally-prime/charts-of-accounts-tally/, opened by content 2026-10-13): "press
        // Alt+H (Multi-Masters) > Multi Create and press Enter", and "press Alt+H (Multi-Masters) > Multi Alter >
        // press Enter". The godowns page quotes the same chord from the same screen.
        //
        // 🔴 IT DISPLACES NOTHING, and the `== KeyModifiers.Alt` EXACT match is what guarantees that rather than a
        // comment claiming it: Ctrl+H (both arms above) and Ctrl+Alt+H are excluded by the match itself, not by
        // ordering. Scoped to the Chart of Accounts — the one screen the vendor documents the chord on — so it is
        // a quiet no-op app-wide, exactly like the Ctrl+J Exception Reports chord it mirrors. !IsTyping keeps it
        // out of the tree's own filter box.
        if (e.Key == Key.H && e.KeyModifiers == KeyModifiers.Alt
            && vm.IsChartOfAccountsScreen && !IsTyping(e) && !IsPickerOpen(e))
        {
            vm.OpenMultiMasters();
            e.Handled = true;
            return;
        }

        // 🔴 BARE Y — THE VENDOR'S SECOND CONFIRMATION KEY FOR A SAVED-VIEW DELETE, AND IT WAS QUOTED IN THE CODE
        // WITHOUT BEING IMPLEMENTED. help.tallysolutions.com/use-save-view-feature-in-tallyprime/ (Delete Saved
        // View of a Report): choose the view and press Enter, then "Press Enter or Y to confirm deletion". Only
        // Enter answered — Y was pressed on the realised window and the view survived — so the panel's own remark
        // quoted a behaviour the product did not have.
        //
        // SCOPED TO THE ARMED STATE, NOT TO THE SCREEN, AND THE DIFFERENCE IS THE WHOLE SAFETY OF IT.
        // `IsSavedViewDeleteArmed` requires the panel to be the active pane, in delete mode, with THIS row already
        // named by a first Enter. So Y cannot arm anything (the vendor's arming press is Enter alone), cannot act
        // after the highlight has moved (OnSelectedChanged throws the arming away), and is not claimed on any other
        // screen — bare Y elsewhere still reaches its owners below, Export Data on the Gateway root among them.
        //
        // POSITION: deliberately ABOVE the letter arms further down this first-match-wins chain, because a bare
        // letter over a data-driven column must not be able to swallow a confirmation the operator can see on
        // screen. `!IsTyping(e)` for the reason every letter arm here carries it.
        if (e.Key == Key.Y && e.KeyModifiers == KeyModifiers.None
            && vm.IsSavedViewDeleteArmed && !IsTyping(e))
        {
            vm.ConfirmSavedViewDeleteWithY();
            e.Handled = true;
            return;
        }

        // Alt+I toggles the in-progress POS bill between Single and Multi tender mode (both ways, RQ-42). Scoped to
        // the POS Billing screen so it never collides elsewhere. (Since ruling 17 the item-invoice toggle is on
        // Ctrl+H, not Ctrl+I; this arm is Alt+I and was never related to either, but the exact-modifier guard
        // below still matters — it is what keeps Ctrl+Alt+I off this arm.)
        if (e.Key == Key.I && e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.PosBilling)
        {
            vm.TogglePosPaymentMode();
            e.Handled = true;
            return;
        }

        // Alt+A surfaces the POS bill's per-rate tax analysis (RQ-53). Scoped to the POS Billing screen; Ctrl+A
        // (accept) is a separate binding (Control) so this does not shadow it.
        if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.PosBilling)
        {
            vm.ShowPosTaxAnalysis();
            e.Handled = true;
            return;
        }

        // Alt+A on the Outstandings report SETTLES the spacebar-selected bills — by opening a Single-Entry
        // Receipt/Payment PRE-LOADED with them as Against-Reference allocations, which the operator confirms
        // (date, cash/bank ledger, per-bill amounts) and Accepts. It POSTS NOTHING itself. This is the
        // replacement for the deleted Ctrl+B settlement arm; see the RESERVED block where that arm used to be.
        //
        // WHY Alt+A: TallyPrime's Reports bottom bar carries "Alt+A — Add voucher in report", which is precisely
        // the semantic needed (create a voucher FROM this report), and it is already the meaning this app gives
        // Alt+A on the Day Book — one key, one meaning. It squats nothing, so it does not repeat the IV-28
        // mistake of picking the first letter of our own feature name.
        //
        // ORDER: BELOW the POS Alt+A immediately above, ABOVE the Day-Book Alt+A immediately below. The three
        // guards are disjoint today — OpenPageColumn calls ClearSubScreens (which nulls Reports) before setting
        // the page, so IsDayBookReport cannot hold while Screen.Outstandings is current, and Screen.PosBilling
        // excludes both. The position is nevertheless deliberate, because this chain is FIRST-MATCH-WINS: if that
        // invariant ever changes, the screen the operator is actually STANDING ON must win, and Outstandings sits
        // above the Day Book for exactly that reason. Ctrl+A (Accept) is a separate Control-modified arm much
        // further up, and !Control here keeps it that way.
        if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.IsOutstandingsScreen)
        {
            vm.OpenSettlementVoucherFromOutstandings();
            e.Handled = true;
            return;
        }

        // W-V2 census 11.9 — Alt+A on the RE-HOMED Bills Receivable / Bills Payable REPORT opens the settlement
        // helper page for the side on screen.
        //
        // 🔴 WITHOUT THIS ARM THE RE-HOME WOULD HAVE STRANDED A SHIPPED WORKFLOW. The menu rows "Receivables"
        // and "Payables" now open ReportKinds (so the reports finally get Ctrl+P, Ctrl+E, F2, F12, Alt+F12 and
        // Alt+K), which means nothing else routes to Screen.Outstandings any more — and that page is the only
        // place the spacebar bill multi-select and the settlement preload live. An unreachable-but-shipped
        // screen is precisely the defect census row 11.10 already records ("one shipped report nobody can
        // reach"), and re-homing without this line would have created a second instance of it in the same wave.
        //
        // ORDER: immediately BELOW the Screen.Outstandings arm above, so standing ON the settle page keeps
        // priority, and ABOVE the Day Book arm below. The guards are disjoint (one tests a page Screen, this
        // one tests Screen.Report via Reports.Kind), but this chain is first-match-wins and the ordering is
        // what keeps that true if the guards ever stop being disjoint.
        //
        // 🔴 <c>IsLiveReportPage</c> IS LOAD-BEARING AND THIS ARM SHIPPED WITHOUT IT. The kind test alone is
        // report-CONTEXT width: <see cref="MainWindowViewModel.Reports"/> stays bound BENEATH an F12 config
        // panel, an Alt+F12 sort/filter panel, an Alt+K saved-views panel and a Print Preview column, so the
        // bare pattern fired while the operator was standing INSIDE one of those and teleported them out of the
        // panel they were working in — measured, not theorised: Alt+A inside F12 over Bills Receivable landed on
        // Screen.Outstandings, and inside Print Preview over Bills Payable it did the same. IsLiveReportPage is
        // the predicate this codebase already wrote for exactly this distinction ("the live report page and no
        // other surface"), and it is the one a verb that NAVIGATES AWAY must use. Both cases are locked by
        // AltA_on_a_rehomed_outstandings_report_is_refused_while_a_column_is_stacked_over_it.
        if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.IsLiveReportPage
            && vm.Reports is { Kind: ReportKind.ReceivablesOutstanding or ReportKind.PayablesOutstanding })
        {
            vm.OpenSettlementPageFromOutstandingsReport();
            e.Handled = true;
            return;
        }

        // Alt+A on the Day Book ADDS a voucher (WI-12; Book p.431 "Add a voucher in a report"): it opens a
        // voucher-type picker beside the live Day Book (the report is NOT destroyed) and refreshes it on save.
        // Ordered AFTER the POS Alt+A so POS keeps priority, and scoped to the Day Book (IsDayBookReport) — copying
        // the Alt+K report-context pattern below — so it never hijacks Alt+A elsewhere. A no-op off the Day Book.
        // 🔴 `!IsDayBookRowHidden` matches the door: OpenAddVoucherFromReport refuses while a picker column is on
        // top, so claiming the chord there would swallow Alt+A to fire nothing. Nothing below this arm claims
        // Alt+A (the bare-letter menu arm requires KeyModifiers.None), so the fall-through is a clean no-op.
        if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.IsDayBookReport && !vm.IsDayBookRowHidden)
        {
            vm.OpenAddVoucherFromReport();
            e.Handled = true;
            return;
        }

        // Ctrl+S (RQ-8) opens the "Save View" panel over an open report — name and store the report's current
        // configuration (kind + period/as-of + detail + F12 options + sort/filter + comparative columns). Report
        // context only, so it never fires while a drill column is the active pane. Ctrl+A on the panel saves it.
        if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control) && vm.IsReportContext)
        {
            vm.OpenSaveView();
            e.Handled = true;
            return;
        }

        // W2-13a (census row 14.5) — Ctrl+B opens BASIS OF VALUES (the report Scale Factor) over the live report.
        // help.tallysolutions.com gives Ctrl+B as "To views values in different ways in a report"; the chord was
        // verified free before it was taken (every other Key.B arm in this file carries Alt, and the bare-B menu
        // quick-jump at the bottom is guarded by CanQuickJump, which excludes a report page).
        // 🔴 The guard is the EXACT condition the button-bar row is enabled on, and that is deliberate. Guarding
        // only on IsReportContext would leave the arm consuming Ctrl+B on a report that cannot scale, i.e. a key
        // that is swallowed and fires nothing beside a badge that is honestly dimmed — the two would disagree,
        // which is the defect SettlementFromOutstandingsTests exists to keep out. Here they cannot.
        // Census 11.13: the gate is SupportsBasisOfValues (Scale Factor OR Type of Bills), so Ctrl+B also opens the
        // panel on Bills Receivable / Payable, where it carries Type of Bills > Overdue Bills.
        if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && vm.IsReportContext && vm.Reports is { SupportsBasisOfValues: true })
        {
            vm.OpenBasisOfValues();
            e.Handled = true;
            return;
        }

        // Census row 2.13 — Ctrl+J opens EXCEPTION REPORTS ("Show Unused") over the live Chart of Accounts.
        // help.tallysolutions.com's Chart of Accounts page gives the route verbatim: Alt+G (Go To) > Chart of
        // Accounts > Ledgers, then "Ctrl+J (Exception Reports) > Show Unused", producing the "List of Ledgers
        // (Unused)". The chord was verified free before it was taken — this is the ONLY Key.J arm in this file.
        // 🔴 Guarded on the SAME condition OpenExceptionReports refuses on, so the key never gets swallowed on a
        // screen where it fires nothing; without the guard Ctrl+J would be consumed app-wide for no effect.
        if (e.Key == Key.J && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && vm.IsChartOfAccountsScreen)
        {
            vm.OpenExceptionReports();
            e.Handled = true;
            return;
        }

        // W28 V3 (census 5.2 / 5.7 / 5.8) — Ctrl+J on the DAY BOOK opens the vendor's three EXCEPTION REPORTS:
        // Optional Vouchers, Cancelled Vouchers, Post-Dated Vouchers. The vendor names both the chord and the
        // whole set (help.tallysolutions.com/tally-prime/accounting-financial-reports/day-book-tally/).
        //
        // 🔴 IT IS A SECOND ARM ON THE SAME CHORD, AND THE TWO CONTEXTS ARE DISJOINT BY CONSTRUCTION.
        // `IsChartOfAccountsScreen` above and `IsDayBookReport` here can never both be true — the first requires
        // Screen.ChartOfAccounts, the second requires Reports bound with Kind == DayBook — so neither rebinds the
        // other and the order of the two arms does not matter. This is the same resolution the Alt+I and Alt+A
        // context branches use (see BuildButtonBar), rather than the shadowing trap that a single arm with two
        // meanings would be.
        // 🔴 Guarded on BOTH conditions OpenExceptionReportsPicker refuses on, so the key is never swallowed on a
        // screen where it would fire nothing. The door refuses when the live report is not the Day Book AND when a
        // Day-Book picker column is already on top (its own, or the Alt+A/Alt+I voucher-type one) — the second
        // clause used to be missing here while `e.Handled = true` ran unconditionally, so with the picker open
        // Ctrl+J was consumed and did nothing, which is exactly what the sentence above claimed could not happen.
        if (e.Key == Key.J && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && vm.IsDayBookReport && !vm.IsDayBookRowHidden)
        {
            vm.OpenExceptionReportsPicker();
            e.Handled = true;
            return;
        }

        // Census 4.17, wave 16 lb (T2-198) — Ctrl+J on the MEMORANDUM REGISTER opens its two exception views,
        // cancelled and post-dated (help.tallysolutions.com/memorandum-voucher/, last updated 2026-10-22: "To view
        // the list of cancelled vouchers and post-dated vouchers, press Ctrl+J (Exception Reports)."). A third arm on
        // the chord; disjoint from both above (the register is neither the Chart of Accounts nor the Day Book), and
        // guarded on the exact predicate OpenMemorandumExceptionReports refuses on, so it is never swallowed.
        if (e.Key == Key.J && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && vm.IsMemorandumRegisterReport)
        {
            vm.OpenMemorandumExceptionReports();
            e.Handled = true;
            return;
        }

        // Census 6.12, wave 17 mc (T2-200 (5)) — Ctrl+J (Exception Reports) and Alt+J (Stat Adjustment) on the GST ANNUAL
        // COMPUTATION, the two chords help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/ names
        // there. Disjoint from the three arms above (a different report kind), and guarded on the predicate both doors
        // refuse on, so neither chord is swallowed where it would do nothing.
        // Wave 19 pd (T2-212 (5)): on a markable VOUCHER LIST of the report, Alt+J is "Accept as is" and Alt+H "Exclude
        // Vouchers" — the vendor's keys on its GSTR-3B exception lists — and they toggle the stored mark of the highlighted
        // voucher. Above the Stat Adjustment arm on purpose: on those lists the list's own verb wins; every other level of
        // the report keeps Alt+J = Stat Adjustment. Alt+H is otherwise bound only on the Chart of Accounts (disjoint).
        if (e.Key is Key.J or Key.H && e.KeyModifiers == KeyModifiers.Alt && vm.IsGstAnnualComputationMarkableList)
        {
            vm.ToggleGstAnnualComputationMark(e.Key == Key.J
                ? Apex.Ledger.Domain.GstAnnualOverride.AcceptedAsValid
                : Apex.Ledger.Domain.GstAnnualOverride.Ignored);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.J && vm.IsGstAnnualComputationReport
            && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Alt)
        {
            if (e.KeyModifiers == KeyModifiers.Control) vm.OpenGstAnnualComputationExceptionReports();
            else vm.OpenGstAnnualComputationStatAdjustment();
            e.Handled = true;
            return;
        }

        // ── 🔴 THE Alt+K SAVED-VIEWS ARM WAS DELETED HERE, AND THE HOLE IS LEFT LABELLED ON PURPOSE. ──────────
        // It read `Key.K && Alt && vm.IsReportContext` -> `vm.OpenSavedViews()`. Two things were wrong with it
        // at once, and both are fixed rather than traded:
        //   • Alt+K is the vendor's COMPANY MENU ("To open the company menu with the list of actions related to
        //     managing your company", help.tallysolutions.com/tally-prime/keyboard-shortcuts-tally/). Because
        //     this arm sat ABOVE the ShellChordTable dispatch and claimed the key on every report, the company
        //     menu — Create, Alter, Select, Shut, Users and Passwords, Password Policy, Data Vault — had NO
        //     keyboard door on any of this build's 82 report kinds. ShellChordTable's Alt+K entry had been
        //     scoped `&& !vm.IsReportContext` to stay out of this arm's way; that clause is now deleted and the
        //     chord is whole.
        //   • Saved Views itself is reached the way the vendor reaches it: Ctrl+H (Change View) > Saved Views,
        //     the arm added beside Change Mode further up. It did not lose a door, it gained the right one.
        // DO NOT RE-ADD A REPORT-SCOPED Key.K ARM HERE. If a new report feature needs a chord, take one the
        // vendor does not document, and record it in docs/invented-vs-cloned.md.

        // 🔴 Alt+P — THE VENDOR'S **PRINT MENU** (census rows 12.1 / 12.6). Vendor, verbatim: "To open the print
        // menu for printing transactions or reports." Its pair, Ctrl+P ("To print the current voucher or
        // report"), already ships and is untouched below.
        //
        // MEASURED BEFORE THIS ARM: Alt+P was INERT ON EVERY SCREEN IN THE PRODUCT. The bare-P arm below reads
        // `!e.KeyModifiers.HasFlag(KeyModifiers.Alt)`, the Ctrl+P arms require Control, and the bare-letter menu
        // quick-jump at the bottom of this handler requires `KeyModifiers == None`. No arm matched Alt+P, so a
        // documented vendor chord did nothing anywhere. Nothing is displaced by taking it.
        //
        // ORDER: above the Ctrl+P and bare-P arms, so the intent is explicit rather than incidental — the same
        // reason Alt+Y sits above bare-Y further down.
        if (e.Key == Key.P && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.IsPrintablePage && !IsTyping(e))
        {
            vm.OpenPrintMenu();
            e.Handled = true;
            return;
        }

        // Ctrl+P on an OPEN Print Preview (census 12.5) opens the Printer column — the machine's physical print
        // queues, the copy count, and Ctrl+A to spool. The vendor's own print chord is Ctrl+P
        // (help.tallysolutions.com, "How to Print Invoices/Reports in TallyPrime").
        //
        // 🔴 This MUST sit before the P/Ctrl+P preview arm below, which is guarded on `IsPrintablePage` — and
        // that predicate is deliberately TRUE while a preview column is open, because the report stays bound
        // beneath it. So Ctrl+P was already being swallowed there by an OpenPrintPreview() that immediately
        // returned ("preview already open"): the chord was consumed and did nothing. Nothing about the bare P
        // changes; only the Ctrl-modified chord, and only once a preview exists.
        if (e.Key == Key.P && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.PrintPreview && !IsTyping(e))
        {
            vm.OpenPrinter();
            e.Handled = true;
            return;
        }

        // P / Ctrl+P (RQ-9) opens the Print Preview of the CURRENT report — renders it to a de-branded PDF and
        // shows the paginated layout; "Save PDF" writes the bytes. Report context only (so the bare P never
        // fires while a drill column is active). Checked before the bare-P menu quick-jump (Profit & Loss),
        // which is guarded to menu screens, and before the Ctrl+P falls through to anything else.
        if (e.Key == Key.P && vm.IsPrintablePage && !e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !IsTyping(e))
        {
            vm.OpenPrintPreview();
            e.Handled = true;
            return;
        }

        // 🔴 Alt+E — THE VENDOR'S **EXPORT MENU** (census row 13.5). Vendor, verbatim: "To open the export menu
        // for exporting masters, transactions, or reports." Its pair is Ctrl+E, "To export the current voucher
        // or report", which is bound on a report further down this handler.
        //
        // MEASURED BEFORE THIS ARM: Alt+E WAS DOING Ctrl+E's JOB. The arm immediately below guarded only
        // `!Control`, so bare E and Alt+E BOTH opened the current-object export panel directly — the vendor's
        // menu chord silently performing the vendor's current-object verb, while the real current-object chord
        // was unreachable on a report. Both halves move in one edit, because moving either alone would leave
        // some screen with no export chord at all.
        //
        // 🔴 THIS ARM MUST SIT ABOVE THE BARE-E ARM. That arm still accepts anything that is not Control, Alt
        // included; first-match-wins is what stops it swallowing Alt+E again. The bare E is deliberately NOT
        // narrowed — it is this application's own quick key, advertised as "E: Export" on the header hint, and
        // not a vendor chord to get wrong.
        if (e.Key == Key.E && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.IsExportablePage && !IsTyping(e))
        {
            vm.OpenExportMenu();
            e.Handled = true;
            return;
        }

        // E (RQ-14/16) opens the Export panel for the CURRENT report OR master list (Chart of Accounts,
        // ledgers, stock items) — choose CSV/XLSX/PDF, folder, filename and an optional timestamp; applying
        // writes the file via Apex.Ledger.Io. Exportable-page context only (a report or a master list), and not
        // while typing in a field (so a name-entry keystroke on a master screen goes to the field, not the
        // export jump). The header hint reads "E: Export". No Ctrl — and, since the Alt+E arm above claims it
        // first, no Alt either.
        if (e.Key == Key.E && vm.IsExportablePage && !e.KeyModifiers.HasFlag(KeyModifiers.Control) && !IsTyping(e))
        {
            vm.OpenExport();
            e.Handled = true;
            return;
        }

        // 🔴 Alt+O on the E-Mail compose column — HAND THE COMPOSED mailto: TO THE OS MAIL CLIENT.
        //
        // This arm exists because `EmailComposeViewModel.MailtoUri` was a fully-computed, change-notified,
        // twice-tested property with ZERO consumers anywhere in src/: no binding, no command, and
        // `Process.Start` appeared nowhere in the repository. The panel's own summary said the mailto "opens
        // the OS mail client" and nothing in the shipped application opened anything — the dead-capability
        // shape this project has already filed twice (CostReports.BuildLedgerBreakup; MultiAccountPrintViewModel,
        // census T2-40). Alt+O and the panel's button are the two doors, and both run the one method.
        //
        // It MUST be tested before the bare-O Import arm below, which accepts Alt+O too. The two guards are
        // disjoint today (that one requires Screen.Gateway) but ordering makes the precedence explicit rather
        // than incidental — the same reason the Alt+Y arm sits above the bare-Y arm further down.
        //
        // No !IsTyping guard, per the screen-scoped Alt+letter convention established above: the caret is
        // normally IN the To/Subject/Body box when the operator wants to hand off, Alt+letter emits no
        // character, and the arm is scoped to a screen where the only meaning of O is "Open".
        if (e.Key == Key.O && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.EmailCompose)
        {
            vm.OpenMailtoInMailClient();
            e.Handled = true;
            return;
        }

        // Alt+O on the "Share via WhatsApp" column (census 14.10) — hand the prepared wa.me link to the OS.
        // The SAME verb as the arm above, on the sibling channel, so one chord means one thing across the share
        // family. It refuses (with a reason on the panel's status line) until the document has been saved,
        // because the message text NAMES the file the operator is asked to attach.
        //
        // 🔴 This arm SENDS NOTHING. It opens WhatsApp with text pre-filled; WhatsApp's link scheme carries text
        // only, so the file cannot ride it. See WhatsAppShareViewModel for why the vendor's WABA/BSP feature is
        // not buildable here and why the smaller honest thing is what ships.
        if (e.Key == Key.O && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.WhatsAppShare)
        {
            vm.ShareViaWhatsApp();
            e.Handled = true;
            return;
        }

        // O / Alt+O (Gateway → Import; RQ-20..24) opens the "Import" panel: read a canonical JSON/XML backup (or a
        // flat CSV) + choose the duplicate policy, then engine-routed apply into the open company. Only on the bare
        // Gateway cascade (a company is open, no page/voucher/master column on top, not typing) — the header hint
        // reads "O: Import". Accepts the bare O and Alt+O; never fires inside a voucher/ledger field.
        if (e.Key == Key.O && vm.CurrentScreen == Screen.Gateway
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control) && !IsTyping(e))
        {
            vm.OpenImport();
            e.Handled = true;
            return;
        }

        // Alt+Y (Data → Backup / Restore; the R-7 carve-out) opens the data-safety submenu column from anywhere,
        // INCLUDING with no company open. This MUST be tested BEFORE the bare-Y Export-Data branch below, which only
        // excludes Ctrl — an Alt+Y would otherwise fall into it and open the wrong screen.
        // 🔴 A12 review w6, F4: this arm used to require `vm.Company is not null`, so with nothing open the
        // vendor's own route — "Press Alt+Y (Data) > Backup & Restore > Restore"
        // (help.tallysolutions.com/restore-company-data/) — did nothing, and restore was reachable only through the
        // invented Company Select row (IV-140). ShowDataMenu stopped bouncing to Company Select on this branch, and
        // BuildDataColumn offers only Restore when nothing is open, so the guard protected nothing any more.
        if (e.Key == Key.Y && e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !IsTyping(e))
        {
            vm.ShowDataMenu();
            e.Handled = true;
            return;
        }

        // Ctrl+E on the Restore panel EXAMINES the chosen backup (reads its manifest; touches nothing). The
        // destructive step stays on Ctrl+A, and the VM refuses that until this has passed and the tick is on.
        if (e.Key == Key.E && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.CurrentScreen == Screen.RestoreCompany)
        {
            vm.ExamineRestore();
            e.Handled = true;
            return;
        }

        // 🔴 Ctrl+E — THE VENDOR'S **EXPORT CURRENT** (census row 13.5). Vendor, verbatim: "To export the
        // current voucher or report." Before this arm, Ctrl+E on a report did NOTHING: the only Key.E + Control
        // arm in this handler is the Restore one immediately above, scoped to Screen.RestoreCompany, so the
        // vendor's export chord was unbound on all 82 report kinds and on every master list.
        //
        // 🔴 THE RESTORE ARM IS NOT TOUCHED, AND ITS POSITION IS THE PROOF. Ctrl+E on Screen.RestoreCompany is a
        // real shipped behaviour (Examine the chosen backup; the destructive step is a separate Ctrl+A that
        // refuses until Examine has passed). This arm sits BELOW it and first-match-wins, so Restore keeps the
        // chord unconditionally — the two do not merely have disjoint-looking guards, the incumbent is
        // structurally unreachable past. ReportChordFidelityTests pins that Restore still answers to Ctrl+E.
        //
        // The guard is `IsExportablePage`, the same predicate the bare-E and Alt+E arms above use, so the chord
        // is never consumed on a screen where OpenExport would decline.
        if (e.Key == Key.E && e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && vm.IsExportablePage && !IsTyping(e))
        {
            vm.OpenExport();
            e.Handled = true;
            return;
        }

        // Y (Gateway → Export Data; RQ-19/DP-4) opens the "Export Data" panel: a canonical JSON/XML backup of the
        // whole company. Same Gateway-root guard as Import — the header hint reads "Y: Data".
        if (e.Key == Key.Y && vm.CurrentScreen == Screen.Gateway
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control) && !IsTyping(e))
        {
            vm.OpenExportData();
            e.Handled = true;
            return;
        }

        // 🔴 Alt+M — THE VENDOR'S **SHARE MENU** (census rows 13.7 / 14.10). Vendor, verbatim: "To open the Share
        // menu for sharing transactions or reports through e-mail or WhatsApp." Its pair, Ctrl+M ("To e-mail the
        // current voucher or report"), already ships on the arm immediately below and is untouched.
        //
        // MEASURED BEFORE THIS ARM: Alt+M was INERT. The only Key.M arm in this tunnel is the e-mail one below,
        // and it reads `!e.KeyModifiers.HasFlag(KeyModifiers.Alt)` — it excludes Alt by construction — so the
        // vendor's Share chord matched nothing anywhere. The W-chord remarks below already recorded that Alt+M
        // was free and that IV-64's recommended route was a channel picker on it; this is that picker.
        //
        // 🔴 THE GUARD IS IsShareablePage, NOT IsPrintablePage, AND THAT IS A CORRECTION. Printability is TRUE on
        // every master list (its third arm is TopMasterExportSource()), but NEITHER share channel can build a
        // panel from a master list — so this arm used to match on the Chart of Accounts, set e.Handled, and draw
        // a Share menu whose two rows were both inert. Matching the view model's own gate keeps Alt+M from being
        // swallowed where it cannot act. See MainWindowViewModel.IsShareablePage.
        if (e.Key == Key.M && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
            && vm.IsShareablePage && !IsTyping(e))
        {
            vm.OpenShareMenu();
            e.Handled = true;
            return;
        }

        // M / Ctrl+M (RQ-25/26) opens the "E-Mail" compose panel for the CURRENT report or the drilled voucher /
        // tax invoice — the attachment defaults to its exported PDF. The hand-off is OFFLINE: Save writes a
        // byte-stable .eml (with the attachment) or a mailto opens the OS mail client — nothing is sent. Printable
        // page context only (a report, or a voucher-detail drill), and not while typing. The header hint reads
        // "M: E-Mail". Accepts the bare M and Ctrl+M.
        if (e.Key == Key.M && vm.IsPrintablePage && !e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !IsTyping(e))
        {
            vm.OpenEmailCompose();
            e.Handled = true;
            return;
        }

        // W / Ctrl+W (census row 14.10) opens the "Share via WhatsApp" panel for the CURRENT report or the drilled
        // voucher / tax invoice — the SECOND CHANNEL on the same share seam as M, with the same IsPrintablePage
        // guard, the same not-while-typing rule and the same offline contract. The header hint reads "W: WhatsApp".
        //
        // 🔴 THIS CHORD IS INVENTED, NOT CLONED, AND IS RECORDED AS SUCH IN docs/invented-vs-cloned.md (IV-64).
        // The reference product does not put WhatsApp on its own key at all: it nests WhatsApp UNDER the same
        // Alt+M "Share" access point as E-Mail, sharing one configuration layer.
        // 🔴 CORRECTED 2026-09-07 — THIS COMMENT USED TO CLAIM "our M / Ctrl+M is already spent on the e-mail
        // compose column, so the vendor's chord could not be reused without displacing a shipped one". THAT WAS
        // FALSE. The vendor's chord is Alt+M, and Alt+M IS FREE here: the only Key.M arm in this tunnel is the
        // e-mail one above, and it reads `!e.KeyModifiers.HasFlag(KeyModifiers.Alt)` — it excludes Alt by
        // construction. W was measured free before it was taken, and that part stands; but W was NOT forced, it
        // was chosen, and IV-64's recommended route (a channel picker on the vendor's own Alt+M) costs nothing.
        // Do not present W as fidelity, and do not repeat the collision claim.
        if (e.Key == Key.W && vm.IsPrintablePage && !e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !IsTyping(e))
        {
            vm.OpenWhatsAppShare();
            e.Handled = true;
            return;
        }

        // Spacebar toggles the highlighted bill's multi-select on the Outstandings page (not while typing).
        if (e.Key == Key.Space && vm.IsOutstandingsScreen && !IsTyping(e))
        {
            vm.ToggleOutstandingSelection();
            e.Handled = true;
            return;
        }

        // Wave 20 qd (census 2.13) — Spacebar selects the highlighted master on the Chart of Accounts for Alt+D: the
        // vendor's "select one or more ledgers using Spacebar and press Alt+D (Delete)".
        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None && vm.IsChartOfAccountsScreen && !IsTyping(e))
        {
            vm.ToggleChartSelection();
            e.Handled = true;
            return;
        }

        // W2-03 (census 5.11) — Spacebar ACTIVATES / DEACTIVATES the highlighted voucher type. `!IsTyping(e)` is
        // load-bearing on this screen and not merely copied: the master carries a Name and an Abbreviation box, and
        // without the guard a space typed into either would silently switch a voucher type off.
        if (e.Key == Key.Space && !IsTyping(e) && vm.ToggleHighlightedVoucherTypeActive())
        {
            e.Handled = true;
            return;
        }

        // census 8.13 — the Import Bank Statement page owns F7 / Alt+F7 / R while it is the current screen
        // (help.tallysolutions.com/auto-create-vouchers/: "F7 Create Vch/Multi-Vch", "Alt+F7 Create
        // Voucher(Consolidate)", "R Mark as Regular & Reconcile").
        //
        // 🔴 PLACED HERE, ABOVE THE GLOBAL MODIFIER BLOCKS, DELIBERATELY. Bare F7 and Alt+F7 are both already
        // spent globally (Journal, and Stock Journal / Manufacturing Journal), so without a page-scoped arm ahead
        // of them this page's two vendor chords would open an inventory voucher instead. The guard is the screen,
        // so every other page behaves exactly as before — the same shape as the `Key.F9 when vm.IsReorderStatusReport`
        // arm below. R additionally needs `!IsTyping(e)`: this page carries a CSV-path text box, and an "r" typed
        // into it must not post a batch of pending vouchers.
        if (vm.CurrentScreen == Screen.BankStatementImport && vm.BankStatementImport is { } statementImport)
        {
            var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            switch (e.Key)
            {
                case Key.F7 when alt && !ctrl:
                    statementImport.CreateConsolidatedVoucherForSelection(); e.Handled = true; return;
                case Key.F7 when !alt && !ctrl:
                    statementImport.CreateVouchersForSelection(); e.Handled = true; return;
                case Key.R when !alt && !ctrl && !IsTyping(e):
                    statementImport.MarkSelectedAsRegular(); e.Handled = true; return;
            }
        }

        // Inventory/order voucher shortcuts (modifier + F-key). Checked before the plain F-key switch so a
        // modified F-key never falls through to its bare-key report/voucher action.
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            switch (e.Key)
            {
                // Ctrl+F9 on the Reorder Status report raises a Purchase Order pre-filled from the selected row
                // (item + main location + Order-to-be-Placed qty; RQ-53). Checked before the blank-PO shortcut.
                case Key.F9 when vm.IsReorderStatusReport: vm.RaisePurchaseOrderFromReorder(); e.Handled = true; return;
                case Key.F9: vm.OpenInventoryVoucher(Apex.Ledger.Domain.VoucherBaseType.PurchaseOrder); e.Handled = true; return;
                // Census 11.9 (wave 17, track mb): Ctrl+F8 on Group Outstandings is Bill-wise — "Press Ctrl+F8
                // (Bill-wise) to view the due date, number of days overdue, and so on for each bill."
                // (help.tallysolutions.com/manage-receivables-outstanding-tally/). Checked before the global Sales Order.
                case Key.F8 when vm.IsGroupOutstandingsReport:
                    vm.SetGroupOutstandingsLevel(billWise: true); e.Handled = true; return;
                case Key.F8: vm.OpenInventoryVoucher(Apex.Ledger.Domain.VoucherBaseType.SalesOrder); e.Handled = true; return;
                case Key.F6: vm.OpenInventoryVoucher(Apex.Ledger.Domain.VoucherBaseType.RejectionIn); e.Handled = true; return;
                case Key.F5: vm.OpenInventoryVoucher(Apex.Ledger.Domain.VoucherBaseType.RejectionOut); e.Handled = true; return;
                // Ctrl+F7 Physical Stock — TallyPrime's official key ("To open Physical Stock | Ctrl+F7"). The type
                // was seeded and rendered as "F10", which in this app opens the Other Vouchers menu, while Ctrl+F7
                // was bound to nothing: the UI advertised a route that did not exist. Ctrl+F7 was free — this block
                // previously handled only F5/F6/F8/F9, and Key.F7 appears nowhere else under Control — so nothing is
                // shadowed. (F10 deliberately stays Apex's Other Vouchers menu: it is the only route to Memorandum,
                // Reversing Journal and the four Job Work types, and re-cutting it to TallyPrime's voucher/master
                // list would break a working, discoverable route to chase a label. Decision D7 option A / X6.)
                case Key.F7: vm.OpenInventoryVoucher(Apex.Ledger.Domain.VoucherBaseType.PhysicalStock); e.Handled = true; return;
            }
        }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            // Report parameter shortcuts (RQ-1/RQ-2) take priority while a report is the active page: Alt+F1
            // toggles detailed↔summary, Alt+F2 sets the period window. Checked before the inventory Alt+F
            // shortcuts so they never fire on a report page.
            if (vm.IsReportContext)
            {
                switch (e.Key)
                {
                    case Key.F1: vm.ReportToggleDetailed(); e.Handled = true; return;
                    case Key.F2: vm.ReportSetPeriod(); e.Handled = true; return;
                    // Alt+F12 opens the RQ-3 Sort/Filter panel. Placed with the report shortcuts and before
                    // the inventory Alt+F block so it never collides with the inventory voucher hotkeys.
                    case Key.F12: vm.OpenReportSortFilter(); e.Handled = true; return;
                }
            }

            switch (e.Key)
            {
                // Alt+F5 Debit Note / Alt+F6 Credit Note (WI-12; catalog §"Alt+F5 Debit Note · Alt+F6 Credit Note").
                // The §34 CN/DN entry screens are fully implemented but had no key route; these bind the advertised
                // accelerators to the existing accounting voucher entry. Checked before the inventory Alt+F kinds and
                // after the report-context Alt+F block above so a report page's Alt+F1/F2/F12 still win.
                // Census 4.17 clause (2), wave 15 track kc — on a memorandum's alteration screen the two note keys
                // CHANGE THE MEMO'S VOUCHER TYPE, like F4-F9 do there (IV-450), instead of opening a fresh note.
                case Key.F5 when vm.IsAlteringMemorandum:
                    vm.ChooseMemorandumConvertTarget(Apex.Ledger.Domain.VoucherBaseType.DebitNote); e.Handled = true; return;
                case Key.F6 when vm.IsAlteringMemorandum:
                    vm.ChooseMemorandumConvertTarget(Apex.Ledger.Domain.VoucherBaseType.CreditNote); e.Handled = true; return;
                case Key.F5: vm.OpenVoucher(Apex.Ledger.Domain.VoucherBaseType.DebitNote); e.Handled = true; return;
                case Key.F6: vm.OpenVoucher(Apex.Ledger.Domain.VoucherBaseType.CreditNote); e.Handled = true; return;
                case Key.F9: vm.OpenInventoryVoucher(Apex.Ledger.Domain.VoucherBaseType.ReceiptNote); e.Handled = true; return;
                case Key.F8: vm.OpenInventoryVoucher(Apex.Ledger.Domain.VoucherBaseType.DeliveryNote); e.Handled = true; return;
                // Alt+F7 (RQ-53): a Manufacturing Journal is a Stock-Journal-derived type, so once the BOM feature
                // is on (F12 "Set Components (BOM)") Alt+F7 opens the Manufacturing Journal; otherwise it stays the
                // plain Stock Journal, so a non-BOM company is unaffected.
                case Key.F7 when vm.Company is { SetComponentsBom: true }:
                    vm.OpenManufacturingJournal(); e.Handled = true; return;
                case Key.F7: vm.OpenInventoryVoucher(Apex.Ledger.Domain.VoucherBaseType.StockJournal); e.Handled = true; return;
            }
        }

        // F12 on an open voucher/invoice print-preview opens the RQ-12 print-config panel (title override,
        // narration on/off, copy marking). Checked before the report F12 so it never re-opens report config.
        if (e.Key == Key.F12 && vm.CurrentScreen == Screen.PrintPreview
            && !e.KeyModifiers.HasFlag(KeyModifiers.Alt) && !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            vm.OpenPrintConfig();
            e.Handled = true;
            return;
        }

        // Bare F2 / F12 on a report page act on the report (RQ-1 as-of, RQ-6 configuration) rather than the
        // global button bar. Checked before the general switch. Ctrl+A on the open F12 panel applies it.
        if (vm.IsReportContext && !e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            switch (e.Key)
            {
                case Key.F2: vm.ReportSetAsOf(); e.Handled = true; return;
                case Key.F12: vm.OpenReportConfig(); e.Handled = true; return;
                // F8 on the Reorder Status report toggles the "reorder only" filter (RQ-53). Checked before the
                // bare-F8 global button-bar action so it never falls through on that report.
                case Key.F8 when vm.IsReorderStatusReport: vm.ReportToggleReorderOnly(); e.Handled = true; return;
                // F8 on the supplier Payment Advice narrows it to the reconciled payments (census 8.7;
                // help.tallysolutions.com/payment-advice/). Same door, same reason: checked before the bare-F8
                // global button-bar action so it never falls through on this report.
                case Key.F8 when vm.IsSupplierPaymentAdviceReport:
                    vm.ReportToggleAdviceReconciledOnly();
                    e.Handled = true;
                    return;
                // F8 on either half of the Cheque Register is the vendor's "Cheque Status Filter" (census 8.5;
                // help.tallysolutions.com/cheque-register/, "View Cheques with Specific Statuses"). Same door and
                // same ordering as the two arms above.
                case Key.F8 when vm.IsChequeRegisterReport:
                    vm.ReportCycleChequeStatusFilter();
                    e.Handled = true;
                    return;
                // F8 on the Memorandum Register (census 4.17, wave 16 lb, "press F8 (Columnar)") needs NO arm here:
                // the button bar's single F8 row IS "Columnar" on that report (BuildButtonBar), and the bare-F8
                // Fire(vm, "F8") below runs it. An arm here was measured redundant (disabling it left every
                // F8 test green), so it is not kept as a second, unpinnable door.
                // F5 on the Deposit Slip switches Cash ⇄ Cheque (census 8.6;
                // help.tallysolutions.com/deposit-slips/). 🔴 SCOPED TO THAT REPORT AND CHECKED FIRST, because
                // the global F5 is the Payment voucher — without this guard F5 would open a Payment over the
                // slip, which is the exact "global chord shadows a report chord" trap the F4/Contra note records.
                case Key.F5 when vm.IsDepositSlipReport:
                    vm.ReportToggleDepositSlipKind();
                    e.Handled = true;
                    return;
                // F5 on Group Outstandings (census 11.9, wave 17 mb: "Press F5 (Ledger-wise) to view the outstanding
                // amount for each customer/supplier.") needs NO arm here, for the reason the Memorandum F8 note above
                // gives: the button bar's single F5 row IS "Ledger-wise" on that report, and the bare-F5
                // Fire(vm, "F5") below runs it. An arm here was measured redundant (mutation M1 left every test green).
                // Wave 16 la (census 6.12 O2/O3): F5 on the GST Annual Computation's HSN/SAC summary switches
                // Summary View ⇄ Registration Period View (help.tallysolutions.com/tally-prime/india-gst/
                // gst-annual-computation-tally/: "Press F5 to switch between Summary View and Registration Period
                // View."). Scoped and checked before the global F5 (Payment) for the Deposit Slip's reason.
                case Key.F5 when vm.IsGstAnnualComputationHsnViewReport:
                    vm.ReportToggleGstAnnualComputationHsnView();
                    e.Handled = true;
                    return;
            }
        }

        switch (e.Key)
        {
            // The !IsPickerOpen guard is the USER CONTRACT: arrows must work on every screen INCLUDING inside a
            // dropdown. Without it this tunnel consumed both keys before the open popup could see them — measured
            // on Ledger Creation with a 26-row picker open: `BEFORE down: pickerSel=25 open=True` ->
            // `AFTER down: pickerSel=25 open=True`, with `bubble: Down handled=True src=ComboBoxItem`. The
            // highlight could not be moved by keyboard AT ALL, which made the Enter/Escape yields below very
            // nearly pointless — an operator could reach a dropdown but never navigate it.
            //
            // !IsTyping alone does not cover this: it tests `e.Source is TextBox`, and with a dropdown open
            // e.Source is a ComboBoxItem. Same blind spot that left Left (below) unguarded.
            //
            // NARROWNESS: with NO dropdown open these arms are untouched, and they are the Miller-column
            // navigation — the most-used key pair in the app. Arrows_with_no_picker_open_still_move_the_cascade_selection
            // locks that direction (measured Gateway: selIdx 1 -> 2 on Down, back to 1 on Up).
            // Census 3.9 (wave-8 review F1): the M BOM screen opens with the caret in its new-name box, so the
            // !IsTyping arms below would swallow the arrows and the existing names could no longer be walked.
            // A one-line box has no use for Up/Down, so on THIS box only they move the BOM-name highlight. Scoped
            // to the box by name: every other TextBox keeps the !IsTyping behaviour untouched.
            case Key.Up when vm.CurrentScreen == Screen.BomNameList && IsBomNameListNewNameBox(e):
                vm.MoveUp();
                e.Handled = true;
                break;
            case Key.Down when vm.CurrentScreen == Screen.BomNameList && IsBomNameListNewNameBox(e):
                vm.MoveDown();
                e.Handled = true;
                break;
            case Key.Up when !IsTyping(e) && !IsPickerOpen(e):
                vm.MoveUp();
                ScrollReportHighlightIntoView(vm);
                ScrollChartHighlightIntoView(vm);
                e.Handled = true;
                break;
            case Key.Down when !IsTyping(e) && !IsPickerOpen(e):
                vm.MoveDown();
                ScrollReportHighlightIntoView(vm);
                ScrollChartHighlightIntoView(vm);
                e.Handled = true;
                break;
            // Right / Enter drills into the highlighted item (adds the column to the right and moves
            // focus there). Right is a navigation key only when not editing a text field.
            case Key.Right when !IsTyping(e):
                vm.DrillIn();
                e.Handled = true;
                break;
            // V3 — USER DECISION: "Enter opens it." Enter on a FOCUSED, CLOSED picker OPENS its dropdown. This
            // arm MUST precede BOTH Enter arms below, because on a focused closed picker each of them would
            // otherwise claim the key: on a master screen the next arm raises "Accept …? (Y/N)" (measured), and
            // on any screen the ActivateSelected arm drills the cascade. Placing it here makes Enter open the
            // picker instead — and only then; the guards below still stand for every other Enter.
            //
            // NARROWNESS — three ways it is scoped so nothing else moves:
            //   • IsPickerFocusedClosed matches ONLY a ComboBox that holds focus AND is closed. A menu/cascade
            //     column focuses a menu row (not a ComboBox), so Enter still drills there
            //     (Enter_on_a_menu_column_still_drills_the_cascade); with nothing focused e.Source is the
            //     MainWindow, so the no-picker master prompt is untouched
            //     (Enter_with_no_picker_open_still_raises_the_master_accept_prompt).
            //   • It requires the dropdown CLOSED, so an already-OPEN picker is excluded — the !IsPickerOpen
            //     yields below keep owning Enter there (commit the highlighted row + close), which is what lets
            //     open→Down→commit compose (Enter_opens_then_Down_highlights_then_Enter_commits_and_closes).
            //   • !IsAcceptPromptOpen keeps the :261 confirmation arm the owner of Enter while a prompt is up.
            // e.Handled stops fall-through to the arms below AND stops the ComboBox toggling the dropdown shut.
            case Key.Enter when !vm.IsAcceptPromptOpen && IsPickerFocusedClosed(e):
                OpenFocusedPicker(e);
                e.Handled = true;
                break;
            // WI-11: Enter on a master screen ASKS before saving ("Accept Ledger? (Y/N)") instead of committing
            // silently. Ctrl+A is unaffected — it has its own arm far above and still saves outright. Guarded on
            // the prompt not already being up so Enter cannot stack a second confirmation; every other Enter
            // (cascade navigation, drill-in, non-master pages) falls through to ActivateSelected exactly as before.
            // The guard is deliberately SIDE-EFFECT-FREE — it only reads state. RequestMasterAccept (which
            // RAISES the prompt) is called in the body, never in the `when` clause: a pattern-match guard that
            // mutates would raise a confirmation as a side effect of merely testing this arm, and would silently
            // change meaning the moment anyone appended another condition after it.
            // The !IsPickerOpen guard is the D1 fix. With a dropdown OPEN this arm used to fire, so an operator
            // who picked a row and pressed Enter got "Accept Ledger? (Y/N)" over a still-open dropdown instead
            // of their selection (measured on Ledger Creation:
            // `AFTER enter: open=True promptOpen=True promptText='Accept Ledger? (Y/N)'`). Live on all 24
            // IsMasterAcceptScreen screens. Enter now falls through to the dropdown, which owns it.
            case Key.Enter when vm.IsMasterAcceptScreen && !vm.IsAcceptPromptOpen && !IsPickerOpen(e):
                vm.RequestMasterAccept();
                e.Handled = true;
                break;
            // The SAME guard is load-bearing here, and not decoration: without it the arm above merely hands the
            // stolen Enter to this one — the prompt stops appearing but the key is still consumed and the
            // dropdown still never sees it. Both arms must yield for Enter to actually reach the picker.
            // 🔴 `viaAcceptChord: false` — THE ONE CALL SITE IN THE APP THAT OPTS OUT, AND IT IS LOAD-BEARING.
            // This arm is reached by a BARE Enter, after the `DrillSelectedRow` arm at :415 has already declined
            // the key. On a matrix report DrillSelectedRow ALWAYS declines (Rows is empty), so without this flag
            // an Enter aimed at a drill reaches ActivateSelected's `case Screen.Report when …` arms — one of
            // which POSTS A JOURNAL VOUCHER. Measured before the flag existed: one Enter on the re-homed
            // Gratuity Provision register took the voucher count 0 -> 1, with no confirmation, on the key that
            // means "drill" on every other report in the product. Ctrl+A (:537) and the WI-11 "Y" confirmation
            // both keep the default `true`, so the ~40 accept screens are untouched.
            case Key.Enter when !IsPickerOpen(e):
            {
                var fromCopyBom = vm.CurrentScreen == Screen.CopyBomDetails;
                vm.ActivateSelected(viaAcceptChord: false);
                AfterCopyBomApplied(vm, fromCopyBom);
                e.Handled = true;
                break;
            }
            // Left / Esc removes the rightmost column (focus returns to the previous column). Left is a
            // navigation key only when not editing a text field (there it moves the caret).
            //
            // The !IsPickerOpen guard is the SAME D2 fix as on Escape below, and it belongs here for the same
            // reason: this comment calls Left and Esc one pair, and they must be guarded as one pair. Guarding
            // only Escape left this arm reachable with a dropdown open, because !IsTyping tests
            // `e.Source is TextBox` and an open dropdown makes e.Source a ComboBoxItem. Measured, and
            // byte-identical to the D2 work-loss: `BEFORE left: columns=2 screen=LedgerMaster
            // ledgerMasterNull=False dropDownOpen=True` -> `AFTER left: columns=1 screen=Gateway
            // ledgerMasterNull=True` — one Left aimed at the dropdown discarded the half-typed ledger.
            //
            // As with Escape the guard is OPEN and not "focused": a closed picker must still let Left pop the
            // column in one press, or ~157 form screens lose a keyboard exit
            // (Left_on_a_CLOSED_picker_still_pops_the_column_in_one_press locks it).
            case Key.Left when !IsTyping(e) && !IsPickerOpen(e):
                if (vm.CurrentScreen == Screen.CopyBomDetails) FocusNamedAfterPop("BomMasterRoot");
                vm.Back();
                // Census 3.9 (IV-227), the same refocus as the Escape arm below: the components screen opens with
                // focus on its root, which is exactly where Left pops, so without this the M BOM list came back
                // with no focused element and a typed new BOM name was dropped (review W9-fb F1).
                if (vm.CurrentScreen == Screen.BomNameList) FocusBomNameListNewName();
                e.Handled = true;
                break;
            // The !IsPickerOpen guard is the D2 fix. This arm was completely unguarded, so ONE Escape aimed at
            // closing a dropdown also popped the Miller column and destroyed the in-progress master (measured on
            // Ledger Creation: `BEFORE esc: columns=2 screen=LedgerMaster` -> `AFTER esc: columns=1
            // screen=Gateway ledgerMasterNull=True` — a half-typed ledger discarded by a keystroke the operator
            // aimed at the dropdown). Escape is TWO presses by settled contract: the first closes the dropdown
            // (the ComboBox does that itself once this arm yields), the second reaches Back() and pops.
            //
            // The guard is IsPickerOpen and NOT IsTyping / "a picker is focused": a CLOSED picker leaves Escape
            // unhandled (measured), so if this arm yielded on mere focus there would be no keyboard way out of a
            // form column on ~157 screens.
            case Key.Escape when !IsPickerOpen(e):
                // Census 3.9 (review W9-fb F2): Escape on Copy BoM Details removes the focused panel; give the
                // components screen beneath its keyboard context back rather than leave nothing focused.
                if (vm.CurrentScreen == Screen.CopyBomDetails) FocusNamedAfterPop("BomMasterRoot");
                vm.Back();
                // Census 3.9 (IV-227): Escape from the components screen now lands back on the M BOM list, whose
                // new-name box is still attached, so its attach-time focus does not run again. Put the caret back.
                if (vm.CurrentScreen == Screen.BomNameList) FocusBomNameListNewName();
                e.Handled = true;
                break;

            // F-key button bar (mirrors the right panel).
            case Key.F1: Fire(vm, "F1"); e.Handled = true; break;
            case Key.F2: Fire(vm, "F2"); e.Handled = true; break;
            case Key.F3: Fire(vm, "F3"); e.Handled = true; break;
            case Key.F4: Fire(vm, "F4"); e.Handled = true; break;
            case Key.F5: Fire(vm, "F5"); e.Handled = true; break;
            case Key.F6: Fire(vm, "F6"); e.Handled = true; break;
            case Key.F7: Fire(vm, "F7"); e.Handled = true; break;
            case Key.F8: Fire(vm, "F8"); e.Handled = true; break;
            case Key.F9: Fire(vm, "F9"); e.Handled = true; break;
            // Wave 20 qd — on the Chart of Accounts F10 is the vendor's "F10 (Other Master)". First, or the arm below
            // would leave the chart for a voucher menu.
            case Key.F10 when vm.IsChartOfAccountsScreen && !IsTyping(e):
                vm.OpenChartOtherMaster(); e.Handled = true; break;
            // F10 opens the "Other Vouchers" menu (Transactions → Vouchers → Other Vouchers) — the route to the
            // Job Work In/Out Order + Material In/Out screens (Phase 6 slice 8; RQ-45/RQ-53). Menu context only,
            // never while typing in a field.
            case Key.F10 when vm.Company is not null && !IsTyping(e):
                vm.ShowOtherVouchersMenu(); e.Handled = true; break;
            case Key.F11: Fire(vm, "F11"); e.Handled = true; break;
            case Key.F12: Fire(vm, "F12"); e.Handled = true; break;

            // Report quick letters — only on the menu screens (never while entering a voucher /
            // ledger, where the letter is meant for the field, not a report jump).
            case Key.B when CanQuickJump(vm, e): Fire(vm, "B"); e.Handled = true; break;
            case Key.P when CanQuickJump(vm, e): Fire(vm, "P"); e.Handled = true; break;
            case Key.T when CanQuickJump(vm, e): Fire(vm, "T"); e.Handled = true; break;
            case Key.D when CanQuickJump(vm, e): Fire(vm, "D"); e.Handled = true; break;
        }

        // WI-9 / WI-2 — the bare-letter menu arm, LAST on purpose.
        //
        // Placed at the very end of the first-match-wins chain so it cannot shadow a single accelerator that
        // already shipped: every earlier arm (Ctrl+A, Alt+X, the report Alt+F1/F2/F12, the E/O/Y/M/P panels, the
        // B/P/T/D quick-jumps, the F-key bar) gets the keystroke first and only an UNCLAIMED letter reaches here.
        //
        // What it then does depends on the focused column's KIND, which is how WI-2 and WI-9 stop fighting over
        // the same keystroke: on an AUTHORED menu column the letter activates the row that owns it as a hotkey
        // (the letter painted red); on a DATA-DRIVEN picker column it filters the list (type-ahead) instead.
        // MainWindowViewModel.HandleMenuLetter owns that decision and returns false when nothing claimed the
        // letter, leaving the event unhandled so behaviour elsewhere is unchanged.
        if (!e.Handled && !IsTyping(e)
            && e.KeyModifiers == KeyModifiers.None
            && TryGetLetter(e.Key, out var letter)
            && vm.HandleMenuLetter(letter))
        {
            e.Handled = true;
        }
    }

    /// <summary>Maps a bare A–Z key to its letter; false for anything else (digits, F-keys, navigation).</summary>
    private static bool TryGetLetter(Key key, out char letter)
    {
        if (key >= Key.A && key <= Key.Z)
        {
            letter = (char)('A' + (key - Key.A));
            return true;
        }
        letter = '\0';
        return false;
    }

    private static bool IsTyping(KeyEventArgs e) => e.Source is TextBox;

    /// <summary>
    /// True when the keystroke originated inside a picker whose dropdown is currently OPEN — the state in which
    /// Up, Down, Enter, Left and Escape belong to the dropdown, not to this window.
    ///
    /// <para><b>The five arms that consult it, and why they are exactly these five.</b> Up/Down move the
    /// highlight INSIDE the popup (the settled contract that arrows work on every screen, dropdowns included);
    /// Enter takes the highlighted row; Left and Escape are the two documented keyboard exits from a form column
    /// and must not pop it while a popup is up. Every one of those was measured being stolen by this tunnel. The
    /// F-key bar is deliberately NOT guarded — F4 stays Contra with a dropdown open, and a test pins it.</para>
    ///
    /// <para><b>Why the parent walk.</b> Once a dropdown opens, focus moves into the popup, so
    /// <c>e.Source</c> is a <c>ComboBoxItem</c> (measured) and never the <c>ComboBox</c> itself — a plain
    /// <c>e.Source is ComboBox</c> test would miss every case this guard exists for.</para>
    ///
    /// <para><b>Why "open" and not "focused".</b> Left and Escape are the only two keyboard exits from a form
    /// column. A picker that is merely focused but CLOSED must still let both reach <c>Back()</c>, or ~157
    /// screens lose their keyboard route out. Requiring <c>IsDropDownOpen</c> keeps the guard to exactly the
    /// state where the popup has something to do with the key. This is deliberately NOT a widening of
    /// <see cref="IsTyping"/>: that predicate answers a different question (is the operator typing into a text
    /// field) and reaches far more arms.</para>
    ///
    /// <para><b>Scope note.</b> Under Avalonia's headless platform the popup is hosted in the same top-level, so
    /// this window tunnel sees the keystroke and the guard is what stops it. On Win32 the popup may live in a
    /// separate <c>PopupRoot</c>, in which case the tunnel never runs and the guard is simply inert — it cannot
    /// make that case worse.</para>
    /// </summary>
    private static bool IsPickerOpen(KeyEventArgs e)
    {
        for (var c = e.Source as StyledElement; c is not null; c = c.Parent)
            if (c is ComboBox { IsDropDownOpen: true }) return true;
        return false;
    }

    /// <summary>
    /// True when the keystroke originated on a picker that IS focused but whose dropdown is CLOSED — the state
    /// in which V3 ("Enter opens it.") turns Enter into an OPEN gesture. This is the exact complement of
    /// <see cref="IsPickerOpen"/> on the open/closed axis: that guard yields keys to an OPEN popup; this one
    /// arms Enter for a CLOSED, focused picker. Kept a sibling predicate deliberately — it must NOT widen
    /// <see cref="IsTyping"/> (which answers a different question and reaches ~157 screens).
    /// <para><b>Why the focus requirement.</b> A keyboard event's <c>Source</c> is the focused element, so a
    /// closed ComboBox on its logical-parent chain already contains focus; requiring
    /// <c>IsKeyboardFocusWithin</c> as well pins that intent and refuses to fire on a closed picker that merely
    /// happens to be an ancestor of some other focused control. Measured on the real window: a focused closed
    /// picker gives <c>e.Source = ComboBox</c> with <c>IsFocused = IsKeyboardFocusWithin = true</c>.</para>
    /// </summary>
    private static bool IsPickerFocusedClosed(KeyEventArgs e) => FocusedClosedPicker(e) is not null;

    /// <summary>The focused, CLOSED <see cref="ComboBox"/> the key originated on, or null — the single walk
    /// that backs both <see cref="IsPickerFocusedClosed"/> and <see cref="OpenFocusedPicker"/>.</summary>
    private static ComboBox? FocusedClosedPicker(KeyEventArgs e)
    {
        for (var c = e.Source as StyledElement; c is not null; c = c.Parent)
            if (c is ComboBox { IsDropDownOpen: false } cb && cb.IsKeyboardFocusWithin) return cb;
        return null;
    }

    /// <summary>Opens the focused, closed picker the key originated on (the V3 "Enter opens it." action).</summary>
    private static void OpenFocusedPicker(KeyEventArgs e)
    {
        if (FocusedClosedPicker(e) is { } picker) picker.IsDropDownOpen = true;
    }

    /// <summary>
    /// Resolves the inventory-voucher line the key event originated on by walking the control tree up from the
    /// key source to the first element whose DataContext is an <see cref="InventoryVoucherLineViewModel"/> — so
    /// Alt+B on a specific row targets that row. Returns null when the key came from outside any line row.
    /// </summary>
    private static InventoryVoucherLineViewModel? FocusedInventoryLine(KeyEventArgs e)
    {
        for (var c = e.Source as StyledElement; c is not null; c = c.Parent)
            if (c.DataContext is InventoryVoucherLineViewModel line)
                return line;
        return null;
    }

    /// <summary>
    /// Report quick-letters fire only on menu screens, never while typing in a field, and only for a
    /// keystroke carrying NO modifier at all.
    ///
    /// <para><b>The modifier hole this closes (Phase 10.11 S1).</b> This predicate tested only
    /// <c>IsMenuScreen &amp;&amp; !IsTyping(e)</c>, and the <c>switch (e.Key)</c> that consults it tests no
    /// modifiers either — so all four quick-jumps fired for EVERY chord no earlier arm had already claimed.
    /// Measured on Company Select (the one screen they are reachable on: once a company is open
    /// <c>IsGatewayCascade</c> is true and <see cref="MainWindowViewModel.IsMenuScreen"/> is false):
    /// <b>Alt+D opened the Day Book</b>, and so did Ctrl+D and Shift+D; Alt+B/Alt+P/Alt+T opened their
    /// reports too. The fix belongs HERE and not on the four arms — a per-arm fix on D would have left three
    /// survivors.</para>
    ///
    /// <para><b>Why it had to be its own change, ahead of everything else in the phase.</b> A later slice
    /// binds <b>Alt+D to DELETE</b>. Binding a destructive verb on top of a chord that already fires a
    /// navigation would make a stray Alt+D both destructive and ambiguous — which one won would depend on
    /// the screen. The hole is closed first so Alt+D is genuinely unclaimed when delete arrives.</para>
    ///
    /// <para><b>Why <c>== KeyModifiers.None</c> and not merely "no Alt".</b> It is the identical predicate
    /// the WI-2/WI-9 bare-letter menu arm at the end of this handler already uses, so "bare letter" means one
    /// thing in both places. It deliberately excludes Shift as well: a quick-jump is a bare-letter
    /// accelerator, and admitting Shift would leave the same class of hole open on the next chord anyone
    /// binds. Nothing else changes — with no modifier held these four arms behave exactly as before, which
    /// <c>Bare_D_on_company_select_still_opens_the_day_book</c> and its B/P/T sibling pin.</para>
    /// </summary>
    private static bool CanQuickJump(MainWindowViewModel vm, KeyEventArgs e)
        => vm.IsMenuScreen && !IsTyping(e) && e.KeyModifiers == KeyModifiers.None;

    private static void Fire(MainWindowViewModel vm, string key)
    {
        foreach (var b in vm.ButtonBar)
            if (b.Key == key)
            {
                if (b.Enabled) b.Action();
                return;
            }
    }

    private void OnCreateCompanyClick(object? sender, RoutedEventArgs e)
        => Vm?.CreateCompany();

    /// <summary>
    /// Dismisses the user-ruling-26 upgrade banner — the notice that this book's closing stock value moved when
    /// it was migrated off the retired Last-Sale-Cost basis at schema v65.
    ///
    /// <para>Dismissal is session-local by design: it does NOT clear the per-item remediation marker, so the
    /// warning returns on the next open and the record that the figures were restated is never destroyed. See
    /// <c>MainWindowViewModel.DismissValuationRemediationWarning</c>.</para>
    /// </summary>
    private void OnDismissValuationRemediationWarningClick(object? sender, RoutedEventArgs e)
        => Vm?.DismissValuationRemediationWarning();

    /// <summary>
    /// The bank ledger master's <b>Add book</b> button (census 8.5). The view model is reached through the
    /// button's own DataContext rather than through <c>Vm</c>: this block lives inside the ledger master's
    /// DataTemplate, so the nearest DataContext IS the <c>LedgerMasterViewModel</c>, and going via the shell
    /// would need a second property that could drift out of step with the template.
    /// </summary>
    private void OnAddChequeBookClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is LedgerMasterViewModel vm) vm.AddChequeBook();
    }

    /// <summary>The bank ledger master's <b>Remove</b> button for the selected cheque book (census 8.5).</summary>
    private void OnRemoveChequeBookClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is LedgerMasterViewModel vm) vm.RemoveChequeBook();
    }

    private void OnAcceptCompanyProfileClick(object? sender, RoutedEventArgs e)
        => Vm?.AlterCompany?.Accept();

    /// <summary>
    /// The voucher-entry screen's on-screen <b>Accept</b> button. Phase 10.11 S5d routed it through the shell's
    /// single accept decision instead of calling <c>VoucherEntry.Accept()</c> directly: the same screen now serves
    /// entry AND alteration, and <c>Accept</c> HARD-REFUSES on an altering one, so the button and Ctrl+A would
    /// have disagreed the moment alteration became reachable.
    /// </summary>
    private void OnAcceptVoucherClick(object? sender, RoutedEventArgs e)
        => Vm?.AcceptVoucherEntryOrAlteration();

    /// <summary>
    /// The voucher-entry screen's "Cancel (Esc)" button — it <b>ABANDONS THE ENTRY SCREEN</b> (discards a
    /// half-keyed voucher and pops its column), which is <see cref="MainWindowViewModel.AbandonEntry"/>.
    ///
    /// <para>🔴 <b>It was called <c>OnCancelVoucherClick</c> and that name is now actively wrong.</b> Phase 10.11
    /// S3 renamed the view-model verb <c>CancelVoucher</c> → <c>AbandonEntry</c> because <b>Alt+X now means
    /// CANCEL A POSTED VOUCHER</b> — a different, destructive act on a document that is already on the books — and
    /// S4 adds a real <b>DELETE</b> verb beside it. Leaving a handler named "cancel voucher" that actually abandons
    /// an entry screen put three different meanings on two names, in the one slice where the difference between
    /// "throw away what I am typing", "void a posted document" and "remove a posted document" has to be exact.</para>
    ///
    /// <para><b>Renaming this is not cosmetic: a XAML <c>Click=</c> binds by NAME at RUNTIME</b>, so renaming the
    /// method without renaming the binding (or the reverse) compiles clean, ships, and fails only when a user
    /// clicks the button. Both were changed together, and
    /// <c>XamlClickHandlerBindingTests</c> now proves every <c>Click=</c> in the window resolves to a declared
    /// handler, so the next half-rename is caught by a test instead of by an operator.</para>
    /// </summary>
    private void OnAbandonVoucherEntryClick(object? sender, RoutedEventArgs e)
        => Vm?.AbandonEntry();

    private void OnAddVoucherLineClick(object? sender, RoutedEventArgs e)
        => Vm?.AddVoucherLine();

    private void OnAddItemInvoiceLineClick(object? sender, RoutedEventArgs e)
        => Vm?.AddItemInvoiceLine();

    private void OnAddAccountingInvoiceLineClick(object? sender, RoutedEventArgs e)
        => Vm?.AddAccountingInvoiceLine();

    /// <summary>Removes the Particulars row the clicked "✕" belongs to (the button's own DataContext IS that row).</summary>
    private void OnRemoveAccountingInvoiceLineClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.VoucherEntry is { } entry && (sender as Control)?.DataContext is AccountingInvoiceLineViewModel row)
            entry.RemoveAccountingInvoiceLine(row);
    }

    /// <summary>T2-238 (2): removes the additional-ledger row the clicked "✕" belongs to.</summary>
    private void OnRemoveItemLedgerClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.VoucherEntry is { } entry && (sender as Control)?.DataContext is AdditionalCostRowViewModel row)
            entry.RemoveItemLedgerRow(row);
    }

    private void OnToggleItemInvoiceClick(object? sender, RoutedEventArgs e)
        => Vm?.ToggleItemInvoice();

    private void OnToggleAccountingInvoiceClick(object? sender, RoutedEventArgs e)
        => Vm?.ToggleAccountingInvoice();

    private void OnAddAdditionalCostClick(object? sender, RoutedEventArgs e)
        => Vm?.VoucherEntry?.AddAdditionalCostRow();

    private void OnAddTransferAdditionalCostClick(object? sender, RoutedEventArgs e)
        => Vm?.InventoryVoucherEntry?.AddAdditionalCostRow();

    private void OnAcceptInventoryVoucherClick(object? sender, RoutedEventArgs e)
        => Vm?.InventoryVoucherEntry?.Accept();

    private void OnCancelInventoryVoucherClick(object? sender, RoutedEventArgs e)
        => Vm?.AbandonEntry();

    private void OnAddInventoryLineClick(object? sender, RoutedEventArgs e)
        => Vm?.AddInventoryLine();

    private void OnAddInventoryDestinationLineClick(object? sender, RoutedEventArgs e)
        => Vm?.AddInventoryDestinationLine();

    private void OnAddBillAllocationClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: VoucherLineViewModel line })
            Vm?.AddBillAllocation(line);
    }

    private void OnAddCostAllocationClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: VoucherLineViewModel line })
            Vm?.AddCostAllocation(line);
    }

    /// <summary>
    /// G-1 — "+ Add bill" on the INVOICE-mode Bill-wise panel. Unlike the plain-grid sibling above, the allocations
    /// belong to the screen (the party leg is derived at Accept), so the row is added to the entry view model itself.
    /// </summary>
    private void OnAddInvoiceBillAllocationClick(object? sender, RoutedEventArgs e) =>
        Vm?.VoucherEntry?.AddInvoiceBillAllocation();

    /// <summary>G-1 — "Remove" on an invoice-mode Bill-wise row (keeps at least one while the panel is on).</summary>
    private void OnRemoveInvoiceBillAllocationClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: BillAllocationRowViewModel row })
            Vm?.VoucherEntry?.RemoveInvoiceBillAllocation(row);
    }

    /// <summary>G-6 — "+ Add particular" on the Single-Entry grid (the many side).</summary>
    private void OnAddSingleEntryParticularClick(object? sender, RoutedEventArgs e) =>
        Vm?.VoucherEntry?.AddSingleEntryParticular();

    // 🔴 Both of these called Create() unconditionally while their Ctrl+A arms branched on IsAltering, so the
    // pointer path on either ALTERATION screen tried to create a duplicate and failed on the name clash. Same
    // defect, same fix, same reason as the account group below: the button and the accelerator must run the
    // same verb. ~~Budget and Scenario deliberately keep a bare Create() — neither has a ForAlter factory.~~
    // 🔴 STALE, CORRECTED W10 gb (census 2.9/2.10): both have had ForAlter since W46 AF, and their handlers
    // (OnCreateBudgetClick / OnCreateScenarioClick, below) branch on IsAltering exactly like these two.
    private void OnCreateCostCategoryClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.CostCategoryMaster is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    private void OnCreateCostCentreClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.CostCentreMaster is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    /// <summary>
    /// The Outstandings "Settle Bills (Alt+A)" button — the same route the Alt+A key takes, so the button and the
    /// accelerator can never do two different things. It OPENS a pre-loaded settlement voucher; it posts nothing.
    /// </summary>
    private void OnSettleBillsClick(object? sender, RoutedEventArgs e)
        => Vm?.OpenSettlementVoucherFromOutstandings();

    // 🔴 THE SAME DEFECT THE ACCOUNT-GROUP COMMENT BELOW DESCRIBES, STILL LIVE ON THE LEDGER. It called Create()
    // unconditionally, so on the Ledger ALTERATION screen (Ctrl+Enter from the ledger list) the pointer path
    // tried to create a SECOND ledger with the same name and printed "a ledger named 'X' already exists" over a
    // valid alteration. Ctrl+A branched correctly the whole time (MainWindowViewModel.cs, the LedgerMaster arm),
    // so the button and the accelerator did two different things — exactly what that comment forbids.
    private void OnCreateLedgerClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.LedgerMaster is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    // 🔴 The button must branch the SAME way Ctrl+A does. It did not: it called Create() unconditionally, so on
    // the Group ALTERATION screen the pointer path tried to create a second group with the same name and printed
    // "A group named 'X' already exists" over a perfectly valid alteration. Found while adding the census 2.2
    // fields, which is when the alteration screen grew enough of them to be worth using.
    private void OnCreateAccountGroupClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.AccountGroupMaster is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    /// <summary>
    /// 🔴 The multi-master grid's commit button. It calls <c>Accept()</c> — the SAME method the Ctrl+A arm calls —
    /// which branches on the grid's <c>Mode</c> internally.
    ///
    /// <para><b>There is deliberately no <c>IsAltering</c> branch in this handler, and that is the point.</b>
    /// T2-105 is a class of defect in which a pointer handler and a keyboard arm call two DIFFERENT commit
    /// methods and eventually disagree: on four Area-3 masters the handler ran a bare unconditional
    /// <c>Create()</c> over an alteration screen, duplicating the master or silently losing the correction. The
    /// remedy here is structural rather than careful — the view model exposes ONE commit method, so there is no
    /// second method for this handler to call by mistake and no branch here to get wrong. The button's caption is
    /// bound to <c>CommitLabel</c> for the same reason.</para>
    /// </summary>
    private void OnMultiMasterCreateClick(object? sender, RoutedEventArgs e)
        => Vm?.MultiMasterCreate?.Accept();

    /// <summary>
    /// The pointer affordance for the vendor's <b>Alt+B (Zero Opening Balance)</b> on the Multi Ledger Alteration
    /// grid. <c>ZeroOpeningBalances()</c> is gated on the grid's own <c>ShowsZeroOpeningBalance</c>, so this is a
    /// no-op anywhere the button is not visible — the gate lives in the view model, where it is headlessly
    /// testable, rather than in the button's visibility alone.
    /// </summary>
    private void OnMultiMasterZeroOpeningClick(object? sender, RoutedEventArgs e)
        => Vm?.MultiMasterCreate?.ZeroOpeningBalances();

    /// <summary>
    /// W2-14 — puts the caret in the Go To search box the instant the overlay is realised, so Alt+G is followed
    /// by typing and nothing else. Without this the keystrokes after Alt+G would go to whatever held focus
    /// behind the overlay, which is the screen the operator is trying to leave.
    /// </summary>
    private void OnGoToSearchBoxAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is TextBox box) box.Focus();
    }

    /// <summary>
    /// Wave 18 nb (<c>T2-220</c> (1), IV-556) — Go To (Alt+G) drawn over the Columnar options step or the convert
    /// chooser took the caret into its search box, and closing it (Esc, or Alt+G again) left NOTHING focused: the
    /// step's account box (or the chooser's amount box) opened with the caret only on attach, so the letters the
    /// operator typed next were lost until the step was closed and reopened. When Go To has closed and one of those
    /// overlays is still up, the caret goes back into its box.
    /// </summary>
    private void RestoreOverlayCaretAfterGoTo(MainWindowViewModel vm)
    {
        if (vm.IsGoToOpen) return;
        var name = vm.IsColumnarOptionsOpen ? "ColumnarAccountBox"
            : vm.IsConvertMemorandumOpen ? "ConvertMemoAmountBox"
            : null;
        if (name is null) return;
        if (this.GetVisualDescendants().OfType<TextBox>()
                .FirstOrDefault(b => b.Name == name && b.IsEffectivelyVisible) is { } box)
            box.Focus();
    }

    /// <summary>One key on the Columnar options step (see its arm in <see cref="OnKeyDown"/>).</summary>
    private void OnColumnarOptionsKey(MainWindowViewModel vm, KeyEventArgs e)
    {
        var step = vm.ColumnarOptions!;
        if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.A) vm.AcceptMemorandumColumnarOptions();
        else if (e.KeyModifiers == KeyModifiers.Shift && e.Key == Key.Tab) step.MoveBack();
        else if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.F4) return;
        else
            switch (e.Key)
            {
                case Key.Down: step.MoveDown(); break;
                case Key.Up: step.MoveUp(); break;
                case Key.Enter or Key.Tab: vm.AdvanceMemorandumColumnarOptions(); break;
                case Key.Escape: vm.CloseMemorandumColumnarOptions(); break;
                case >= Key.F1 and <= Key.F24: break;
                case Key.Space or Key.Right when step.Step(+1): break;
                case Key.Left when step.Step(-1): break;
                case Key.Y when step.SetSwitch(true): break;
                case Key.N when step.SetSwitch(false): break;
                default:
                    if (step.IsOnAccountLine) return;   // the account box's own key
                    break;
            }

        e.Handled = true;
        ScrollColumnarStepIntoView();
    }

    /// <summary>
    /// T2-195 — keeps a report's highlighted line on screen when its rows are drawn by a plain ItemsControl, which has
    /// no selection to follow (a ListBox scrolls to its own). Only the vertical offset moves:
    /// <c>BringIntoView</c> would also jump a wide report sideways to the far end of the row.
    /// </summary>
    private void ScrollReportHighlightIntoView(MainWindowViewModel vm)
    {
        if (!vm.IsLiveReportPage || vm.Reports!.HighlightedLine is not { } line) return;

        var row = this.GetVisualDescendants().OfType<ItemsControl>()
            .Where(c => c is not ListBox && c.IsEffectivelyVisible)
            .Select(c => c.ContainerFromItem(line)).FirstOrDefault(c => c is not null);
        if (row is null) return;

        var scroller = row.GetVisualAncestors().OfType<ScrollViewer>()
            .FirstOrDefault(s => s.Extent.Height > s.Viewport.Height);
        if (scroller is null || row.TranslatePoint(default, scroller) is not { } at) return;

        var below = at.Y + row.Bounds.Height - scroller.Viewport.Height;
        var shift = at.Y < 0 ? at.Y : Math.Max(0, below);
        if (shift != 0) scroller.Offset = scroller.Offset.WithY(scroller.Offset.Y + shift);
    }

    /// <summary>Wave 20 qd — the Chart of Accounts' highlight is a bound flag, not focus, so the pane did not follow it:
    /// past the first screenful the operator was arrowing, and now would be Spacebar-selecting for deletion, on rows
    /// they could not see.</summary>
    private void ScrollChartHighlightIntoView(MainWindowViewModel vm)
    {
        if (!vm.IsChartOfAccountsScreen || vm.ChartOfAccounts!.HighlightedIndex is not (>= 0 and var index)) return;
        if (this.GetVisualDescendants().OfType<ItemsControl>().FirstOrDefault(c => c.Name == "ChartRows")
                ?.ContainerFromIndex(index) is Control row)
            row.BringIntoView();
    }

    /// <summary>The step's lines and its account list sit in ScrollViewers and their rows never take focus (the caret
    /// stays in the account box), so the highlight is brought into view here, as Go To's and the convert chooser's is.
    /// Posted: typing and moving rebuild the rows, which have no containers until the next layout pass.</summary>
    private void ScrollColumnarStepIntoView() => Dispatcher.UIThread.Post(() =>
    {
        if (Vm?.ColumnarOptions is not { } step) return;
        foreach (var (name, index) in new[]
                 { ("ColumnarOptionLines", step.Lines.IndexOf(step.Selected)), ("ColumnarAccounts", step.AccountIndex) })
            if (index >= 0 && this.GetVisualDescendants().OfType<ItemsControl>().FirstOrDefault(c => c.Name == name)
                    ?.ContainerFromIndex(index) is Control row)
                row.BringIntoView();
    }, DispatcherPriority.Background);

    /// <summary>Census 4.17 clause (1) — the caret goes to the convert chooser's amount box as it opens, so the
    /// operator can re-enter the amount at once (Up/Down still move the type highlight; see OnKeyDown). The Columnar
    /// options step's account box opens the same way.</summary>
    private void OnConvertMemoAmountAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is TextBox box)
        {
            box.Focus();
            box.SelectAll();
        }
    }

    /// <summary>
    /// Census 3.9 (wave-8 review F1) — the caret goes to the M BOM screen's new-name box the moment the screen
    /// opens: <i>"In the Stock Item Multi Components (M BOM) screen, enter the name of the new BOM and press
    /// Enter."</i> (help.tallysolutions.com/tally-prime/inventory-in-manufacturing/manage-inventory-in-manufacturing-tally/).
    /// Without it nothing held focus, the operator's letters went nowhere, and the Enter that followed opened the
    /// HIGHLIGHTED existing BOM for alteration instead of creating the one they typed. Deferred to the Loaded pass
    /// because the page's visibility binding may not have settled when the box attaches; a hidden box refuses focus.
    /// The arrows still walk the list while the caret is here — see the BomNameList arms in <see cref="OnKeyDown"/>.
    /// </summary>
    private void OnBomNameListNewNameAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not TextBox box) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (box.IsEffectivelyVisible && box.IsEffectivelyEnabled) box.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Census 3.9 (review W9-fb F2) — after Enter / Ctrl+A on Copy BoM Details has copied the lines and popped back
    /// to the components screen, the caret goes to the empty <i>Unit of manufacture</i> box, where the vendor's
    /// screenshot of the result (<c>copy-of-bom-bom-screen-tally.gif</c> on
    /// help.tallysolutions.com/tally-prime/inventory-in-manufacturing/manage-inventory-in-manufacturing-tally/) shows
    /// it. Before this the focused panel was removed and nothing held focus, so the value typed next was lost.
    /// </summary>
    private void AfterCopyBomApplied(MainWindowViewModel vm, bool fromCopyBom)
    {
        if (fromCopyBom && vm.CurrentScreen == Screen.BomMaster) FocusNamedAfterPop("BomUnitOfManufacture");
    }

    /// <summary>Census 3.9 — focuses the visible, enabled control named <paramref name="name"/> on the Loaded pass,
    /// once the popped column has left the visual tree (the reason <see cref="OnBomNameListNewNameAttached"/> gives).
    /// Only while the components screen is the current screen.</summary>
    private void FocusNamedAfterPop(string name)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is not MainWindowViewModel { CurrentScreen: Screen.BomMaster }) return;
            var target = this.GetVisualDescendants().OfType<Control>()
                .FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible && c.IsEffectivelyEnabled);
            target?.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Census 3.9 (IV-227) — returns the caret to the M BOM screen's new-name box after Escape pops back to
    /// it. Deferred to the Loaded pass for the reason <see cref="OnBomNameListNewNameAttached"/> gives.</summary>
    private void FocusBomNameListNewName()
    {
        Dispatcher.UIThread.Post(() =>
        {
            var box = this.GetVisualDescendants().OfType<TextBox>()
                .FirstOrDefault(t => t.Name == "BomNameListNewName" && t.IsEffectivelyVisible && t.IsEffectivelyEnabled);
            box?.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Census 3.9 — the Copy BoM Details screen takes focus when it opens, so the caret leaves the text box
    /// or picker of the components screen beneath and Up / Down / Enter reach the shell's ordinary arms (StepActive
    /// and ActivateSelected each carry a CopyBomDetails arm) instead of that box or picker.</summary>
    private void OnCopyBomDetailsAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Control panel) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (panel.IsEffectivelyVisible) panel.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Census 3.9 (IV-227) — the components screen is now STACKED beside the M BOM list, so the list's new-name box
    /// stays attached (and focused) while the components screen is up: letters typed there would silently edit a
    /// name on the screen BEHIND. When the components screen attaches and focus is still in that box, focus moves to
    /// the components screen instead. Any other focus is left exactly where it is.
    /// </summary>
    private void OnBomMasterRootAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Control root) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (FocusManager?.GetFocusedElement() is TextBox { Name: "BomNameListNewName" } && root.IsEffectivelyVisible)
                root.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>True when the keystroke came from the M BOM screen's new-name box (census 3.9).</summary>
    private static bool IsBomNameListNewNameBox(KeyEventArgs e) => e.Source is TextBox { Name: "BomNameListNewName" };

    /// <summary>
    /// W2-14 — drags the results panel to the highlighted row.
    ///
    /// <para>🔴 Why this cannot be left to the framework. Everywhere else in this shell a ScrollViewer follows
    /// the keyboard for free, because the thing being moved is FOCUS and a focused control brings itself into
    /// view. Go To deliberately keeps focus in the search box — that is the whole interaction, type and arrow
    /// at once — so its rows are never focused and nothing scrolls on their behalf. The overlay opens
    /// UNFILTERED over the entire menu, a couple of hundred rows in a 460px panel, so without this the
    /// highlight is off the bottom of the panel after a dozen presses of Down and the operator is pressing
    /// Enter on a screen whose name they were never shown.</para>
    /// </summary>
    private void ScrollGoToSelectionIntoView()
    {
        var index = Vm?.GoTo?.SelectedIndex ?? -1;
        if (index < 0) return;

        // The overlay lives inside a DataTemplate, so it is not a named field on this window.
        var list = this.GetVisualDescendants().OfType<ItemsControl>()
            .FirstOrDefault(c => c.Name == "GoToResults");
        if (list?.ContainerFromIndex(index) is Control row) row.BringIntoView();
    }

    /// <summary>
    /// T2-189 F4 (wave 15, track kc) — drags the Convert Memorandum chooser's type list to the highlighted row,
    /// the twin of <see cref="ScrollGoToSelectionIntoView"/> and for its reason: the caret stays in the amount box,
    /// so the type rows are never focused and the 260px <c>ScrollViewer</c> never follows the highlight by itself.
    /// </summary>
    private void ScrollConvertMemoSelectionIntoView()
    {
        var index = Vm?.ConvertMemo?.SelectedIndex ?? -1;
        if (index < 0) return;

        var list = this.GetVisualDescendants().OfType<ItemsControl>()
            .FirstOrDefault(c => c.Name == "ConvertMemoTargets");
        if (list?.ContainerFromIndex(index) is Control row) row.BringIntoView();
    }

    /// <summary>
    /// W2-14 — retyping re-ranks the list and puts the highlight back on row one, so the panel has to come back
    /// up with it. Posted rather than called inline: the rebuilt rows do not have containers until the layout
    /// pass that follows this keystroke, and asking for row one's container before that returns nothing.
    /// </summary>
    private void OnGoToSearchTextChanged(object? sender, TextChangedEventArgs e)
        => Dispatcher.UIThread.Post(ScrollGoToSelectionIntoView, DispatcherPriority.Background);

    /// <summary>
    /// 14.2 — drags the Switch To column to the highlighted row. <b>The same defect, the same fix, as
    /// <see cref="ScrollGoToSelectionIntoView"/></b>, and written as its twin on purpose rather than shared: the
    /// two lists live in different containers (an overlay vs a cascade column) and the only thing they have in
    /// common is the ItemsControl name lookup.
    ///
    /// <para>🔴 <b>Why it is needed at all.</b> The Switch To cursor is a BOUND FLAG on the row
    /// (<c>IsHighlighted</c>), never keyboard focus — focus stays where it was, which is what lets a bare letter
    /// type into the prefix filter. Nothing therefore brings a row into view on its own. The list opens
    /// UNFILTERED over every destination the Gateway can reach — measured at 99 rows of 26px, several times the
    /// column's height — so without this the highlight is off the bottom after a dozen presses of Down and the
    /// operator is pressing Enter on a destination whose name they were never shown. Roughly four fifths of the
    /// list was unreachable by keyboard.</para>
    /// </summary>
    private void ScrollSwitchToSelectionIntoView()
    {
        var index = Vm?.SwitchTo?.SelectedIndex ?? -1;
        if (index < 0) return;

        // The panel lives inside a DataTemplate, so it is not a named field on this window.
        var list = this.GetVisualDescendants().OfType<ItemsControl>()
            .FirstOrDefault(c => c.Name == "SwitchToResults");
        if (list?.ContainerFromIndex(index) is Control row) row.BringIntoView();
    }

    /// <summary>
    /// The same scroll, POSTED — for the two keys that REBUILD the list (a typed prefix character and Backspace).
    /// Rebuilding drops the highlight back to row one, and the new rows have no containers until the layout pass
    /// after this keystroke, so asking for row one's container inline returns nothing. Go To posts for exactly
    /// this reason on its own TextChanged.
    /// </summary>
    private void PostScrollSwitchToSelectionIntoView()
        => Dispatcher.UIThread.Post(ScrollSwitchToSelectionIntoView, DispatcherPriority.Background);

    private void OnAddBudgetLineClick(object? sender, RoutedEventArgs e)
        => Vm?.BudgetMaster?.AddLine();

    // W46 AF (census 2.9): branches exactly as the Screen.BudgetMaster arm in ActivateSelected does. A bare
    // unconditional Create() here would be the 3.2/3.5 demotion defect re-introduced through the mouse.
    private void OnCreateBudgetClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.BudgetMaster is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    private void OnReconcileBankClick(object? sender, RoutedEventArgs e)
        => Vm?.BankReconciliation?.Reconcile();

    private void OnImportBankStatementClick(object? sender, RoutedEventArgs e)
        => Vm?.BankStatementImport?.Import();

    // census 8.13 — auto-create vouchers from the imported statement. Both chords create OPTIONAL vouchers only;
    // R is the separate, deliberate act that puts them on the books.
    private void OnCreateStatementVouchersClick(object? sender, RoutedEventArgs e)
        => Vm?.BankStatementImport?.CreateVouchersForSelection();

    private void OnCreateConsolidatedStatementVoucherClick(object? sender, RoutedEventArgs e)
        => Vm?.BankStatementImport?.CreateConsolidatedVoucherForSelection();

    private void OnMarkOptionalVouchersRegularClick(object? sender, RoutedEventArgs e)
        => Vm?.BankStatementImport?.MarkSelectedAsRegular();

    // W46 AF (census 2.10): branches, for the same reason as OnCreateBudgetClick above.
    private void OnCreateScenarioClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.ScenarioMaster is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    // W33 C3: branches exactly as the Ctrl+A arm in ActivateSelected does. 🔴 The mouse button and the keyboard
    // chord MUST agree.
    // 🔴 THIS COMMENT IS CORRECTED RATHER THAN LEFT TO MISLEAD. It used to cite OnCreateStockCategoryClick below
    // as "the shipped counter-example (it calls Create() unconditionally while the keyboard branches)". That was
    // true and is no longer: that handler, and the three beside it, were fixed under T2-105 — see the block
    // above them. The rule the comment states still holds; the example it pointed at is gone.
    private void OnCreateCurrencyClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.CurrencyMaster is not { } master) return;
        if (master.IsAltering) master.AlterCurrency(); else master.CreateCurrency();
    }

    private void OnCreateExchangeRateClick(object? sender, RoutedEventArgs e)
        => Vm?.CurrencyMaster?.CreateRate();

    private void OnCreateStockGroupClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.StockGroupMaster is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    // 🔴 T2-105 — THE FOUR POINTER ARMS BELOW EACH RAN THE *CREATE* VERB UNCONDITIONALLY ON AN ALTERATION
    // SCREEN. Each view-model has a fully reachable alter mode (ForAlter via the Ctrl+Enter master-list arm), so
    // the keyboard route altered while the on-screen button created a DUPLICATE master and reported success.
    // They now branch on IsAltering exactly as OnCreateStockGroupClick, OnCreatePriceLevelClick and
    // OnSavePriceListClick already do. Each is covered by a pointer test, because every one of these sites had
    // GREEN keyboard tests over a live pointer defect — that is the whole lesson of T2-99.

    private void OnCreateStockCategoryClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.StockCategoryMaster is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    private void OnCreateUnitClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.UnitMaster is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    private void OnCreateGodownClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.GodownMaster is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    private void OnCreateStockItemClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.StockItemMaster is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    private void OnCreateBatchClick(object? sender, RoutedEventArgs e)
        => Vm?.BatchMaster?.Create();

    private void OnAcceptBatchAllocationClick(object? sender, RoutedEventArgs e)
        => Vm?.AcceptCurrent();

    // 🔴 census 3.9: BRANCHES, exactly as the Ctrl+A arm in MainWindowViewModel.AcceptCurrentPage does. The BOM
    // screen now also serves the item-side "Alter Components (BOM)" alteration; a bare Create() here would turn a
    // CLICKED correction into a second BOM (or a "name already exists" refusal) — the create-and-append shape
    // this area was demoted for three times.
    private void OnCreateBomClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.BomMaster is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    // W33 C3: branches exactly as the Ctrl+A arm does — see OnCreateCurrencyClick for why the two routes must
    // agree rather than one of them always creating.
    private void OnCreatePriceLevelClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.PriceLevels is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    // 🔴 census 3.12: BRANCHES, exactly as the Ctrl+A arm in MainWindowViewModel.AcceptCurrentPage does — see
    // OnCreatePriceLevelClick for why the pointer route and the keyboard route must agree rather than one of them
    // always creating. This handler used to be a bare `Create()`, i.e. the CREATE verb, on the one button the
    // Reorder Level ALTERATION screen renders: an operator who corrected a reorder figure and then CLICKED
    // instead of pressing Ctrl+A would have had CreateOrUpdate mint a NEW Guid and discard the row they opened,
    // while the screen reported success — the same shape as T2-99 on the price list.
    private void OnCreateReorderLevelClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.ReorderLevels is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Create();
    }

    // 🔴 T2-99 (census 3.11): BRANCHES, exactly as the Ctrl+A arm in
    // MainWindowViewModel.AcceptCurrentPage does — see OnCreatePriceLevelClick for why the pointer route and the
    // keyboard route must agree rather than one of them always creating. This handler used to be a bare
    // `Save()`, i.e. the CREATE verb, on the one button the Price List ALTERATION screen renders: an operator who
    // corrected a fat-fingered slab rate and then CLICKED instead of pressing Ctrl+A either lost the correction
    // (AddOrReviseList refuses a same-or-earlier date) or, having also moved Applicable-From forward, APPENDED A
    // SECOND VERSION while the screen reported success — leaving the wrong rate live for every invoice dated
    // inside the original version's window. A price-list rate is money on every subsequent invoice, so the two
    // routes are now tested separately (PriceListVersionAlterTests): a COMPLETE verb row does not certify that
    // the pointer and the keyboard agree.
    private void OnSavePriceListClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.PriceLists is not { } master) return;
        if (master.IsAltering) master.Alter(); else master.Save();
    }

    private void OnAddPriceListSlabClick(object? sender, RoutedEventArgs e)
        => Vm?.PriceLists?.AddSlabRow();

    // 🔴 census 3.11: the POINTER route for the whole-price-list withdrawal, and it goes through the SAME
    // `RequestDeleteWholePriceList` the Alt+Shift+D accelerator calls — so the button cannot drift into deleting
    // without the confirmation, and every gate (no company, a question already up, mid-alteration, no pair, an
    // empty history) is decided in the one place. Nothing is destroyed here: this only puts the question up, and
    // the operator still answers Y. That is deliberately stricter than the Save button beside it, because this
    // verb is irreversible.
    private void OnDeleteWholePriceListClick(object? sender, RoutedEventArgs e)
        => Vm?.RequestDeleteWholePriceList();

    private void OnAddBomLineClick(object? sender, RoutedEventArgs e)
        => Vm?.BomMaster?.AddBlankLine();

    private void OnAcceptManufacturingJournalClick(object? sender, RoutedEventArgs e)
        => Vm?.ManufacturingJournalEntry?.Accept();

    private void OnCancelManufacturingJournalClick(object? sender, RoutedEventArgs e)
        => Vm?.AbandonEntry();

    private void OnAddManufacturingCostClick(object? sender, RoutedEventArgs e)
        => Vm?.ManufacturingJournalEntry?.AddBlankAdditionalCost();

    // POS Billing (Phase 6 slice 7; RQ-38..RQ-44) — accept / cancel / add line / toggle payment mode / tax analysis.
    private void OnAcceptPosClick(object? sender, RoutedEventArgs e)
        => Vm?.AcceptPosBillingOrAlteration();

    private void OnCancelPosClick(object? sender, RoutedEventArgs e)
        => Vm?.AbandonEntry();

    private void OnAddPosItemLineClick(object? sender, RoutedEventArgs e)
        => Vm?.PosBilling?.AddItemLine();

    private void OnTogglePosPaymentModeClick(object? sender, RoutedEventArgs e)
        => Vm?.PosBilling?.TogglePaymentMode();

    private void OnShowPosTaxAnalysisClick(object? sender, RoutedEventArgs e)
        => Vm?.PosBilling?.ShowTaxAnalysis();

    // Job Work In/Out Order (Phase 6 slice 8; RQ-47) — accept / cancel / add component line.
    private void OnAcceptJobWorkOrderClick(object? sender, RoutedEventArgs e)
        => Vm?.JobWorkOrderEntry?.Accept();

    private void OnCancelJobWorkOrderClick(object? sender, RoutedEventArgs e)
        => Vm?.AbandonEntry();

    private void OnAddJobWorkLineClick(object? sender, RoutedEventArgs e)
        => Vm?.JobWorkOrderEntry?.AddBlankLine();

    // Material In/Out movement (Phase 6 slice 8; RQ-48) — accept / cancel / add source & destination lines.
    private void OnAcceptMaterialClick(object? sender, RoutedEventArgs e)
        => Vm?.MaterialMovementEntry?.Accept();

    private void OnCancelMaterialClick(object? sender, RoutedEventArgs e)
        => Vm?.AbandonEntry();

    private void OnAddMaterialSourceLineClick(object? sender, RoutedEventArgs e)
        => Vm?.MaterialMovementEntry?.AddSourceLine();

    private void OnAddMaterialDestinationLineClick(object? sender, RoutedEventArgs e)
        => Vm?.MaterialMovementEntry?.AddDestinationLine();

    /// <summary>Opens the batch-allocation sub-screen (RQ-3) for the inventory-voucher line the button sits on.</summary>
    private void OnOpenBatchAllocationClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ViewModels.InventoryVoucherLineViewModel line })
            Vm?.InventoryVoucherEntry?.RequestBatchAllocation(line);
    }

    /// <summary>
    /// G-5 — opens the batch-allocation sub-screen for the ITEM-INVOICE (Purchase F9 / Sales F8) line the button
    /// sits on. A separate handler from the stock-screen one because the two grids are hosted by different entry
    /// view models; the line type is shared.
    /// </summary>
    private void OnOpenItemInvoiceBatchAllocationClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ViewModels.InventoryVoucherLineViewModel line })
            Vm?.VoucherEntry?.RequestBatchAllocation(line);
    }

    private void OnApplyGstClick(object? sender, RoutedEventArgs e)
        => Vm?.GstConfig?.Apply();

    // GST Rate Setup (Phase 9 slice 1) — seed the GST 2.0 defaults, append a dated rate window, append a cess window.
    private void OnSeedAdvancedGstClick(object? sender, RoutedEventArgs e)
        => Vm?.GstRateSetup?.SeedDefaults();

    private void OnAddRateHistoryClick(object? sender, RoutedEventArgs e)
        => Vm?.GstRateSetup?.AddRateHistory();

    private void OnAddCessRateClick(object? sender, RoutedEventArgs e)
        => Vm?.GstRateSetup?.AddCess();

    // TDS/TCS (Phase 7 slice 1) — F11 Enable TDS / Enable TCS + the two Statutory-master Create actions.
    private void OnApplyTdsClick(object? sender, RoutedEventArgs e)
        => Vm?.GstConfig?.ApplyTds();

    private void OnApplyTcsClick(object? sender, RoutedEventArgs e)
        => Vm?.GstConfig?.ApplyTcs();

    // Provident Fund (Phase 8 slice 4) — F11 Enable Provident Fund + the PF ECR export / save-return actions.
    private void OnApplyPfClick(object? sender, RoutedEventArgs e)
        => Vm?.GstConfig?.ApplyPf();

    // GST offline return files (W2-06) — writes the selected return's JSON to the chosen export folder.
    private void OnExportGstReturnJsonClick(object? sender, RoutedEventArgs e)
        => Vm?.GstOfflineReturns?.ExportJson();

    /// <summary>
    /// The GSTR-6 (ISD) offline-JSON export button — the mouse route to the same action Ctrl+A dispatches. The page
    /// had NEITHER: Ctrl+A wrote the file and reported nothing, and there was no button at all, so a filer who did
    /// not know the chord had no route to the return and a filer who did had no confirmation it was written.
    /// </summary>
    private void OnExportGstr6JsonClick(object? sender, RoutedEventArgs e)
        => Vm?.Gstr6Report?.ExportJson();

    private void OnExportEcrClick(object? sender, RoutedEventArgs e)
        => Vm?.PfEcrReport?.ExportEcr();

    private void OnSaveReturnPfEcrClick(object? sender, RoutedEventArgs e)
        => Vm?.SaveReturnPfEcr();

    // Employees' State Insurance (Phase 8 slice 5) — F11 Enable ESI + the ESI contribution export / save-return.
    private void OnApplyEsiClick(object? sender, RoutedEventArgs e)
        => Vm?.GstConfig?.ApplyEsi();

    private void OnExportEsiContributionClick(object? sender, RoutedEventArgs e)
        => Vm?.EsiContributionReport?.ExportReturn();

    private void OnSaveReturnEsiContributionClick(object? sender, RoutedEventArgs e)
        => Vm?.SaveReturnEsiContribution();

    // Professional Tax (Phase 8 slice 6) — F11 Enable Professional Tax + the PT register export / save-return actions.
    private void OnApplyPtClick(object? sender, RoutedEventArgs e)
        => Vm?.GstConfig?.ApplyPt();

    private void OnExportProfessionalTaxClick(object? sender, RoutedEventArgs e)
        => Vm?.ProfessionalTaxRegister?.ExportRegister();

    private void OnSaveReturnProfessionalTaxClick(object? sender, RoutedEventArgs e)
        => Vm?.SaveReturnProfessionalTax();

    // Kerala Flood Cess (census row 6.26) — the return's CSV export / save-return actions.
    private void OnExportKeralaFloodCessClick(object? sender, RoutedEventArgs e)
        => Vm?.ExportKeralaFloodCessReturn();

    private void OnSaveReturnKeralaFloodCessClick(object? sender, RoutedEventArgs e)
        => Vm?.SaveReturnKeralaFloodCess();

    // Set/Alter Form No. on the two Declaration Forms registers (census 15.6) — the editor's two buttons.
    private void OnApplyCstFormClick(object? sender, RoutedEventArgs e)
        => Vm?.ReportApplySetCstForm();

    private void OnCancelCstFormClick(object? sender, RoutedEventArgs e)
        => Vm?.Reports?.CancelSetCstForm();

    // State VAT & CST (W-N1; census 15.1 / 15.6) — F11 "Enable Value Added Tax (VAT)" plus the Company VAT
    // Details block. Applied on the button rather than on the checkbox because the TIN, the dealer type and the
    // Form-C rate must be keyed BEFORE anything is written; a change handler would persist a half-filled
    // registration the moment the box was ticked.
    private void OnApplyVatClick(object? sender, RoutedEventArgs e)
        => Vm?.GstConfig?.ApplyVat();

    // Gratuity + statutory Bonus (Phase 8 slice 9) — F11 Enable Gratuity / Enable Bonus + the Gratuity provision post.
    private void OnApplyGratuityClick(object? sender, RoutedEventArgs e)
        => Vm?.GstConfig?.ApplyGratuity();

    private void OnApplyBonusClick(object? sender, RoutedEventArgs e)
        => Vm?.GstConfig?.ApplyBonus();

    private void OnPostGratuityProvisionClick(object? sender, RoutedEventArgs e)
        => Vm?.GratuityProvisionRegister?.PostProvision();

    // §192 salary TDS (Phase 8 slice 7) — F11 Enable Salary TDS, the Form-12BB declaration save, and the
    // Form 24Q / Form 16 export + save-return actions.
    private void OnApplySalaryTdsClick(object? sender, RoutedEventArgs e)
        => Vm?.GstConfig?.ApplySalaryTds();

    private void OnSaveTaxDeclarationClick(object? sender, RoutedEventArgs e)
        => Vm?.TaxDeclarationMaster?.Save();

    private void OnExportForm24QClick(object? sender, RoutedEventArgs e)
        => Vm?.Form24Q?.ExportFvu();

    private void OnSaveReturnForm24QClick(object? sender, RoutedEventArgs e)
        => Vm?.SaveReturnForm24Q();

    private void OnExportForm16Click(object? sender, RoutedEventArgs e)
        => Vm?.Form16?.ExportPdf();

    private void OnSaveReturnForm16Click(object? sender, RoutedEventArgs e)
        => Vm?.SaveReturnForm16();

    private void OnCreateNatureOfPaymentClick(object? sender, RoutedEventArgs e)
        => Vm?.NatureOfPaymentMaster?.Accept(); // census 6.28: Create or Alter, the same verb Ctrl+A runs

    /// <summary>The Nature-of-Payment master's SECONDARY action — runs exactly what Ctrl+U runs, so the pointer
    /// and the keyboard cannot diverge (the same rule W2-03 applies to the Voucher Type master's Accept).</summary>
    private void OnAddMissingPredefinedNatureOfPaymentClick(object? sender, RoutedEventArgs e)
        => Vm?.NatureOfPaymentMaster?.AddMissingPredefined();

    private void OnCreateNatureOfGoodsClick(object? sender, RoutedEventArgs e)
        => Vm?.NatureOfGoodsMaster?.Accept(); // census 6.36: Create or Alter, the same verb Ctrl+A runs

    // GST masters (census 6.23 / 6.25; schema v61) — the two Create actions plus the primary-registration rename.
    private void OnCreateGstRegistrationClick(object? sender, RoutedEventArgs e)
        => Vm?.GstRegistrationsMaster?.Create();

    private void OnRenamePrimaryGstRegistrationClick(object? sender, RoutedEventArgs e)
        => Vm?.GstRegistrationsMaster?.RenamePrimary();

    private void OnCreateGstClassificationClick(object? sender, RoutedEventArgs e)
        => Vm?.GstClassificationMaster?.Create();

    // Payroll masters (Phase 8 slice 1) — the five Create actions + the Payroll-Unit Simple/Compound toggle.
    private void OnCreateEmployeeCategoryClick(object? sender, RoutedEventArgs e)
        => Vm?.EmployeeCategoryMaster?.Create();

    private void OnCreateEmployeeGroupClick(object? sender, RoutedEventArgs e)
        => Vm?.EmployeeGroupMaster?.Create();

    private void OnCreateEmployeeClick(object? sender, RoutedEventArgs e)
        => Vm?.EmployeeMaster?.Create();

    private void OnCreatePayrollUnitClick(object? sender, RoutedEventArgs e)
        => Vm?.PayrollUnitMaster?.Create();

    /// <summary>W2-03 — the Voucher Type master's Accept button. Runs the SAME verb Ctrl+A runs (create or
    /// alter, per the screen's caption), so the pointer and the keyboard cannot diverge.</summary>
    private void OnCreateVoucherTypeClick(object? sender, RoutedEventArgs e)
        => Vm?.VoucherTypeMaster?.Create();

    /// <summary>W-K1 (census 9.9): adds the named Voucher Class to the Stock Journal type under alteration.</summary>
    private void OnAddVoucherClassClick(object? sender, RoutedEventArgs e)
        => Vm?.VoucherTypeMaster?.AddClass();

    /// <summary>W-K1 (census 9.9): removes the class whose row's Remove button was pressed. The row is read from
    /// the button's own DataContext rather than from a selection, so a list with no selection concept still
    /// removes exactly the row the operator pressed.</summary>
    private void OnRemoveVoucherClassClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: VoucherClassListRow row })
            Vm?.VoucherTypeMaster?.RemoveClass(row.Id);
    }

    // ---------------------------------- census 2.6 (v62): the selected class's accounting tables

    /// <summary>Opens the census-2.6 tables — the vendor's Default Accounting Allocations and Additional
    /// Accounting Entries — for the class whose row was pressed. Read from the button's own DataContext, like the
    /// Remove handler above, so no selection concept is needed on the list.</summary>
    private void OnSelectVoucherClassClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: VoucherClassListRow row })
            Vm?.VoucherTypeMaster?.SelectClass(row.Id);
    }

    private void OnAddClassAllocationClick(object? sender, RoutedEventArgs e)
        => Vm?.VoucherTypeMaster?.AddAllocation();

    private void OnRemoveClassAllocationClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: VoucherClassAllocationRow row })
            Vm?.VoucherTypeMaster?.RemoveAllocation(row.Id);
    }

    private void OnAddClassEntryClick(object? sender, RoutedEventArgs e)
        => Vm?.VoucherTypeMaster?.AddAdditionalEntry();

    private void OnRemoveClassEntryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: VoucherClassEntryRow row })
            Vm?.VoucherTypeMaster?.RemoveAdditionalEntry(row.Id);
    }

    private void OnPayrollUnitSimpleClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.PayrollUnitMaster is { } m) m.IsCompound = false;
    }

    private void OnPayrollUnitCompoundClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.PayrollUnitMaster is { } m) m.IsCompound = true;
    }

    private void OnCreateAttendanceTypeClick(object? sender, RoutedEventArgs e)
        => Vm?.AttendanceTypeMaster?.Create();

    // Pay Head master (Phase 8 slice 2) — the Create action + the computation basis/slab editor add/remove.
    private void OnCreatePayHeadClick(object? sender, RoutedEventArgs e)
        => Vm?.PayHeadMaster?.Create();

    private void OnAddBasisComponentClick(object? sender, RoutedEventArgs e)
        => Vm?.PayHeadMaster?.AddBasisComponent();

    private void OnRemoveBasisComponentClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.PayHeadMaster is { } m && (sender as Control)?.DataContext is PayHeadBasisRow row)
            m.RemoveBasisComponent(row);
    }

    private void OnAddSlabClick(object? sender, RoutedEventArgs e)
        => Vm?.PayHeadMaster?.AddSlab();

    private void OnRemoveSlabClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.PayHeadMaster is { } m && (sender as Control)?.DataContext is PayHeadSlabRow row)
            m.RemoveSlab(row);
    }

    // Salary Details / structure master (Phase 8 slice 2) — the Save action.
    private void OnSaveSalaryStructureClick(object? sender, RoutedEventArgs e)
        => Vm?.SalaryDetails?.Save();

    // Attendance / Production voucher (Phase 8 slice 3) — add a line + record the entries.
    private void OnAddAttendanceLineClick(object? sender, RoutedEventArgs e)
        => Vm?.AttendanceVoucher?.AddBlankRow();

    private void OnRecordAttendanceClick(object? sender, RoutedEventArgs e)
        => Vm?.AttendanceVoucher?.Accept();

    // Payroll voucher (Phase 8 slice 3) — compute the salary breakdown, then post the balanced voucher.
    private void OnComputePayrollClick(object? sender, RoutedEventArgs e)
        => Vm?.PayrollVoucher?.Compute();

    private void OnPostPayrollClick(object? sender, RoutedEventArgs e)
        => Vm?.PayrollVoucher?.Accept();

    private void OnDepositTdsStatPaymentClick(object? sender, RoutedEventArgs e)
        => Vm?.TdsStatPayment?.Deposit();

    private void OnExportFvuForm26QClick(object? sender, RoutedEventArgs e)
        => Vm?.Form26Q?.ExportFvu();

    private void OnSaveReturnForm26QClick(object? sender, RoutedEventArgs e)
        => Vm?.SaveReturnForm26Q();

    private void OnDepositTcsStatPaymentClick(object? sender, RoutedEventArgs e)
        => Vm?.TcsStatPayment?.Deposit();

    private void OnExportFvuForm27EQClick(object? sender, RoutedEventArgs e)
        => Vm?.Form27EQ?.ExportFvu();

    private void OnSaveReturnForm27EQClick(object? sender, RoutedEventArgs e)
        => Vm?.SaveReturnForm27EQ();

    // Phase 7 slice 7 — TDS/TCS certificates + control chart: Export PDF (Ctrl+A) / Save & Return (Alt+B).
    private void OnExportPdfForm16AClick(object? sender, RoutedEventArgs e)
        => Vm?.Form16A?.ExportPdf();

    private void OnSaveReturnForm16AClick(object? sender, RoutedEventArgs e)
        => Vm?.SaveReturnForm16A();

    private void OnExportPdfForm27DClick(object? sender, RoutedEventArgs e)
        => Vm?.Form27D?.ExportPdf();

    private void OnSaveReturnForm27DClick(object? sender, RoutedEventArgs e)
        => Vm?.SaveReturnForm27D();

    private void OnExportPdfForm27AClick(object? sender, RoutedEventArgs e)
        => Vm?.Form27A?.ExportPdf();

    private void OnSaveReturnForm27AClick(object? sender, RoutedEventArgs e)
        => Vm?.SaveReturnForm27A();

    private void OnApplyReportConfigClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyReportConfig();

    private void OnApplyPrintConfigClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyPrintConfig();

    /// <summary>Census 12.5 — the preview's "Printer… (Ctrl+P)" button: opens the physical-printer column.</summary>
    private void OnOpenPrinterClick(object? sender, RoutedEventArgs e)
        => Vm?.OpenPrinter();

    /// <summary>
    /// Census 12.5 — the Printer panel's "Print (Ctrl+A)" button. Fire-and-forget for the same reason the Ctrl+A
    /// arm is: the panel reports the spooler's answer on its own status line, and awaiting a spooler on the UI
    /// thread would freeze the shell on a slow or offline queue.
    /// </summary>
    private void OnPrintToPrinterClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) _ = vm.PrintCurrentJobAsync();
    }

    // W2-32 (census 12.6) — the Multi-Account Printing panel's three buttons. Print calls the SAME
    // Vm.PrintMultiAccountJob() the Ctrl+A arm reaches, so the two cannot print DIFFERENT documents.
    //
    // 🔴 That is NOT the same as "the button and the accelerator can never diverge", which is what this comment
    // used to claim, and which is false. They are guarded by different predicates: this handler has no screen
    // test at all and prints whenever it is invoked, while the Ctrl+A arm in OnKeyDown fires only under
    // `vm.CurrentScreen == Screen.MultiAccountPrint`. So the two agree on WHAT is printed and not on WHEN — with
    // the panel's view model still alive after a navigation away, a click here still prints and Ctrl+A does
    // nothing. What the shared call really guarantees is the thing worth guaranteeing: no second copy of the
    // print logic can rot behind the button. Say that, and not more.
    private void OnPrintMultiAccountClick(object? sender, RoutedEventArgs e)
        => Vm?.PrintMultiAccountJob();

    // Census 12.6 (multi-voucher half) — the Print button calls the SAME Vm.PrintMultiVoucherJob() the Ctrl+A
    // arm reaches, so no second copy of the print logic can rot behind the button. As with the multi-account
    // twin above, that is NOT the same as "button and accelerator can never diverge": this handler has no
    // screen test and the Ctrl+A arm fires only under `vm.CurrentScreen == Screen.MultiVoucherPrint`, so they
    // agree on WHAT is printed and not on WHEN.
    private void OnPrintMultiVoucherClick(object? sender, RoutedEventArgs e)
        => Vm?.PrintMultiVoucherJob();

    // Census 12.7's export arm. Same shape as OnPrintMultiAccountClick above, and the same caveat applies:
    // this handler shares the CALL with the Ctrl+A arm (so no second copy of the export logic can rot behind
    // the button) and NOT the guard (the key arm tests the screen; this does not).
    private void OnExportMultiAccountClick(object? sender, RoutedEventArgs e)
        => Vm?.ExportMultiAccountJob();

    private void OnApplyMultiAccountExportClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyMultiAccountExport();

    private void OnMultiAccountSelectAllClick(object? sender, RoutedEventArgs e)
        => Vm?.MultiAccountPrint?.SelectAll();

    private void OnMultiAccountSelectNoneClick(object? sender, RoutedEventArgs e)
        => Vm?.MultiAccountPrint?.SelectNone();

    private void OnApplyExportClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyExport();

    private void OnApplyExportDataClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyExportData();

    private void OnApplyImportDataClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyImport();

    // ---- The file / folder chooser (census row 13.10 / T1-20) ----

    /// <summary>
    /// The "Browse…" button on every path-carrying panel. The same entry point as Alt+B, so the button and the
    /// chord can never drift apart.
    /// </summary>
    private void OnBrowseForPathClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) _ = BrowseForPathAsync(vm);
    }

    /// <summary>
    /// Asks the view model WHAT path the open screen needs, asks the operating system FOR it, and hands the answer
    /// back to the view model. Every product decision is on the view-model side of this method; the only thing
    /// that happens here is the dialog.
    ///
    /// <para>A cancelled dialog returns null and <see cref="MainWindowViewModel.ApplyBrowsedPath"/> changes
    /// nothing — the typed path stays exactly as it was, which matters most on the Restore panel, where that path
    /// is the archive about to overwrite a whole company.</para>
    ///
    /// <para>The screen is re-checked after the await: a dialog is modal to the OS, not to us, and the operator
    /// could have been moved on by anything that ran meanwhile. Writing a chosen path into whatever screen
    /// happens to be open by then is exactly the class of defect this feature exists to remove.</para>
    /// </summary>
    private async System.Threading.Tasks.Task BrowseForPathAsync(MainWindowViewModel vm)
    {
        if (vm.BrowseRequest() is not { } request) return;

        var screenAsked = vm.CurrentScreen;
        string? picked;
        try
        {
            picked = await FilePathPicker.PickAsync(request);
        }
        catch (Exception)
        {
            // A platform whose dialog fails is a reason to leave the typed path alone, not to crash the shell:
            // the TextBox is still there and still works, so the feature degrades to exactly what shipped before.
            return;
        }

        if (picked is null) return;
        if (vm.CurrentScreen != screenAsked) return;

        vm.ApplyBrowsedPath(picked);
    }

    // ---- Data -> Backup / Restore (the R-7 carve-out) ----

    private void OnApplyBackupClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyBackup();

    private void OnApplyVerifyDataClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyVerifyData();

    private void OnApplySplitCompanyClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplySplitCompany();

    private void OnExamineRestoreClick(object? sender, RoutedEventArgs e)
        => Vm?.ExamineRestore();

    private void OnApplyRestoreClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyRestore();

    private void OnSaveEmailClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) SaveEmailToDocuments(vm);
    }

    /// <summary>"Open in Mail Client (Alt+O)" on the compose panel — the SAME door Alt+O runs. Until this
    /// handler, <c>EmailComposeViewModel.MailtoUri</c> had no consumer anywhere in <c>src/</c>.</summary>
    private void OnOpenMailClientClick(object? sender, RoutedEventArgs e)
        => Vm?.OpenMailtoInMailClient();

    /// <summary>"Save document (Ctrl+A)" on the WhatsApp share panel — the SAME door Ctrl+A runs.</summary>
    private void OnSaveWhatsAppDocumentClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) SaveWhatsAppDocumentToDocuments(vm);
    }

    /// <summary>"Open in WhatsApp (Alt+O)" on the share panel — the SAME door Alt+O runs. Sends nothing.</summary>
    private void OnOpenWhatsAppClick(object? sender, RoutedEventArgs e)
        => Vm?.ShareViaWhatsApp();

    /// <summary>
    /// Writes the shared document to a Documents-folder path derived from the panel's own suggested file name.
    /// The same thin path-choosing layer <see cref="SaveEmailToDocuments"/> is, and for the same reason: the view
    /// model is disk-free so it stays headlessly testable.
    /// </summary>
    private static void SaveWhatsAppDocumentToDocuments(MainWindowViewModel vm)
    {
        if (vm.WhatsAppShare is not { } share) return;
        var dir = Services.ExportFolderDefault.Resolve();   // never empty - see ExportFolderDefault
        vm.SaveWhatsAppDocument(Path.Combine(dir, share.SuggestedFileName));
    }

    private void OnSaveSmtpClick(object? sender, RoutedEventArgs e)
        => Vm?.SaveSmtpSettings();

    /// <summary>The Apply button on the F1 (Help) &gt; Settings page (census row 1.8). Same door Ctrl+A runs.</summary>
    private void OnApplyAppSettingsClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyAppSettings();

    // Census 16.2 — the Security Control screens' buttons. Each is a one-line hand-off to the view model, which
    // holds every rule; nothing about a password is decided in the view. 🔴 None of these ever reads a password
    // back out of a control — the view model clears NewPassword itself the moment a verb succeeds.
    private void OnAddSecurityLevelClick(object? sender, RoutedEventArgs e)
        => Vm?.SecurityUsers?.CreateLevel();

    private void OnAddSecurityUserClick(object? sender, RoutedEventArgs e)
        => Vm?.SecurityUsers?.CreateUser();

    private void OnSetSecurityUserPasswordClick(object? sender, RoutedEventArgs e)
        => Vm?.SecurityUsers?.SetPasswordForSelectedUser();

    private void OnSaveSecurityUsersClick(object? sender, RoutedEventArgs e)
        => Vm?.SaveSecurityUsers();

    private void OnSavePasswordPolicyClick(object? sender, RoutedEventArgs e)
        => Vm?.SavePasswordPolicy();

    // 🔴 Census 16.1 — the Data Vault's three buttons. Each mirrors a keyboard route (Ctrl+A / Alt+D / Ctrl+A)
    // so neither the mouse nor the keyboard is the only way in.
    private void OnApplyDataVaultClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyDataVault();

    private void OnRemoveDataVaultClick(object? sender, RoutedEventArgs e)
        => Vm?.RemoveDataVault();

    private void OnUnlockCompanyClick(object? sender, RoutedEventArgs e)
        => Vm?.UnlockCompany();

    private void OnApplyReportSortFilterClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyReportSortFilter();

    private void OnClearReportSortFilterClick(object? sender, RoutedEventArgs e)
        => Vm?.ClearReportSortFilter();

    private void OnApplyAddComparisonColumnClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyAddComparisonColumn();

    private void OnApplyAutoColumnsClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyAutoColumns();

    private void OnClearComparativeClick(object? sender, RoutedEventArgs e)
        => Vm?.ClearComparative();

    private void OnApplySaveViewClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplySaveView();

    private void OnOpenSavedViewClick(object? sender, RoutedEventArgs e)
        => Vm?.OpenSelectedSavedView();

    /// <summary>"Apply" on the Ctrl+B Basis-of-Values panel (W2-13a / census 14.5) — the SAME door Ctrl+A runs.</summary>
    private void OnApplyBasisOfValuesClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyBasisOfValues();

    /// <summary>Census 11.13 (IV-305): the Accept button on the F6 ageing criteria — the same door as Enter / Ctrl+A.</summary>
    private void OnApplyAgeingCriteriaClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyAgeingCriteria();

    /// <summary>
    /// Census 11.13 (IV-306) — the caret goes to period 1's From box the moment the F6 ageing criteria open, so the
    /// operator types the windows at once ("Specify the required ageing criteria and press Enter."). Without it the
    /// caret stayed on the report beneath and the digits went nowhere. Deferred to the Loaded pass because a box whose
    /// visibility binding has not settled refuses focus (the reason <see cref="OnBomNameListNewNameAttached"/> gives).
    /// </summary>
    private void OnAgeingFromAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not TextBox { DataContext: AgeingPeriodRow { Number: "1" } } box) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is not MainWindowViewModel { CurrentScreen: Screen.AgeingCriteria }) return;
            if (!box.IsEffectivelyVisible || !box.IsEffectivelyEnabled) return;
            box.Focus();
            box.SelectAll();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Wave 20 qd — the caret goes to the From box as the F2 period panel opens, for the reason
    /// <see cref="OnAgeingFromAttached"/> gives.</summary>
    private void OnChartPeriodFromAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not TextBox { DataContext: ChartPeriodViewModel } box) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is not MainWindowViewModel { CurrentScreen: Screen.ChartPeriod }) return;
            box.Focus();
            box.SelectAll();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The Accept button on the F2 period panel.</summary>
    private void OnApplyChartPeriodClick(object? sender, RoutedEventArgs e) => Vm?.ApplyChartPeriod();

    /// <summary>The Apply button on the Ctrl+J Exception Reports panel (census 2.13).</summary>
    private void OnApplyExceptionReportsClick(object? sender, RoutedEventArgs e)
        => Vm?.ApplyExceptionReports();


    /// <summary>
    /// "Save PDF" on the Print-Preview panel: writes the rendered bytes to a file. The renderer is disk-free;
    /// this thin layer just picks a path (the user's Documents folder with a report-derived file name) and calls
    /// the VM, which writes the stream. A full save-file dialog can replace the path choice in a later slice.
    /// </summary>
    private void OnSavePrintPreviewClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) SavePrintPreviewToDocuments(vm);
    }

    /// <summary>Picks a default-folder path from the report title and asks the VM to write the rendered PDF bytes.</summary>
    private static void SavePrintPreviewToDocuments(MainWindowViewModel vm)
    {
        if (vm.PrintPreview is not { } preview) return;
        var dir = Services.ExportFolderDefault.Resolve();   // never empty - see ExportFolderDefault
        var name = SafeFileName(preview.ReportTitle) + ".pdf";
        vm.SavePrintPreview(Path.Combine(dir, name));
    }

    /// <summary>
    /// "Save .eml" on the E-Mail compose panel: writes the byte-stable message (with the exported-PDF attachment)
    /// to a Documents-folder path derived from the document title. The composer is disk-free; this thin layer just
    /// picks the path and calls the VM. A full save-file dialog can replace the path choice in a later slice.
    /// Nothing is sent — the .eml is handed to the OS mail client by the user.
    /// </summary>
    private static void SaveEmailToDocuments(MainWindowViewModel vm)
    {
        if (vm.EmailCompose is not { } compose) return;
        var dir = Services.ExportFolderDefault.Resolve();   // never empty - see ExportFolderDefault
        var name = SafeFileName(compose.DocumentTitle) + ".eml";
        vm.SaveEmail(Path.Combine(dir, name));
    }

    /// <summary>Turns a report title into a safe file-name stem (invalid path chars → '_'; blank → "Report").</summary>
    private static string SafeFileName(string title)
    {
        var stem = string.IsNullOrWhiteSpace(title) ? "Report" : title.Trim();
        foreach (var c in Path.GetInvalidFileNameChars())
            stem = stem.Replace(c, '_');
        return stem;
    }

    private void OnDeleteSavedViewClick(object? sender, RoutedEventArgs e)
        => Vm?.DeleteSelectedSavedView();

    private void OnUnitSimpleClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.UnitMaster is { } m) m.IsCompound = false;
    }

    private void OnUnitCompoundClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.UnitMaster is { } m) m.IsCompound = true;
    }

    private void OnRecomputeForexClick(object? sender, RoutedEventArgs e)
        => Vm?.ForexReport?.Recompute();

    private void OnBookForexAdjustmentClick(object? sender, RoutedEventArgs e)
        => Vm?.ForexReport?.BookAdjustment();

    // ---------------------------------------------------------------- Stock-Summary drill → Stock Item Movement

    /// <summary>Double-click a Stock-Summary item row → open that item's Stock Item Movement report.</summary>
    private void OnStockSummaryDrill(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: ReportRow row })
            Vm?.DrillReport(row);
    }

    /// <summary>
    /// Enter on the highlighted Stock-Summary row drills into that item's Stock Item Movement report
    /// (keyboard-first). Handled here (and marked handled) so it does not bubble to the cascade driver.
    /// </summary>
    private void OnStockSummaryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (sender is ListBox { SelectedItem: ReportRow row } && row.CanDrill)
        {
            Vm?.DrillReport(row);
            e.Handled = true;
        }
    }

    // ---------------------------------------------------------------- RQ-7 accounting-report drill (TB/BS/P&L/Day Book)

    /// <summary>Double-click an accounting-report row → drill (TB/BS/P&amp;L ledger → its vouchers; Day Book → the voucher).</summary>
    private void OnAccountingReportDrill(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: ReportRow row })
            Vm?.DrillReport(row);
    }

    /// <summary>
    /// Enter on the highlighted accounting-report row drills into the report's per-kind target (keyboard-first).
    /// A no-op on a non-drillable row. Marked handled so it does not bubble to the cascade driver.
    /// </summary>
    private void OnAccountingReportKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (sender is ListBox { SelectedItem: ReportRow row } && row.CanDrill)
        {
            Vm?.DrillReport(row);
            e.Handled = true;
        }
    }
}
