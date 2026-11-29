using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using static Wavee.ReleaseNotes;

namespace Wavee.ReleaseTool;

/// <summary>
/// <c>validate --media-base &lt;url&gt;</c>: every highlight's media must be on the media origin with these bytes, or be staged for upload
/// (the file is in the notes folder, which <see cref="ReleaseNotesValidation.ValidateMedia"/> already requires, and its key is free). The
/// origin's keys are immutable (a year of cache, <c>ops/media/README.md</c>), so a key that already holds OTHER bytes is an error here,
/// before anything is packed: the file needs a new name. HEAD only, with a query that the CDN does not have cached; the bytes are compared
/// through the ETag R2 answers (the object's MD5), else the length.
/// </summary>
static class MediaOriginCheck
{
    public static async Task RunAsync(ReleaseNotesDocument doc, string notesDir, string mediaBase, List<string> errors, List<string> warnings, CancellationToken ct)
    {
        string root = mediaBase.EndsWith('/') ? mediaBase : mediaBase + "/";
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.TryParseAdd("Wavee.ReleaseTool");
        int present = 0, staged = 0;
        string probe = Guid.NewGuid().ToString("N");
        foreach (var (src, _) in ReleaseNotesValidation.MediaEntries(doc))
        {
            string full = Path.Combine(notesDir, src);
            if (!File.Exists(full)) continue;   // ValidateMedia reports it
            string key = ReleaseNotesValidation.MediaOriginKey(doc.Version, src);
            HttpResponseMessage response;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Head, root + key + "?check=" + probe);
                response = await http.SendAsync(request, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                warnings.Add($"media origin: {key} could not be checked ({ex.Message}); the media step checks it after the upload");
                continue;
            }
            using (response)
            {
                if (response.StatusCode == HttpStatusCode.NotFound) { staged++; continue; }
                if (!response.IsSuccessStatusCode)
                {
                    warnings.Add($"media origin: {key} answered {(int)response.StatusCode}; the media step checks it after the upload");
                    continue;
                }
                long size = new FileInfo(full).Length;
                string? etag = response.Headers.ETag?.Tag?.Trim('"');
                bool same;
                if (etag is { Length: 32 } && !response.Headers.ETag!.IsWeak)
                {
                    using var fs = File.OpenRead(full);
                    same = string.Equals(etag, Convert.ToHexStringLower(MD5.HashData(fs)), StringComparison.OrdinalIgnoreCase);
                }
                else same = response.Content.Headers.ContentLength == size;
                if (same) present++;
                else errors.Add($"media origin: {key} already holds other bytes. Keys there are immutable (cached for a year): give {src} a new name");
            }
        }
        Console.WriteLine($"    media origin {root}: {present} already published, {staged} to upload (ops/media/Publish-WaveeMedia.ps1 -Area notes)");
    }
}
