using System;
using Avalonia.Controls;

namespace SkyCD.Plugin.InternetSource.Ftp.Views;

public partial class SftpHostKeyFields : UserControl
{
    public SftpHostKeyFields()
    {
        InitializeComponent();
        DetachedFromVisualTree += (_, _) => (DataContext as IDisposable)?.Dispose();
    }
}
