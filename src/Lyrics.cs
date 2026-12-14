using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MacDock
{
    static class Lyrics
    {
        const int MaxBytes = 128 * 1024, MaxResponseBytes = 512 * 1024, CacheEntries = 32;
        static readonly Regex Stamp = new Regex(@"\G\[([0-9]{1,3}):([0-5][0-9])(?:[.:]([0-9]{1,3}))?\]", RegexOptions.CultureInvariant);
        static readonly Regex WordStamp = new Regex(@"<([0-9]{1,3}):([0-5][0-9])(?:[.:]([0-9]{1,3}))?>");
        static readonly Regex Offset = new Regex(@"(?im)^\[offset:([+-]?[0-9]{1,9})\]\s*$");
        static readonly object CacheGate = new object();
        static int cacheGeneration;

        internal sealed class Line
        {
            internal double At;
            internal string Text;
            internal Word[] Words;
        }

        internal struct Word { internal double At; internal int Start; }

        [DataContract]
        sealed class Reply
        {
            [DataMember(Name = "trackName")] public string Title { get; set; }
            [DataMember(Name = "artistName")] public string Artist { get; set; }
            [DataMember(Name = "syncedLyrics")] public string Text { get; set; }
        }

        internal static Line[] Parse(string text)
        {
            var lines = new List<Line>();
            if (string.IsNullOrEmpty(text)) return lines.ToArray();
            var offset = Offset.Match(text);
            double shift = offset.Success ? int.Parse(offset.Groups[1].Value, CultureInfo.InvariantCulture) / 1000d : 0;
            foreach (string row in text.Split('\n'))
            {
                int start = 0;
                var match = Stamp.Match(row);
                while (match.Success)
                {
                    start = match.Index + match.Length;
                    match = match.NextMatch();
                }
                if (start == 0) continue;
                string words = row.Substring(start).Trim();
                List<Word> timed = null;
                int removed = 0;
                foreach (Match word in WordStamp.Matches(words))
                {
                    if (timed == null) timed = new List<Word>();
                    timed.Add(new Word { At = Seconds(word) + shift, Start = word.Index - removed });
                    removed += word.Length;
                }
                if (timed != null) words = WordStamp.Replace(words, "");
                var timing = timed == null ? null : timed.ToArray();
                for (match = Stamp.Match(row); match.Success; match = match.NextMatch())
                    lines.Add(new Line { At = Math.Max(0, Seconds(match) + shift), Text = words, Words = timing });
            }
            return lines.OrderBy(line => line.At).ToArray();
        }

        static double Seconds(Match match)
        {
            var fraction = match.Groups[3].Value;
            return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * 60 +
                int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) +
                (fraction.Length == 0 ? 0 : int.Parse(fraction, CultureInfo.InvariantCulture) / Math.Pow(10, fraction.Length));
        }

        static string Folder(string directory) { return Path.Combine(directory, "lyrics"); }

        static FileInfo[] CachedFiles(string folder)
        {
            for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
                if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("La carpeta de letras contiene un enlace.");
            if (!Directory.Exists(folder)) return new FileInfo[0];
            return new DirectoryInfo(folder).GetFiles("*.lrc")
                .Where(f => Regex.IsMatch(f.Name, @"\A(?:[0-9A-F]{2}-){31}[0-9A-F]{2}\.lrc\z") &&
                    (f.Attributes & FileAttributes.ReparsePoint) == 0).ToArray();
        }

        internal static bool HasCache(string directory) { return CachedFiles(Folder(directory)).Length > 0; }

        internal static void Clear(string directory)
        {
            lock (CacheGate)
            {
                cacheGeneration++;
                foreach (var file in CachedFiles(Folder(directory))) file.Delete();
            }
        }

        internal static Line[] Load(string title, string artist, Func<bool> cancelled)
        {
            string folder = Folder(Program.DataDir), path;
            int version;
            using (var sha = SHA256.Create())
                path = Path.Combine(folder, BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(artist + "\n" + title))) + ".lrc");
            lock (CacheGate)
            {
                version = cacheGeneration;
                try
                {
                    var file = CachedFiles(folder).FirstOrDefault(f => f.FullName == path);
                    if (file != null && file.Length <= MaxBytes) return Parse(File.ReadAllText(path, Encoding.UTF8));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (cancelled() || title.Length > 512 || artist.Length > 512) return new Line[0];
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                var request = (HttpWebRequest)WebRequest.Create("https://lrclib.net/api/search?track_name=" +
                    Uri.EscapeDataString(title) + "&artist_name=" + Uri.EscapeDataString(artist));
                request.UserAgent = "MacDock (synchronized lyrics)";
                request.AllowAutoRedirect = false;
                request.Timeout = request.ReadWriteTimeout = 3500;
                string text;
                using (var response = request.GetResponse())
                using (var stream = response.GetResponseStream())
                using (var body = new MemoryStream())
                {
                    var buffer = new byte[4096];
                    int read;
                    while (!cancelled() && (read = stream.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        if (body.Length + read > MaxResponseBytes) return new Line[0];
                        body.Write(buffer, 0, read);
                    }
                    if (cancelled()) return new Line[0];
                    body.Position = 0;
                    var replies = (Reply[])new DataContractJsonSerializer(typeof(Reply[])).ReadObject(body);
                    var reply = replies == null ? null : replies.FirstOrDefault(r => r != null && !string.IsNullOrEmpty(r.Text) &&
                        string.Equals(r.Title, title, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(r.Artist, artist, StringComparison.OrdinalIgnoreCase));
                    text = reply == null ? null : reply.Text;
                }
                if (text == null || Encoding.UTF8.GetByteCount(text) + 3 > MaxBytes) return new Line[0];
                var lines = Parse(text);
                if (lines.Length == 0 || cancelled()) return lines;
                lock (CacheGate)
                {
                    if (cacheGeneration == version && !cancelled())
                    {
                        try
                        {
                            var files = CachedFiles(folder);
                            Directory.CreateDirectory(folder);
                            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return lines;
                            foreach (var file in files.OrderByDescending(f => f.LastWriteTimeUtc)
                                .Skip(CacheEntries - 1)) file.Delete();
                            File.WriteAllText(path, text, Encoding.UTF8);
                        }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }
                return lines;
            }
            catch (WebException ex) { if (ex.Response != null) ex.Response.Close(); }
            catch (IOException) { }
            catch (SerializationException) { }
            catch (System.Xml.XmlException) { }
            catch (NotSupportedException) { }
            return new Line[0];
        }
    }
}
