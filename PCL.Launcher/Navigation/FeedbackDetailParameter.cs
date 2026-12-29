// SPDX-License-Identifier: Apache-2.0

namespace PCL.Navigation;

public sealed record FeedbackDetailParameter(FeedbackItem Item, string? StatusKey)
{
    public Uri? GitHubUrl =>
        Uri.TryCreate(Item.Url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host == "github.com"
            ? uri
            : null;
}