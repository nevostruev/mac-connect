using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

public partial class MainWindow
{
    sealed record Card(Computer Mac,Profile? Account,BitmapSource? Preview)
    {
        public string Detail => Account==null ? Mac.Host : $"{Account.User}  ·  {Mac.Host}";
    }

    Profile? previewAccount;
    bool hasFrame;
    List<Profile> accounts=[];
    List<Computer> nearby=[];
    Computer? selected;
    bool filling;
    string nearbyHint="";

    void SetupLibrary()
    {
        SearchCard.IsVisibleChanged+=(_,_)=>{
            var sweep=SearchCard.IsVisible && SystemParameters.ClientAreaAnimation
                ? new DoubleAnimation(-150,240,TimeSpan.FromSeconds(1.45)) { RepeatBehavior=RepeatBehavior.Forever }
                : null;
            Shimmer.RenderTransform.BeginAnimation(TranslateTransform.XProperty,sweep);
        };
        Loaded+=async (_,_)=>{ Host.Focus(); RefreshCards(); await FindComputers(); };
        Browse.Click+=async (_,_)=>{ RefreshCards(); if(Tabs.SelectedIndex==0) await FindComputers(); };
        Tabs.SelectionChanged+=(_,e)=>{
            if(e.Source!=Tabs) return;
            Computers.SelectedItem=Saved.SelectedItem=null;
            UpdateHint();
        };
        Computers.SelectionChanged+=(_,_)=>SelectCard(Computers.SelectedItem as Card);
        Saved.SelectionChanged+=(_,_)=>SelectCard(Saved.SelectedItem as Card);
        Host.TextChanged+=(_,_)=>AddressChanged();
        Port.TextChanged+=(_,_)=>AddressChanged();
        User.TextChanged+=(_,_)=>{ if(!filling){ Password.Clear(); UpdateAccount(); } };
        Forget.Click+=(_,_)=>{
            if(Saved.SelectedItem is not Card {Account:{} p}) return;
            try
            {
                Vault.Forget(p);
                PreviewCache.Remove(p);
                Password.Clear();
                RefreshCards();
                Remember.IsChecked=false;
                Status.Text="Saved account removed.";
            }
            catch(Exception ex) { Status.Text=ex.Message; }
        };
    }

    async void ConnectCard(object sender,System.Windows.Input.MouseButtonEventArgs e)
    {
        if(e.ChangedButton!=System.Windows.Input.MouseButton.Left || !Library.IsEnabled ||
           session!=null || sender is not System.Windows.Controls.ListBoxItem
           { IsSelected:true, Content:Card card }) return;

        e.Handled=true;
        if(card.Account==null)
        {
            if(Status.Text.Length==0) Status.Text="Enter your Mac username and password to connect.";
            if(User.Text.Length==0) User.Focus(); else Password.Focus();
            return;
        }
        // Use the clicked account even if the user edited the form after selection.
        SelectCard(card);
        if(Account()==card.Account) await Open();
    }

    void AddressChanged()
    {
        if(filling) return;
        selected=null;
        Password.Clear();
        Computers.SelectedItem=Saved.SelectedItem=null;
        UpdateAccount();
    }

    Computer Destination(int port)=>selected ?? new Computer(Host.Text.Trim(),Host.Text.Trim(),port);

    Profile? Account()
    {
        if(!int.TryParse(Port.Text,out var port)) return null;
        return accounts.Find(p=>p.Matches(Destination(port)) && p.User==User.Text.Trim());
    }

    void UpdateAccount()
    {
        bool saved=Account()!=null;
        PasswordLabel.Text=saved ? "Saved password · type to replace" : "Password";
        Remember.IsChecked=saved;
    }

    void SelectCard(Card? card)
    {
        UpdateHint();
        if(card==null) return;
        filling=true;
        selected=card.Mac;
        Host.Text=selected.Host;
        Port.Text=selected.Port.ToString();
        User.Text=card.Account?.User??"";
        Password.Clear();
        filling=false;
        UpdateAccount();
        Status.Text=accounts.Count(p=>p.Matches(selected))>1 && card.Account==null
            ? "Choose an account in Saved or enter its username." : "";
        if(User.Text.Length==0) User.Focus(); else Connect.Focus();
    }

    void UpdateHint()
    {
        Hint.Text=Tabs.SelectedIndex==0 ? nearbyHint :
            accounts.Count==0 ? "Remember a password when connecting to add a Mac here." : "";
        Forget.Visibility=Tabs.SelectedIndex==1 && Saved.SelectedItem!=null ? Visibility.Visible : Visibility.Collapsed;
    }

    Card MakeCard(Computer mac,Profile? account)=>new(mac,account,
        account==null ? null : PreviewCache.Load(account));

    void RefreshCards()
    {
        try { accounts=Vault.List(); }
        catch(Exception ex) { accounts=[]; Status.Text="Credential Manager unavailable. "+ex.Message; }
        Saved.ItemsSource=accounts.Select(p=>MakeCard(p.Mac,p)).ToList();
        RefreshNearby();
        UpdateAccount();
    }

    void RefreshNearby()
    {
        Computers.ItemsSource=nearby.Select(mac=>{
            var matches=accounts.Where(p=>p.Matches(mac)).ToList();
            return MakeCard(mac,matches.Count==1 ? matches[0] : null);
        }).ToList();
        UpdateHint();
    }

    async Task FindComputers()
    {
        Browse.IsEnabled=false;
        nearbyHint="";
        SearchCard.Visibility=nearby.Count==0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshProgress.Visibility=nearby.Count==0 ? Visibility.Collapsed : Visibility.Visible;
        Searching.Visibility=Visibility.Visible;
        UpdateHint();
        try
        {
            nearby=await Task.Run(Discovery.Find).WaitAsync(TimeSpan.FromSeconds(10));
            nearbyHint=nearby.Count==0 ? "No shared screens found. Enter an address or refresh." : "";
            // Keep the connecting card in place until Open refreshes the library.
            if(Library.IsEnabled) RefreshNearby();
        }
        catch(Exception ex) { nearbyHint="Discovery failed. "+ex.GetBaseException().Message; }
        finally
        {
            Searching.Visibility=Visibility.Collapsed;
            Browse.IsEnabled=true;
            UpdateHint();
        }
    }

    void SavePreview()
    {
        if(hasFrame && previewAccount!=null && Screen.Source!=null) PreviewCache.Save(previewAccount,Screen.Source);
        hasFrame=false;
        previewAccount=null;
    }
}
