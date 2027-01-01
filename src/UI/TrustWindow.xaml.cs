using System.Windows;

internal partial class TrustWindow : Window
{
    internal TrustWindow(Computer mac,string? received=null,bool remember=false,string? previous=null)
    {
        InitializeComponent();
        Destination.Text=$"{mac.Host}  ·  Port {mac.Port}";
        Loaded+=(_,_)=>Cancel.Focus();
        if(received==null)
        {
            Heading.Text="Connect using Standard (ARD)?";
            Explanation.Text="Standard cannot verify the Mac’s identity. Screen contents, keystrokes and mouse input travel unencrypted after login.";
            Note.Text="Only continue on a trusted network or through a verified SSH tunnel.";
            CurrentKey.Visibility=Visibility.Collapsed;
            SkipWarning.Visibility=Visibility.Visible;
            Trust.Content="Connect";
            return;
        }
        NewKey.Text="SHA256:"+received;
        if(previous==null)
        {
            Explanation.Text="This account has no saved HEVC fingerprint. Check the fingerprint with the Mac owner or a trusted record before sending your password.";
            Note.Text=remember
                ? "After a successful connection, Mac Connect will remember this key with the saved account and block unexpected changes."
                : "Trust applies only to this connection. No password or fingerprint will be saved.";
        }
        else
        {
            Heading.Text="Mac identity changed";
            Explanation.Text="The key differs from the one saved for this account. Mac Connect blocked the connection before sending your password.";
            OldKey.Text="SHA256:"+previous;
            Previous.Visibility=Visibility.Visible;
            Trust.Visibility=Visibility.Collapsed;
            Cancel.Content="Close";
            Note.Text="Check the address and verify the new fingerprint independently. Only after confirming a legitimate change, forget the account in Saved and connect again.";
        }
    }

    void Accept(object sender,RoutedEventArgs e)=>DialogResult=true;
}
