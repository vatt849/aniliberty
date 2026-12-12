using aniliberty.Api.Data.Releases;
using aniliberty.Helpers;
using aniliberty.Pages.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.WinUI.Collections;
using System;
using System.Threading.Tasks;

namespace aniliberty.Pages.Models;

public partial class CatalogViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isLoading; // для начальной загрузки (первая страница)

    [ObservableProperty]
    private bool _isLoadingMore; // для подгрузки следующих страниц

    private readonly CatalogSource _source;
    public IncrementalLoadingCollection<CatalogSource, ReleaseCatalog> Items { get; }

    public IRelayCommand<ReleaseCatalog> ItemSelectedCommand { get; }
    public IAsyncRelayCommand LoadMoreCommand { get; }

    // Команда для переключения layout (будет вызываться из View)
    public IRelayCommand<string> SwitchLayoutCommand { get; }

    public IRelayCommand<int> FavCommand { get; }

    public bool UserLoggedIn => AppSettings.IsSessionActive();

    public CatalogViewModel()
    {
        _source = new();
        Items = new(_source, 20);

        SwitchLayoutCommand = new RelayCommand<string>(OnSwitchLayout);
        ItemSelectedCommand = new RelayCommand<ReleaseCatalog>(OnItemSelected);
        LoadMoreCommand = new AsyncRelayCommand(LoadMoreAsync);

        FavCommand = new RelayCommand<int>(OnFav);

        _ = Items.RefreshAsync();
    }

    // Событие, которое будет подхватывать View для смены Layout
    public event EventHandler<LayoutKind>? LayoutChanged = null;
    private void OnSwitchLayout(string? layoutName)
    {
        var layout = layoutName == "List" ? LayoutKind.List : LayoutKind.Grid;
        LayoutChanged?.Invoke(this, layout);
    }

    private void OnItemSelected(ReleaseCatalog? item)
    {
        if (item is null) return;

        App.MainWindow.Navigate(typeof(ReleasePage), item.ID);
    }

    public async Task RefreshAsync()
    {
        IsLoading = true;
        try
        {
            _source.Reset();
            await Items.RefreshAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    // Метод для подгрузки следующей страницы (вызывается автоматически при прокрутке)
    private async Task LoadMoreAsync()
    {
        // Проверяем, есть ли ещё данные (HasMoreItems доступен только для чтения)
        // и не идёт ли уже загрузка
        if (Items.HasMoreItems && !Items.IsLoading && !IsLoadingMore)
        {
            IsLoadingMore = true;
            try
            {
                await Items.LoadMoreItemsAsync(0);
            }
            finally
            {
                IsLoadingMore = false;
            }
        }
    }

    private void OnFav(int id)
    {
        // Логика добавления/удаления из избранного
        Debugger.WriteLine($"fav clicked for ID {id}");
    }
}
