class Starts
{
    void Hits(string text)
    {
        // ruleid: process-shell
        Process.Start("tool", text);
        // ruleid: process-shell
        Process.Start(new ProcessStartInfo("/bin/sh", ["-c", text]));
        // ruleid: process-shell
        Process.Start(new ProcessStartInfo("cmd.exe") { RedirectStandardError = true });
        // ruleid: process-shell
        Process.Start(new ProcessStartInfo("tool", $"-f {text}"));
        // ruleid: process-shell
        var start = new ProcessStartInfo("tool") { UseShellExecute = true };
        // ruleid: process-shell
        start.UseShellExecute = true;
        // ruleid: process-shell
        start.Arguments = text;
    }

    void Allowed(string text)
    {
        // ok: process-shell
        var start = new ProcessStartInfo("tool", ["-f", text]) { UseShellExecute = false };
        // ok: process-shell
        start.ArgumentList.Add(text);
        // ok: process-shell
        Process.Start(start);
    }
}
