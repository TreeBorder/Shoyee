using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI;
using Shoyee.Contracts.Options;

namespace Shoyee.Agent.Models;

/// <summary>
/// 模型客户端工厂：三档（主 / 小 / 视觉）都走 OpenAI 兼容端点，不引任何厂商专用 provider 包。
///
/// API key 只从环境变量读（<see cref="ModelEndpoint.ApiKeyEnv"/> 存变量名），不存在配置文件里。
/// 配了 <see cref="ModelProfiles.Fallbacks"/> 时，每档都是一条「主端点 → 备用端点」的链：
/// 主端点失败（网络 / 5xx / 超时）立刻换下一个，不等 SDK 自己重试。
/// 每次调用都新建客户端；生命周期跟着持有它的运行时组件走。
/// </summary>
public sealed class ModelClientFactory
{
    private readonly ModelProfiles _profiles;
    private readonly Func<string, string?> _readEnvironment;
    private readonly ILogger<FallbackChatClient> _logger;

    /// <summary>从工作区配置创建。</summary>
    /// <param name="config">工作区配置。</param>
    /// <param name="logger">故障转移日志（可空 = 不记）。</param>
    public ModelClientFactory(WorkspaceConfig config, ILogger<FallbackChatClient>? logger = null)
        : this(config.Models, null, logger)
    {
    }

    /// <summary>从模型档位创建。</summary>
    /// <param name="profiles">模型档位。</param>
    /// <param name="readEnvironment">环境变量读取（测试可注入；默认 <see cref="Environment.GetEnvironmentVariable(string)"/>）。</param>
    /// <param name="logger">故障转移日志（可空 = 不记）。</param>
    public ModelClientFactory(
        ModelProfiles profiles,
        Func<string, string?>? readEnvironment = null,
        ILogger<FallbackChatClient>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        _profiles = profiles;
        _readEnvironment = readEnvironment ?? Environment.GetEnvironmentVariable;
        _logger = logger ?? NullLogger<FallbackChatClient>.Instance;
    }

    /// <summary>主模型（对话）。</summary>
    public IChatClient CreateMain() => CreateChain(_profiles.Main);

    /// <summary>小模型（摘要/标题/压缩/智能审批）。</summary>
    public IChatClient CreateSmall() => CreateChain(_profiles.Small);

    /// <summary>视觉模型；没配置时返回 null（不启用图片分析）。</summary>
    public IChatClient? CreateVision() => _profiles.Vision is null ? null : CreateChain(_profiles.Vision);

    /// <summary>按端点创建客户端。</summary>
    /// <param name="endpoint">端点配置。</param>
    public IChatClient Create(ModelEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        if (!Uri.TryCreate(endpoint.BaseUrl, UriKind.Absolute, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException($"模型端点 BaseUrl 不是合法的 http(s) 地址：{endpoint.BaseUrl}", nameof(endpoint));
        }

        var apiKey = _readEnvironment(endpoint.ApiKeyEnv);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(
                $"环境变量 {endpoint.ApiKeyEnv} 未设置或为空：模型 {endpoint.ModelId} 无法鉴权。"
                + "把密钥放进启动环境（或工作区 .env），配置文件里只写变量名。");
        }

        var options = new OpenAIClientOptions { Endpoint = baseUri };
        if (endpoint.TimeoutSeconds is > 0 and var seconds)
        {
            options.NetworkTimeout = TimeSpan.FromSeconds(seconds);
        }

        // 有备用端点就别让 SDK 自己慢慢重试——快速失败才能及时切换。
        if (_profiles.Fallbacks is { Count: > 0 })
        {
            options.RetryPolicy = new ClientRetryPolicy(maxRetries: 0);
        }

        return new OpenAIClient(new ApiKeyCredential(apiKey), options)
            .GetChatClient(endpoint.ModelId)
            .AsIChatClient();
    }

    private IChatClient CreateChain(ModelEndpoint primary)
    {
        var clients = new List<IChatClient> { Create(primary) };
        if (_profiles.Fallbacks is { Count: > 0 } fallbacks)
        {
            clients.AddRange(fallbacks.Select(Create));
        }

        return clients.Count == 1 ? clients[0] : new FallbackChatClient(clients, _logger);
    }
}
