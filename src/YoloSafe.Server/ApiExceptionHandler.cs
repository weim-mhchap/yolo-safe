using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;

namespace YoloSafe.Server;

public sealed class ApiExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title) = exception switch
        {
            ArgumentException => (StatusCodes.Status400BadRequest, "请求参数无效"),
            KeyNotFoundException => (StatusCodes.Status404NotFound, "资源不存在"),
            InvalidOperationException => (StatusCodes.Status409Conflict, "当前操作与系统状态冲突"),
            SqliteException { SqliteErrorCode: 19 } => (StatusCodes.Status409Conflict, "数据仍被其他记录使用"),
            _ => (StatusCodes.Status500InternalServerError, "服务器处理请求失败")
        };
        if (status >= 500) logger.LogError(exception, "Unhandled API exception.");
        else logger.LogInformation(exception, "API request rejected with status {StatusCode}.", status);
        context.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = title,
                Detail = status < 500 ? exception.Message : "请查看服务日志并稍后重试。"
            }
        });
    }
}
