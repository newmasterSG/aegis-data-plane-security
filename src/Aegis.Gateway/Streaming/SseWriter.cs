using System.Text;
using System.Text.Json;
using Aegis.Contracts.Models.Chat;
using Aegis.Gateway.OpenAi;

namespace Aegis.Gateway.Streaming;

/// <summary>
/// Writes a finished, inspected answer as an OpenAI-compatible SSE stream (<c>chat.completion.chunk</c> events,
/// then <c>[DONE]</c>), so streaming clients work unchanged.
/// </summary>
/// <remarks>
/// Response inspection needs the whole answer before anything reaches the caller: a secret or PII value split
/// across two tokens could otherwise slip out before it is recognisable. So the gateway buffers, inspects, and only
/// then streams the vetted text. Time-to-first-token therefore equals full generation time; meanwhile
/// <see cref="SseKeepAlive"/> keeps the connection from looking idle.
/// </remarks>
public static class SseWriter
{
    private const int ChunkChars = 64;
    private static readonly byte[] Done = "data: [DONE]\n\n"u8.ToArray();

    public static async Task WriteAsync(Stream body, string id, long created, ChatResponse response, CancellationToken cancellationToken)
    {
        var content = response.Message.Content;

        await WriteChunkAsync(body, Chunk(new DeltaDto("assistant", string.Empty), null), cancellationToken).ConfigureAwait(false);

        var position = 0;
        while (position < content.Length)
        {
            var length = Math.Min(ChunkChars, content.Length - position);
            if (position + length < content.Length && char.IsHighSurrogate(content[position + length - 1]))
            {
                length--; // never split a surrogate pair (emoji)
            }

            await WriteChunkAsync(body, Chunk(new DeltaDto(null, content.Substring(position, length)), null), cancellationToken)
                .ConfigureAwait(false);
            position += length;
        }

        await WriteChunkAsync(body, Chunk(new DeltaDto(null, null), response.FinishReason ?? "stop"), cancellationToken)
            .ConfigureAwait(false);

        if (response.Usage is not null)
        {
            await WriteChunkAsync(body, new ChatCompletionChunkDto(id, "chat.completion.chunk", created, response.Model, [],
                OpenAiMapper.ToUsage(response.Usage)), cancellationToken).ConfigureAwait(false);
        }

        await body.WriteAsync(Done, cancellationToken).ConfigureAwait(false);
        await body.FlushAsync(cancellationToken).ConfigureAwait(false);

        ChatCompletionChunkDto Chunk(DeltaDto delta, string? finishReason) =>
            new(id, "chat.completion.chunk", created, response.Model, [new ChunkChoiceDto(0, delta, finishReason)], null);
    }

    /// <summary>
    /// An OpenAI-style mid-stream error (<c>data: {"error":{...}}</c>), without <c>[DONE]</c>: the stream did not
    /// complete. Carries the same envelope a non-streaming caller would get, never model text.
    /// </summary>
    public static async Task WriteErrorAsync(Stream body, ErrorEnvelopeDto error, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(error, GatewayJsonContext.Default.ErrorEnvelopeDto);
        await body.WriteAsync(Encoding.UTF8.GetBytes($"data: {json}\n\n"), cancellationToken).ConfigureAwait(false);
        await body.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteChunkAsync(Stream body, ChatCompletionChunkDto chunk, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(chunk, GatewayJsonContext.Default.ChatCompletionChunkDto);
        await body.WriteAsync(Encoding.UTF8.GetBytes($"data: {json}\n\n"), cancellationToken).ConfigureAwait(false);
        await body.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}
