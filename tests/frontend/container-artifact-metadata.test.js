'use strict';
// Offline contract for declared container metadata, not runtime or deployment evidence.
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '../..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8');
const sdk = JSON.parse(read('global.json')).sdk.version;
const sdkLine = sdk.split('.').slice(0, 2).join('.');
function declaredRelease(image,kind) {
    // Accept an immutable digest or a more specific release tag as well as the current line.
    const m = image.match(new RegExp('^mcr\\.microsoft\\.com/dotnet/'+kind+':(\\d+\\.\\d+)(?:\\.\\d+)?(?:-[a-z0-9.-]+)?(?:@sha256:[a-f0-9]{64})?$','i'));
    assert.ok(m,'Expected an explicit .NET release tag');
    return m[1];
}

for (const spec of [
    {recipe:'Dockerfile',project:'RAC.Api'},
    {recipe:'Dockerfile.web',project:'RAC.Web'}
]) {
    const {recipe,project} = spec;
    const projectFile = 'src/'+project+'/'+project+'.csproj';
    const target = read(projectFile).match(/<TargetFramework>net(\d+\.\d+)<\/TargetFramework>/);
    const lines = read(recipe).split(/\r?\n/).map(line => line.trim())
        .filter(line => line && !line.startsWith('#'));
    const stageIndexes = lines.flatMap((line,i) => /^FROM\s/i.test(line) ? [i] : []);
    test(recipe+' declares build/runtime release matching the project and SDK line', () => {
        assert.ok(target, 'Expected an explicit target framework');
        assert.equal(target[1],sdkLine,'Project target and pinned SDK release line diverged');
        assert.equal(stageIndexes.length,2,'Expected independent build and runtime stages');
        const [build,runtime] = stageIndexes.map(i=>lines[i].split(/\s+/));
        assert.equal(declaredRelease(build[1],'sdk'),sdkLine,'Builder release line diverged');
        assert.equal((build[2]||'').toUpperCase(),'AS');
        assert.equal(build[3],'build','Runtime copy references the named build stage');
        assert.equal(declaredRelease(runtime[1],'aspnet'),sdkLine,'Runtime release line diverged');
        // The tag identifies a release line, not a reproducible SDK patch or OCI digest.
    });

    test(recipe+' declares the intended published assembly and application user', () => {
        assert.equal(stageIndexes.length,2);
        const build = lines.slice(stageIndexes[0]+1,stageIndexes[1]);
        const runtime = lines.slice(stageIndexes[1]+1);
        const publication = build.filter(line => /^RUN\s+dotnet\s+publish\s/i.test(line)
            && line.split(/\s+/).includes(projectFile));
        assert.equal(publication.length,1,'Publish must use the selected project');
        const options = publication[0].split(/\s+/);
        assert.equal(options[options.indexOf('-c')+1],'Release');
        const output = options[options.indexOf('-o')+1];
        assert.equal(output,'/app/publish');
        assert.ok(runtime.includes('WORKDIR /app'));
        assert.ok(runtime.includes('COPY --from=build '+output+' .'),'Runtime artifact copy is missing');
        const entryPoints = runtime.filter(line => /^ENTRYPOINT\s/i.test(line));
        assert.equal(entryPoints.length,1);
        assert.deepEqual(JSON.parse(entryPoints[0].replace(/^ENTRYPOINT\s+/i,'')),['dotnet',project+'.dll']);
        assert.equal(runtime.filter(line => /^USER\s/i.test(line)).at(-1),'USER $APP_UID',
            'Declared final stage must retain the application user');
        // The effective image UID, actual image digest, and process health are NOT tested here.
        const ports = runtime.filter(line => /^EXPOSE\s/i.test(line));
        assert.deepEqual(ports,['EXPOSE 8080']);
        assert.ok(runtime.includes('ENV ASPNETCORE_URLS=http://+:8080'));
    });
}
