using System.Diagnostics;
using System.Security.Cryptography;
using RAC.Infrastructure;

namespace RAC.Tests;

public sealed class RacLegacyCredentialFileSafetyTests
{
    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void Legacy_credential_store_rejects_junctions_without_touching_target(bool testnet,bool nested)
    {
        if (!OperatingSystem.IsWindows()) return;
        var root=Path.Combine(Path.GetTempPath(),"RAC-LegacyVault-Test-"+Guid.NewGuid().ToString("N"));
        var target=Path.Combine(root,"target");
        var junction=Path.Combine(root,"junction");
        Directory.CreateDirectory(target);
        var key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var secret=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        try
        {
            var physical=nested?Path.Combine(target,"nested","vault"):target;
            var redirected=nested?Path.Combine(junction,"nested","vault"):junction;
            if(testnet)new BinanceTestnetCredentialStore(physical).Save(key,secret);
            else new BinanceSpotCredentialStore(physical).Save(key,secret);
            var envelope=Assert.Single(Directory.GetFiles(physical));
            var before=File.ReadAllBytes(envelope);
            using var process=Process.Start(new ProcessStartInfo("cmd.exe",
                $"/d /c mklink /J \"{junction}\" \"{target}\"")
                {UseShellExecute=false,CreateNoWindow=true}) ??
                throw new InvalidOperationException("Cannot launch isolated junction fixture.");
            process.WaitForExit();
            Assert.Equal(0,process.ExitCode);
            Assert.True((File.GetAttributes(junction)&FileAttributes.ReparsePoint)!=0);

            if(testnet)
            {
                var blocked=new BinanceTestnetCredentialStore(redirected);
                Assert.False(blocked.IsConfigured);
                Assert.Throws<InvalidOperationException>(()=>blocked.Load());
                Assert.Throws<InvalidOperationException>(()=>blocked.Save(key,secret));
                var missing=new BinanceTestnetCredentialStore(Path.Combine(junction,"must-not-create","vault"));
                Assert.False(missing.IsConfigured);
                Assert.Throws<InvalidOperationException>(()=>missing.Save(key,secret));
            }
            else
            {
                var blocked=new BinanceSpotCredentialStore(redirected);
                Assert.False(blocked.IsConfigured);
                Assert.Throws<InvalidOperationException>(()=>blocked.Load());
                Assert.Throws<InvalidOperationException>(()=>blocked.Save(key,secret));
                Assert.Throws<InvalidOperationException>(()=>blocked.Delete());
                var missing=new BinanceSpotCredentialStore(Path.Combine(junction,"must-not-create","vault"));
                Assert.False(missing.IsConfigured);
                Assert.Throws<InvalidOperationException>(()=>missing.Save(key,secret));
            }
            Assert.Equal(before,File.ReadAllBytes(envelope));
            Assert.False(Directory.Exists(Path.Combine(target,"must-not-create")));
        }
        finally
        {
            if(Directory.Exists(junction))Directory.Delete(junction);
            if(Directory.Exists(root))Directory.Delete(root,true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Legacy_credential_store_rejects_oversized_envelope_without_decoding(bool testnet)
    {
        if (!OperatingSystem.IsWindows()) return;
        var root=Path.Combine(Path.GetTempPath(),"RAC-LegacyVault-Test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var filename=testnet?"binance-spot-testnet-only.dpapi":"binance-spot-readonly.dpapi";
            var path=Path.Combine(root,filename);
            using(var stream=File.Create(path))stream.SetLength(64*1024+1);
            InvalidOperationException error;
            if(testnet)
            {
                var store=new BinanceTestnetCredentialStore(root);
                error=Assert.Throws<InvalidOperationException>(()=>store.Load());
                Assert.False(store.IsConfigured);
            }
            else
            {
                var store=new BinanceSpotCredentialStore(root);
                error=Assert.Throws<InvalidOperationException>(()=>store.Load());
                Assert.False(store.IsConfigured);
            }
            Assert.DoesNotContain(path,error.Message);
            Assert.Contains("encrypted credential payload",error.Message,StringComparison.OrdinalIgnoreCase);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Fact]
    public void Legacy_spot_and_testnet_envelopes_preserve_separate_names_and_entropy()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root=Path.Combine(Path.GetTempPath(),"RAC-LegacyVault-Test-"+Guid.NewGuid().ToString("N"));
        var key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var secret=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        try
        {
            var spot=new BinanceSpotCredentialStore(root);
            var testnet=new BinanceTestnetCredentialStore(root);
            spot.Save(key,secret);testnet.Save(key,secret);
            Assert.True(spot.IsConfigured);Assert.True(testnet.IsConfigured);
            var a=spot.Load();var b=testnet.Load();
            Assert.True(a.ApiKey==key&&a.ApiSecret==secret);
            Assert.True(b.ApiKey==key&&b.ApiSecret==secret);
            var spotFile=Path.Combine(root,"binance-spot-readonly.dpapi");
            var testFile=Path.Combine(root,"binance-spot-testnet-only.dpapi");
            File.Copy(spotFile,testFile,true);
            Assert.Throws<CryptographicException>(()=>testnet.Load());
            spot.Delete();Assert.False(spot.IsConfigured);
            Assert.True(File.Exists(testFile));
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
