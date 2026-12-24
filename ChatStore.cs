using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Keeps a small copy of the chats last shown, so the next start can show them at once while Facebook loads.
// The copy is compressed, then encrypted for the current Windows account. It is display-only: nothing is
// ever sent based on it. Except for Read, Write and Delete, use it from the window's thread only.
internal sealed class ChatStore
{
    internal const int MaxChats = 12, MaxMessages = 40;
    // Raise this when the meaning of saved messages changes. Copies with another version are ignored.
    internal const int Version = 2;
    private const int MaxImage = 400 * 1024, MaxImages = 4 * 1024 * 1024, MaxFile = 16 * 1024 * 1024;
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("MessengerWindow saved chats");

    private readonly string file;
    private readonly object fileLock = new object();
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = MaxFile };
    private readonly List<Dictionary<string, object>> chats = new List<Dictionary<string, object>>();
    private readonly Dictionary<string, string> images = new Dictionary<string, string>();      // content id -> picture
    private readonly Dictionary<string, string> pageImages = new Dictionary<string, string>();  // page's own id -> content id
    private object[] threads = new object[0];
    private int generation;

    internal ChatStore(string file) { this.file = file; Active = ""; }
    internal string Active { get; private set; }
    internal bool Changed { get; set; }
    internal bool HasContent { get { return threads.Length > 0; } }
    internal int Generation { get { lock (fileLock) return generation; } }

    // The page numbers its pictures from 1 after every load, so refer to them by content instead.
    internal void AddImage(string pageId, string data)
    {
        if (pageId == null || data == null || data.Length > MaxImage || pageId.StartsWith("full:", StringComparison.Ordinal) ||
            !Regex.IsMatch(data, "\\Adata:image/(webp|png|jpeg);base64,[A-Za-z0-9+/=]+\\z")) return;
        string id;
        using (var sha = SHA256.Create())
            id = "c:" + BitConverter.ToString(sha.ComputeHash(Encoding.ASCII.GetBytes(data))).Replace("-", "").ToLowerInvariant();
        images[id] = data;
        pageImages[pageId] = id;
        if (images.Count > 200) UsedImages();
    }

    internal void Keep(IDictionary<string, object> snapshot)
    {
        var list = Value(snapshot, "threads") as object[];
        if (Value(snapshot, "page") as string != "messages" || list == null || list.Length == 0) return;
        threads = CopyAll(list, 0);
        Changed = true;
        string key = Value(snapshot, "active") as string;
        // Only messages already matched to their chat, so a copy can never hold them under the wrong name.
        if (String.IsNullOrEmpty(key) || !IsTrue(snapshot, "verified") || IsTrue(snapshot, "loading")) return;
        Active = key;
        var messages = Value(snapshot, "messages") as object[];
        if (messages == null || messages.Length == 0) return;
        chats.RemoveAll(chat => (string)chat["key"] == key);
        chats.Insert(0, new Dictionary<string, object> { { "key", key }, { "name", Value(snapshot, "name") as string ?? "" },
            { "messages", CopyAll(messages, Math.Max(0, messages.Length - MaxMessages)) } });
        if (chats.Count > MaxChats) chats.RemoveRange(MaxChats, chats.Count - MaxChats);
    }

    internal string Serialize()
    {
        return json.Serialize(new Dictionary<string, object> { { "version", Version }, { "active", Active }, { "threads", threads }, { "chats", chats }, { "images", UsedImages() } });
    }

    // Adds a saved copy without replacing anything newer that arrived in the meantime.
    internal void Merge(IDictionary<string, object> saved)
    {
        if (saved == null) return;
        var list = Value(saved, "threads") as object[];
        if (threads.Length == 0 && list != null) threads = list;
        if (Active == "") Active = Value(saved, "active") as string ?? "";
        foreach (object item in Value(saved, "chats") as object[] ?? new object[0]) {
            var chat = item as Dictionary<string, object>;
            string key = chat == null ? null : Value(chat, "key") as string;
            if (key == null || !(Value(chat, "messages") is object[]) || chats.Count >= MaxChats || chats.Exists(other => (string)other["key"] == key)) continue;
            chats.Add(chat);
        }
        var pictures = Value(saved, "images") as IDictionary<string, object>;
        if (pictures != null) foreach (var item in pictures) if (item.Value is string && !images.ContainsKey(item.Key)) images[item.Key] = (string)item.Value;
    }

    internal void Reset()
    {
        threads = new object[0]; Active = ""; Changed = false;
        chats.Clear(); images.Clear(); pageImages.Clear();
    }

    internal IDictionary<string, object> Read()
    {
        lock (fileLock) {
            try {
                var info = new FileInfo(file);
                if (!info.Exists || info.Length > MaxFile) return null;
                byte[] packed = ProtectedData.Unprotect(File.ReadAllBytes(file), Purpose, DataProtectionScope.CurrentUser);
                using (var input = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress))
                using (var output = new MemoryStream()) {
                    var buffer = new byte[65536];
                    int count;
                    while ((count = input.Read(buffer, 0, buffer.Length)) > 0) {
                        if (output.Length + count > MaxFile) return null;
                        output.Write(buffer, 0, count);
                    }
                    var saved = new JavaScriptSerializer { MaxJsonLength = MaxFile }.DeserializeObject(Encoding.UTF8.GetString(output.ToArray())) as IDictionary<string, object>;
                    return saved != null && Value(saved, "version") is int && (int)Value(saved, "version") == Version ? saved : null;
                }
            }
            // A missing, damaged or foreign copy only means a normal start.
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
            catch (CryptographicException) { return null; } catch (InvalidDataException) { return null; }
            catch (ArgumentException) { return null; } catch (InvalidOperationException) { return null; }
        }
    }

    // Does nothing if the copy was deleted after "text" was prepared, for example by signing out.
    internal void Write(string text, int expected)
    {
        lock (fileLock) {
            if (expected != generation) return;
            string temporary = file + ".new";
            try {
                byte[] packed;
                using (var output = new MemoryStream()) {
                    using (var zip = new GZipStream(output, CompressionLevel.Fastest, true)) {
                        byte[] plain = Encoding.UTF8.GetBytes(text);
                        zip.Write(plain, 0, plain.Length);
                    }
                    packed = ProtectedData.Protect(output.ToArray(), Purpose, DataProtectionScope.CurrentUser);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllBytes(temporary, packed);
                if (File.Exists(file)) File.Replace(temporary, file, null); else File.Move(temporary, file);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { } catch (CryptographicException) { }
        }
    }

    internal void Delete()
    {
        Reset();
        lock (fileLock) {
            generation++;
            foreach (string path in new[] { file, file + ".new" }) {
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    // Pictures still in use, most recent chats first, within the size limit. Drops the rest.
    private Dictionary<string, string> UsedImages()
    {
        var used = new Dictionary<string, string>();
        int size = 0;
        foreach (object thread in threads) AddUsed(thread, used, ref size);
        foreach (var chat in chats) foreach (object message in (object[])chat["messages"]) AddUsed(message, used, ref size);
        foreach (string id in new List<string>(images.Keys)) if (!used.ContainsKey(id) && !pageImages.ContainsValue(id)) images.Remove(id);
        return used;
    }
    private void AddUsed(object item, Dictionary<string, string> used, ref int size)
    {
        var fields = item as IDictionary<string, object>;
        if (fields == null) return;
        var list = new List<object> { Value(fields, "picture"), Value(fields, "avatar") };
        list.AddRange(Value(fields, "pictures") as object[] ?? new object[0]);
        foreach (object value in list) {
            var picture = value as IDictionary<string, object>;
            string id = picture == null ? null : Value(picture, "ref") as string, data;
            if (id == null || used.ContainsKey(id) || !images.TryGetValue(id, out data) || size + data.Length > MaxImages) continue;
            used[id] = data;
            size += data.Length;
        }
    }

    private object[] CopyAll(object[] list, int start)
    {
        var copies = new List<object>();
        for (int i = start; i < list.Length; i++) {
            var source = list[i] as IDictionary<string, object>;
            if (source == null) continue;
            var copy = new Dictionary<string, object>();
            foreach (var field in source) {
                if (field.Key == "picture" || field.Key == "avatar") copy[field.Key] = CopyPicture(field.Value);
                else if (field.Key == "pictures") {
                    var pictures = new List<object>();
                    foreach (object picture in field.Value as object[] ?? new object[0]) {
                        object kept = CopyPicture(picture);
                        if (kept != null) pictures.Add(kept);
                    }
                    copy[field.Key] = pictures.ToArray();
                }
                // Message numbers belong to one page load. Mark these so they are never mistaken for live ones.
                else if (field.Key == "id") copy[field.Key] = "c" + field.Value;
                else if (field.Value == null || field.Value is string || field.Value is bool || field.Value is int) copy[field.Key] = field.Value;
            }
            copies.Add(copy);
        }
        return copies.ToArray();
    }
    private object CopyPicture(object value)
    {
        var picture = value as IDictionary<string, object>;
        if (picture == null) return null;
        string source = Value(picture, "src") as string, pageId = Value(picture, "ref") as string, id;
        if (source != null) return new Dictionary<string, object> { { "src", source } };
        return pageId != null && pageImages.TryGetValue(pageId, out id) ? new Dictionary<string, object> { { "ref", id } } : null;
    }
    private static object Value(IDictionary<string, object> fields, string name)
    {
        object value;
        return fields.TryGetValue(name, out value) ? value : null;
    }
    private static bool IsTrue(IDictionary<string, object> fields, string name)
    {
        object value = Value(fields, name);
        return value is bool && (bool)value;
    }
}
