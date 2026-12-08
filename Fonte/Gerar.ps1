param([string]$Game, [string]$Output, [string]$OriginalDll = (Join-Path $Game 'Mods/FortifyYourBase.TurfWars.dll'))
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
$a = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($OriginalDll, $parameters)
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
$init = ($types | Where-Object FullName -CEQ 'S2_TW.FybCommon.FortifyApi').Methods | Where-Object Name -CEQ 'Init'
$instructions = @($init.Body.Instructions)
$categoryCall = @($instructions | Where-Object { $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -ceq 'CreateCategory' })
$createEntry = @($instructions | ForEach-Object Operand | Where-Object { $_ -is [Mono.Cecil.GenericInstanceMethod] -and $_.Name -ceq 'CreateEntry' -and $_.GenericArguments[0].FullName -ceq 'System.Boolean' })
$refs = @($m.GetMemberReferences())
$getValue = @($refs | Where-Object FullName -CEQ '!0 MelonLoader.MelonPreferences_Entry`1<System.Boolean>::get_Value()')
if ($categoryCall.Count -ne 1 -or $createEntry.Count -ne 1 -or $getValue.Count -ne 1) { throw 'A API de prefer�ncias n�o corresponde � DLL esperada.' }

$displayName = 'TurfWars - By MatheuzPatoo'
$metadata = $a.CustomAttributes | Where-Object { $_.AttributeType.FullName -ceq 'MelonLoader.MelonInfoAttribute' } | Select-Object -First 1
$metadata.ConstructorArguments[1] = [Mono.Cecil.CustomAttributeArgument]::new($m.TypeSystem.String, $displayName)
$metadata.ConstructorArguments[2] = [Mono.Cecil.CustomAttributeArgument]::new($m.TypeSystem.String, '0.0.3')
$metadata.ConstructorArguments[3] = [Mono.Cecil.CustomAttributeArgument]::new($m.TypeSystem.String, 'MatheuzPatoo')

$enumBase = [Mono.Cecil.TypeReference]::new('System', 'Enum', $m, $m.TypeSystem.CoreLibrary)
$language = [Mono.Cecil.TypeDefinition]::new('FortifyTurfWars', 'Language', [Mono.Cecil.TypeAttributes]'Public, Sealed', $enumBase)
$m.Types.Add($language)
$value = [Mono.Cecil.FieldDefinition]::new('value__', [Mono.Cecil.FieldAttributes]'Public, SpecialName, RTSpecialName', $m.TypeSystem.Int32)
$language.Fields.Add($value)
$ordinal = 0
foreach ($name in @('PTBR', 'English')) {
    $choice = [Mono.Cecil.FieldDefinition]::new($name, [Mono.Cecil.FieldAttributes]'Public, Static, Literal, HasDefault', $language)
    $choice.Constant = [int]$ordinal
    $language.Fields.Add($choice)
    $ordinal++
}
$preferenceType = [Mono.Cecil.GenericInstanceType]::new($getValue[0].DeclaringType.ElementType)
$preferenceType.GenericArguments.Add($language)
$readLanguage = [Mono.Cecil.MethodReference]::new('get_Value', $getValue[0].ReturnType, $preferenceType)
$readLanguage.HasThis = $true
$createLanguage = [Mono.Cecil.GenericInstanceMethod]::new($createEntry[0].ElementMethod)
$createLanguage.GenericArguments.Add($language)
$entry = [Mono.Cecil.FieldDefinition]::new('LanguagePreference', [Mono.Cecil.FieldAttributes]'Private, Static', $preferenceType)
$helper.Fields.Add($entry)
$useEnglish = [Mono.Cecil.MethodDefinition]::new('UseEnglish', [Mono.Cecil.MethodAttributes]'Assembly, Static, HideBySig', $m.TypeSystem.Boolean)
$helper.Methods.Add($useEnglish)
$il = $useEnglish.Body.GetILProcessor()
$read = $il.Create([Mono.Cecil.Cil.OpCodes]::Ldsfld, $entry)
$il.Emit([Mono.Cecil.Cil.OpCodes]::Ldsfld, $entry)
$il.Emit([Mono.Cecil.Cil.OpCodes]::Brtrue_S, $read)
$il.Emit([Mono.Cecil.Cil.OpCodes]::Ldc_I4_0)
$il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
$il.Append($read)
$il.Emit([Mono.Cecil.Cil.OpCodes]::Callvirt, $readLanguage)
$il.Emit([Mono.Cecil.Cil.OpCodes]::Ldc_I4_1)
$il.Emit([Mono.Cecil.Cil.OpCodes]::Ceq)
$il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)

