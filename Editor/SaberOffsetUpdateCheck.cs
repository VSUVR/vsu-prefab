using System;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace VSU.SaberOffset.Editor
{
    public enum SaberOffsetUpdateState
    {
        None,
        Checking,
        UpToDate,
        NewerAvailable,
        Failed
    }

    public readonly struct SaberOffsetUpdateResult
    {
        public readonly SaberOffsetUpdateState state;
        public readonly string installed;
        public readonly string latest;
        public readonly string releaseUrl;

        public SaberOffsetUpdateResult(SaberOffsetUpdateState state, string installed = null, string latest = null, string releaseUrl = null)
        {
            this.state = state;
            this.installed = installed;
            this.latest = latest;
            this.releaseUrl = releaseUrl;
        }

        public string Message
        {
            get
            {
                switch (state)
                {
                    case SaberOffsetUpdateState.Checking: return "Checking for updates.";
                    case SaberOffsetUpdateState.UpToDate: return $"You have the newest version ({installed}).";
                    case SaberOffsetUpdateState.NewerAvailable: return $"Version {latest} is available and you have {installed}.";
                    case SaberOffsetUpdateState.Failed: return "Could not check for updates.";
                    default: return "";
                }
            }
        }
    }

    public static class SaberOffsetUpdateCheck
    {
        public const string LatestUrl = "https://api.github.com/repos/VSUVR/vsu-prefab/releases/latest";
        public const string ReleasePageUrl = "https://github.com/VSUVR/vsu-prefab/releases/tag/";
        public const string UserAgent = "vsu-prefab";
        public const int TimeoutSeconds = 10;

        private static readonly Regex VersionPattern = new Regex(@"^v?(\d{1,6})\.(\d{1,6})\.(\d{1,6})$");

        [Serializable]
        private class Release
        {
            public string tag_name = "";
        }

        public static string InstalledVersion()
        {
            PackageInfo info = PackageInfo.FindForAssembly(typeof(SaberOffsetUpdateCheck).Assembly);
            return info != null ? info.version : null;
        }

        public static bool TryParseVersion(string text, out Version version)
        {
            version = null;
            if (string.IsNullOrEmpty(text)) return false;
            Match m = VersionPattern.Match(text.Trim());
            if (!m.Success) return false;
            version = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
            return true;
        }

        public static string TagFromJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                Release release = JsonUtility.FromJson<Release>(json);
                return release != null && !string.IsNullOrEmpty(release.tag_name) ? release.tag_name : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        public static SaberOffsetUpdateResult Evaluate(bool success, long statusCode, string body, string installed)
        {
            var failed = new SaberOffsetUpdateResult(SaberOffsetUpdateState.Failed, installed);
            if (!success || statusCode != 200) return failed;
            if (!TryParseVersion(installed, out Version mine)) return failed;
            string tag = TagFromJson(body);
            if (!TryParseVersion(tag, out Version theirs)) return failed;
            string latest = theirs.ToString(3);
            if (theirs <= mine) return new SaberOffsetUpdateResult(SaberOffsetUpdateState.UpToDate, mine.ToString(3), latest);
            return new SaberOffsetUpdateResult(SaberOffsetUpdateState.NewerAvailable, mine.ToString(3), latest, ReleasePageUrl + tag.Trim());
        }

        public static UnityWebRequest CreateRequest()
        {
            UnityWebRequest request = UnityWebRequest.Get(LatestUrl);
            request.timeout = TimeoutSeconds;
            request.redirectLimit = 2;
            request.SetRequestHeader("User-Agent", UserAgent);
            request.SetRequestHeader("Accept", "application/vnd.github+json");
            return request;
        }

        public static void Start(Action<SaberOffsetUpdateResult> done)
        {
            string installed = InstalledVersion();
            UnityWebRequest request = CreateRequest();
            UnityWebRequestAsyncOperation operation;
            try
            {
                operation = request.SendWebRequest();
            }
            catch (Exception)
            {
                request.Dispose();
                done(new SaberOffsetUpdateResult(SaberOffsetUpdateState.Failed, installed));
                return;
            }
            operation.completed += _ =>
            {
                SaberOffsetUpdateResult result;
                try
                {
                    bool ok = request.result == UnityWebRequest.Result.Success;
                    result = Evaluate(ok, request.responseCode, ok ? request.downloadHandler.text : null, installed);
                }
                catch (Exception)
                {
                    result = new SaberOffsetUpdateResult(SaberOffsetUpdateState.Failed, installed);
                }
                finally
                {
                    request.Dispose();
                }
                done(result);
            };
        }
    }
}
