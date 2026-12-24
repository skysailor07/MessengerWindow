using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

// Reactions, replies, editing, unsending and other message actions. Our interface shows the menu and questions,
// and Facebook's own menu and questions are operated behind it with real mouse input.
// The chat, the recipient and the message itself are checked again right before every click that changes something.
internal sealed partial class ChatWindow
{
    private static readonly Point Away = new Point(2, 2);
    private bool menuActive;
    private int menuNumber;
    private string menuKey, menuName, menuItem, menuWant;

    private bool CanUsePage { get { return ready && !official && panelKind == "" && !web.IsDisposed && !quitting; } }
    private static bool IsPageError(Exception error)
    {
        return error is InvalidOperationException || error is ExternalException || error is ArgumentException || error is NullReferenceException;
    }

    // Runs one step with the page to itself. Unless the menu or a question stays open for the next step, cleans up after it.
    private async Task RunMenuStep(string type, int id, bool first, Func<Dictionary<string, object>, Task<string>> step)
    {
        var answer = new Dictionary<string, object> { { "type", type }, { "id", id } };
        string code = "failed";
        await actionGate.WaitAsync();
        try {
            if (first) await EndMessageMenu();
            if (CanUsePage && (first || (menuActive && menuNumber == id))) {
                if (first) menuNumber = id;
                try { code = await step(answer); }
                catch (Exception error) { if (!IsPageError(error)) throw; }
                if (code != "menu" && code != "dialog") await EndMessageMenu();
            }
        } finally { actionGate.Release(); }
        answer["code"] = ErrorCode(code);
        Post(answer);
    }
    // Closes Facebook's menu if it is open, moves the mouse away and scrolls back. Never answers a question.
    private async Task EndMessageMenu()
    {
        if (!menuActive) return;
        menuActive = false;
        if (!ready || web.IsDisposed) return;
        try {
            if (await Bridge("menuShown") == "ok") await PressKey("Escape", 27, 0, null);
            await MousePage("mouseMoved", Away);
        }
        catch (Exception error) { if (!IsPageError(error)) throw; }
        await Bridge("actDone");
    }
    private async Task CloseMessageMenu(int id)
    {
        await actionGate.WaitAsync();
        try { if (menuNumber == id) await EndMessageMenu(); }
        finally { actionGate.Release(); }
    }

    // ---- finding the message and its buttons ----
    private async Task<string> HoverMessage()
    {
        menuActive = true;
        await SetPageFocus(true);
        await MousePage("mouseMoved", Away);
        await Task.Delay(120);
        string code = await Bridge("aim", menuKey, menuName, menuItem, menuWant);
        if (code != "ok") return code;
        // Wait until scrolling has stopped.
        string last = "", point = "";
        for (int i = 0; i < 20; i++) {
            await Task.Delay(60);
            point = await Bridge("aimPoint");
            if (point == "messageChanged") return point;
            if (point == last && point != "wait") break;
            last = point;
        }
        Point at;
        if (point != last || !ReadPoint(point, out at)) return "menuMissing";
        await MousePage("mouseMoved", new Point(at.X + 1, at.Y));
        await MousePage("mouseMoved", at);
        return "ok";
    }
    private async Task<string> WaitForButton(string name)
    {
        string last = "";
        for (int i = 0; i < 24; i++) {
            await Task.Delay(60);
            string point = await Bridge("toolbarPoint", name);
            Point at;
            if (point == last && ReadPoint(point, out at)) return point;
            last = point;
        }
        return "menuMissing";
    }
    private async Task<string> ReadMessageMenu(Dictionary<string, object> answer)
    {
        string code = await HoverMessage();
        if (code != "ok") return code;
        string point = await WaitForButton("more");
        if (point == "menuMissing") return point;
        answer["extras"] = json.DeserializeObject(await Bridge("toolbarItems"));
        // Looking for the other buttons must not change what counts as new.
        point = await Bridge("toolbarPoint", "more");
        if (!await ClickPage(point)) return "menuMissing";
        string last = "";
        for (int i = 0; i < 30; i++) {
            await Task.Delay(70);
            string items = await Bridge("menuItems");
            if (items == last && items.StartsWith("[", StringComparison.Ordinal)) {
                answer["items"] = json.DeserializeObject(items);
                return "menu";
            }
            last = items;
        }
        return "menuMissing";
    }
    private Task OpenMessageMenu(int id, string key, string name, string item, string want)
    {
        return RunMenuStep("menu", id, true, async answer => {
            if (!IsChatKey(key) || String.IsNullOrWhiteSpace(name) || want == null || want.Length > 40000 ||
                !Regex.IsMatch(item ?? "", "\\A[0-9]{1,9}\\.[0-9]{1,4}\\z")) return "failed";
            menuKey = key; menuName = name; menuItem = item; menuWant = want;
            return await ReadMessageMenu(answer);
        });
    }

