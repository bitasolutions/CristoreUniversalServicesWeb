namespace CristoreServicesManagement.Api.Documentation;

public static class SwaggerConfiguration
{
    public static IServiceCollection AddApiDocumentation(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options => options.SwaggerDoc("v1", new()
        {
            Title = "Cristore Services Management API", Version = "v1",
            Description = "Sign in with /api/auth/login to use protected operations. Swagger sends the CSRF header automatically. Cookie sessions and server permissions apply."
        }));
        return services;
    }

    public static void UseApiDocumentation(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment()) return;
        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "Cristore API v1");
            options.DocumentTitle = "Cristore API — Swagger";
            options.UseRequestInterceptor("""
                function(request) {
                    request.credentials = 'same-origin';
                    if (!['GET', 'HEAD', 'OPTIONS'].includes((request.method || 'GET').toUpperCase())) {
                        return fetch('/api/auth/csrf', { credentials: 'same-origin' })
                            .then(function(response) {
                                if (!response.ok) throw new Error('Unable to obtain a CSRF token.');
                                return response.json();
                            })
                            .then(function(csrf) {
                                request.headers['X-CSRF-TOKEN'] = csrf.token;
                                return request;
                            });
                    }
                    return request;
                }
                """);
        });
    }
}