$register = [Mono.Cecil.MethodDefinition]::new('Register', [Mono.Cecil.MethodAttributes]'Assembly, Static, HideBySig', $m.TypeSystem.Void)
$register.Parameters.Add([Mono.Cecil.ParameterDefinition]::new('category', [Mono.Cecil.ParameterAttributes]::None, $categoryCall[0].Operand.ReturnType))
$helper.Methods.Add($register)
$reg = $register.Body.GetILProcessor()
$reg.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
$reg.Emit([Mono.Cecil.Cil.OpCodes]::Ldstr, 'Language')
$reg.Emit([Mono.Cecil.Cil.OpCodes]::Ldc_I4_0)
$reg.Emit([Mono.Cecil.Cil.OpCodes]::Ldstr, 'Idioma / Language')
$reg.Emit([Mono.Cecil.Cil.OpCodes]::Ldstr, 'PTBR ou English.')
$reg.Emit([Mono.Cecil.Cil.OpCodes]::Ldc_I4_0)
$reg.Emit([Mono.Cecil.Cil.OpCodes]::Ldc_I4_0)
$reg.Emit([Mono.Cecil.Cil.OpCodes]::Ldnull)
$reg.Emit([Mono.Cecil.Cil.OpCodes]::Ldnull)
$reg.Emit([Mono.Cecil.Cil.OpCodes]::Callvirt, $createLanguage)
$reg.Emit([Mono.Cecil.Cil.OpCodes]::Stsfld, $entry)
$reg.Emit([Mono.Cecil.Cil.OpCodes]::Ret)

$patch = $init.Body.GetILProcessor()
$duplicate = $patch.Create([Mono.Cecil.Cil.OpCodes]::Dup)
$patch.InsertAfter($categoryCall[0], $duplicate)
$patch.InsertAfter($duplicate, $patch.Create([Mono.Cecil.Cil.OpCodes]::Call, $register))
$methods = [Collections.Generic.Dictionary[string,Mono.Cecil.MethodDefinition]]::new([StringComparer]::Ordinal)
$count = 0
$paletteNames = @('Gold', 'Orange', 'Purple', 'Pink', 'Teal', 'White', 'Silver', 'Black')
foreach ($type in $types) {
    if ($type.FullName -cnotmatch '^FortifyTurfWars\.') { continue }
    foreach ($method in $type.Methods) {
        if (!$method.HasBody) { continue }
        $rename = 0
        foreach ($ins in $method.Body.Instructions) {
            if ($ins.OpCode.Code -ne 'Ldstr') { continue }
            $english = [string]$ins.Operand
            if (($english -ceq 'Turf Wars' -and $method.Name -in 'Build','Boot') -or
                ($english -ceq 'Turf' -and $method.Name -ceq 'get_AppTitle')) {
                $ins.Operand = $displayName
                continue
            }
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
                $body.Emit([Mono.Cecil.Cil.OpCodes]::Call,$useEnglish)
                $body.Emit([Mono.Cecil.Cil.OpCodes]::Brtrue_S,$original)
                $body.Emit([Mono.Cecil.Cil.OpCodes]::Ldstr,$portuguese)
                $body.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
                $body.Append($original)
                $body.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
            }
            if ($type.Name -ceq 'YourCrew' -and $method.Name -ceq '.cctor' -and $english -cin $paletteNames) { continue }
            $ins.OpCode = [Mono.Cecil.Cil.OpCodes]::Call
            $ins.Operand = $methods[$english]
            $count++
        }
    }
}
# Recreate only the mod's phone panel when its rendered language is stale.
$app = $m.GetType('FortifyTurfWars.TurfApp')
$build = $app.Methods | Where-Object Name -CEQ 'Build'
$created = $app.Methods | Where-Object Name -CEQ 'OnCreatedUI'
$fill = $app.Methods | Where-Object Name -CEQ 'FillInner'
$gameObject = $build.Parameters[0].ParameterType
$root = [Mono.Cecil.FieldDefinition]::new('_languagePanel', [Mono.Cecil.FieldAttributes]::Private, $gameObject)
$parent = [Mono.Cecil.FieldDefinition]::new('_languageContainer', [Mono.Cecil.FieldAttributes]::Private, $gameObject)
$rendered = [Mono.Cecil.FieldDefinition]::new('_renderedEnglish', [Mono.Cecil.FieldAttributes]::Private, $m.TypeSystem.Boolean)
foreach ($f in @($root, $parent, $rendered)) { $app.Fields.Add($f) }
$refresh = [Mono.Cecil.MethodDefinition]::new('RefreshLanguage', [Mono.Cecil.MethodAttributes]'Private, HideBySig', $m.TypeSystem.Void)
$app.Methods.Add($refresh)
$code = $refresh.Body.GetILProcessor()
$ret = $code.Create([Mono.Cecil.Cil.OpCodes]::Ret)
$unityEquals = $refs | Where-Object FullName -CEQ 'System.Boolean UnityEngine.Object::op_Equality(UnityEngine.Object,UnityEngine.Object)' | Select-Object -First 1
$destroy = $refs | Where-Object FullName -CEQ 'System.Void UnityEngine.Object::Destroy(UnityEngine.Object)' | Select-Object -First 1
$setActive = $refs | Where-Object FullName -CEQ 'System.Void UnityEngine.GameObject::SetActive(System.Boolean)' | Select-Object -First 1
$code.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
$code.Emit([Mono.Cecil.Cil.OpCodes]::Ldfld, $rendered)
$code.Emit([Mono.Cecil.Cil.OpCodes]::Call, $useEnglish)
$code.Emit([Mono.Cecil.Cil.OpCodes]::Beq_S, $ret)
foreach ($f in @($parent, $root)) {
    $code.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
    $code.Emit([Mono.Cecil.Cil.OpCodes]::Ldfld, $f)
    $code.Emit([Mono.Cecil.Cil.OpCodes]::Ldnull)
    $code.Emit([Mono.Cecil.Cil.OpCodes]::Call, [Mono.Cecil.MethodReference]$unityEquals)
    $code.Emit([Mono.Cecil.Cil.OpCodes]::Brtrue_S, $ret)
}
$code.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
$code.Emit([Mono.Cecil.Cil.OpCodes]::Ldfld, $root)
$code.Emit([Mono.Cecil.Cil.OpCodes]::Ldc_I4_0)
$code.Emit([Mono.Cecil.Cil.OpCodes]::Callvirt, [Mono.Cecil.MethodReference]$setActive)
$code.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
$code.Emit([Mono.Cecil.Cil.OpCodes]::Ldfld, $root)
$code.Emit([Mono.Cecil.Cil.OpCodes]::Call, [Mono.Cecil.MethodReference]$destroy)
$code.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
$code.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
$code.Emit([Mono.Cecil.Cil.OpCodes]::Ldfld, $parent)
$code.Emit([Mono.Cecil.Cil.OpCodes]::Call, $created)
$code.Append($ret)
$buildIL = $build.Body.GetILProcessor()
$firstStore = $build.Body.Instructions | Where-Object { $_.OpCode.Code -eq 'Stloc_0' } | Select-Object -First 1
if ($firstStore.Previous.Operand.Name -cne 'Panel') { throw 'A cria��o do painel mudou.' }
$next = $firstStore.Next
foreach ($field in @($parent, $root, $rendered)) {
    $buildIL.InsertBefore($next, $buildIL.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_0))
    $load = switch ($field.Name) {
        '_languageContainer' { $buildIL.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_1) }
        '_languagePanel' { $buildIL.Create([Mono.Cecil.Cil.OpCodes]::Ldloc_0) }
        '_renderedEnglish' { $buildIL.Create([Mono.Cecil.Cil.OpCodes]::Call, $useEnglish) }
    }
    $buildIL.InsertBefore($next, $load)
    $buildIL.InsertBefore($next, $buildIL.Create([Mono.Cecil.Cil.OpCodes]::Stfld, $field))
}
$fillIL = $fill.Body.GetILProcessor()
$first = $fill.Body.Instructions[0]
$fillIL.InsertBefore($first, $fillIL.Create([Mono.Cecil.Cil.OpCodes]::Ldarg_0))
$fillIL.InsertBefore($first, $fillIL.Create([Mono.Cecil.Cil.OpCodes]::Call, $refresh))

