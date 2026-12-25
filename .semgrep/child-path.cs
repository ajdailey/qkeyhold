class Paths
{
    const string FileName = "settings.conf";

    void Hits(string folder, string name)
    {
        // ruleid: child-path
        var one = Path.Combine(folder, name);
        // ruleid: child-path
        var two = Path.Join(folder, "in", entry.Name);
        // ruleid: child-path
        var three = Path.Combine(folder, $"log-{name}.txt");
        // ruleid: child-path
        File.OpenRead($"{folder}/{name}");
        // ruleid: child-path
        new FileStream(folder + "/" + name, options);
    }

    void Allowed(string folder, string name)
    {
        // ok: child-path
        var one = Path.Combine(folder, "logs", "a.log");
        // ok: child-path
        var two = Path.Combine(folder, FileName);
        // ok: child-path
        var three = Path.Combine(folder, Settings.FileName);
        // ok: child-path
        var four = SafePath.Child(folder, name);
        // ok: child-path
        File.OpenRead(four);
    }
}
