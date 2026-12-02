using Microsoft.AspNetCore.HttpOverrides;

namespace Fcg.Users.Api.Presentation;

/// <summary>
/// Redes cujos proxies são confiáveis para informar o IP do cliente (X-Forwarded-For).
/// Ex.: ForwardedHeaders__KnownNetworks__0=10.0.0.0/8 (rede de pods do cluster, onde roda o Kong).
/// </summary>
public sealed class ForwardedHeadersSettings
{
    public const string SectionName = "ForwardedHeaders";

    public string[] KnownNetworks { get; init; } = [];
}

/// <summary>
/// Atrás do API Gateway (Kong, ADR-0014 do fcg-orchestration), Connection.RemoteIpAddress é o IP do POD do Kong,
/// não o do cliente. Sem esta configuração, o rate limiting por IP (RateLimitingExtensions) coloca TODOS os clientes
/// na mesma partição: 20 logins/min para o sistema inteiro.
///
/// O Kong ACRESCENTA o IP real do cliente ao fim de X-Forwarded-For ("ip-forjado-pelo-cliente, ip-real").
/// ForwardLimit = 1 faz o middleware ler só a última entrada, a que o Kong escreveu. Por isso um cliente que envia
/// X-Forwarded-For: 1.2.3.4 não consegue fugir do limite.
///
/// O cabeçalho só é aceito quando a conexão vem de uma rede listada em KnownNetworks. Uma requisição direta,
/// de fora dessas redes, mantém o IP da conexão: ninguém "escolhe" o próprio IP só mandando um cabeçalho.
/// Sem nenhuma rede configurada, vale o padrão do ASP.NET Core, que confia apenas em loopback: seguro por padrão.
/// </summary>
public static class GatewayForwardedHeadersExtensions
{
    public static IServiceCollection AddGatewayForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(ForwardedHeadersSettings.SectionName).Get<ForwardedHeadersSettings>()
            ?? new ForwardedHeadersSettings();

        services.Configure<ForwardedHeadersOptions>(options => Configure(options, settings));
        return services;
    }

    /// <summary>Público para ser testado sem subir o host (ver ForwardedHeadersTests).</summary>
    public static void Configure(ForwardedHeadersOptions options, ForwardedHeadersSettings settings)
    {
        // Só o IP e o esquema. X-Forwarded-Host fica de fora: o discovery (/.well-known/openid-configuration)
        // monta o jwks_uri a partir do Host, e um Host vindo do cliente não deve entrar nele.
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;

        foreach (var cidr in settings.KnownNetworks)
        {
            // CIDR inválido derruba a aplicação na partida (fail fast): melhor que confiar em rede errada calado.
            if (!System.Net.IPNetwork.TryParse(cidr, out var network))
            {
                throw new InvalidOperationException($"ForwardedHeaders:KnownNetworks contém um CIDR inválido: '{cidr}'.");
            }

            options.KnownIPNetworks.Add(network);
        }
    }
}