# Keep palette names canonical and translate each label when it is displayed.
$paletteText = [Mono.Cecil.MethodDefinition]::new('PaletteText', [Mono.Cecil.MethodAttributes]'Assembly, Static, HideBySig', $m.TypeSystem.String)
$paletteText.Parameters.Add([Mono.Cecil.ParameterDefinition]::new('name', [Mono.Cecil.ParameterAttributes]::None, $m.TypeSystem.String))
$helper.Methods.Add($paletteText)
$pal = $paletteText.Body.GetILProcessor()
$equals = $refs | Where-Object FullName -CEQ 'System.Boolean System.String::op_Equality(System.String,System.String)' | Select-Object -First 1
foreach ($name in $paletteNames) {
    $miss = $pal.Create([Mono.Cecil.Cil.OpCodes]::Nop)
    $pal.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
    $pal.Emit([Mono.Cecil.Cil.OpCodes]::Ldstr, $name)
    $pal.Emit([Mono.Cecil.Cil.OpCodes]::Call, [Mono.Cecil.MethodReference]$equals)
    $pal.Emit([Mono.Cecil.Cil.OpCodes]::Brfalse_S, $miss)
    $pal.Emit([Mono.Cecil.Cil.OpCodes]::Call, $methods[$name])
    $pal.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    $pal.Append($miss)
}
$pal.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
$pal.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
foreach ($t in @($app, $m.GetType('FortifyTurfWars.YourCrew'))) {
    foreach ($method in $t.Methods | Where-Object Name -in 'BuildCrew','SetColour','Close','DrawGui') {
        $il = $method.Body.GetILProcessor()
        foreach ($i in @($method.Body.Instructions)) {
            if ($i.Operand -is [Mono.Cecil.FieldReference] -and $i.Operand.FullName -ceq '!0 System.ValueTuple`2<System.String,UnityEngine.Color>::Item1') {
                $il.InsertAfter($i, $il.Create([Mono.Cecil.Cil.OpCodes]::Call, $paletteText))
            }
            if ($i.Operand -is [Mono.Cecil.Cil.Instruction] -and $i.OpCode.Code.ToString().EndsWith('_S')) {
                $i.OpCode = [Mono.Cecil.Cil.OpCodes].GetField($i.OpCode.Code.ToString().Substring(0, $i.OpCode.Code.ToString().Length - 2)).GetValue($null)
            }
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





