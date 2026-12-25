// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Core;

namespace Islet.Modules.Convert.Tests;

internal static partial class Checks
{
    // ---- the page, laid out in memory and never on the screen ----

    private static void LoadTheme(bool light)
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Clear();
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
        {
            var folder = Path.Combine(at.FullName, "src", "Islet.App");
            if (!File.Exists(Path.Combine(folder, "Theme.xaml"))) continue;

            foreach (var name in new[] { light ? "Theme.Light.xaml" : "Theme.Dark.xaml", "Theme.xaml" })
            {
                using var stream = File.OpenRead(Path.Combine(folder, name));
                app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(stream));
            }

            return;
        }

        throw new DirectoryNotFoundException("the theme of the app");
    }

    /// <summary>A page in a window that is far off the screen and never shown.</summary>
    private sealed class Stage : IDisposable
    {
        private readonly HwndSource _source;
        private readonly Border _frame;

        internal Stage(FrameworkElement page, double width, double height)
        {
            _frame = new Border { Child = page, Width = width, Height = height, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            _frame.SetResourceReference(Border.BackgroundProperty, "Bg");
            System.Windows.Documents.TextElement.SetFontFamily(_frame, new FontFamily("Segoe UI Variable Text, Segoe UI"));

            // In the screen's own dots, of which there can be up to three for one of the page's.
            _source = new HwndSource(new HwndSourceParameters("page", (int)width * 3, (int)height * 3) { WindowStyle = unchecked((int)0x80000000), PositionX = -30000 }) { RootVisual = _frame };
            Pump();
        }

        internal void Paint(string file)
        {
            Pump();
            _frame.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)_frame.ActualWidth, (int)_frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(_frame);
            File.WriteAllBytes(file, Png(bitmap));
        }

        public void Dispose() => _source.Dispose();
    }

    private static IEnumerable<T> All<T>(DependencyObject from) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is T found) yield return found;
            foreach (var one in All<T>(child)) yield return one;
        }
    }

    private static void Press(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static RadioButton ChipNamed(ConvertView view, string label) => view.ImageFormats.Children.OfType<RadioButton>().First(c => Equals(c.Content, label));

    private static void PageChecks()
    {
        LoadTheme(light: false);
        var view = new ConvertView();
        using var stage = new Stage(view, 600, 780);

        static bool IsShown(UIElement element) => element.Visibility == Visibility.Visible;

        Check("to begin with: PNG, no options open, nothing to start",
            ChipNamed(view, "PNG").IsChecked == true && !view.ConvertButton.IsEnabled && !IsShown(view.PreviewCard) && !IsShown(view.PdfCard) && !IsShown(view.PagesCard) &&
            !IsShown(view.FileListBox) && All<CheckBox>(view.StepsCard).Count(static c => c.IsVisible || c.Visibility == Visibility.Visible && c.ActualHeight > 0) == 5);

        view.SizeTick.IsChecked = true;
        Pump();
        Check("a step without a chosen format keeps each picture's own", ChipNamed(view, "Same as now").IsChecked == true && view.FirstSizeBox.ActualHeight > 0);
        ChipNamed(view, "PNG").IsChecked = true;
        view.TurnTick.IsChecked = true;
        Check("a chosen format is not changed", ChipNamed(view, "PNG").IsChecked == true);

        var folder = Path.Combine(Folder, "dropped");
        foreach (var name in new[] { "photo 10.jpg", "photo 2.jpg", "photo 1.jpg" }) Make($"dropped/{name}", FullJpeg());
        Make("dropped/desktop.ini", [1]);
        Make("dropped/notes.txt", [1]);
        Make("dropped/deeper/other.jpg", [1]);
        view.AddFiles([folder, folder]);
        view.AddFiles([Path.Combine(folder, "photo 2.jpg")]);
        Is("a folder: its pictures once, sorted as Explorer does", string.Join(", ", view.FileList.Items.OfType<FileRow>().Select(static r => r.Name)), "photo 1.jpg, photo 2.jpg, photo 10.jpg");
        Is("counted", view.FileCount.Text, "3 files");
        Check("now it can start, and there is a preview", view.ConvertButton.IsEnabled && IsShown(view.PreviewCard));

        foreach (var tick in new[] { view.LimitTick, view.MarkTick, view.DetailsTick, view.NamesTick, view.EnlargeTick }) tick.IsChecked = true;
        Check("the preview arrives", PumpUntil(() => view.PreviewImage.Source is not null && view.PreviewText.Text.Length > 0), view.PreviewText.Text);
        Check("what the pictures say is counted", PumpUntil(() => view.DetailsSummary.Text.Contains("3 say where they were taken", StringComparison.Ordinal)), view.DetailsSummary.Text);
        Check("and shown for the chosen one", view.DetailsOfOne.Text.Contains("Place: 19.07603, 72.87777", StringComparison.Ordinal), view.DetailsOfOne.Text);
        Check("the new names are shown", PumpUntil(() => view.NamesPreview.Text.Contains("photo 10.jpg becomes photo 10 03.png", StringComparison.Ordinal)), view.NamesPreview.Text);

        view.MarkPicture.IsChecked = true;
        view.SizeByBox.SelectedIndex = 3;
        Pump();
        Check("a box has two numbers", view.SecondSizeBox.IsVisible || view.SecondSize.Visibility == Visibility.Visible);

        // Everything is open now, so everything that can be used can be asked for its name.
        void Named(string when)
        {
            Pump();
            var nameless = All<Control>(view).Where(static c => c is ButtonBase or TextBox or ComboBox or Slider or ListBox or ListBoxItem && c.Focusable && c.TemplatedParent is null)
                .Where(static c => string.IsNullOrWhiteSpace(UIElementAutomationPeer.CreatePeerForElement(c)?.GetName())).Select(static c => $"{c.GetType().Name} {c.Name}").ToArray();
            Check($"every control has a name, {when}", nameless.Length == 0, string.Join(", ", nameless));
        }

        Named("with all steps open");
        view.MarkText.IsChecked = true;
        ChipNamed(view, "One PDF").IsChecked = true;
        view.AddFiles([Make("paper.pdf", Latin("%PDF"))]);
        Named("for a PDF");
        Check("one PDF: its own card, no names, no size limit", IsShown(view.PdfCard) && !IsShown(view.NamesPanel) && !view.LimitTick.IsEnabled && !view.DetailsTick.IsEnabled && !IsShown(view.PagesCard));

        view.FileList.SelectedIndex = 2;
        Press(view.UpButton);
        Is("moved up", string.Join(", ", view.FileList.Items.OfType<FileRow>().Select(static r => r.Name)), "photo 1.jpg, photo 10.jpg, photo 2.jpg, paper.pdf");
        Is("and still chosen", ((FileRow)view.FileList.SelectedItem).Name, "photo 10.jpg");
        Press(view.DownButton);
        Press(view.DownButton);
        Press(view.DownButton);
        Is("down to the end and no further", view.FileList.SelectedIndex, 3);
        Press(view.SortNameButton);
        Is("sorted again", string.Join(", ", view.FileList.Items.OfType<FileRow>().Select(static r => r.Name)), "paper.pdf, photo 1.jpg, photo 2.jpg, photo 10.jpg");

        ChipNamed(view, "PNG").IsChecked = true;
        Check("pages of a PDF: how sharp", IsShown(view.PagesCard));
        view.FileList.SelectedIndex = 0;
        Press(view.RemoveButton);
        Check("taken off the list", view.FileList.Items.Count == 3 && !IsShown(view.PagesCard));

        view.MarkPicture.IsChecked = true;

        foreach (var (box, text, hint) in new[]
        {
            (view.FirstSizeBox, "", "Type a number of pixels"), (view.FirstSizeBox, "-5", "Type a number of pixels"), (view.FirstSizeBox, "99999999", "Type a number of pixels"),
            (view.LimitBox, "lots", "Type how many KB"),
        })
        {
            var before = box.Text;
            view.LimitTick.IsChecked = true;
            box.Text = text;
            Press(view.ConvertButton);
            Check($"\"{text}\" is not taken, and that is said", view.Status.Text.StartsWith(hint, StringComparison.Ordinal) && !view.IsHoldingWork, view.Status.Text);
            box.Text = before;
        }

        Press(view.ConvertButton);
        Check("a mark without a picture is asked for", view.Status.Text.StartsWith("Choose the picture", StringComparison.Ordinal), view.Status.Text);
        view.MarkText.IsChecked = true;
        view.MarkTextBox.Text = " ";
        Press(view.ConvertButton);
        Check("a mark without words too", view.Status.Text.StartsWith("Type the words", StringComparison.Ordinal), view.Status.Text);

        Press(view.ClearButton);
        Check("the list is cleared", view.FileList.Items.Count == 0 && !view.ConvertButton.IsEnabled && !IsShown(view.PreviewCard));
    }

    private static void PageRunChecks()
    {
        LoadTheme(light: true);
        var view = new ConvertView();
        using var stage = new Stage(view, 600, 780);

        var folder = Directory.CreateDirectory(Path.Combine(Folder, "page run")).FullName;
        view.AddFiles([Make("page run/one.jpg", FullJpeg()), Make("page run/bad.jpg", Latin("no")), Make("page run/two.png", Png(Quarters(320, 240)))]);
        var rows = view.FileList.Items.OfType<FileRow>().ToArray();

        view.SizeTick.IsChecked = true;
        view.FirstSizeBox.Text = "100";
        view.DetailsTick.IsChecked = true;
        view.NamesTick.IsChecked = true;
        view.NamesBox.Text = "New [number]";
        Press(view.ConvertButton);
        Check("it runs, and can be stopped but not started twice", view.IsHoldingWork && view.CancelButton.Visibility == Visibility.Visible && !view.ConvertButton.IsEnabled);
        Check("and ends", PumpUntil(() => !view.IsHoldingWork));
        Is("the files are there", string.Join(", ", FilesIn(folder)), "New 01.jpg, New 03.png, bad.jpg, one.jpg, two.png");
        Is("how many, and that the others say why", view.Status.Text, "2 of 3 files are done. 1 could not be done; its line says why.");
        Check("each row says what happened", rows[0].Status.Contains("removed: place", StringComparison.Ordinal) && rows[1].Status.Contains("not a picture", StringComparison.Ordinal) && rows[2].Status.Contains("100 x 75", StringComparison.Ordinal), string.Join(" / ", rows.Select(static r => r.Status)));
        Is("also to a screen reader", rows[1].Spoken, "bad.jpg, " + rows[1].Status);
        Check("the folder can be opened", view.ShowButton.Visibility == Visibility.Visible);

        view.Prepare(ConvertWish.Pdf);
        view.PdfNameBox.Text = "Both";
        Press(view.ConvertButton);
        PumpUntil(() => !view.IsHoldingWork);
        Check("one PDF from the page", File.Exists(Path.Combine(folder, "Both.pdf")) && PagesOf(Path.Combine(folder, "Both.pdf")).Length == 2, view.Status.Text);
        Is("said in words", view.Status.Text, "2 pictures are in Both.pdf. 1 could not be used; its line says why.");

        // Stopped from the page.
        Press(view.ClearButton);
        view.AddFiles([.. Enumerable.Range(1, 6).Select(static i => Make($"page run/long {i}.jpg", Jpeg(Photo(2000, 1500, i), 95)))]);
        ChipNamed(view, "PNG").IsChecked = true;
        Press(view.ConvertButton);
        PumpUntil(() => view.ProgressBand.Value > 0);
        Press(view.CancelButton);
        Check("stopped", PumpUntil(() => !view.IsHoldingWork) && view.Status.Text.StartsWith("Stopped after", StringComparison.Ordinal), view.Status.Text);
        Check("nothing half done is left", !FilesIn(folder).Any(static f => f.Contains('~', StringComparison.Ordinal)));
        var waiting = view.FileList.Items.OfType<FileRow>().Count(static r => r.Status == "waiting");
        Check("the rest say they are waiting", waiting > 0 && !view.FileList.Items.OfType<FileRow>().Any(static r => r.Status == "working…"), $"{waiting}");
    }

    private static void CommandChecks()
    {
        LoadTheme(light: false);
        var module = new ConvertModule();
        var commands = module.Commands().ToArray();
        Is("five commands", string.Join(' ', commands.Select(static c => c.Id)), "convert.show convert.resize convert.pdf convert.details convert.watermark");
        Check("each with words to find it by, and none with a question", commands.All(static c => c is { Title.Length: > 5, Subtitle.Length: > 10, Keywords.Length: > 10, Confirm: null }));

        foreach (var (wish, opened) in new[] { (ConvertWish.Resize, "SizeTick"), (ConvertWish.Details, "DetailsTick"), (ConvertWish.Watermark, "MarkTick"), (ConvertWish.Pdf, "PdfCard") })
        {
            var view = new ConvertView();
            view.Prepare(wish);
            var found = view.FindName(opened);
            Check($"{wish} opens the page ready for it", found is CheckBox { IsChecked: true } && ChipNamed(view, "Same as now").IsChecked == true || found is Border { Visibility: Visibility.Visible } && ChipNamed(view, "One PDF").IsChecked == true);
            view.CancelWork();
        }

        var window = new ConvertWindow();
        Check("the window can still be made", window is { MinWidth: 520, MinHeight: 520, Title.Length: > 0 });
        window.ClosingForReal = true;
        window.Close();
    }

    /// <summary>By hand: pictures of the page, to be looked at.</summary>
    private static int DrawPage(string folder)
    {
        Directory.CreateDirectory(folder);
        var one = Make("draw/Beach at sunset.jpg", With(Jpeg(Photo(1600, 1000, 3)), ExifSegment(AllCameraNotes())));
        var files = new[] { one, Make("draw/Screenshot 12.png", Png(Quarters(800, 500))), Make("draw/गोवा की छुट्टी.jpg", FullJpeg(6)), Make("draw/broken.jpg", Latin("no")) };

        foreach (var light in new[] { false, true })
        {
            LoadTheme(light);
            var shade = light ? "light" : "dark";

            void Draw(string name, double width, double height, Action<ConvertView> set)
            {
                var view = new ConvertView();
                using var stage = new Stage(view, width, height);
                set(view);
                var until = DateTime.UtcNow.AddSeconds(1.5);
                PumpUntil(() => DateTime.UtcNow > until && !view.IsHoldingWork);
                stage.Paint(Path.Combine(folder, $"{name}-{shade}.png"));
            }

            Draw("1 empty", 600, 780, static _ => { });
            Draw("2 one file", 600, 1000, v => v.AddFiles([one]));
            Draw("3 all steps", 600, 2700, v =>
            {
                v.AddFiles(files);
                foreach (var tick in new[] { v.SizeTick, v.LimitTick, v.TurnTick, v.MarkTick, v.DetailsTick, v.NamesTick }) tick.IsChecked = true;
                v.MarkTextBox.Text = "© Asha Rao 2026";
                v.ShapeBox.SelectedIndex = 3;
            });
            Draw("4 narrow", 520, 2900, v =>
            {
                v.AddFiles(files);
                foreach (var tick in new[] { v.SizeTick, v.LimitTick, v.TurnTick, v.MarkTick, v.DetailsTick, v.NamesTick }) tick.IsChecked = true;
                v.SizeByBox.SelectedIndex = 3;
                v.MarkPicture.IsChecked = true;
            });
            Draw("5 pdf and results", 600, 1700, v =>
            {
                v.AddFiles(files);
                v.Prepare(ConvertWish.Pdf);
                Press(v.ConvertButton);
            });
            Draw("6 results", 600, 1000, v =>
            {
                v.AddFiles(files);
                v.DetailsTick.IsChecked = true;
                Press(v.ConvertButton);
            });
        }

        return 0;
    }
}
