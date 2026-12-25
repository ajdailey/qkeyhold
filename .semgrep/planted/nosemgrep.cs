class Hidden
{
    // The scan must find this in spite of the comment on it.
    string File => Path.GetTempFileName(); // nosemgrep
}
