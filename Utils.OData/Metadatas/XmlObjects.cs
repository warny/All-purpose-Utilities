using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Serialization;
using System.Diagnostics;

namespace Utils.OData.Metadatas;

[XmlRoot(ElementName = "Edmx", Namespace = "http://docs.oasis-open.org/odata/ns/edmx")]
public class Edmx
{
    [XmlElement("DataServices", Namespace = "http://docs.oasis-open.org/odata/ns/edmx")]
    public DataServices[] DataServices { get; set; } = null!;
}

public class DataServices
{
    [XmlElement("Schema", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public Schema[] Schemas { get; set; } = null!;
}

public class Schema
{
    [XmlElement("EntityType", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public EntityType[] EntityTypes { get; set; } = null!;

    [XmlElement("Annotations", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public AnnotationsSet[] AnnotationsSets { get; set; } = null!;
}

[DebuggerDisplay("EntityType : {Name}")]
public class EntityType
{
    [XmlAttribute("Name", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public string Name { get; set; } = null!;

    [XmlElement("Key", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public Key Key { get; set; } = null!;

    [XmlElement("Property", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public Property[] Properties { get; set; } = null!;

}
public class Key
{
    [XmlElement("PropertyRef", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public PropertyRef[] PropertyRefs { get; set; } = null!;
}

[DebuggerDisplay("Key : {Name}")]
public class PropertyRef
{
    [XmlAttribute("Name", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public string Name { get; set; } = null!;
}

[DebuggerDisplay("Keys : {Name} {Type} {MaxLength}")]
public class Property
{
    [XmlAttribute("Name", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public string Name { get; set; } = null!;

    [XmlAttribute("Type", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public string Type { get; set; } = null!;

    [XmlAttribute("MaxLength", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public int MaxLength { get; set; }

    // Item 52/54: EDM Nullable facet — absent means nullable=true per OData spec.
    [XmlAttribute("Nullable", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public string? NullableFacet { get; set; }

    /// <summary>
    /// Returns <see langword="true"/> when the property allows null values.
    /// Defaults to <see langword="true"/> when the EDM <c>Nullable</c> facet is absent,
    /// as required by the OData specification.
    /// </summary>
    [XmlIgnore]
    public bool IsNullable => !string.Equals(NullableFacet, "false", StringComparison.OrdinalIgnoreCase);

    [XmlElement("Annotation", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public Annotation[] Annotations { get; set; } = null!;
}

public class AnnotationsSet
{
    [XmlElement("Annotation", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public Annotation[] Annotations { get; set; } = null!;
}

[DebuggerDisplay("Keys : {Term} {String} {Bool}")]
public class Annotation
{
    [XmlAttribute("Term", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public string Term { get; set; } = null!;

    [XmlAttribute("String", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public string String { get; set; } = null!;

    [XmlAttribute("Bool", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public bool Bool { get; set; }

    [XmlElement("EnumMember", Namespace = "http://docs.oasis-open.org/odata/ns/edm")]
    public EnumMember[] EnumMembers { get; set; } = null!;
}

[DebuggerDisplay("EnumMember : {Value}")]
public class EnumMember
{
    [XmlText]
    public string Value { get; set; } = null!;
}

