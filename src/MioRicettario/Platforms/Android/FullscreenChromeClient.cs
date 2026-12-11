using Android.Content.PM;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using AndroidX.Core.View;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using AView = Android.Views.View;

namespace MioRicettario.Platforms.Droid;

/// <summary>
/// Permette ai video nei WebView (player della ricetta, YouTube) di andare a tutto schermo:
/// il WebView di Android lo fa solo se l'app mostra la "vista personalizzata" che il player le passa.
/// A tutto schermo si può ruotare il telefono; il tasto Indietro esce dal tutto schermo.
/// </summary>
public sealed class FullscreenChromeClient(IWebViewHandler handler) : MauiWebChromeClient(handler)
{
    private static FullscreenChromeClient? _active;
    private AView? _view;
    private ICustomViewCallback? _callback;
    private ScreenOrientation _previousOrientation;

    public override void OnShowCustomView(AView? view, ICustomViewCallback? callback)
    {
        var activity = Platform.CurrentActivity;
        if (view is null || activity?.Window is null || _view is not null)
        {
            callback?.OnCustomViewHidden();
            return;
        }

        _view = view;
        _callback = callback;
        _active = this;
        view.SetBackgroundColor(Android.Graphics.Color.Black);
        var decor = (FrameLayout)activity.Window.DecorView;
        decor.AddView(view, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        var insets = WindowCompat.GetInsetsController(activity.Window, decor);
        insets.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
        insets.Hide(WindowInsetsCompat.Type.SystemBars());

        _previousOrientation = activity.RequestedOrientation;
        activity.RequestedOrientation = ScreenOrientation.FullUser; // segue la rotazione del telefono
    }

    public override void OnHideCustomView()
    {
        var activity = Platform.CurrentActivity;
        if (_view is not null && activity?.Window is not null)
        {
            var decor = (FrameLayout)activity.Window.DecorView;
            decor.RemoveView(_view);
            WindowCompat.GetInsetsController(activity.Window, decor).Show(WindowInsetsCompat.Type.SystemBars());
            activity.RequestedOrientation = _previousOrientation;
        }
        _view = null;
        _callback?.OnCustomViewHidden();
        _callback = null;
        if (_active == this) _active = null;
    }

    private static ScreenOrientation? _pageOrientation;

    /// <summary>Tutto schermo della pagina (pulsante ⛶ dell'app): nasconde le barre di sistema e sblocca la rotazione.</summary>
    public static void SetImmersive(bool on)
    {
        var activity = Platform.CurrentActivity;
        if (activity?.Window is null) return;
        var insets = WindowCompat.GetInsetsController(activity.Window, activity.Window.DecorView);
        if (on)
        {
            insets.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
            insets.Hide(WindowInsetsCompat.Type.SystemBars());
            _pageOrientation ??= activity.RequestedOrientation;
            activity.RequestedOrientation = ScreenOrientation.FullUser;
        }
        else
        {
            insets.Show(WindowInsetsCompat.Type.SystemBars());
            if (_pageOrientation is { } o) activity.RequestedOrientation = o;
            _pageOrientation = null;
        }
    }

    /// <summary>Esce dal tutto schermo, se attivo (tasto Indietro). True se lo era.</summary>
    public static bool ExitFullscreen()
    {
        if (_active is null) return false;
        _active.OnHideCustomView();
        return true;
    }
}
