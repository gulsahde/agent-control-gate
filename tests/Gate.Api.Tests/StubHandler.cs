using System.Net;
using System.Text;

namespace Gate.Api.Tests;

/// <summary>Stands in for Odoo: answers each HTTP request with the next prepared response.</summary>
internal sealed class StubHandler(
    Func<string, HttpResponseMessage> respond,
    Action<HttpRequestMessage>? inspect = null) : HttpMessageHandler
{
    public static (StubHandler Handler, List<string> Requests) Answering(params string[] responses)
    {
        var queue = new Queue<string>(responses);
        var requests = new List<string>();
        var handler = new StubHandler(body =>
        {
            requests.Add(body);
            return Respond(HttpStatusCode.OK, queue.Dequeue());
        });
        return (handler, requests);
    }

    public static HttpResponseMessage Respond(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public HttpClient Client() => new(this) { BaseAddress = new Uri("http://odoo.test/json/2/") };

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Before the body is read: reading it would buffer it and set the length.
        inspect?.Invoke(request);
        return respond(await request.Content!.ReadAsStringAsync(cancellationToken));
    }
}
