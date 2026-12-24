#if !NET9_0_OR_GREATER
namespace System.Runtime.CompilerServices;

/// <summary>
/// The attribute .NET 9 declares, for the older target frameworks: the compiler (C# 13 and later) recognizes it by its name, in this
/// assembly and in those that reference it.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor | AttributeTargets.Property, Inherited = false)]
internal sealed class OverloadResolutionPriorityAttribute : Attribute
{
    /// <summary>Initializes the attribute.</summary>
    /// <param name="priority">The priority of the overload; the greatest is preferred, <c>0</c> is the default.</param>
    public OverloadResolutionPriorityAttribute(int priority)
    {
        Priority = priority;
    }

    /// <summary>Gets the priority of the overload.</summary>
    public int Priority { get; }
}
#endif
