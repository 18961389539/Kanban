using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MainAPP.ViewModels;

namespace MainAPP.Views;

public partial class AssistantView : UserControl
{
    private const double NearBottomThreshold = 48;
    private const double InputMinHeight = 40;
    private const double InputMaxHeight = 120;

    private AssistantViewModel? _attached;
    private readonly HashSet<AssistantTurn> _turns = [];
    private readonly DispatcherTimer _liveAnnounceTimer;
    private AssistantTurn? _pendingLiveTurn;
    private bool _followTail = true;

    public AssistantView()
    {
        InitializeComponent();
        _liveAnnounceTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(1200),
        };
        _liveAnnounceTimer.Tick += OnLiveAnnounceTick;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is AssistantViewModel vm && !ReferenceEquals(_attached, vm))
        {
            Detach();
            _attached = vm;
            vm.Messages.CollectionChanged += OnMessagesChanged;
            foreach (var turn in vm.Messages)
                Subscribe(turn);
            vm.PropertyChanged += OnViewModelChanged;
        }
        Refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Detach();

    private void Detach()
    {
        if (_attached is null)
            return;
        _liveAnnounceTimer.Stop();
        _pendingLiveTurn = null;
        _attached.Messages.CollectionChanged -= OnMessagesChanged;
        foreach (var turn in _turns)
            turn.PropertyChanged -= OnTurnChanged;
        _turns.Clear();
        _attached.PropertyChanged -= OnViewModelChanged;
        _attached = null;
    }

    private void Subscribe(AssistantTurn turn)
    {
        if (_turns.Add(turn))
            turn.PropertyChanged += OnTurnChanged;
    }

    private void Unsubscribe(AssistantTurn turn)
    {
        if (_turns.Remove(turn))
            turn.PropertyChanged -= OnTurnChanged;
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
            Refresh();
    }

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        // 输入法组合期间回车用于上屏，不触发发送
        if (e.Key == Key.ImeProcessed)
            return;
        // Shift+Enter 等带修饰键的回车交给输入框换行
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None)
            return;
        if (DataContext is AssistantViewModel vm && vm.SendCommand.CanExecute(null))
        {
            vm.SendCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnInputTextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox box || box.ActualWidth <= 0)
            return;
        // 按内容重新测量高度：40（单行）到 120（约 5 行），超出后框内滚动
        box.Height = double.NaN;
        box.Measure(new Size(box.ActualWidth, double.PositiveInfinity));
        var height = Math.Clamp(box.DesiredSize.Height, InputMinHeight, InputMaxHeight);
        if (double.IsNaN(box.Height) || Math.Abs(box.Height - height) > 0.5)
            box.Height = height;
    }

    private bool IsNearBottom()
        => Transcript.ScrollableHeight <= 0
           || Transcript.ScrollableHeight - Transcript.VerticalOffset <= NearBottomThreshold;

    private void ScrollToEndIfFollowing()
    {
        if (_followTail)
            Transcript.ScrollToEnd();
    }

    private void OnTranscriptScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // 控件初始化早期可能尚未生成回底按钮，先跳过
        if (ScrollToBottomButton is null)
            return;

        // 内容自身变高（新气泡、流式追加、视口变化）不改变用户的阅读位置判断：
        // 处于跟随态时继续贴底，避免新气泡高度超过阈值后被误判为"用户上翻"
        if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0)
        {
            if (_followTail)
            {
                if (e.VerticalChange == 0 && Transcript.ScrollableHeight > Transcript.VerticalOffset)
                    Transcript.ScrollToEnd();
                return;
            }
            if (e.VerticalChange == 0)
                return;
        }

        // 只有用户主动上翻才脱离底部跟随；补发"回到底部"浮钮
        _followTail = IsNearBottom();
        var visibility = _followTail ? Visibility.Collapsed : Visibility.Visible;
        if (ScrollToBottomButton.Visibility != visibility)
            ScrollToBottomButton.Visibility = visibility;
    }

    private void OnScrollToBottomClick(object sender, RoutedEventArgs e)
    {
        _followTail = true;
        ScrollToBottomButton.Visibility = Visibility.Collapsed;
        Transcript.ScrollToEnd();
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
        {
            foreach (var item in e.OldItems)
            {
                if (item is AssistantTurn turn)
                {
                    Unsubscribe(turn);
                    if (ReferenceEquals(_pendingLiveTurn, turn))
                    {
                        _liveAnnounceTimer.Stop();
                        _pendingLiveTurn = null;
                    }
                }
            }
        }
        if (e.NewItems != null)
        {
            foreach (var item in e.NewItems)
            {
                if (item is AssistantTurn turn)
                {
                    Subscribe(turn);
                    // 自己刚发出的问题：无论此前滚到哪里，都回到最新位置
                    if (turn.IsUser)
                        _followTail = true;
                }
            }
        }

        ScrollToEndIfFollowing();
    }

    private void OnTurnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AssistantTurn.Text) && sender is AssistantTurn { IsUser: false } turn)
        {
            // 读屏播报：流式期间反复刷新计时，停顿或结束后只播报一次当前回答
            _pendingLiveTurn = turn;
            _liveAnnounceTimer.Stop();
            _liveAnnounceTimer.Start();
        }
        if (e.PropertyName is nameof(AssistantTurn.Text) or nameof(AssistantTurn.QueryTrace) or nameof(AssistantTurn.Notice))
            ScrollToEndIfFollowing();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 回答结束立即播报最后一段，不必等防抖计时
        if (e.PropertyName == nameof(AssistantViewModel.IsBusy) && _attached is { IsBusy: false })
            FlushLiveAnnounce();
        // 思考中占位气泡出现 / 状态文案切换时保持滚动贴底
        if (e.PropertyName is nameof(AssistantViewModel.IsThinking) or nameof(AssistantViewModel.Status))
        {
            if (_attached is { IsBusy: true })
                ScrollToEndIfFollowing();
        }
    }

    private void OnLiveAnnounceTick(object? sender, EventArgs e) => FlushLiveAnnounce();

    /// <summary>对流式回答做防抖播报：在对应气泡上触发 LiveRegionChanged，让读屏器念出最终文本。</summary>
    private void FlushLiveAnnounce()
    {
        _liveAnnounceTimer.Stop();
        if (_pendingLiveTurn is not { } turn)
            return;
        _pendingLiveTurn = null;
        if (string.IsNullOrEmpty(turn.Text))
            return;
        var reply = FindDescendant<TextBlock>(Transcript, block =>
            ReferenceEquals(block.DataContext, turn)
            && AutomationProperties.GetLiveSetting(block) == AutomationLiveSetting.Polite);
        if (reply is null || !reply.IsLoaded)
            return;
        UIElementAutomationPeer.CreatePeerForElement(reply)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static T? FindDescendant<T>(DependencyObject root, Func<T, bool> match)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed && match(typed))
                return typed;
            if (FindDescendant(child, match) is { } nested)
                return nested;
        }
        return null;
    }

    private void Refresh()
    {
        if (DataContext is AssistantViewModel vm)
            vm.RefreshContext();
    }
}
