using System.Text.Json;
using StarSeagulls.Publisher;
using StarSeagulls.Publisher.Web;
internal static class WebsiteProfileChecks
{
    internal static async Task<int> Run(string root)
    {
        var checks=0;
        void Check(bool ok,string name){if(!ok)throw new Exception("FAIL "+name);checks++;Console.WriteLine("PASS website profile: "+name);}
        var profile=Path.Combine(root,"website-profile");
        var key=Path.Combine(root,"synthetic-ssh-key"); File.WriteAllText(key,"synthetic-only-not-a-real-key");
        using(var workspace=new Workspace(profile))
        {
            async Task<JsonElement> Run(string action,object data,bool success=true)
            {
                workspace.Start(new(action,JsonSerializer.SerializeToElement(data)));
                var deadline=DateTime.UtcNow.AddSeconds(5);
                while(workspace.State().GetProperty("busy").GetBoolean()&&DateTime.UtcNow<deadline)await Task.Delay(10);
                var state=workspace.State();
                if(state.GetProperty("busy").GetBoolean()||(state.GetProperty("error").GetString()=="")!=success)throw new Exception(action+":"+state.GetProperty("error").GetString());
                return state;
            }
            var initial=workspace.State().GetProperty("websiteProfile");
            Check(initial.GetProperty("sshHost").GetString()=="10.0.0.20"&&initial.GetProperty("sshPort").GetInt32()==22&&initial.GetProperty("publicOrigin").GetString()!.EndsWith("/updates/client/"),"documented target visible without a JSON configuration");
            await Run("website-probe",new{},false);
            Check(workspace.State().GetProperty("error").GetString()!.Contains("clé SSH"),"missing key explained before any connection attempt");
            await Run("website-profile",new{name="Client mémorisé",sshKeyFile=key,contractFile="contract-not-yet-created",adoptionFile="",approvalFile="",signingKeyFile=""});
            var count=0;
            workspace.CheckWebsiteConnection=(p,ct)=>{count++;if(p.Settings.SshKeyFile!=key)throw new Exception("wrong key");return Task.CompletedTask;};
            var state=await Run("website-probe",new{});
            Check(count==1&&state.GetProperty("websiteProbe").GetString()!.Contains("écriture et publication non testées"),"connection success does not claim distribution approval or write permission");
            Check(state.GetProperty("publicationReview").ValueKind==JsonValueKind.Null&&!state.GetRawText().Contains("synthetic-only-not-a-real-key"),"probe never creates publication confirmation or exposes key bytes");
            Check(!File.ReadAllText(Path.Combine(profile,"website-profile.json")).Contains("synthetic-only-not-a-real-key"),"only private file references are persisted");
            workspace.CheckWebsiteConnection=async(p,ct)=>await Task.Delay(Timeout.Infinite,ct);
            workspace.Start(new("website-probe",JsonSerializer.SerializeToElement(new{})));
            await Task.Delay(30);Check(workspace.Cancel(),"connection probe can be cancelled");
            while(workspace.State().GetProperty("busy").GetBoolean())await Task.Delay(10);
            Check(workspace.State().GetProperty("errorKind").GetString()=="cancelled"&&workspace.State().GetProperty("websiteProbe").GetString()!.Contains("échec"),"cancelled probe does not retain a success status");
        }
        using(var restarted=new Workspace(profile))
        {
            var restored=restarted.State().GetProperty("websiteProfile");
            Check(restored.GetProperty("name").GetString()=="Client mémorisé"&&restored.GetProperty("settings").GetProperty("sshKeyFile").GetString()==key,"profile restored after restart without secret duplication");
            Check(restarted.State().GetProperty("websiteProbe").GetString()!.Contains("non contrôlée"),"previous connection check is not treated as permanent connectivity");
        }
        return checks;
    }
}
