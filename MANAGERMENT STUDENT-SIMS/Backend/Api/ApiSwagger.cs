using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace MANAGERMENT_STUDENT_SIMS.Api;

/// <summary>Swagger document for /api/v1 only (MVC pages are not part of the API), with a Bearer "Authorize" button.</summary>
public static class ApiSwagger
{
    public static void Configure(SwaggerGenOptions options)
    {
        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "SIMS API",
            Version = "v1",
            Description = "REST API for SIMS. Sign in with POST /api/v1/auth/login, then click Authorize and paste the token."
        });
        options.DocInclusionPredicate((_, description) => description.RelativePath?.StartsWith("api/", StringComparison.OrdinalIgnoreCase) == true);
        options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Name = "Authorization",
            Description = "JWT from POST /api/v1/auth/login"
        });
        options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("Bearer", document)] = []
        });
        options.CustomSchemaIds(type => type.FullName?.Replace("MANAGERMENT_STUDENT_SIMS.", string.Empty).Replace('+', '.'));
    }
}
