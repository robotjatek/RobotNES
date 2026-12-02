namespace NESCore.SaveState;

/// <summary>Raised when a save-state file cannot be parsed (magic mismatch, truncation, etc).</summary>
public class SaveStateCorruptedException : Exception
{
    public SaveStateCorruptedException(string message) : base(message) { }
    public SaveStateCorruptedException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Raised when the file was written by a newer format version than this build understands.</summary>
public class SaveStateVersionException(string message) : Exception(message);

/// <summary>Raised when a save state belongs to a different ROM than the currently loaded one.</summary>
public class SaveStateRomMismatchException(string message) : Exception(message);
