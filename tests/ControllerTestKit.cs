using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.ScrunchSync.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Tests;

/// <summary>
/// What the controller tests share: the plugin with a given configuration, a signed-in caller,
/// and a fake Seerr/Radarr that records every call. Test classes that install the plugin share
/// <see cref="Plugin.Instance"/>, so they are in the "Plugin.Instance" collection and don't run
/// at the same time.
/// </summary>
internal static class ControllerTestKit
{
    /// <summary>
    /// Makes <paramref name="config"/> the plugin's configuration (<see cref="Plugin.Instance"/>).
    /// </summary>
    /// <param name="config">The configuration.</param>
    /// <param name="root">A temporary folder for the plugin's paths.</param>
    public static void InstallPlugin(PluginConfiguration config, string root)
    {
        var paths = Stub.Create<IApplicationPaths>((m, _) => m.ReturnType == typeof(string) ? root : null);
        var xml = Stub.Create<IXmlSerializer>((m, _) => m.Name.StartsWith("Deserialize", StringComparison.Ordinal) ? config : null);
        _ = new Plugin(paths, xml);
    }

    /// <summary>
    /// The Jellyfin session of the given user.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="admin">Whether they are an administrator.</param>
    /// <returns>The session, as the controllers read it.</returns>
    public static IAuthorizationContext Caller(Guid userId, bool admin)
    {
        var user = new User("profile1", "Default", "Default") { Id = userId };
        if (admin)
        {
            user.SetPermission(PermissionKind.IsAdministrator, true);
        }

        return new FakeAuth(new AuthorizationInfo { User = user });
    }

    /// <summary>
    /// Gives a controller an empty request, as ASP.NET would.
    /// </summary>
    /// <typeparam name="T">The controller.</typeparam>
    /// <param name="controller">The controller.</param>
    /// <returns>The same controller.</returns>
    public static T WithRequest<T>(this T controller)
        where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        return controller;
    }

    private sealed class FakeAuth : IAuthorizationContext
    {
        private readonly AuthorizationInfo _caller;

        public FakeAuth(AuthorizationInfo caller) => _caller = caller;

        public Task<AuthorizationInfo> GetAuthorizationInfo(HttpContext requestContext) => Task.FromResult(_caller);

        public Task<AuthorizationInfo> GetAuthorizationInfo(HttpRequest requestContext) => Task.FromResult(_caller);
    }
}

/// <summary>
/// A fake Seerr, Radarr and Sonarr: answers by method and address, records every call.
/// Anything not set up answers 404.
/// </summary>
internal sealed class FakeServers : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _answers = new();

    public List<string> Calls { get; } = new();

    public string? LastBody { get; private set; }

    /// <summary>Gets every X-Api-Key value sent, in order.</summary>
    public List<string> SentKeys { get; } = new();

    public void Answer(string method, string url, HttpStatusCode status, string body) =>
        _answers[method + " " + url] = () => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public void Answer(string method, string url, Func<HttpResponseMessage> answer) => _answers[method + " " + url] = answer;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var key = request.Method.Method + " " + request.RequestUri;
        Calls.Add(key);
        if (request.Headers.TryGetValues("X-Api-Key", out var keys))
        {
            SentKeys.AddRange(keys);
        }

        if (request.Content != null)
        {
            LastBody = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }

        return _answers.TryGetValue(key, out var answer)
            ? answer()
            : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent(string.Empty) };
    }
}

/// <summary>
/// An interface whose every member answers through one function: enough of Jellyfin's
/// large server interfaces for a controller test.
/// </summary>
public class Stub : DispatchProxy
{
    private Func<MethodInfo, object?[]?, object?> _answer = (_, _) => null;

    public static T Create<T>(Func<MethodInfo, object?[]?, object?> answer)
        where T : class
    {
        var proxy = Create<T, Stub>();
        ((Stub)(object)proxy)._answer = answer;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var value = _answer(targetMethod!, args);
        var type = targetMethod!.ReturnType;
        return value ?? (type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null);
    }
}
