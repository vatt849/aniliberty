using aniliberty.Api.Data.Genres;
using CommunityToolkit.WinUI.Controls;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace aniliberty.Api.Data.Releases
{
    public class ReleaseCatalog : Release
    {
        [JsonPropertyName("genres")]
        public List<Genre> Genres { get; set; }

        [JsonPropertyName("episodes_total")]
        public int? EpisodesTotal { get; set; }

        public ObservableCollection<MetadataItem> ListMetadata
        {
            get
            {
                var _labels = new ObservableCollection<MetadataItem>();

                if (Year > 0)
                    _labels.Add(new() { Label = Year.ToString() });

                string typeMetaString = $"{Type.Description}";
                if (EpisodesTotal > 0)
                    typeMetaString += $" ({EpisodesTotal} эп.)";
                if (AverageDurationOfEpisode > 0)
                    typeMetaString += $", {AverageDurationOfEpisode} мин";

                _labels.Add(new() { Label = typeMetaString });

                if (IsOngoing)
                    _labels.Add(new() { Label = "В работе" });
                else
                    _labels.Add(new() { Label = "Завершён" });

                return _labels;
            }
        }

    }
}
