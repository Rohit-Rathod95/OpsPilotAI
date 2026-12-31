using OpsPilot.DemoService.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

// Shared operational state
builder.Services.AddSingleton<OperationalLogStore>();
builder.Services.AddSingleton<ServiceState>();

var app = builder.Build();

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Initialize state and record the startup event.
_ = app.Services.GetRequiredService<ServiceState>();

app.MapControllers();

app.Run();