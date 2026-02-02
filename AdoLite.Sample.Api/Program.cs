using AdoLite.Core.Base;
using AdoLite.Core.Enums;
using AdoLite.Extension;
using AdoLite.Core.Interfaces;
using Microsoft.Extensions.Configuration;

var builder = WebApplication.CreateBuilder(args);

// Logging
builder.Logging.ClearProviders();
builder.Logging.AddConsole();

// Read connection strings with env override
string GetConn(string key, string envVar)
{
    var env = Environment.GetEnvironmentVariable(envVar);
    if (!string.IsNullOrWhiteSpace(env)) return env;
    return builder.Configuration.GetConnectionString(key) ?? string.Empty;
}

ResiliencyOptions GetResiliency(string key)
{
    var opts = builder.Configuration.GetSection($"Resiliency:{key}").Get<ResiliencyOptions>();
    return opts ?? new ResiliencyOptions();
}

var settings = new DatabaseSettings();
settings.Connections["SqlServer"] = new DatabaseConfig
{
    Provider = DatabaseProvider.SqlServer,
    ConnectionString = GetConn("SqlServer", "ADOLITE_SQLSERVER_CONNECTION"),
    Resiliency = GetResiliency("SqlServer")
};
settings.Connections["Postgres"] = new DatabaseConfig
{
    Provider = DatabaseProvider.PostgreSQL,
    ConnectionString = GetConn("Postgres", "ADOLITE_POSTGRES_CONNECTION"),
    Resiliency = GetResiliency("Postgres")
};
settings.Connections["MySql"] = new DatabaseConfig
{
    Provider = DatabaseProvider.MySQL,
    ConnectionString = GetConn("MySql", "ADOLITE_MYSQL_CONNECTION"),
    Resiliency = GetResiliency("MySql")
};

builder.Services.AddAdoLiteDataContexts(settings);
builder.Services.AddSingleton(settings);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapGet("/", () => Results.Ok("AdoLite Sample API"));

app.MapGet("/api/dbinfo", (IDataContextFactory factory) =>
{
    using var sql = factory.Create("SqlServer");
    using var pg = factory.Create("Postgres");
    using var my = factory.Create("MySql");

    var sqlCount = SafeCount(() => sql.GetCount("SELECT COUNT(*) FROM Customers"));
    var pgCount = SafeCount(() => pg.GetCount("SELECT 0")); // replace with real table
    var myCount = SafeCount(() => my.GetCount("SELECT 0")); // replace with real table

    return Results.Ok(new
    {
        SqlServerCount = sqlCount,
        PostgresCount = pgCount,
        MySqlCount = myCount
    });
});

app.Run();

static int SafeCount(Func<int> func)
{
    try { return func(); }
    catch { return -1; }
}
