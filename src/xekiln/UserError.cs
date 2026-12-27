namespace XenonKiln;

/// <summary>A problem the user can act on. Printed without a stack trace.</summary>
public sealed class UserError(string message) : Exception(message);
