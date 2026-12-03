#if NETSTANDARD2_0
namespace System.Runtime.CompilerServices
{
    /// <summary>
    /// Enables C# 9+ record and init-only setter compilation on netstandard2.0.
    /// </summary>
    internal static class IsExternalInit
    {
    }
}
#endif
