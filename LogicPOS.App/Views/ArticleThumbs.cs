using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using LogicPOS.Core;
using LogicPOS.Core.FrontOffice;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.App.Views;

/// <summary>Small article images beside a line or a suggestion. Each image is read once.</summary>
internal sealed class ArticleThumbs
{
    private readonly Dictionary<Guid, Bitmap?> _bitmaps = new();
    private readonly Dictionary<Guid, Task<Bitmap?>> _loads = new();

    public Border Create(Guid articleId)
    {
        var image = new Image
        {
            Classes = { "bo_listing_thumb" },
            Width = 30,
            Height = 30,
            Stretch = Stretch.Uniform
        };
        var frame = new Border
        {
            Classes = { "bo_listing_thumb_frame" },
            Child = image,
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        // Already read: shown at once, so a list drawn again does not blink
        if (_bitmaps.TryGetValue(articleId, out var bitmap))
        {
            image.Source = bitmap;
        }
        else
        {
            Bind(frame, image, articleId);
        }

        return frame;
    }

    public Task<Bitmap?> LoadAsync(IPosCatalogService service, Guid articleId, CancellationToken token)
    {
        if (_bitmaps.TryGetValue(articleId, out var cached))
        {
            return Task.FromResult(cached);
        }

        if (_loads.TryGetValue(articleId, out var pending))
        {
            return pending.WaitAsync(token);
        }

        var load = ReadAsync(service, articleId);
        if (load.IsCompleted == false)
        {
            _loads[articleId] = load;
        }

        return load.WaitAsync(token);
    }

    private void Bind(Border frame, Image image, Guid articleId)
    {
        if (articleId == Guid.Empty || AppComposition.Services?.GetService<IPosCatalogService>() is not { } service)
        {
            return;
        }

        var tokenSource = new CancellationTokenSource();
        frame.DetachedFromVisualTree += (_, _) => tokenSource.Cancel();
        _ = ShowAsync();

        async Task ShowAsync()
        {
            try
            {
                var bitmap = await LoadAsync(service, articleId, tokenSource.Token);
                if (bitmap is null || tokenSource.IsCancellationRequested)
                {
                    return;
                }

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (tokenSource.IsCancellationRequested == false)
                    {
                        image.Source = bitmap;
                    }
                });
            }
            catch (Exception)
            {
                // Keep the empty thumb when the article has no image.
            }
        }
    }

    private async Task<Bitmap?> ReadAsync(IPosCatalogService service, Guid articleId)
    {
        try
        {
            var data = await service.GetButtonImageAsync(ButtonImageKind.Article, articleId, CancellationToken.None);
            Bitmap? bitmap = null;
            if (string.IsNullOrWhiteSpace(data) == false)
            {
                bitmap = await Task.Run(() => PosWindow.DecodeBitmapOffUi(data));
            }

            _bitmaps[articleId] = bitmap;
            return bitmap;
        }
        finally
        {
            _loads.Remove(articleId);
        }
    }
}
