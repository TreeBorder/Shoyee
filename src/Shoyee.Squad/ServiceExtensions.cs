using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shoyee.Contracts.Abstractions;
using Shoyee.Contracts.Options;

namespace Shoyee.Squad;

/// <summary>Squad 看板注册（Daemon 组合根只在 <see cref="BoardOptions.IsEnabled"/> 为 true 时调用）。</summary>
public static class ServiceExtensions
{
    /// <summary>注册 <see cref="IBoardService"/> 的 Squad 实现与它用的命名 HttpClient。</summary>
    /// <param name="services">服务集合。</param>
    /// <param name="options">看板配置；必须已启用并填了 <c>url</c>。</param>
    public static IServiceCollection AddShoyeeSquadBoard(
        this IServiceCollection services,
        BoardOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.AddHttpClient(SquadBoardClient.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        services.TryAddSingleton<IBoardService>(sp => new SquadBoardClient(
            options,
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(SquadBoardClient.HttpClientName)));

        return services;
    }
}
