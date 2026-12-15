namespace Graduation.Web;

public static class Program
{
    public static Task Main(string[] args) => Build(WebApplication.CreateBuilder(args)).RunAsync();

    public static WebApplication Build(WebApplicationBuilder builder)
    {
        builder.Services.AddControllersWithViews();

        var app = builder.Build();
        app.UseExceptionHandler(error => error.Run(context =>
            context.Response.WriteAsync("暂时无法处理请求，请稍后重试。")));
        app.UseHttpsRedirection();
        app.UseStatusCodePages("text/plain; charset=utf-8", "请求未完成，请刷新页面后重试。");
        app.UseStaticFiles();
        app.MapGet("/", () => Results.Redirect("/login"));
        app.MapControllers();
        return app;
    }
}
