class Catches
{
    void Hits()
    {
        try { Run(); }
        // ruleid: silent-catch
        catch { }
        try { Run(); }
        // ruleid: silent-catch
        catch (IOException) { }
        try { Run(); }
        // ruleid: silent-catch
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        try { Run(); }
        // ruleid: silent-catch
        catch (Exception e) when (Is(e, typeof(IOException)))
        {
            continue;
        }
    }

    void Allowed()
    {
        // ok: silent-catch
        try
        {
            Run();
        }
        catch (IOException e)
        {
            log.LogWarning(e, "Run failed");
        }
        // ok: silent-catch
        try
        {
            Run();
        }
        catch
        {
            throw;
        }
        try
        {
            Run();
        }
        // ok: silent-catch
        catch (IOException)
        {
            // The file is only a cache.
        }
        try
        {
            Run();
        }
        // ok: silent-catch
        catch (IOException e)
        {
            return Failure(e);
        }
    }
}
