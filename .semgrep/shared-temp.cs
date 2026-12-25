class Temporaries
{
    void Hits()
    {
        // ruleid: shared-temp
        var one = Path.GetTempFileName();
        // ruleid: shared-temp
        var two = Path.Combine(Path.GetTempPath(), "a");
        // ruleid: shared-temp
        var three = "/tmp/qkeyhold.log";
    }

    void Allowed()
    {
        // ok: shared-temp
        var one = Directory.CreateTempSubdirectory("qkeyhold-test-");
        // ok: shared-temp
        var two = "/etc/tmp/a";
    }
}
