using CasCap.Client.Constants;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CasCap.Filters;

/// <summary>Resolves agent action arguments after authentication, authorisation and model binding.</summary>
internal sealed class AgentNameFilter(AgentPublicNames names) : IAsyncActionFilter
{
    /// <inheritdoc/>
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var arguments = context.ActionArguments;
        arguments.TryGetValue(AdministrationRoutes.AgentNameParameter, out var value);
        if (value is string || context.Controller is Controllers.AgentDiscoveryController
            || context.Controller is Controllers.AdministrationController
                && context.ActionDescriptor.RouteValues["action"] == "GetAgents")
        {
            if (await names.HasCollisionAsync(context.HttpContext.RequestAborted))
            {
                context.Result = new ConflictObjectResult(new ProblemDetails { Status = 409, Title = "Public agent name already in use." });
                return;
            }
            if (value is string name)
                arguments[AdministrationRoutes.AgentNameParameter] = names.Storage(name);
        }
        await next();
    }
}