    // ---- choosing something ----
    private Task PickMessageAction(int id, string text, string tool)
    {
        return RunMenuStep("menuResult", id, false, async answer => {
            if (tool == "reply" || tool == "forward") {
                if (await Bridge("menuShown") == "ok") await PressKey("Escape", 27, 0, null);
                string code = await HoverMessage();
                if (code != "ok") return code;
                string button = await WaitForButton(tool);
                if (button == "menuMissing") return button;
                code = await Bridge("toolPicked", tool);
                if (code != "ok") return code;
                return await ClickPage(await Bridge("toolbarPoint", tool)) ? await WaitForOutcome(answer) : "menuChanged";
            }
            if (String.IsNullOrEmpty(text) || text.Length > 60) return "failed";
            string point = await Bridge("menuPick", text);
            if (point == "closed") {
                // Facebook closed its menu in the meantime. Open it again for the same message.
                string again = await ReadMessageMenu(new Dictionary<string, object>());
                if (again != "menu") return again;
                point = await Bridge("menuPick", text);
            }
            return await ClickPage(point) ? await WaitForOutcome(answer) : ErrorCode(point);
        });
    }
    // What Facebook did after the click: asked something, started a reply or an edit, or simply finished.
    private async Task<string> WaitForOutcome(Dictionary<string, object> answer)
    {
        DateTime start = DateTime.UtcNow, done = DateTime.MinValue, other = DateTime.MinValue;
        string last = "";
        while (DateTime.UtcNow - start < TimeSpan.FromSeconds(5)) {
            await Task.Delay(90);
            string result = await Bridge("menuAfter");
            DateTime now = DateTime.UtcNow;
            if (result == "reply" || result == "edit" || result == "failed") return result;
            // Wait until the question has stopped changing.
            if (result == last && result.StartsWith("{", StringComparison.Ordinal)) {
                answer["dialog"] = json.DeserializeObject(result);
                return "dialog";
            }
            last = result;
            if (result != "complex") other = DateTime.MinValue;
            else if (other == DateTime.MinValue) other = now;
            else if (now - other > TimeSpan.FromMilliseconds(1300)) return "panel";
            if (result != "done") done = DateTime.MinValue;
            else if (done == DateTime.MinValue) done = now;
            else if (now - done > TimeSpan.FromMilliseconds(900)) return "ok";
        }
        return "unsure";
    }
    private Task React(int id, string emoji)
    {
        return RunMenuStep("menuResult", id, false, async answer => {
            if (String.IsNullOrEmpty(emoji) || emoji.Length > 24) return "failed";
            if (await Bridge("menuShown") == "ok") await PressKey("Escape", 27, 0, null);
            string code = await HoverMessage();
            if (code != "ok") return code;
            string button = await WaitForButton("react");
            if (!await ClickPage(button)) return "menuMissing";
            string last = "";
            for (int i = 0; i < 30; i++) {
                await Task.Delay(70);
                string point = await Bridge("reactPoint", emoji);
                if (point == "messageChanged" || point == "recipient" || point == "thread" || point == "dialog") return point;
                if (point != last || point == "wait") { last = point; continue; }
                if (point.StartsWith("[", StringComparison.Ordinal)) {
                    // This chat offers other reactions. Show those instead of choosing a different one.
                    answer["reactions"] = json.DeserializeObject(point);
                    return "reactMissing";
                }
                if (!await ClickPage(point)) return ErrorCode(point);
                for (int wait = 0; wait < 20; wait++) {
                    await Task.Delay(100);
                    if (await Bridge("menuShown") != "ok") return "ok";
                }
                return "unsure";
            }
            return "menuMissing";
        });
    }

    // ---- questions ----
    private Task AnswerDialog(int id, string signature, int choice, int button)
    {
        return RunMenuStep("menuResult", id, false, async answer => {
            if (String.IsNullOrEmpty(signature) || button < 0) return "failed";
            if (choice >= 0) {
                string current = await Bridge("dialogChoice", signature);
                if (current == "dialogChanged") return current;
                if (current != choice.ToString()) {
                    if (!await ClickPage(await Bridge("dialogPoint", signature, "choice", choice, -1))) return "dialogChanged";
                    for (int i = 0; i < 15 && current != choice.ToString(); i++) {
                        await Task.Delay(100);
                        current = await Bridge("dialogChoice", signature);
                    }
                    // Never confirm unless Facebook shows the same choice.
                    if (current != choice.ToString()) return "dialogChanged";
                }
            }
            string point = "wait";
            for (int i = 0; i < 15 && point == "wait"; i++) {
                point = await Bridge("dialogPoint", signature, "button", button, choice);
                if (point == "wait") await Task.Delay(100);
            }
            return await ClickPage(point) ? await WaitForDialog(answer, signature, 8) : "dialogChanged";
        });
    }
    private Task CancelDialog(int id, string signature)
    {
        return RunMenuStep("menuResult", id, false, async answer => {
            string point = await Bridge("dialogPoint", signature ?? "", "cancel", -1, -1);
            if (point == "dialogChanged") return "panel";
            if (!await ClickPage(point)) await PressKey("Escape", 27, 0, null);
            string code = await WaitForDialog(answer, signature, 2);
            return code == "ok" ? "cancelled" : code;
        });
    }
    private async Task<string> WaitForDialog(Dictionary<string, object> answer, string signature, int seconds)
    {
        DateTime start = DateTime.UtcNow, closed = DateTime.MinValue;
        string last = "";
        while (DateTime.UtcNow - start < TimeSpan.FromSeconds(seconds)) {
            await Task.Delay(100);
            string result = await Bridge("dialogAfter", signature);
            if (result == last && result.StartsWith("{", StringComparison.Ordinal)) {
                answer["dialog"] = json.DeserializeObject(result);
                return "dialog";
            }
            last = result;
            if (result != "closed") closed = DateTime.MinValue;
            else if (closed == DateTime.MinValue) closed = DateTime.UtcNow;
            else if (DateTime.UtcNow - closed > TimeSpan.FromMilliseconds(450)) return "ok";
        }
        // It is still open, for example with an error. Show it rather than guess.
        return last == "closed" ? "ok" : "panel";
    }

