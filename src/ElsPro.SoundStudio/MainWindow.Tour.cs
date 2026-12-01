using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ElsPro.SoundStudio;

/// <summary>Optional walkthrough: dims the window, highlights one area per step and explains it.</summary>
public partial class MainWindow
{
    private sealed record TourStep(string Title, string Body, Func<FrameworkElement[]>? Targets);

    private TourStep[]? _tour;
    private int _tourIndex = -1;

    private bool TourActive => TourLayer.Visibility == Visibility.Visible;

    private TourStep[] Tour => _tour ??= new[]
    {
        new TourStep("Willkommen im ELSPro Sound Studio",
            "Hier baust du aus WAV-Dateien ein fertiges Sirenen-Sound-Pack für pm_elspro. " +
            "Die Einführung zeigt dir in wenigen Schritten, wo was ist. Du kannst sie jederzeit über das ?-Symbol oben rechts erneut starten.",
            null),
        new TourStep("Pack-Einstellungen",
            "Der Resource-Name wird der Ordnername der fertigen FiveM-Resource. Den Präfix kannst du leer lassen, dann wird er abgeleitet. " +
            "Die Samplerate gilt für alle Töne.",
            () => new FrameworkElement[] { PackCard }),
        new TourStep("Gruppen",
            "Jede Gruppe wird ein eigener AWC-Container und eine Audio-Bank, z. B. Polizei oder Feuerwehr. " +
            "Mit + legst du eine Gruppe an, ID und Name änderst du unten.",
            () => new FrameworkElement[] { GroupsCard }),
        new TourStep("Töne",
            "Zieh WAV-Dateien oder ganze Ordner in die Liste. ID, Anzeigename, Art, Lautstärke und Reichweite änderst du direkt in der Tabelle.",
            () => new FrameworkElement[] { SoundsCard }),
        new TourStep("Loop-Prüfung",
            "Bei Schleifen prüft die App automatisch, ob der Übergang klickt. Zeigt eine Zeile „Klickt“, setzt „Beheben“ eine Überblendung. " +
            "Deine WAV-Datei bleibt dabei unverändert.",
            () => new FrameworkElement[] { CheckLoopsButton, FixAllButton }),
        new TourStep("Vorschau",
            "Spielt den ausgewählten Ton so ab, wie er später gebaut wird – Schleifen laufen endlos. Ein Doppelklick auf eine Zeile geht auch.",
            () => new FrameworkElement[] { PlayButton, StopButton }),
        new TourStep("Protokoll",
            "Hier stehen Hinweise und Warnungen, z. B. zu klickenden Schleifen, Übersteuerung oder aufgeteilten Containern.",
            () => new FrameworkElement[] { LogCard }),
        new TourStep("Darstellung und Hilfe",
            "Wähle Hell, Dunkel oder „System“ (wie Windows). Über das ?-Symbol startest du diese Einführung erneut.",
            () => new FrameworkElement[] { TourButton, ThemeSelector }),
        new TourStep("Build",
            "Speichert das Projekt und erzeugt die fertige Resource. Ohne Ausgabeordner landet sie im Ordner „build“ neben der Projektdatei.",
            () => new FrameworkElement[] { BuildButton }),
    };

    private void ShowTourOnFirstStart()
    {
        if (AppSettings.Current.TourSeen) return;
        Dispatcher.BeginInvoke(() => StartTour(), DispatcherPriority.ApplicationIdle);
    }

    private void TourButton_Click(object sender, RoutedEventArgs e) => StartTour(skipWelcome: true);

    private void StartTour(bool skipWelcome = false)
    {
        CommitGridEdits();
        _tourIndex = skipWelcome ? 1 : 0;
        TourLayer.Opacity = 0;
        TourLayer.Visibility = Visibility.Visible;
        TourLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        ShowTourStep();
    }

    private void EndTour()
    {
        TourLayer.Visibility = Visibility.Collapsed;
        _tourIndex = -1;
        if (!AppSettings.Current.TourSeen)
        {
            AppSettings.Current.TourSeen = true;
            AppSettings.Current.Save();
        }
    }

