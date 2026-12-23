using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shoyee.Contracts.Options;
using Shoyee.Ocr;

namespace Shoyee.Ocr.DeepSeek;

/// <summary>DeepSeek OCR 注册（Daemon 组合根按 <see cref="OcrOptions.Provider"/> 选择）。</summary>
public static class ServiceExtensions
{
    /// <summary>注册 <see cref="IOcrProvider"/> 的 DeepSeek 实现；配置取 <c>ocr.providers.deepseek</c>。</summary>
    /// <param name="services">服务集合。</param>
    /// <param name="ocr">OCR 配置（可空 = 全部默认）。</param>
    public static IServiceCollection AddShoyeeOcrDeepSeek(this IServiceCollection services, OcrOptions? ocr = null)
    {
        var options = ocr?.GetProviderOptions<DeepSeekOcrOptions>("deepseek") ?? new DeepSeekOcrOptions();
        services.TryAddSingleton<IOcrProvider>(sp =>
            new DeepSeekOcrProvider(
                options ?? new DeepSeekOcrOptions(),
                sp.GetRequiredService<WorkspaceConfig>().Models));
        return services;
    }
}
