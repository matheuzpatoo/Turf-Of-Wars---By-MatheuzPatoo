param([string]$Game, [string]$Output)
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $Game 'MelonLoader/net6/Mono.Cecil.dll')
$resolver = [Mono.Cecil.DefaultAssemblyResolver]::new()
foreach ($folder in @('MelonLoader/net6','MelonLoader/Il2CppAssemblies','Mods','Plugins','UserLibs')) {
    $resolver.AddSearchDirectory((Join-Path $Game $folder))
}
$runtime = Get-ChildItem 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App' -Directory -Filter '6.*' | Sort-Object Name -Descending | Select-Object -First 1
if ($runtime) { $resolver.AddSearchDirectory($runtime.FullName) }
$parameters = [Mono.Cecil.ReaderParameters]::new()
$parameters.AssemblyResolver = $resolver
$a = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $Game 'Mods/FortifyYourBase.TurfWars.dll'), $parameters)
$m = $a.MainModule
$types = @($m.GetTypes())
if($types.FullName -contains 'FortifyTurfWars.Localization') { throw 'Use a DLL original como entrada.' }
$lookup = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
Get-Content -LiteralPath (Join-Path $PSScriptRoot 'textos.txt') -Encoding utf8 | ForEach-Object {
    $parts = $_.Split('|', 2)
    if ($parts.Count -eq 2) { $lookup.Add($parts[0].Replace('\n', "`n"), $parts[1].Replace('\n', "`n")) }
}
$helper = [Mono.Cecil.TypeDefinition]::new('FortifyTurfWars', 'Localization', [Mono.Cecil.TypeAttributes]'NotPublic, Abstract, Sealed', $m.TypeSystem.Object)
$m.Types.Add($helper)
$field = [Mono.Cecil.FieldDefinition]::new('English', [Mono.Cecil.FieldAttributes]'Private, Static, InitOnly', $m.TypeSystem.Boolean)
$helper.Fields.Add($field)
$ctor = [Mono.Cecil.MethodDefinition]::new('.cctor', [Mono.Cecil.MethodAttributes]'Private, Static, SpecialName, RTSpecialName', $m.TypeSystem.Void)
$helper.Methods.Add($ctor)
$refs = @($m.GetMemberReferences())
$userData = $refs | Where-Object FullName -EQ 'System.String MelonLoader.Utils.MelonEnvironment::get_UserDataDirectory()' | Select-Object -First 1
$combine = $refs | Where-Object FullName -EQ 'System.String System.IO.Path::Combine(System.String,System.String)' | Select-Object -First 1
$exists = $refs | Where-Object FullName -EQ 'System.Boolean System.IO.File::Exists(System.String)' | Select-Object -First 1
$il = $ctor.Body.GetILProcessor()
$il.Emit([Mono.Cecil.Cil.OpCodes]::Call,[Mono.Cecil.MethodReference]$userData)
$il.Emit([Mono.Cecil.Cil.OpCodes]::Ldstr,'TurfWars.en.txt')
$il.Emit([Mono.Cecil.Cil.OpCodes]::Call,[Mono.Cecil.MethodReference]$combine)
$il.Emit([Mono.Cecil.Cil.OpCodes]::Call,[Mono.Cecil.MethodReference]$exists)
$il.Emit([Mono.Cecil.Cil.OpCodes]::Stsfld,$field)
$il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
$methods = [Collections.Generic.Dictionary[string,Mono.Cecil.MethodDefinition]]::new([StringComparer]::Ordinal)
$count = 0
foreach ($type in $types) {
    if ($type.FullName -cnotmatch '^FortifyTurfWars\.') { continue }
    foreach ($method in $type.Methods) {
        if (!$method.HasBody) { continue }
        $rename = 0
        foreach ($ins in $method.Body.Instructions) {
            if ($ins.OpCode.Code -ne 'Ldstr') { continue }
            $english = [string]$ins.Operand
            $portuguese = ''
            if ($english -ceq 'Rename' -and $method.FullName -match 'TurfApp::BuildCrew') {
                $rename++
                if ($rename -ne 2) { continue }
                $portuguese = 'Renomear'
            } elseif (!$lookup.TryGetValue($english,[ref]$portuguese)) { continue }
            if ($english -ceq 'Turf Wars' -and $method.Name -ne 'Build') { continue }
            if ($english -ceq 'Turf' -and $method.Name -notin 'get_AppTitle','get_IconLabel') { continue }
            if (!$methods.ContainsKey($english)) {
                $translation = [Mono.Cecil.MethodDefinition]::new("Text$($methods.Count)", [Mono.Cecil.MethodAttributes]'Assembly, Static, HideBySig', $m.TypeSystem.String)
                $helper.Methods.Add($translation)
                $methods.Add($english,$translation)
                $body = $translation.Body.GetILProcessor()
                $original = $body.Create([Mono.Cecil.Cil.OpCodes]::Ldstr,$english)
                $body.Emit([Mono.Cecil.Cil.OpCodes]::Ldsfld,$field)
                $body.Emit([Mono.Cecil.Cil.OpCodes]::Brtrue_S,$original)
                $body.Emit([Mono.Cecil.Cil.OpCodes]::Ldstr,$portuguese)
                $body.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
                $body.Append($original)
                $body.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
            }
            $ins.OpCode = [Mono.Cecil.Cil.OpCodes]::Call
            $ins.Operand = $methods[$english]
            $count++
        }
    }
}
if ($count -lt 100) { throw "Textos insuficientes identificados: $count" }
$a.Write($Output)
$b = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($Output)
if (($m.AssemblyReferences.FullName -join '|') -cne ($b.MainModule.AssemblyReferences.FullName -join '|')) { throw 'As refer�ncias mudaram.' }
"Textos �nicos: $($methods.Count); ocorr�ncias: $count; assembly: $($b.Name.FullName)"
$b.Dispose()
$a.Dispose()


