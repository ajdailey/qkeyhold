using Avalonia.Platform.Storage;

namespace QKeyhold.Ui.Tests;

/// <summary>A window to choose a file that answers at once and records what it was asked.</summary>
internal sealed class FakeStorage : IStorageProvider
{
    /// <summary>What the user chooses, or null for Cancel.</summary>
    internal Uri? Answer { get; set; }

    internal bool Throws { get; set; }

    internal List<FilePickerOpenOptions> Asked { get; } = [];

    /// <summary>Runs when the window opens.</summary>
    internal Action Opens { get; set; } = () => { };

    public bool CanOpen => true;

    public bool CanSave => false;

    public bool CanPickFolder => false;

    public Task<IReadOnlyList<IStorageFile>> OpenFilePickerAsync(FilePickerOpenOptions options)
    {
        Asked.Add(options);
        Opens();
#pragma warning disable CA2000 // The caller disposes it, and it holds nothing.
        return Throws
            ? throw new InvalidOperationException("mock failure")
            : Task.FromResult<IReadOnlyList<IStorageFile>>(
                Answer is null ? [] : [new Chosen(Answer)]
            );
#pragma warning restore CA2000
    }

    public async Task<OpenFilePickerResult> OpenFilePickerWithResultAsync(
        FilePickerOpenOptions options
    ) => new() { Files = await OpenFilePickerAsync(options) };

    public Task<IStorageFile?> SaveFilePickerAsync(FilePickerSaveOptions options) =>
        throw new NotSupportedException();

    public Task<SaveFilePickerResult> SaveFilePickerWithResultAsync(
        FilePickerSaveOptions options
    ) => throw new NotSupportedException();

    public Task<IReadOnlyList<IStorageFolder>> OpenFolderPickerAsync(
        FolderPickerOpenOptions options
    ) => throw new NotSupportedException();

    public Task<IStorageBookmarkFile?> OpenFileBookmarkAsync(string bookmark) =>
        throw new NotSupportedException();

    public Task<IStorageBookmarkFolder?> OpenFolderBookmarkAsync(string bookmark) =>
        throw new NotSupportedException();

    public Task<IStorageFile?> TryGetFileFromPathAsync(Uri filePath) =>
        throw new NotSupportedException();

    public Task<IStorageFolder?> TryGetFolderFromPathAsync(Uri folderPath) =>
        throw new NotSupportedException();

    public Task<IStorageFolder?> TryGetWellKnownFolderAsync(WellKnownFolder wellKnownFolder) =>
        throw new NotSupportedException();

    /// <summary>A file the user chose. The program uses only its path.</summary>
    private sealed class Chosen(Uri place) : IStorageFile
    {
        public string Name => place.Segments[^1];

        public Uri Path => place;

        public bool CanBookmark => false;

        public void Dispose() { }

        public Task<Stream> OpenReadAsync() => throw new NotSupportedException();

        public Task<Stream> OpenWriteAsync() => throw new NotSupportedException();

        public Task<StorageItemProperties> GetBasicPropertiesAsync() =>
            throw new NotSupportedException();

        public Task<string?> SaveBookmarkAsync() => throw new NotSupportedException();

        public Task<IStorageFolder?> GetParentAsync() => throw new NotSupportedException();

        public Task DeleteAsync() => throw new NotSupportedException();

        public Task<IStorageItem?> MoveAsync(IStorageFolder destination) =>
            throw new NotSupportedException();
    }
}
