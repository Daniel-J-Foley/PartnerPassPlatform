using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using PartnerPassPlatform.Api;
using PartnerPassPlatform.Core;
using PartnerPassPlatform.Infrastructure;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
    context.ProblemDetails.Extensions["correlationId"] = context.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler(options => { });
builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)
    .ConfigureApiBehaviorOptions(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var problem = new ValidationProblemDetails(context.ModelState)
        {
            Status = StatusCodes.Status400BadRequest,
            Instance = context.HttpContext.Request.Path
        };
        problem.Extensions["correlationId"] = context.HttpContext.TraceIdentifier;
        return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    };
});
builder.Services.AddOpenApi();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentPartner, CurrentPartner>();
builder.Services.AddScoped<MemberService>();
builder.Services.AddScoped<PassService>();
builder.Services.AddSingleton<IUniqueViolationDetector, SqlServerUniqueViolationDetector>();
builder.Services.AddScoped<IMemberRepository, MemberRepository>();
builder.Services.AddScoped<IPassRepository, PassRepository>();
builder.Services.AddDbContext<PartnerDbContext>(options => options.UseSqlServer(
    builder.Configuration.GetConnectionString("PartnerDatabase")
        ?? throw new InvalidOperationException("ConnectionStrings:PartnerDatabase must be configured.")));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.Authority = builder.Configuration["Authentication:Authority"]
        ?? throw new InvalidOperationException("Authentication:Authority must be configured.");
    options.Audience = builder.Configuration["Authentication:Audience"]
        ?? throw new InvalidOperationException("Authentication:Audience must be configured.");
    options.MapInboundClaims = false;
    options.RequireHttpsMetadata = true;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        RoleClaimType = "roles"
    };
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = context =>
        {
            var principal = context.Principal;
            var azp = principal?.FindAll("azp").ToArray();
            var version = principal?.FindAll("ver").ToArray();
            var identityType = principal?.FindAll("idtyp").ToArray();
            if (azp is not { Length: 1 } || !Guid.TryParse(azp[0].Value, out var partnerId) ||
                partnerId == Guid.Empty || version is not { Length: 1 } || version[0].Value != "2.0" ||
                principal!.HasClaim(c => c.Type == "scp") ||
                identityType is { Length: > 0 } && (identityType.Length != 1 || identityType[0].Value != "app"))
                context.Fail("A valid v2 application identity is required.");
            return Task.CompletedTask;
        }
    };
});

builder.Services.AddAuthorization(options =>
    options.AddPolicy("MemberAccess", policy => policy.RequireAuthenticatedUser().RequireRole("Members.Access")));

builder.Services.AddAuthorization(options =>
    options.AddPolicy("PassAccess", policy => policy.RequireAuthenticatedUser().RequireRole("Passes.Access")));


var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
    app.MapOpenApi();
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();

public partial class Program;
