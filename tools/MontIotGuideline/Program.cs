// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

// Generates _docker/gaeco/mont-iot.guideline (SchemaVersion 3.0) with the classification mont:IotDataPoint.
// Usage: MontIotGuideline [mont-iot.properties.json] [out.guideline]
// Identifiers are fixed so a re-generated file upserts the same guideline in the GuidelineService.
// Pattern: BACtwin tools/MontBactwinGuideline.
using System.Text.Json;
using Guideline.Model.Enums;
using Guideline.Model.Model;
using GuidelineModelIO;

var sourcePath = args.Length > 0 ? args[0] : Path.Combine("..", "..", "ontology", "mont-iot.properties.json");
var output = args.Length > 1 ? args[1] : Path.Combine("..", "..", "_docker", "gaeco", "mont-iot.guideline");

using var source = JsonDocument.Parse(File.ReadAllText(sourcePath));
var root = source.RootElement;
var cls = root.GetProperty("classification");

var guideline = new Guideline.Model.Model.Guideline
{
    SchemaVersion = Guideline.Model.Model.Guideline.CurrentSchemaVersion,
    Identifier = "a7a324da-52b0-4ee8-b338-68948fb7ab8d",
    ID = "a510c158-c514-4689-b2a1-d432160b0fbc",
    Name = "mont - IoT extension",
    Description = "IoT data points received via MQTT Sparkplug B (IoT-MQTT app, UC-12): link, description and last value.",
    Version = "1.0",
};
guideline.ComplexData.Identifier = StableGuid("complexdata");
guideline.ComplexData.ID = StableGuid("complexdata-id");
guideline.Domain.Identifier = "a90a4e50-bdec-4622-a1c0-76c368368e3f";
guideline.Domain.ID = guideline.Domain.Identifier;
guideline.Domain.Name = "mont IoT";
guideline.Domain.Version = "1.0";

var propertySet = new PropertySet
{
    Identifier = "4d5684ed-4e82-459b-8043-4e178a674906",
    ID = "4d5684ed-4e82-459b-8043-4e178a674906",
    Name = "IoT",
};
guideline.Domain.PropertySets.Add(propertySet);

var classification = new Classification
{
    Identifier = cls.GetProperty("iri").GetString()!,
    ID = cls.GetProperty("iri").GetString()!,
    Code = cls.GetProperty("code").GetString()!,
    Name = cls.GetProperty("name").GetString()!,
    Definition = "Data point of an IoT device (Sparkplug B metric), CRMdig D1 Digital Object, subclass of mont:DigitalResource.",
    Description = "One measured quantity of a sensor or gateway, linked to a sensor, space, storey or building via mont:isAbout. Holds the description and the last value; the history stays in the IoT-MQTT app.",
    Version = "1.0",
};
// Parent stays empty: a parent can only be referenced inside the same guideline file;
// mont:DigitalResource lives in the core model mont. The subclass edge is in mont-iot.ttl.

var sort = 0;
foreach (var p in root.GetProperty("properties").EnumerateArray())
{
    var id = p.GetProperty("iri").GetString()!;
    var name = p.GetProperty("name").GetString()!;
    var description = p.GetProperty("description").GetString()!;

    Property property;
    PropertyAssignment assignment;
    if (p.GetProperty("type").GetString() == "enum")
    {
        // One item whose Values map the stored value to its label (BACtwin stumbling block 8).
        var enumProperty = new PropertyEnum { StorageType = StorageType.String };
        var item = new PropertyEnumItem { ID = StableGuid($"enum|{id}"), Name = name };
        foreach (var it in p.GetProperty("items").EnumerateArray())
            item.Values[it.GetProperty("name").GetString()!] = it.GetProperty("label").GetString()!;
        enumProperty.Enums.Add(item);
        property = enumProperty;
        assignment = new PropertyEnumAssignment { Property = enumProperty, FreeTextEnabled = false };
    }
    else
    {
        var stringProperty = new PropertySimple { StorageType = StorageType.String };
        property = stringProperty;
        assignment = new PropertySimpleAssignment { Property = stringProperty };
    }

    property.Identifier = id;
    property.ID = id;
    property.Code = name;
    property.Name = name;
    property.Description = description;
    property.Definition = description;
    assignment.ID = StableGuid("assignment|" + id);
    guideline.Domain.Properties.Add(property);

    classification.ClassificationProperties.Add(new ClassificationProperty
    {
        // Same identifier as the property: graph events key node properties by it.
        Identifier = id,
        ID = id,
        IsRequired = p.GetProperty("required").GetBoolean(),
        PropertyAssignment = assignment,
        PropertySet = propertySet,
        SortNumber = sort++,
    });
}
guideline.Domain.Classifications.Add(classification);

var readerWriter = new GuidelineReaderWriter();
readerWriter.GuidelineWrite(guideline, output);

// Round trip: the reader the services use must accept the result.
var check = readerWriter.GuidelineRead(output);
var c = check.Domain.Classifications.Single();
Console.WriteLine($"Wrote {Path.GetFullPath(output)}: SchemaVersion {check.SchemaVersion}, {c.Identifier}, {c.ClassificationProperties.Count} properties");
foreach (var cp in c.ClassificationProperties)
{
    var prop = cp.PropertyAssignment.Property;
    var detail = prop is PropertyEnum pe ? $"enum {pe.Enums.Sum(e => e.Values.Count)}" : prop.StorageType.ToString();
    Console.WriteLine($"  {cp.Identifier,-65} {detail}{(cp.IsRequired ? ", required" : "")}");
}
return 0;

// Deterministic GUID (MD5 of a name) so that every run writes the same file.
static string StableGuid(string name) =>
    new Guid(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes("mont-iot|" + name))).ToString();