    private void ShowTourStep()
    {
        var step = Tour[_tourIndex];
        int last = Tour.Length - 1;
        TourStepText.Text = _tourIndex == 0 ? "Einführung" : $"Schritt {_tourIndex} von {last}";
        TourTitle.Text = step.Title;
        TourBody.Text = step.Body;
        TourBackButton.Visibility = _tourIndex > 1 ? Visibility.Visible : Visibility.Collapsed;
        TourSkipButton.Visibility = _tourIndex < last ? Visibility.Visible : Visibility.Collapsed;
        TourSkipButton.Content = _tourIndex == 0 ? "Überspringen" : "Beenden";
        TourNextButton.Content = _tourIndex == 0 ? "Einführung starten" : _tourIndex == last ? "Fertig" : "Weiter";
        TourCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        Dispatcher.BeginInvoke(() =>
        {
            PositionTour();
            TourNextButton.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Cuts the highlighted area out of the shade and places the card next to it.</summary>
    private void PositionTour()
    {
        if (!TourActive || _tourIndex < 0) return;
        double w = TourLayer.ActualWidth, h = TourLayer.ActualHeight;
        if (w <= 0 || h <= 0) return;

        Rect? target = null;
        foreach (var el in Tour[_tourIndex].Targets?.Invoke() ?? Array.Empty<FrameworkElement>())
        {
            if (!el.IsVisible) continue;
            var r = el.TransformToAncestor(RootGrid).TransformBounds(new Rect(el.RenderSize));
            target = target is { } t ? Rect.Union(t, r) : r;
        }

        Geometry shade = new RectangleGeometry(new Rect(0, 0, w, h));
        if (target is { } tr)
        {
            tr.Inflate(6, 6);
            target = tr;
            shade = new CombinedGeometry(GeometryCombineMode.Exclude, shade, new RectangleGeometry(tr, 12, 12));
            TourHighlight.Margin = new Thickness(tr.Left, tr.Top, 0, 0);
            TourHighlight.Width = tr.Width;
            TourHighlight.Height = tr.Height;
            TourHighlight.Visibility = Visibility.Visible;
        }
        else
        {
            TourHighlight.Visibility = Visibility.Collapsed;
        }
        TourShade.Data = shade;

        TourCard.Margin = new Thickness(0); // DesiredSize includes the margin of the previous step otherwise
        TourCard.Measure(new Size(TourCard.Width, double.PositiveInfinity));
        double cw = TourCard.Width, ch = TourCard.DesiredSize.Height;
        const double gap = 12, edge = 12;
        double Clamp(double v, double max) => Math.Max(edge, Math.Min(v, max - edge));

        double x, y;
        if (target is not { } t2)
        {
            x = (w - cw) / 2;
            y = (h - ch) / 2;
        }
        else if (t2.Bottom + gap + ch <= h - edge) // below
        {
            x = Clamp(t2.Left, w - cw);
            y = t2.Bottom + gap;
        }
        else if (t2.Top - gap - ch >= edge) // above
        {
            x = Clamp(t2.Left, w - cw);
            y = t2.Top - gap - ch;
        }
        else if (t2.Right + gap + cw <= w - edge) // right
        {
            x = t2.Right + gap;
            y = Clamp(t2.Top, h - ch);
        }
        else if (t2.Left - gap - cw >= edge) // left
        {
            x = t2.Left - gap - cw;
            y = Clamp(t2.Top, h - ch);
        }
        else // large area: inside, near its bottom
        {
            x = Clamp(t2.Left + (t2.Width - cw) / 2, w - cw);
            y = Clamp(t2.Bottom - ch - 24, h - ch);
        }
        TourCard.Margin = new Thickness(x, y, 0, 0);
    }

    private void TourNext_Click(object sender, RoutedEventArgs e)
    {
        if (_tourIndex >= Tour.Length - 1) { EndTour(); return; }
        _tourIndex++;
        ShowTourStep();
    }

    private void TourBack_Click(object sender, RoutedEventArgs e)
    {
        if (_tourIndex <= 1) return;
        _tourIndex--;
        ShowTourStep();
    }

    private void TourSkip_Click(object sender, RoutedEventArgs e) => EndTour();

    /// <summary>Escape ends the walkthrough, arrow keys step through it.</summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!TourActive) return;
        switch (e.Key)
        {
            case Key.Escape: EndTour(); e.Handled = true; break;
            case Key.Right: TourNext_Click(sender, e); e.Handled = true; break;
            case Key.Left: TourBack_Click(sender, e); e.Handled = true; break;
        }
    }
}
