using Flurl;

namespace aniliberty.Api
{
    internal class Static
    {
        private const string STATIC_URL = @"https://anilibria.top";

        public static string ToFullUrl(string? staticUrl)
        {
            if (string.IsNullOrEmpty(staticUrl))
            {
                return "ms-appx:///Assets/Placeholders/PosterTransparent.png";
            }

            return new Url(STATIC_URL).AppendPathSegment(staticUrl);
        }
    }
}
