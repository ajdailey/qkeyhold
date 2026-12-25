// ruleid: suppression-reason
#pragma warning disable CA5394
#pragma warning restore CA5394

// ok: suppression-reason
#pragma warning disable CA5394 // The seed repeats a test; nothing here is a secret.
#pragma warning restore CA5394

// ruleid: suppression-reason
#pragma warning disable
#pragma warning restore

// ruleid: suppression-reason
[SuppressMessage("Security", "CA5394")]
class One { }

// ok: suppression-reason
[SuppressMessage("Security", "CA5394", Justification = "The seed repeats a test.")]
class Two { }

// ruleid: suppression-reason
[assembly: SuppressMessage("Security", "CA5394", Justification = "Everywhere.")]

// ruleid: suppression-reason
var one = Path.GetTempFileName(); // nosemgrep: shared-temp
