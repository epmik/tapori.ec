using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Tapori.Domain;

namespace Tapori.Services;

public sealed class ProblemFilter(IModelMetadataProvider metadata) : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not RuleViolation error)
            return;

        context.Result = new ViewResult
        {
            ViewName = "~/Views/Shared/Problem.cshtml",
            StatusCode = error.Message == "denied" ? 403 : 409,
            ViewData = new ViewDataDictionary<string>(metadata, context.ModelState) { Model = error.Message }
        };
        context.ExceptionHandled = true;
    }
}
