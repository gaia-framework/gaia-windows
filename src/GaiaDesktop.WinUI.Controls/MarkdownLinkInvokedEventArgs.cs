namespace GaiaDesktop.WinUI.Controls;

public sealed class MarkdownLinkInvokedEventArgs(Uri uri) : EventArgs
{
    public Uri Uri { get; } = uri;
}