    // ---- editing ----
    private async Task SelectAllInPage()
    {
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
            "{\"type\":\"rawKeyDown\",\"key\":\"a\",\"code\":\"KeyA\",\"windowsVirtualKeyCode\":65,\"modifiers\":2,\"commands\":[\"selectAll\"]}");
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
            "{\"type\":\"keyUp\",\"key\":\"a\",\"code\":\"KeyA\",\"windowsVirtualKeyCode\":65}");
    }
    private async Task<string> SaveEdit(string key, string name, string text)
    {
        text = (text ?? "").Replace("\r\n", "\n").Trim();
        if (!IsChatKey(key) || String.IsNullOrWhiteSpace(name) || text.Length == 0 || text.Length > 5000) return "failed";
        await actionGate.WaitAsync();
        bool pressed = false;
        try {
            if (!CanUsePage) return "failed";
            await EndMessageMenu();
            await SetPageFocus(true);
            string code = await Bridge("editBegin", key, name);
            if (code != "ok") return ErrorCode(code);
            await SelectAllInPage();
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++) {
                if (i > 0) await PressKey("Enter", 13, 8, "\r");
                if (lines[i].Length > 0)
                    await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText", json.Serialize(new Dictionary<string, object> { { "text", lines[i] } }));
            }
            for (int i = 0; i < 10; i++) {
                await Task.Delay(80);
                code = await Bridge("editVerify", key, name, text);
                if (code != "content") break;
            }
            // Remember what is in the box now, so trying again can replace exactly that.
            await Bridge("editNote");
            if (code != "ok") return ErrorCode(code);
            if (await Bridge("editVerify", key, name, text) != "ok") return "editGone";
            pressed = true;
            await PressKey("Enter", 13, 0, "\r");
            for (int i = 0; i < 25; i++) {
                await Task.Delay(120);
                if (await Bridge("editDone") == "ok") return "ok";
            }
            return "unsure";
        }
        catch (Exception error) {
            if (!IsPageError(error)) throw;
            return pressed ? "unsure" : "failed";
        }
        finally { actionGate.Release(); }
    }
    private async Task<bool> CancelEdit(string key, string name)
    {
        if (!IsChatKey(key)) return false;
        await actionGate.WaitAsync();
        try {
            if (!CanUsePage) return false;
            await EndMessageMenu();
            if (!await ClickPage(await Bridge("editCancelPoint")) && await Bridge("editBegin", key, name ?? "") == "ok")
                await PressKey("Escape", 27, 0, null);
            for (int i = 0; i < 15; i++) {
                await Task.Delay(100);
                string left = await Bridge("editLeft", key);
                if (left == "ok") {
                    await SelectAllInPage();
                    await PressKey("Backspace", 8, 0, null);
                }
                if (await Bridge("editDone") == "ok") return true;
            }
            return false;
        }
        catch (Exception error) {
            if (!IsPageError(error)) throw;
            return false;
        }
        finally { actionGate.Release(); }
    }

    private async Task<bool> HandleMessageAction(IDictionary<string, object> message)
    {
        int id = Number(message, "id");
        string key = Field(message, "key"), name = Field(message, "name"), text = Field(message, "text"), signature = Field(message, "signature");
        object value;
        switch (Field(message, "cmd")) {
            case "menuOpen": await OpenMessageMenu(id, key, name, Field(message, "item"), Field(message, "want")); return true;
            case "menuClose": await CloseMessageMenu(id); return true;
            case "menuPick": await PickMessageAction(id, text, Field(message, "tool")); return true;
            case "react": await React(id, Field(message, "emoji")); return true;
            case "dialogAnswer":
                int choice = message.TryGetValue("choice", out value) && value is int ? (int)value : -1;
                int button = message.TryGetValue("button", out value) && value is int ? (int)value : -1;
                await AnswerDialog(id, signature, choice, button);
                return true;
            case "dialogCancel": await CancelDialog(id, signature); return true;
            case "saveEdit":
                string code = await SaveEdit(key, name, text);
                Post(new Dictionary<string, object> { { "type", "sent" }, { "id", id }, { "code", code } });
                return true;
            case "cancelEdit":
                if (!await CancelEdit(key, name)) Post("{\"type\":\"replyStuck\"}");
                return true;
            default: return false;
        }
    }
}
