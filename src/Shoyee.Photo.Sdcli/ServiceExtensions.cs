using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Shoyee.Contracts.Options;

namespace Shoyee.Photo.Sdcli;

/// <summary>sdcli 供应商注册。</summary>
public static class ServiceExtensions
{
    /// <summary>注册 <see cref="IPhotoProvider"/> 的 sdcli 实现；配置取 <c>photo.providers.sdcli</c>。</summary>
    /// <param name="services">服务集合。</param>
    /// <param name="photo">图片配置（可空 = 全部默认）。</param>
    /// <param name="appDataRoot">应用数据根（找智能体头像）；空 = 自行按 <c>SHOYEE_HOME</c> 解析。</param>
    public static IServiceCollection AddShoyeeSdcliPhoto(
        this IServiceCollection services,
        PhotoOptions? photo = null,
        string? appDataRoot = null)
    {
        var options = photo?.GetProviderOptions<SdcliPhotoOptions>("sdcli") ?? new SdcliPhotoOptions();

        services.TryAddSingleton<IPhotoProvider>(sp => new SdcliPhotoProvider(
            options,
            sp.GetRequiredService<WorkspaceConfig>().Root,
            appDataRoot,
            sp.GetService<ILogger<SdcliPhotoProvider>>()));
        return services;
    }
}
