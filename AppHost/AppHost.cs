using Bit.AppHost.Configuration;
using Bit.AppHost.Resources;
using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile(Path.Combine(builder.AppHostDirectory, "appsettings.local.json"), optional: true);
var devTools = builder.AddResourceGroup("dev-tools");
var supportingServices = builder.AddResourceGroup("supporting-services");
var databaseMigrations = builder.AddResourceGroup("database-migrations");
var server = builder.AddResourceGroup("server");
var databaseGroup = builder.AddResourceGroup("databases");
var clients = builder.AddResourceGroup("clients");
var secretsSetup = builder.ConfigureSecrets().WithParentRelationship(devTools);
var databases = builder.ConfigureDatabases(databaseGroup);
builder.ConfigureDatabaseMigrations(databases, secretsSetup, databaseMigrations);
var azurite = builder.ConfigureAzurite(devTools).WithParentRelationship(supportingServices);
var mail = builder.ConfigureMailCatcher().WithParentRelationship(supportingServices);
builder.ConfigureRedis().WithParentRelationship(supportingServices);
builder.ConfigureIdp().WithParentRelationship(supportingServices);
var services = builder.ConfigureMonolithServices(databases, secretsSetup, mail, azurite, server);
builder.ConfigureSeeder().WithParentRelationship(devTools);
builder.ConfigureSeederApi(secretsSetup).WithParentRelationship(devTools);

builder.ConfigureClients(services[MonolithService.Api], clients);
builder.ConfigureKeyConnector(services[MonolithService.Identity])?.WithParentRelationship(server);
builder.WarnWhenConfiguredPathsMissing();

#if ENABLE_NGROK_COMMUNITY_PLUGIN
builder.ConfigureNgrok((services[MonolithService.Billing], MonolithServiceResources.HttpEndpointName));
#endif

builder.Build().Run();
