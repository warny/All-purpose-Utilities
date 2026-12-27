using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Utils.Reflection;

namespace Utils.Net.DNS;

/// <summary>
/// Provides reflection-based helper methods for discovering fields and properties within
/// <see cref="DNSElement"/>-derived classes that are annotated with <see cref="DNSFieldAttribute"/>.
/// </summary>
internal static class DNSPacketHelpers
{
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<(DNSFieldAttribute Attribute, MemberInfo Member)>>
        _fieldCache = new();

    /// <summary>Accessors of the members read or written by reflection: building one compiles its getter and its setter.</summary>
    private static readonly ConcurrentDictionary<MemberInfo, PropertyOrFieldInfo> _accessors = new();

    /// <summary>
    /// Gets the accessor of a field or of a property.
    /// </summary>
    /// <param name="member">The field or the property.</param>
    /// <returns>The accessor, shared by every caller.</returns>
    /// <exception cref="NotSupportedException">Thrown when <paramref name="member"/> is neither a field nor a property.</exception>
    public static PropertyOrFieldInfo GetAccessor(MemberInfo member)
        => _accessors.GetOrAdd(member, static m => new PropertyOrFieldInfo(m));

    /// <summary>
    /// Retrieves all public or non-public instance fields and properties from the specified <paramref name="type"/>
    /// that have a <see cref="DNSFieldAttribute"/> applied, along with the corresponding attribute data.
    /// Results are cached per type: the member list of a DNS element type never changes at runtime.
    /// </summary>
    /// <param name="type">A <see cref="Type"/> that must derive from <see cref="DNSElement"/>.</param>
    /// <returns>
    /// A cached sequence of tuples, where each tuple contains the <see cref="DNSFieldAttribute"/> and a
    /// <see cref="MemberInfo"/> object representing the annotated field or property.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="type"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when the specified <paramref name="type"/> does not derive from <see cref="DNSElement"/>.
    /// </exception>
    public static IReadOnlyList<(DNSFieldAttribute Attribute, MemberInfo Member)> GetDNSFields(Type type)
    {
        if (type is null)
            throw new ArgumentNullException(nameof(type));

        if (!typeof(DNSElement).IsAssignableFrom(type))
            throw new ArgumentException($"{type.FullName} is not a DNSElement", nameof(type));

        return _fieldCache.GetOrAdd(type, static t =>
            t.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
             .Where(m => m is PropertyInfo || m is FieldInfo)
             .Select(m => (attribute: m.GetCustomAttribute<DNSFieldAttribute>(), member: m))
             .Where(x => x.attribute is not null)
             .Select(x => (x.attribute!, x.member))
             .ToList()
        );
    }
}
