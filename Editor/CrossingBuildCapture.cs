using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase.Editor.BuildPipeline;

namespace VRChatTools.Crossings
{
    // Opt-in, one shot. Never initiate, modify or gate a build. SDK preview tools can also invoke this hook.
    public sealed class CrossingBuildCapture : IVRCSDKPreprocessAvatarCallback
    {
        const string Key="VRChatTools.Crossings.NextSdkPass";
        internal static bool Armed
        {
            get => SessionState.GetBool(Key,false);
            set => SessionState.SetBool(Key,value);
        }
        internal static string Summary => SessionState.GetString(Key+".report","");
        public int callbackOrder => int.MaxValue;

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            if (!Armed) return true;
            Armed=false;
            string text;
            try
            {
                var body=CrossingRigSupport.FindBaseBodyRenderer(avatarGameObject);
                if(!body) throw new InvalidOperationException("No skinned reference found.");
                var result=CrossingScan.Run(avatarGameObject,body,null,CrossingScan.Suite.Current,true,true,
                    new List<SkinnedMeshRenderer>(),new CrossingScan.Options { Silent=true });
                var sb=new StringBuilder();
                sb.AppendLine($"SDK preprocess snapshot | {avatarGameObject.name} | inferred reference {body.name} | {DateTime.Now:g}");
                sb.AppendLine($"{result.Results.Count(r=>!r.Contact)} review regions, {result.Results.Count(r=>r.Contact)} incidental, {result.Pairs} pairs. Separate renderers only.");
                foreach(var r in result.Results)
                    sb.AppendLine(FormattableString.Invariant($"{r.Evidence} | {r.Path} | {r.Bone} | {r.LengthMm:F2} mm seam"));
                foreach(var row in result.Coverage.Skip(1)) sb.AppendLine(row);
                text=sb.ToString();
            }
            catch(Exception ex)
            {
                text="SDK snapshot incomplete: "+ex.GetBaseException().Message;
                Debug.LogWarning(text);
            }
            SessionState.SetString(Key+".report",text);
            return true;
        }
    }
}
