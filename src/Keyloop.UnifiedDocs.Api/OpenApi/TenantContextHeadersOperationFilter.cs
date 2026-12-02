using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Keyloop.UnifiedDocs.Api.OpenApi;

internal sealed class TenantContextHeadersOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.ApiDescription.RelativePath != "api/v1/vehicles/{vin}/documents")
        {
            return;
        }

        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = "X-Tenant-Id",
            In = ParameterLocation.Header,
            Description = "Tenant scope. Optional in Development; required in other environments.",
            Required = false,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String }
        });
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = "X-Correlation-Id",
            In = ParameterLocation.Header,
            Description = "Optional request correlation ID; generated when omitted.",
            Required = false,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String }
        });
    }
}
