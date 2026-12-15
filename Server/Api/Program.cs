// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.IotMqtt.Api.Extensions;
using Gaeco.IotMqtt.Api.Hubs;
using Gaeco.IotMqtt.Api.Messaging;
using Gaeco.IotMqtt.Api.Mqtt;
using Gaeco.IotMqtt.Api.Options;
using Gaeco.IotMqtt.Api.Services;
using Gaeco.IotMqtt.Domain.Graph;
using Gaeco.IotMqtt.Domain.Repositories;
using Gaeco.IotMqtt.Infrastructure;
using Gaeco.IotMqtt.Infrastructure.Repositories;
using Gaeco.IotMqtt.Sparkplug;
using FastEndpoints;
using FastEndpoints.Swagger;
using Gaeco.Access.Projection;
using Gaeco.Graph.Projection;
using Gaeco.UseCase.Projection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, logger) => logger
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}"));

builder.Services.AddOptions<PostgresOptions>().Bind(builder.Configuration.GetSection(PostgresOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
// The service's own Keycloak client: the Kafka login and the audience of the user tokens it accepts.
var testing = builder.Environment.IsEnvironment("Testing");
var clientId = testing ? builder.Configuration[AppClient.IdKey] ?? "app-iot-mqtt" : AppClient.Id(builder.Configuration);
var clientSecret = testing ? builder.Configuration[AppClient.SecretKey] : AppClient.Secret(builder.Configuration);

builder.Services.AddOptions<KeycloakOptions>().Bind(builder.Configuration.GetSection(KeycloakOptions.SectionName))
    .Configure(o => o.ClientId = clientId).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<KafkaOptions>().Bind(builder.Configuration.GetSection(KafkaOptions.SectionName))
    .Configure(o =>
    {
        o.ClientId = clientId;
        o.ClientSecret = clientSecret;
    })
    .ValidateDataAnnotations().ValidateOnStart();
var kafka = builder.Configuration.GetSection(KafkaOptions.SectionName).Get<KafkaOptions>() ?? new KafkaOptions();
kafka.ClientId = clientId;
kafka.ClientSecret = clientSecret;
builder.Services.AddOptions<MqttOptions>().Bind(builder.Configuration.GetSection(MqttOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<LastValueThrottleOptions>().Bind(builder.Configuration.GetSection(LastValueThrottleOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<HistoryOptions>().Bind(builder.Configuration.GetSection(HistoryOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();

var vocabulary = new GraphVocabulary();
builder.Configuration.GetSection(GraphVocabulary.SectionName).Bind(vocabulary);
builder.Services.AddSingleton(vocabulary);

// The use cases assigned to the app in PlatformConfig, as the graph projection reads them.
builder.Services.AddSingleton<IAssignedUseCases, AssignedUseCases>();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddPostgres();
builder.Services.AddScoped<IProjectionRepository, ProjectionRepository>();
builder.Services.AddScoped<IDataPointRepository, DataPointRepository>();
builder.Services.AddScoped<IMeasurementRepository, MeasurementRepository>();

builder.Services.AddSingleton<IGraphWriter, GraphWriter>();
builder.Services.AddSingleton<GraphSync>();
builder.Services.AddSingleton<DataPointLock>();
builder.Services.AddSingleton<HostStatus>();
// The payload convention of the host application (UC-12 BR-08): Sparkplug B.
builder.Services.AddSingleton<ISparkplugDecoder, SparkplugBCodec>();
builder.Services.AddScoped<DataPointService>();
builder.Services.AddScoped<ViewService>();
builder.Services.AddScoped<UseCaseCatalog>();

// The names of the use cases (Gaeco.UseCase.Projection) and the graph of the assigned ones (Gaeco.Graph.Projection),
// both in the app database.
builder.Services.AddUseCaseProjection<IotMqttDbContext>(o =>
{
    o.ConsumerGroup = kafka.IdFor("usecase");
    o.BootstrapServers = kafka.Address;
    o.ConfigureKafka = kafka.ApplyLogin;
});
builder.Services.AddGraphProjection<IotMqttDbContext>(o =>
{
    o.ConsumerGroup = kafka.IdFor("graph");
    o.BootstrapServers = kafka.Address;
    o.ConfigureKafka = kafka.ApplyLogin;
});
builder.Services.AddGraphProjectionHandler<GraphCaughtUp>();
builder.Services.AddHostedService<GraphSyncService>();

// The rights of the user groups (Gaeco.Access.Projection): an assignment needs the user's right, not only the app's;
// a data point is written only with what its use case may write.
builder.Services.AddAccessProjection<IotMqttDbContext>(o =>
{
    o.ConsumerGroup = kafka.IdFor("access");
    o.BootstrapServers = kafka.Address;
    o.ConfigureKafka = kafka.ApplyLogin;
});
builder.Services.AddAccessProjectionHandler<AccessRightsChanged>();
builder.Services.AddScoped<AssignPermission>();
builder.Services.AddScoped<IDataPointRights, DataPointRights>();

if (builder.Configuration.GetValue("Mqtt:Enabled", true))
    builder.Services.AddHostedService<SparkplugHostService>();
builder.Services.AddHostedService<HistoryRetentionService>();

builder.Services.AddSignalR();
builder.Services.AddSingleton<ConsumptionProgress>();
builder.Services.AddHostedService<ProgressBroadcastWorker>();

builder.Services.AddFastEndpoints();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
if (builder.Environment.IsDevelopment())
    builder.Services.SwaggerDocument(o =>
    {
        o.ShortSchemaNames = true;
        o.DocumentSettings = s => s.Title = "IoT-MQTT Service";
    });

builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));
builder.Services.AddKeycloakAuthentication(builder.Environment);
builder.Services.AddHealthChecks();

var app = builder.Build();

var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedProto };
forwarded.KnownIPNetworks.Clear();
forwarded.KnownProxies.Clear();
app.UseForwardedHeaders(forwarded);

app.UseSerilogRequestLogging();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

var requireAuthentication = app.Services.GetRequiredService<IOptions<KeycloakOptions>>().Value.RequireAuthentication;
app.UseFastEndpoints(c =>
{
    c.Endpoints.RoutePrefix = "api";
    c.Endpoints.ShortNames = true;
    c.Errors.UseProblemDetails();
    c.Serializer.Options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
    c.Endpoints.Configurator = ep =>
    {
        if (!requireAuthentication)
            ep.AllowAnonymous();
    };
});

if (app.Environment.IsDevelopment())
    app.UseSwaggerGen();

app.MapHealthChecks("/health").AllowAnonymous();
// Anonymous by design, see ProgressHub.
app.MapHub<ProgressHub>("/hubs/progress");

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<IotMqttDbContext>();
    if (app.Environment.IsEnvironment("Testing"))
        await db.Database.EnsureCreatedAsync();
    else
        await db.Database.MigrateAsync();
}

await app.RunAsync();

public partial class Program;
