// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterline.Models;
using Microsoft.Win32;

namespace Afterline;

// Private capture UI only. No legacy MainWindow, archive processor or editor.
internal sealed partial class PrivateCaptureWindow : Window
{
    private readonly AfterlineLagProductionSession _leanSession;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly WindowCloseBarrier _close;
    private readonly StackPanel _navigation = new() { Margin = new Thickness(16) };
    private readonly Grid _pages = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _readerStatus = new() { Text = "Open a log to read it.", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _storage = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ListBox _liveList = new(), _readerList = new();
    private readonly BulkObservableCollection<ChatEntry> _live = new();
    private readonly BulkObservableCollection<LogReaderLineItem> _reader = new();
    private readonly Queue<ChatEntry> _pending = new();
    private readonly object _pendingGate = new();
    private bool _drainScheduled, _leanClosing, _readyToClose, _autoScroll = true;
    private Task? _leanStartup, _stop;
    private readonly Dictionary<Task,CancellationTokenSource> _loads = new();
    private CancellationTokenSource? _readerRequest;
    private long _readerVersion;
    private string _folderIssue = "", _closeIssue = "";
    private bool _showOoc=true, _showIc=true;
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();
    private readonly TextBlock _pageTitle = new() { Text = "LIVE FEED" };
    private readonly TextBlock _crumb = new() { Text = "Live Feed", FontSize = 11, FontWeight = FontWeights.SemiBold };
    private Button? _readerNav;
    // Tooltips stay one short line.
    internal static string? ShortTip(string? text)
    {
        string line=(text??string.Empty).Replace("\r\n"," · ").Replace("\n"," · ").Trim();
        return line.Length==0?null:line.Length>80?line[..77]+"...":line;
    }
    private Button _topButton=null!,_pauseButton=null!,_latestButton=null!;
    internal Button TopButton=>_topButton;
    internal Button PauseButton=>_pauseButton;
    internal Button LatestButton=>_latestButton;
    internal bool AutoScrolling=>_autoScroll;
    internal void ShowLivePage()=>ShowLive();
    // Pausing only stops the view from following new lines; capture keeps running and rows keep arriving.
    private void SetAutoScroll(bool on,bool jump=false)
    {
        _autoScroll=on;_pauseButton.Content=on?"⏸":"▶";_pauseButton.ToolTip=on?"Pause":"Resume";
        if(on&&jump&&LastShown() is {} last)_liveList.ScrollIntoView(last);
    }
    private void ScrollLiveToTop(){if(FirstShown() is not {} first)return;SetAutoScroll(false);_liveList.ScrollIntoView(first);}
    private void ScrollLiveToLatest()=>SetAutoScroll(true,true);
    private readonly TextBlock _toolNotice = new();
    private void ShowNotice(string text)
    {
        string line=(text??string.Empty).Replace("\r\n"," · ").Replace("\n"," · ").Trim();
        _lastNotice=line;_toolNotice.Text=line;ApplyNoticeVisibility();
    }
    // The standing notes and tool messages belong to the Live Feed, Log Reader and Bookmarks & Pins pages, not to Settings.
    private readonly TextBlock _standingNote = new();
    private void ApplyNoticeVisibility()
    {
        bool show=_currentPage!=PageKind.Settings;
        _toolNotice.Visibility=show&&_toolNotice.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
        _standingNote.Visibility=show?Visibility.Visible:Visibility.Collapsed;
    }
    // Slash commands in the standing note are shown in the Afterline red.
    private void BuildStandingNote()
    {
        var red=(Brush)FindResource("AccentHover");
        _standingNote.Style=(Style)FindResource("MutedSmall");_standingNote.Margin=new Thickness(0,2,0,8);
        void Text(string t)=>_standingNote.Inlines.Add(new System.Windows.Documents.Run(t));
        void Cmd(string t)=>_standingNote.Inlines.Add(new System.Windows.Documents.Run(t){Foreground=red,FontWeight=FontWeights.SemiBold});
        Text("Others' ");Cmd("/ame");Text(" can't be displayed.");_standingNote.Inlines.Add(new System.Windows.Documents.LineBreak());
        Text("Timestamps may be inaccurate unless ");Cmd("/timestamps");Text(" is on in-game.");
    }
    private System.Windows.Shapes.Ellipse _connDot=null!;
    private TextBlock _connText=null!;
    internal static readonly Uri GitHubUri=new("https://github.com/infamiera/afterline");
    internal static readonly Uri IssuesUri=new("https://github.com/infamiera/afterline/issues");
    private const string GitHubMarkData="M12 .297c-6.63 0-12 5.373-12 12 0 5.303 3.438 9.8 8.205 11.385.6.113.82-.258.82-.577 0-.285-.01-1.04-.015-2.04-3.338.724-4.042-1.61-4.042-1.61C4.422 18.07 3.633 17.7 3.633 17.7c-1.087-.744.084-.729.084-.729 1.205.084 1.838 1.236 1.838 1.236 1.07 1.835 2.809 1.305 3.495.998.108-.776.417-1.305.76-1.605-2.665-.3-5.466-1.332-5.466-5.93 0-1.31.465-2.38 1.235-3.22-.135-.303-.54-1.523.105-3.176 0 0 1.005-.322 3.3 1.23.96-.267 1.98-.399 3-.405 1.02.006 2.04.138 3 .405 2.28-1.552 3.285-1.23 3.285-1.23.645 1.653.24 2.873.12 3.176.765.84 1.23 1.91 1.23 3.22 0 4.61-2.805 5.625-5.475 5.92.42.36.81 1.096.81 2.22 0 1.606-.015 2.896-.015 3.286 0 .315.21.69.825.57C20.565 22.092 24 17.592 24 12.297c0-6.627-5.373-12-12-12";
    internal enum ConnectionKind { Waiting, Active, Idle }
    // What the status dot says: yellow while waiting for FiveM or its chat connection, green while capturing, grey otherwise.
    internal static (string Text,ConnectionKind Kind) DescribeConnection(string state,bool liveStarted,bool closing)
    {
        if(closing)return("Stopping",ConnectionKind.Idle);
        if(!liveStarted)return("Starting",ConnectionKind.Waiting);
        return state switch
        {
            nameof(CaptureState.Capturing)=>("Capturing",ConnectionKind.Active),
            nameof(CaptureState.WaitingForFiveM)=>("Waiting for FiveM",ConnectionKind.Waiting),
            nameof(CaptureState.WaitingForNui)=>("Waiting for chat connection",ConnectionKind.Waiting),
            nameof(CaptureState.ReconnectGrace)=>("Reconnecting",ConnectionKind.Waiting),
            nameof(CaptureState.Stopped)=>("Stopped",ConnectionKind.Idle),
            _=>(state,ConnectionKind.Waiting)
        };
    }
    internal TextBlock ConnectionText=>_connText;
    internal System.Windows.Shapes.Ellipse ConnectionDot=>_connDot;
    private TextBlock MakeLink(string title,Uri uri)
    {
        var link=new Hyperlink(new Run(title)){NavigateUri=uri,Foreground=(Brush)FindResource("MutedText"),TextDecorations=null};
        link.MouseEnter+=(_,_)=>link.TextDecorations=TextDecorations.Underline;link.MouseLeave+=(_,_)=>link.TextDecorations=null;
        link.RequestNavigate+=(_,e)=>{e.Handled=true;if(_leanClosing)return;try{Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri){UseShellExecute=true});}catch(Exception ex)when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){}};
        return new TextBlock(link){FontSize=11,VerticalAlignment=VerticalAlignment.Center};
    }
    private void OpenScreenshotsFolder()
    {
        if(_leanClosing)return;
        string folder=_settings.ScreenshotFolder;
        try
        {
            if(string.IsNullOrWhiteSpace(folder)||!Directory.Exists(folder)){ShowNotice("No screenshots folder yet.");return;}
            Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});ShowNotice("");
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException){ShowNotice("Could not open the folder.");}
    }
    private void UpdateConnection(AfterlineProductionSnapshot s)
    {
        (string text,ConnectionKind kind)=DescribeConnection(s.State,_leanSession.LiveStarted,_leanClosing);
        if(CaptureWaitingForStart){text="Capture off";kind=ConnectionKind.Idle;}
        _connText.Text=text;
        _connDot.Fill=(Brush)FindResource(kind switch{ConnectionKind.Active=>"Success",ConnectionKind.Waiting=>"Warning",_=>"MutedText"});
    }
    internal Button LiveNav { get; } = new() { Content = NavContent(GlyphLiveFeed, "Live Feed") };
    internal Action? CloseCompleted;
    internal Func<string,CancellationToken,Task<LeanLogSnapshot>> ReaderLoad = LeanLogReaderLoader.LoadAsync;
    internal IReadOnlyList<ChatEntry> LiveRows => _live;
    internal IReadOnlyList<LogReaderLineItem> ReaderRows => _reader;
    internal bool Started => _leanSession.LiveStarted;

    internal PrivateCaptureWindow(AfterlineLagProductionSession session)
    {
        if (!session.IsPrivate) throw new InvalidOperationException("The private shell requires an owned private profile.");
        WindowPlacement.Apply(this);
        _leanSession=session; _settings=session.Settings;
        ChatEntry.ShowTimestamps=_settings.ShowLiveTimestamps;ChatEntry.ColorizeRoleplayLines=_settings.ColorizeRoleplayLines;ChatEntry.PlainText=!_settings.ColorizeRoleplayLines;ChatEntry.ShortCapturedLabel=true;
        AfterlineLeanIsolation.Enable(session.Root);
        _close=new WindowCloseBarrier(ex=>{_closeIssue="Close paused: "+ex.Message+" Close again after storage recovers.";Tick();});
        string version=typeof(PrivateCaptureWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]??"Unknown";
        Title="Afterline — "+version; Width=1100; Height=740; MinWidth=780; MinHeight=520;
        Background=(Brush)FindResource("Bg"); Foreground=(Brush)FindResource("Text");
        var root=new Grid(); root.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(216)}); root.ColumnDefinitions.Add(new ColumnDefinition()); Content=BuildChromeShell(root);
        // Sidebar: brand, grouped navigation and tools, status and Close at the bottom.
        var sidebar=new Border {Background=(Brush)FindResource("Panel"),BorderBrush=(Brush)FindResource("Border"),BorderThickness=new Thickness(0,0,1,0)};
        var sideDock=new DockPanel(); sidebar.Child=sideDock; root.Children.Add(sidebar);
        var brand=new StackPanel {Margin=new Thickness(18,18,18,12)};
        brand.Children.Add(new Image {Source=LoadLogo(),Height=64,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(2,0,0,0)});
        DockPanel.SetDock(brand,Dock.Top); sideDock.Children.Add(brand);
        var bottom=new StackPanel {Margin=new Thickness(12,8,12,12)}; DockPanel.SetDock(bottom,Dock.Bottom); sideDock.Children.Add(bottom);
        _navigation.Margin=new Thickness(12,0,12,0);
        sideDock.Children.Add(new ScrollViewer {Content=_navigation,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        // Main area: breadcrumb bar, page title with a hairline, status, then the page in a card.
        var body=new Grid(); body.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto}); body.RowDefinitions.Add(new RowDefinition()); Grid.SetColumn(body,1); root.Children.Add(body);
        var content=new DockPanel {Margin=new Thickness(24,14,24,16)}; Grid.SetRow(content,1); body.Children.Add(content);
        var header=new StackPanel();
        header.Children.Add(_pageTitle);
        header.Children.Add(new Border {Height=1,Background=(Brush)FindResource("Border"),Margin=new Thickness(0,6,0,8)});
        _status.Style=(Style)FindResource("MutedSmall"); _status.FontSize=12; header.Children.Add(_status); header.Children.Add(BuildStartCaptureButton());
        // Short standing notes; more can be added here later.
        BuildStandingNote();header.Children.Add(_standingNote);
        _toolNotice.Style=(Style)FindResource("MutedSmall"); _toolNotice.Margin=new Thickness(0,0,0,8); _toolNotice.Visibility=Visibility.Collapsed; header.Children.Add(_toolNotice); header.Children.Add(BuildFindBar());
        DockPanel.SetDock(header,Dock.Top); content.Children.Add(header);
        content.Children.Add(new Border {Child=_pages,Background=(Brush)FindResource("Panel"),BorderBrush=(Brush)FindResource("Border"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Padding=new Thickness(10)});
        _navigation.Children.Add(new TextBlock {Text="CHAT",Style=(Style)FindResource("SectionLabel"),Margin=new Thickness(4,0,0,8)});
        LiveNav.Style=(Style)FindResource("NavButton"); _navigation.Children.Add(LiveNav);
        _readerNav=new Button {Content=NavContent(GlyphReader,"Log Reader"),Style=(Style)FindResource("NavButton"),Margin=new Thickness(0,2,0,0)}; _readerNav.Click+=(_,_)=>ShowReader();InitializeBookmarks();
        LiveNav.Click+=(_,_)=>ShowLive();
        // Live Chat controls: Clear on the left; jump to the beginning, pause/resume auto-scroll, and jump to the latest line on the right.
        var controls=new DockPanel {Margin=new Thickness(0,8,0,0),LastChildFill=false};
        var clear=AddButton(controls,"Clear",()=>_live.Clear(),new Thickness(0,0,8,0));DockPanel.SetDock(clear,Dock.Left);
        var liveToggles=BuildLiveToggles();DockPanel.SetDock(liveToggles,Dock.Left);controls.Children.Add(liveToggles);
        InitializeKeybinds();
        InitializeStartup();
        InitializeScreenshots();
        InitializeHighlights();
        InitializeUpdates();
        InitializeLiveLimit();
        InitializeCaptureStart();
        InitializeFolders();
        InitializeDraft();
        InitializeParseToday();DockPanel.SetDock(ParseTodayButton,Dock.Left);ParseTodayButton.Margin=new Thickness(8,0,0,0);controls.Children.Add(ParseTodayButton);
        var scrollTools=new StackPanel {Orientation=Orientation.Horizontal};DockPanel.SetDock(scrollTools,Dock.Right);controls.Children.Add(scrollTools);
        _topButton=AddButton(scrollTools,"↑",ScrollLiveToTop,new Thickness(0,0,6,0));_topButton.ToolTip="Beginning";
        _pauseButton=AddButton(scrollTools,"⏸",()=>SetAutoScroll(!_autoScroll,true),new Thickness(0,0,6,0));
        _latestButton=AddButton(scrollTools,"↓",ScrollLiveToLatest,new Thickness(0));_latestButton.ToolTip="Latest";
        foreach(Button symbol in new[]{_topButton,_pauseButton,_latestButton}){symbol.Width=38;symbol.Padding=new Thickness(0,5,0,5);symbol.FontFamily=new FontFamily("Segoe UI Symbol");}
        SetAutoScroll(LoadAutoScrollDefault());
        var livePage=new DockPanel();_livePage=livePage;DockPanel.SetDock(controls,Dock.Bottom);livePage.Children.Add(controls);livePage.Children.Add(_liveList);_pages.Children.Add(livePage);
        ConfigureList(_liveList,false);_liveList.ItemsSource=_live;
        InitializeManualLabelSettings();InitializeLocalPackageCheck();InitializeStudioLauncher();
        // The helpers above append to the navigation; regroup their items under TOOLS and FOLDERS in the navigation style.
        foreach(UIElement? item in new UIElement?[]{_manualLabelButton,_manualLabelStatus,_localPackageButton,_localPackageStatus,OpenStudioButton,StudioLaunchStatus}) if(item is not null)_navigation.Children.Remove(item);
        void NavItem(Button? button,TextBlock? note,string title,string glyph,bool tooltipNote=false)
        {
            if(button is null)return;
            button.Content=NavContent(glyph,title);button.Style=(Style)FindResource("NavButton");button.Margin=new Thickness(0,2,0,0);_navigation.Children.Add(button);
            if(note is null)return;
            // Keep the sidebar compact: the item's message appears in the page header, or as the item's tooltip for the label.
            var descriptor=System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty,typeof(TextBlock));
            if(tooltipNote){button.ToolTip=ShortTip(note.Text);descriptor.AddValueChanged(note,(_,_)=>button.ToolTip=ShortTip(note.Text));}
            else descriptor.AddValueChanged(note,(_,_)=>ShowNotice(note.Text));
        }
        _navigation.Children.Add(new TextBlock {Text="TOOLS",Style=(Style)FindResource("SectionLabel"),Margin=new Thickness(4,14,0,4)});
        NavItem(OpenStudioButton,StudioLaunchStatus,"Photo Studio",GlyphStudio);
        _navigation.Children.Add(_readerNav);if(_bookmarksNav is not null)_navigation.Children.Add(_bookmarksNav);
        _navigation.Children.Add(new TextBlock {Text="FOLDERS",Style=(Style)FindResource("SectionLabel"),Margin=new Thickness(4,14,0,4)});
        var screenshotsButton=AddButton(_navigation,"Screenshots Folder",OpenScreenshotsFolder,new Thickness(0,2,0,0));MakeNav(screenshotsButton,GlyphScreenshots,"Screenshots Folder");
        var logsButton=AddButton(_navigation,"Logs Folder",OpenLogsFolder,new Thickness(0,2,0,0));MakeNav(logsButton,GlyphLogsFolder,"Logs Folder");
        _navigation.Children.Add(new TextBlock {Text="APP",Style=(Style)FindResource("SectionLabel"),Margin=new Thickness(4,14,0,4)});
        _settingsNav=new Button {Content=NavContent(GlyphSettings,"Settings"),Style=(Style)FindResource("NavButton"),Margin=new Thickness(0,2,0,0)};_settingsNav.Click+=(_,_)=>ShowSettings();_navigation.Children.Add(_settingsNav);
        // Bottom: live capture status (dot + state), then the project links.
        var statusRow=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(4,0,0,0)};
        _connDot=new System.Windows.Shapes.Ellipse {Width=8,Height=8,Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center,Fill=(Brush)FindResource("MutedText")};
        _connText=new TextBlock {FontSize=12,VerticalAlignment=VerticalAlignment.Center,Text="Starting"};
        statusRow.Children.Add(_connDot);statusRow.Children.Add(_connText);bottom.Children.Add(statusRow);
        bottom.Children.Add(BuildHelpLine());
        _storage.Style=(Style)FindResource("MutedSmall"); _storage.Margin=new Thickness(4,6,0,0); _storage.Visibility=Visibility.Collapsed; bottom.Children.Add(_storage);
        bottom.Children.Add(new Border {Height=1,Background=(Brush)FindResource("Border"),Margin=new Thickness(0,12,0,10)});
        var links=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(4,0,0,0)};
        links.Children.Add(new System.Windows.Shapes.Path {Data=Geometry.Parse(GitHubMarkData),Fill=(Brush)FindResource("MutedText"),Width=13,Height=13,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center});
        links.Children.Add(MakeLink("GitHub",GitHubUri));
        links.Children.Add(new TextBlock {Text="  |  ",Style=(Style)FindResource("MutedSmall")});
        links.Children.Add(MakeLink("Report Issues",IssuesUri));
        bottom.Children.Add(links);
        bottom.Children.Add(new TextBlock {Text=version,Style=(Style)FindResource("MutedSmall"),Margin=new Thickness(4,8,0,0)});
        ShowLive();
        session.RestoreView=(rows,token)=>Dispatcher.InvokeAsync(()=>{token.ThrowIfCancellationRequested();lock(_pendingGate)_pending.Clear();_live.ReplaceAll(rows.TakeLast(5000));},DispatcherPriority.Normal,token).Task;
        session.Capture.MessageCaptured+=OnCaptured;
        Loaded+=async(_,_)=>{if(_captureAtLaunch)await BeginCaptureAsync();};
        _timer.Tick+=(_,_)=>Tick();_timer.Start();
        Closing+=(_,e)=>{if(!_allowExit&&!_leanClosing&&!ConfirmLeaveSettings()){e.Cancel=true;return;}if(TryHideOnClose(e))return;_close.HandleClosing(this,e,StopAsync,requireSuccess:true);};
        Closed+=(_,_)=>{if(CloseCompleted is not null)CloseCompleted();else Application.Current.Shutdown();};
    }
    private static Button AddButton(Panel panel,string title,Action click,Thickness? margin=null)
    {var button=new Button {Content=title,Height=ButtonHeight,Padding=ButtonPadding,Margin=margin??new Thickness(0,4,6,4)};button.Click+=(_,_)=>click();panel.Children.Add(button);return button;}
    private void ConfigureList(ListBox list,bool reader)
    {
        VirtualizingPanel.SetIsVirtualizing(list,true);VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);ScrollViewer.SetCanContentScroll(list,true);
        list.SelectionMode=SelectionMode.Extended;list.Background=Brushes.Transparent;list.BorderThickness=new Thickness(0);
        var style=new Style(typeof(ListBoxItem));style.Setters.Add(new Setter(HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch));list.ItemContainerStyle=style;
        var text=new FrameworkElementFactory(typeof(RoleplayColorTextBlock));
        text.SetBinding(RoleplayColorTextBlock.DisplayTextProperty,new Binding("Display"));text.SetBinding(RoleplayColorTextBlock.FallbackBrushProperty,new Binding("Foreground"));
        text.SetBinding(RoleplayColorTextBlock.ExactColorRunsProperty,new Binding(reader?"Entry.DisplayColorRuns":"DisplayColorRuns"));text.SetBinding(RoleplayColorTextBlock.IsSystemMessageProperty,new Binding(reader?"Entry.IsSystemMessage":"IsSystemMessage"));
        text.SetValue(RoleplayColorTextBlock.UseAutomaticColorsProperty,_settings.ColorizeRoleplayLines);text.SetValue(RoleplayColorTextBlock.HighlightProperty,reader);text.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);text.SetValue(MarginProperty,new Thickness(2));
        if(reader)
        {
            var row=new FrameworkElementFactory(typeof(DockPanel));
            var number=new FrameworkElementFactory(typeof(TextBlock));number.SetBinding(TextBlock.TextProperty,new Binding("LineNumber"));number.SetValue(WidthProperty,50d);number.SetValue(DockPanel.DockProperty,Dock.Left);number.SetValue(TextBlock.ForegroundProperty,FindResource("MutedText"));row.AppendChild(number);row.AppendChild(text);list.ItemTemplate=new DataTemplate {VisualTree=row};
        }
        else list.ItemTemplate=new DataTemplate {VisualTree=text};
    }
    private DockPanel? _readerPage;
    private void ShowLive()=>ShowPage(PageKind.Live);
    private void ShowReader()
    {
        if(_readerPage is null)
        {
            _readerPage=new DockPanel();var top=new StackPanel();
            var options=new WrapPanel();
            void Option(string title,bool initial,Action<bool> change){var check=new CheckBox {Content=title,IsChecked=initial,Margin=new Thickness(0,4,12,4)};check.Checked+=(_,_)=>{if(!_syncingToggles)change(true);};check.Unchecked+=(_,_)=>{if(!_syncingToggles)change(false);};options.Children.Add(check);}
            void Refresh(){ConfigureList(_liveList,false);ConfigureList(_readerList,true);_liveList.Items.Refresh();CollectionViewSource.GetDefaultView(_reader).Refresh();}
            Option("OOC",true,v=>{_showOoc=v;Refresh();});Option("IC",true,v=>{_showIc=v;Refresh();});
            Option("Timestamps",_settings.ShowLiveTimestamps,v=>SetDisplayStyle(v,null));
            Option("Auto colors",_settings.ColorizeRoleplayLines,v=>SetDisplayStyle(null,v));
            _readerTimestamps=(CheckBox)options.Children[2];_readerColors=(CheckBox)options.Children[3];
            CollectionViewSource.GetDefaultView(_reader).Filter=item=>item is LogReaderLineItem line&&(line.IsOocLine?_showOoc:_showIc)&&FindMatches(line.RawLine);options.Margin=new Thickness(0,8,0,0);DockPanel.SetDock(options,Dock.Bottom);_readerPage.Children.Add(options);
            var actions=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,8)};
            var open=AddButton(actions,"Open log",async()=>await PickLogAsync(),new Thickness(0,0,8,0));open.Style=(Style)FindResource("PrimaryButton");
            AddButton(actions,"Copy",()=>{if(_leanClosing)return;var selected=_readerList.SelectedItems.OfType<LogReaderLineItem>().OrderBy(row=>row.LineNumber).Select(row=>row.RawLine).ToArray();if(selected.Length==0)return;try{Clipboard.SetText(string.Join(Environment.NewLine,selected));}catch(System.Runtime.InteropServices.ExternalException){_readerStatus.Text="Clipboard busy. Try again.";}});
            AddBookmarkButton(actions);AddButton(actions,"Search all logs",ShowSearchAllLogs,new Thickness(8,0,0,0));top.Children.Insert(0,actions);top.Children.Insert(1,BuildRecentLogsPanel());_readerStatus.Style=(Style)FindResource("MutedSmall");_readerStatus.Margin=new Thickness(0,4,0,8);top.Children.Add(_readerStatus);DockPanel.SetDock(top,Dock.Top);_readerPage.Children.Add(top);ConfigureList(_readerList,true);_readerList.ItemsSource=_reader;_readerPage.Children.Add(_readerList);_pages.Children.Add(_readerPage);
        }
        ShowPage(PageKind.Reader);_=RefreshRecentLogsAsync();
    }
    private async Task PickLogAsync()
    {
        if(_leanClosing)return;
        var picker=new OpenFileDialog {Title="Open chatlog",Filter="TXT chatlogs (*.txt)|*.txt",CheckFileExists=true,RestoreDirectory=true};
        if(Directory.Exists(_settings.ArchiveRoot))picker.InitialDirectory=_settings.ArchiveRoot;
        try{if(picker.ShowDialog(this)==true)await OpenLogAsync(picker.FileName);}
        catch(Exception ex)when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){_readerStatus.Text="Could not open the file picker.";}
    }
    internal async Task OpenLogAsync(string path)
    {
        if(_leanClosing)return;ShowReader();_readerRequest?.Cancel();var cancel=new CancellationTokenSource();_readerRequest=cancel;long version=++_readerVersion;
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);_loads.Add(done.Task,cancel);_readerStatus.Text="Opening chatlog...";
        try{var snapshot=await ReaderLoad(path,cancel.Token);cancel.Token.ThrowIfCancellationRequested();if(!_leanClosing&&version==_readerVersion){_reader.ReplaceAll(snapshot.Rows);_openLogPath=Path.GetFullPath(path);_readerStatus.Text=snapshot.FilePath+Environment.NewLine+snapshot.Rows.Length+" lines | "+snapshot.ColorStatus+DayOverview(snapshot.Rows.Select(row=>row.RawLine),LogBookmarks.For(EnsureBook(),_openLogPath).Count);RecordOpened(path);}}
        catch(OperationCanceledException){}
        catch(Exception ex)when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException){if(!_leanClosing&&version==_readerVersion)_readerStatus.Text="Could not open log; previous view kept. "+ex.Message;}
        finally{_loads.Remove(done.Task);if(ReferenceEquals(_readerRequest,cancel))_readerRequest=null;cancel.Dispose();done.TrySetResult();}
    }
    private void OnCaptured(object? sender,ChatEntry entry)
    {
        if(!_leanSession.LiveStarted)return;
        lock(_pendingGate){_pending.Enqueue(entry);while(_pending.Count>5000)_pending.Dequeue();if(_drainScheduled)return;_drainScheduled=true;}
        _=Dispatcher.BeginInvoke(new Action(Drain),DispatcherPriority.Background);
    }
    private void Drain()
    {
        if(_parseHold){lock(_pendingGate)_drainScheduled=false;return;}
        ChatEntry[] batch;lock(_pendingGate){batch=_pending.ToArray();_pending.Clear();_drainScheduled=false;}
        if(batch.Length==0)return;
        if(_live.Count+batch.Length>_liveLimit)_live.ReplaceAll(_live.Concat(batch).TakeLast(_liveLimit).ToArray());else foreach(var row in batch)_live.Add(row);
        if(_autoScroll&&_liveList.IsVisible&&LastShown() is {} last)_liveList.ScrollIntoView(last);
    }
    private void Tick()
    {
        var s=_leanSession.Snapshot();
        RefreshStartCapture();
        if(_leanSession.LiveStarted)_status.Text=(_leanClosing?"Finishing accepted chat - ":"")+s.State+" | "+s.ServerLabel+" | "+s.ChatRows+" new | "+s.PendingRows+" pending rows";
        if(_closeIssue.Length>0)_status.Text+=Environment.NewLine+_closeIssue;
        // The running counts are not shown; the line appears only while closing, after a problem, or before capture starts.
        _status.Visibility=_leanClosing||_closeIssue.Length>0||!_leanSession.LiveStarted?Visibility.Visible:Visibility.Collapsed;
        var health=s.Storage;_storage.Text=health.Capture+" "+health.Summary+Environment.NewLine+string.Join(Environment.NewLine,health.Notices.Select(n=>n.Message))+_folderIssue;
        UpdateConnection(s);
        if(_manualLabelButton is not null)_manualLabelButton.IsEnabled=!_leanClosing&&(_leanSession.LiveStarted||_leanStartup?.IsCompleted==true);
    }
    private void OpenLogsFolder()
    {
        if(_leanClosing)return;
        try{_leanSession.PrivateProfile!.CheckOwnedPath(_settings.ArchiveRoot);if(!Directory.Exists(_settings.ArchiveRoot))throw new DirectoryNotFoundException();Process.Start(new ProcessStartInfo(_settings.ArchiveRoot){UseShellExecute=true});_folderIssue="";}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException){_folderIssue="Could not open logs folder. Check access.";}
        Tick();
    }
    internal Task StopAsync(){if(_stop?.IsFaulted==true)_stop=null;return _stop??=StopCoreAsync();}
    private async Task StopCoreAsync()
    {
        _leanClosing=true;_closeIssue="";StopManualLabelSettings();++_readerVersion;var pending=_loads.ToArray();foreach(var load in pending)load.Value.Cancel();
        var packageStop=StopLocalPackageCheckAsync();
        await Task.WhenAll(_leanSession.StopAsync(),Task.WhenAll(pending.Select(p=>p.Key)),packageStop);
        Drain();_timer.Stop();_leanSession.Capture.MessageCaptured-=OnCaptured;
        _leanSession.RestoreView=null;
        if(!_readyToClose)
        {
            _readyToClose=true;
            try{var profile=_leanSession.PrivateProfile!;PrivateProfile.CheckPath(profile.Root,profile.ReportFile);PrivateProfile.WriteAtomic(profile.ReportFile,new{Utc=DateTimeOffset.UtcNow,Mode="private-shell",Final=true,Seconds=_elapsed.Elapsed.TotalSeconds,Production=_leanSession.Snapshot(),Retained=_live.Count,ReaderRows=_reader.Count,RejectedServiceAttempts=AfterlineLeanIsolation.RejectedAttempts});}
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){_status.Text="Capture closed; final diagnostic report could not be saved.";}
        }
    }
}
