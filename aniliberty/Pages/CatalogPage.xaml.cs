using aniliberty.Api.Data.Releases;
using aniliberty.Pages.Helpers;
using aniliberty.Pages.Models;
using CommunityToolkit.WinUI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace aniliberty.Pages;

/// <summary>
/// An empty page that can be used on its own or navigated to within a Frame.
/// </summary>
public sealed partial class CatalogPage : Page
{
    public CatalogViewModel ViewModel { get; }

    private const double ThresholdPixels = 200; // Load more data when 200px away from the bottom
    private LayoutKind _currentLayout = LayoutKind.List;
    private bool _isApplyingLayout = false;
    private double _lastAppliedWidth = 0;

    public CatalogPage()
    {
        InitializeComponent();

        ViewModel = new();
        ViewModel.LayoutChanged += OnLayoutChanged;
        //ViewModel.Items.CollectionChanged += OnItemsCollectionChanged;

        DataContext = ViewModel;

        CatalogItemsView.AddHandler(
            PointerPressedEvent,
            new PointerEventHandler(OnItemsViewPointerPressed),
            true
        );

        CatalogItemsView.ItemTemplate = Resources["ListTemplate"] as DataTemplate;

        // Wire up the inner ScrollView event after ItemsView loads
        CatalogItemsView.Loaded += (s, e) =>
        {
            if (CatalogItemsView.ScrollView is ScrollView scrollViewer)
            {
                scrollViewer.ViewChanged += CatalogItemsScrollViewer_ViewChanged;
            }
        };
    }

    private void OnLayoutChanged(object? sender, LayoutKind layoutKind)
    {
        _currentLayout = layoutKind;
        if (layoutKind == LayoutKind.List)
        {
            CatalogItemsView.Layout = new StackLayout();
            CatalogItemsView.ItemTemplate = Resources["ListTemplate"] as DataTemplate;
        }
        else // Grid
        {
            ApplyAdaptiveGridLayout();
            CatalogItemsView.ItemTemplate = Resources["GridTemplate"] as DataTemplate;

            // Принудительно подгружаем дополнительную страницу, если элементов мало
            //    _ = DispatcherQueue.TryEnqueue(async () =>
            //    {
            //        await Task.Delay(100); // даём время на перерисовку
            //        var scrollView = CatalogItemsView.ScrollView;
            //        if (scrollView != null)
            //        {
            //            // Если скролл недоступен (элементы не заполняют экран) и есть ещё данные
            //            if (scrollView.ScrollableHeight <= scrollView.ViewportHeight + 50 &&
            //                ViewModel.Items.HasMoreItems &&
            //                !ViewModel.IsLoadingMore)
            //            {
            //                if (ViewModel.LoadMoreCommand.CanExecute(null))
            //                    await ViewModel.LoadMoreCommand.ExecuteAsync(null);
            //            }
            //        }
            //    });
        }
    }

    private async void CatalogItemsScrollViewer_ViewChanged(ScrollView sender, object args)
    {
        // Calculate remaining scrollable distance
        double remainingDistance = sender.ScrollableHeight - sender.VerticalOffset;

        // If we are close to the bottom and not currently loading, fetch more items
        if (remainingDistance <= ThresholdPixels && ViewModel.Items.HasMoreItems)
        {
            // Вызываем команду ViewModel (которая управляет флагом IsLoadingMore)
            if (ViewModel.LoadMoreCommand.CanExecute(null))
            {
                await ViewModel.LoadMoreCommand.ExecuteAsync(null);
            }
        }
    }

    private void OnItemsViewPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.Handled)
            return;

        var originalSource = e.OriginalSource as FrameworkElement;
        if (originalSource == null)
            return;

        var point = e.GetCurrentPoint(null);
        if (!point.Properties.IsLeftButtonPressed)
            return;

        // Проверяем, не нажата ли кнопка или её потомок
        if (originalSource is Button || originalSource.FindParent<Button>() != null)
            return;

        // Находим ItemsRepeater внутри ItemsView
        var repeater = CatalogItemsView.FindDescendant<ItemsRepeater>();
        if (repeater == null)
            return;

        // Поднимаемся от originalSource до элемента, который является прямым потомком repeater
        var current = originalSource;
        UIElement? container = null;
        while (current != null)
        {
            var parent = VisualTreeHelper.GetParent(current) as FrameworkElement;
            if (parent == repeater)
            {
                container = current;
                break;
            }
            current = parent;
        }

        if (container == null)
            return;

        // Получаем индекс контейнера
        int index = repeater.GetElementIndex(container);
        if (index < 0 || index >= ViewModel.Items.Count)
            return;

        var item = ViewModel.Items[index] as ReleaseCatalog;
        if (item == null)
            return;

        ViewModel.ItemSelectedCommand.Execute(item);
    }

    private void OnItemsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        // Реагируем только на добавление новых элементов
        if (e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Add)
            return;

        // Используем DispatcherQueue, чтобы дать UI обновиться
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            // Проверяем, есть ли ScrollView
            var scrollView = CatalogItemsView.ScrollView;
            if (scrollView == null)
                return;

            // Если скролл отсутствует (или почти отсутствует) и есть ещё данные
            if (scrollView.ScrollableHeight <= scrollView.ViewportHeight + 50 &&
                ViewModel.Items.HasMoreItems &&
                !ViewModel.IsLoadingMore)
            {
                if (ViewModel.LoadMoreCommand.CanExecute(null))
                {
                    ViewModel.LoadMoreCommand.Execute(null);
                }
            }
        });
    }

    private DispatcherQueueTimer _layoutTimer;
    private void CatalogItemsView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_currentLayout != LayoutKind.Grid || _isApplyingLayout) return;

        _layoutTimer?.Stop();
        _layoutTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _layoutTimer.Interval = TimeSpan.FromMilliseconds(50);
        _layoutTimer.Tick += (s, args) =>
        {
            _layoutTimer.Stop();
            ApplyAdaptiveGridLayout();
        };
        _layoutTimer.Start();
    }

    private void ApplyAdaptiveGridLayout()
    {
        if (_isApplyingLayout) return;
        _isApplyingLayout = true;
        try
        {
            if (CatalogItemsView.ActualWidth == 0)
                return;

            // Если ширина не изменилась с прошлого раза, ничего не делаем
            if (Math.Abs(CatalogItemsView.ActualWidth - _lastAppliedWidth) < 1)
                return;

            _lastAppliedWidth = CatalogItemsView.ActualWidth;

            double containerWidth = CatalogItemsView.ActualWidth - 32;
            double desiredItemWidth = 400; // или 200, как у вас
            int columns = Math.Max(1, (int)(containerWidth / desiredItemWidth));
            double actualItemWidth = containerWidth / columns;
            double actualItemHeight = actualItemWidth * 10 / 7;

            if (CatalogItemsView.Layout is UniformGridLayout gridLayout)
            {
                gridLayout.MaximumRowsOrColumns = columns;
                gridLayout.MinItemWidth = actualItemWidth;
                gridLayout.MinItemHeight = actualItemHeight;
            }
            else
            {
                CatalogItemsView.Layout = new UniformGridLayout
                {
                    MaximumRowsOrColumns = columns,
                    MinItemWidth = actualItemWidth,
                    MinItemHeight = actualItemHeight,
                    ItemsStretch = UniformGridLayoutItemsStretch.Uniform
                };
            }
        }
        finally
        {
            _isApplyingLayout = false;
        }
    }
}
