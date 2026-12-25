namespace QKeyhold.App.Cli;

/// <summary>What a command line asks for.</summary>
public enum CommandAction
{
    /// <summary>Open the main window.</summary>
    OpenWindow,

    /// <summary>Print the usage text and exit.</summary>
    ShowHelp,

    /// <summary>Print the version and exit.</summary>
    ShowVersion,

    /// <summary>Print the error and exit with a failure status.</summary>
    Fail,
}
