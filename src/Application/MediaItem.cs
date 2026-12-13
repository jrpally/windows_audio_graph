using System.IO;
namespace AudioInspector;

public record MediaItem(string App,string State,string Title){
    internal bool Matches(string name){
        var process=name.Split(' ')[0].ToLowerInvariant();
        return process switch{
            "microsoft.media.player" or "microsoft.media.player.exe"=>App.StartsWith("Microsoft.ZuneMusic_",StringComparison.OrdinalIgnoreCase)||App.StartsWith("Microsoft.Media.Player",StringComparison.OrdinalIgnoreCase),
            "wmplayer" or "wmplayer.exe"=>App.Equals("wmplayer.exe",StringComparison.OrdinalIgnoreCase),
            "videoui" or "videoui.exe"=>App.StartsWith("Microsoft.ZuneVideo_",StringComparison.OrdinalIgnoreCase),
            _=>false
        };
    }

    internal (string Kind,string Text) Caption(){
        string text=Title.Trim().ReplaceLineEndings(" ");
        if(string.IsNullOrWhiteSpace(text))return ("Media Player","Filename unavailable");
        if(Uri.TryCreate(text,UriKind.Absolute,out var uri)){
            if(!uri.IsFile)return ("Media Player","Network media");
            text=uri.LocalPath;
        }
        if(Path.IsPathFullyQualified(text))text=Path.GetFileName(text);
        return Path.GetExtension(text).ToLowerInvariant() switch{
            ".mp3" or ".wav" or ".flac" or ".aac" or ".m4a" or ".ogg" or ".opus" or ".wma" or
            ".mp4" or ".mkv" or ".mov" or ".avi" or ".wmv" or ".webm" or ".m4v" or ".ac3" or ".eac3"
                =>("Reported filename",Path.GetFileName(text)),
            _=>("Media title",text)
        };
    }
}
