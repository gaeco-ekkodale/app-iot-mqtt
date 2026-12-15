// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.IotMqtt.Domain.Graph;

/// <summary>
/// The classifications and relations of the building graph the app needs: which nodes a data point may be
/// about (the range of <c>mont:isAbout</c> in mont-iot.ttl) and how a building, its storeys, spaces and
/// sensors hang together (for "all data points below this space/building" and the location chain).
/// Bound from the <c>Graph</c> configuration section.
/// </summary>
public sealed class GraphVocabulary
{
    public const string SectionName = "Graph";

    public const string Ifc = "https://identifier.buildingsmart.org/uri/buildingsmart/ifc/4.3/class/";

    /// <summary>Portfolio buildings (IBPDI, use case 1-Portfolio).</summary>
    public List<string> PortfolioBuildingClasses { get; set; } = ["https://ibpdi.org/ontology/2.0/Building"];

    public string IfcBuildingClass { get; set; } = Ifc + "IfcBuilding";

    public string StoreyClass { get; set; } = Ifc + "IfcBuildingStorey";

    public string SpaceClass { get; set; } = Ifc + "IfcSpace";

    /// <summary>IfcSensor; its predefined types (<c>IfcSensorCO2SENSOR</c>, ...) are separate classes with this prefix.</summary>
    public string SensorClass { get; set; } = Ifc + "IfcSensor";

    /// <summary>IfcRelAggregates: project -> site -> building -> storey -> space.</summary>
    public string AggregatesRelation { get; set; } = "https://gaeco.ekkodale.com/ontology/aggregates";

    /// <summary>IfcRelContainedInSpatialStructure: building/storey/space -> element (the sensor).</summary>
    public string ContainsElementRelation { get; set; } = "https://gaeco.ekkodale.com/ontology/containsElement";

    /// <summary>Portfolio building -> the IfcBuildings of its models (gaeco links ontology).</summary>
    public List<string> BuildingToModelRelations { get; set; } =
    [
        "http://gaeco.example.org/links#BuildingHasIfcBuilding",
    ];

    /// <summary>The relations a node's children are reached by (downwards, subject -> object).</summary>
    public IReadOnlyList<string> DownwardRelations => [AggregatesRelation, ContainsElementRelation, .. BuildingToModelRelations];

    /// <summary>The kind of target a classification is, or null when a data point may not be about it.</summary>
    public TargetKind? KindOf(string? classification)
    {
        if (string.IsNullOrEmpty(classification))
            return null;
        if (IsClassOrPredefinedType(classification, SensorClass))
            return TargetKind.Sensor;
        if (IsClassOrPredefinedType(classification, SpaceClass))
            return TargetKind.Space;
        if (IsClassOrPredefinedType(classification, StoreyClass))
            return TargetKind.Storey;
        if (IsClassOrPredefinedType(classification, IfcBuildingClass))
            return TargetKind.Building;
        if (PortfolioBuildingClasses.Contains(classification))
            return TargetKind.PortfolioBuilding;
        return null;
    }

    /// <summary>
    /// The class itself or one of its predefined types, which the IFC guideline models as classes named
    /// class + upper-case type (<c>IfcSensorCO2SENSOR</c>). Other classes sharing the prefix are not
    /// (<c>IfcSpaceHeater</c>, <c>IfcBuildingStorey</c>, <c>IfcBuildingElementProxy</c>).
    /// </summary>
    public static bool IsClassOrPredefinedType(string classification, string @class)
    {
        if (!classification.StartsWith(@class, StringComparison.Ordinal))
            return false;
        var rest = classification.AsSpan(@class.Length);
        foreach (var c in rest)
        {
            if (!(char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_'))
                return false;
        }

        return true;
    }

    /// <summary>Whether a data point may be linked to a node of this class (UC-12 BR-05).</summary>
    public bool IsTarget(string? classification) => KindOf(classification) is not null;
}

/// <summary>What a data point is about.</summary>
public enum TargetKind
{
    Sensor,
    Space,
    Storey,
    Building,
    PortfolioBuilding,
}
