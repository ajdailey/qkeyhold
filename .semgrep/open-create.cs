class Creations
{
    void Hits(string path)
    {
        // ruleid: open-create
        var options = new FileStreamOptions { Mode = FileMode.Create };
        // ruleid: open-create
        new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        // ruleid: open-create
        new FileStream(path, new FileStreamOptions { Mode = FileMode.Append, BufferSize = 0 });
    }

    void Allowed(string path)
    {
        // ok: open-create
        os.OpenOwnerOnly(path, new FileStreamOptions { Mode = FileMode.CreateNew });
        // ok: open-create
        new FileStream(path, FileMode.Open, FileAccess.Read);
    }
}
