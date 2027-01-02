using OpsPilot.AI.Knowledge;
using OpsPilot.AI.Providers;
using OpsPilot.API.ExceptionHandling;
using OpsPilot.API.Observability;
using OpsPilot.Infrastructure.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddOpsPilotAI(builder.Configuration);
builder.Services.AddOpsPilotKnowledgeProcessing(builder.Configuration);
builder.Services.AddOpsPilotInfrastructure(builder.Configuration);
builder.Services.AddExceptionHandler<
    GlobalExceptionHandler>();

builder.Services.AddProblemDetails();

builder.Services.AddOpsPilotObservability(
    builder.Configuration);

var app = builder.Build();

app.UseExceptionHandler();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.Run();
