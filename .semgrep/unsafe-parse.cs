class Parsers
{
    void Hits(string path, string name)
    {
        // ruleid: unsafe-parse
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse };
        // ruleid: unsafe-parse
        var document = XDocument.Load(path);
        // ruleid: unsafe-parse
        var old = new XmlDocument();
        // ruleid: unsafe-parse
        settings.TypeNameHandling = TypeNameHandling.All;
        // ruleid: unsafe-parse
        var type = Type.GetType(name);
        // ruleid: unsafe-parse
        var plugin = Assembly.LoadFrom(path);
    }

    void Allowed(Stream stream)
    {
        // ok: unsafe-parse
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit };
        // ok: unsafe-parse
        using var reader = XmlReader.Create(stream, settings);
        // ok: unsafe-parse
        var host = JsonSerializer.Deserialize(stream, HostJson.Default.Host);
        // ok: unsafe-parse
        var name = typeof(Parsers).Assembly;
    }
}
