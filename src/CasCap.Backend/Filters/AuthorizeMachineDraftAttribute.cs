using CasCap.AgentRuntime.Contracts.V1;
using CasCap.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CasCap.Filters;

/// <summary>Requires an opted-in publisher in addition to the experiment endpoints' activation policy.</summary>
internal sealed class AuthorizeMachineDraftAttribute() : TypeFilterAttribute(typeof(Filter))
{
    private sealed class Filter(
        IOptions<EvaluationComparisonOptions> comparison,
        IOptions<TenantAuthenticationConfig> authentication,
        IAuthorizationService authorization) : IAsyncActionFilter
    {
        /// <inheritdoc/>
        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var draft = context.ActionArguments.Values.Any(value => value is
                ExperimentRequest { Factor.Kind: ExperimentFactor.Instructions } or
                RunExperimentRequest { Request.Factor.Kind: ExperimentFactor.Instructions });
            if (draft && (!comparison.Value.AllowMachineDraftInstructions || !authentication.Value.Enabled
                || !(await authorization.AuthorizeAsync(context.HttpContext.User, AgentRuntimePolicies.DefinitionPublish)).Succeeded))
            {
                context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
                return;
            }
            await next();
        }
    }
}
