using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace MacDock
{
    static class IslandWeather
    {
        static string CachePath { get { return Path.Combine(Program.DataDir, "clima.txt"); } }

        [DataContract]
        sealed class Cities
        {
            [DataMember(Name = "results")] public Location[] Results { get; set; }
        }

        [DataContract]
        sealed class Location
        {
            [DataMember(Name = "latitude", IsRequired = true)] public double Latitude { get; set; }
            [DataMember(Name = "longitude", IsRequired = true)] public double Longitude { get; set; }
        }

        [DataContract]
        sealed class Forecast
        {
            [DataMember(Name = "current")] public Weather Current { get; set; }
        }

        [DataContract]
        sealed class Weather
        {
            [DataMember(Name = "temperature_2m", IsRequired = true)] public double Temperature { get; set; }
            [DataMember(Name = "weather_code", IsRequired = true)] public int Code { get; set; }
        }

        internal static bool TryLoad(string city, out int temperature, out int code)
        {
            temperature = 0;
            code = 0;
            city = (city ?? "").Trim();
            if (city.Length == 0) return false;
            long stamp;
            string cachedCity;
            int cachedTemp, cachedCode;
            long now = DateTime.UtcNow.Ticks;
            if (ReadCache(out cachedCity, out cachedTemp, out cachedCode, out stamp) &&
                string.Equals(cachedCity, city, StringComparison.OrdinalIgnoreCase) &&
                stamp <= now && stamp > now - TimeSpan.TicksPerMinute * 30)
            {
                temperature = cachedTemp;
                code = cachedCode;
                return true;
            }
            var watch = Stopwatch.StartNew();
            var cities = Get<Cities>("https://geocoding-api.open-meteo.com/v1/search?name=" +
                Uri.EscapeDataString(city) + "&count=1&language=es&format=json", watch);
            if (cities == null || cities.Results == null || cities.Results.Length == 0) return false;
            var loc = cities.Results[0];
            if (loc == null || !(Math.Abs(loc.Latitude) <= 90 && Math.Abs(loc.Longitude) <= 180)) return false;
            var forecast = Get<Forecast>("https://api.open-meteo.com/v1/forecast?latitude=" +
                loc.Latitude.ToString("0.####", CultureInfo.InvariantCulture) + "&longitude=" +
                loc.Longitude.ToString("0.####", CultureInfo.InvariantCulture) +
                "&current=temperature_2m,weather_code", watch);
            var weather = forecast == null ? null : forecast.Current;
            if (weather == null || !(Math.Abs(weather.Temperature) <= 100) || weather.Code < 0 || weather.Code > 99) return false;
            temperature = (int)Math.Round(weather.Temperature);
            code = weather.Code;
            WriteCache(city, temperature, code);
            return true;
        }

        static T Get<T>(string url, Stopwatch watch) where T : class
        {
            int remaining = 3500 - (int)watch.ElapsedMilliseconds;
            if (remaining <= 0) return null;
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Timeout = remaining;
            request.ReadWriteTimeout = remaining;
            request.KeepAlive = false;
            request.AllowAutoRedirect = false;
            using (var deadline = new System.Threading.Timer(_ => request.Abort(), null, remaining, -1))
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var body = new MemoryStream())
            {
                if (response.StatusCode != HttpStatusCode.OK) return null;
                byte[] buffer = new byte[4096];
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (body.Length + read > 32768 || watch.ElapsedMilliseconds >= 3500) return null;
                    body.Write(buffer, 0, read);
                }
                body.Position = 0;
                return watch.ElapsedMilliseconds < 3500 ? (T)new DataContractJsonSerializer(typeof(T)).ReadObject(body) : null;
            }
        }

        static bool ReadCache(out string city, out int temperature, out int code, out long stamp)
        {
            city = null;
            temperature = code = 0;
            stamp = 0;
            try
            {
                var file = new FileInfo(CachePath);
                if (!file.Exists || file.Length > 512) return false;
                var parts = File.ReadAllText(file.FullName).Split('|');
                if (parts.Length != 4) return false;
                if (!long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out stamp)) return false;
                city = parts[1];
                return int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out temperature) &&
                    int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out code) &&
                    temperature >= -100 && temperature <= 100 && code >= 0 && code <= 99;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        static void WriteCache(string city, int temperature, int code)
        {
            try
            {
                File.WriteAllText(CachePath, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture) + "|" +
                    city + "|" + temperature.ToString(CultureInfo.InvariantCulture) + "|" +
                    code.ToString(CultureInfo.InvariantCulture), Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
