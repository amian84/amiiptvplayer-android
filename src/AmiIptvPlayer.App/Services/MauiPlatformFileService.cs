namespace AmiIptvPlayer.App.Services;

// Compartir y elegir ficheros con el Share y el selector del
// sistema de MAUI, tal como lo hacían los ViewModels directos.
public sealed class MauiPlatformFileService : IPlatformFileService
{
    public Task ShareFileAsync(string title, string path) =>
        Share.Default.RequestAsync(new ShareFileRequest
        {
            Title = title,
            File = new ShareFile(path),
        });

    public async Task<Stream?> PickFileAsync(string title)
    {
        FileResult? picked = await FilePicker.Default.PickAsync(new PickOptions
        {
            PickerTitle = title,
        });
        return picked is null ? null : await picked.OpenReadAsync();
    }
}
