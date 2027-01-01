using Microsoft.Extensions.Logging;
using QKeyhold.App;
using QKeyhold.App.Controller;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;
using QKeyhold.Crypto;
using QKeyhold.Kdbx;
using QKeyhold.Kdbx.Merging;

namespace QKeyhold.Launcher;

/// <summary>Connects engine and store to the view of the databases. It opens nothing itself.</summary>
internal static class Databases
{
    /// <summary>Makes what <see cref="MainController"/> needs to open databases.</summary>
    /// <param name="view">Shows them.</param>
    /// <param name="clipboard">Takes copied values.</param>
    /// <param name="watch">Follows the session of the user.</param>
    /// <param name="services">The shared services.</param>
    internal static DatabaseDesk Compose(
        IDatabasesView view,
        ISecretClipboard clipboard,
        IDesktopWatch watch,
        AppServices services
    )
    {
        var argon2 = new Argon2();
        var ciphers = new StreamCiphers();
        var store = new LocalStore(
            new DatabaseBackups(
                BackupSettings.Default(services.Location),
                services.Os,
                services.Logs.CreateLogger<DatabaseBackups>()
            ),
            services.Os,
            services.Logs.CreateLogger<LocalStore>()
        );
        var engine = new DatabaseServices(
            new KdbxReader(argon2, ciphers),
            new KdbxWriter(argon2, ciphers),
            store
        )
        {
            Recovery = new RecoveryFolder(
                RecoverySettings.Default(services.Location),
                services.Os,
                services.Logs.CreateLogger<RecoveryFolder>()
            ),
            Merger = new KdbxMerger(),
        };
        return new DatabaseDesk(view, engine, store, services.Os.Clock, clipboard, watch);
    }
}
