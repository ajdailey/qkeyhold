using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Storage;

namespace QKeyhold.App.Controller;

/// <summary>What the main window needs to open databases.</summary>
/// <param name="View">Shows them.</param>
/// <param name="Services">Read and keep them.</param>
/// <param name="Places">Turns their places into text and back.</param>
/// <param name="Clock">Tells the time.</param>
public sealed record DatabaseDesk(
    IDatabasesView View,
    DatabaseServices Services,
    IDatabasePlaces Places,
    TimeProvider Clock
);
