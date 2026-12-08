using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(TurfWarsTraducao.TraducaoMod), "TurfWars PT-BR - By MatheuzPatoo", "1.0.0", "MatheuzPatoo")]
[assembly: MelonGame("TVGS", "Schedule I")]

namespace TurfWarsTraducao
{
    public enum Idioma { PTBR, English }

    public sealed class TraducaoMod : MelonMod
    {
        private const string Original = "FortifyYourBase.TurfWars";
        private static readonly Dictionary<string, string> Textos = new(StringComparer.Ordinal);
        private static MelonPreferences_Entry<Idioma> idioma;
        private static MethodInfo build;
        private static TraducaoMod mod;
        private bool pendente;
        private static readonly ConditionalWeakTable<object, PainelTraduzido> Paineis = new();

        private sealed class PainelTraduzido
        {
            internal GameObject Container;
            internal GameObject Root;
            internal Idioma Idioma;
            internal bool Reconstruindo;
        }

        public override void OnInitializeMelon()
        {
            mod = this;
            pendente = true;
        }

        public override void OnUpdate()
        {
            if (!pendente) return;
            pendente = false;
            Aplicar();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Aplicar()
        {
            try
            {
                var original = AppDomain.CurrentDomain.GetAssemblies()
                    .SingleOrDefault(asm => asm.GetName().Name == Original);
                using var alvos = AbrirRecurso("alvos.txt");
                var versao = Guid.Parse(alvos.ReadLine());
                if (original == null || original.ManifestModule.ModuleVersionId != versao ||
                    original.GetType("FortifyTurfWars.Localization") != null)
                {
                    LoggerInstance.Warning("Instale a DLL original do TurfWars 1.4.4 IL2CPP antes de usar o complemento de tradução.");
                    return;
                }

                using var traducoes = AbrirRecurso("textos.txt");
                string linha;
                while ((linha = traducoes.ReadLine()) != null)
                {
                    int divisor = linha.IndexOf('|');
                    if (divisor < 0) continue;
                    Textos.Add(linha.Substring(0, divisor).Replace("\\n", "\n"),
                        linha.Substring(divisor + 1).Replace("\\n", "\n"));
                }
                idioma = MelonPreferences.CreateCategory("MatheuzPatoo_TurfWars_Traducao", "TurfWars PT-BR")
                    .CreateEntry("Language", Idioma.PTBR, "Idioma / Language");

                var tipo = original.GetType("FortifyTurfWars.TurfApp", true);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                build = tipo.GetMethod("Build", flags, null, new[] { typeof(GameObject) }, null)
                    ?? throw new MissingMethodException(tipo.FullName, "Build");
                var fill = tipo.GetMethod("FillInner", flags, null, Type.EmptyTypes, null)
                    ?? throw new MissingMethodException(tipo.FullName, "FillInner");

                var transpiler = new HarmonyMethod(typeof(TraducaoMod), nameof(TraduzirInstrucoes));
                int quantidade = 0;
                while ((linha = alvos.ReadLine()) != null)
                {
                    var metodo = original.ManifestModule.ResolveMethod(int.Parse(linha));
                    LoggerInstance.Msg("Aplicando tradução: " + metodo.DeclaringType.Name + "." + metodo.Name);
                    HarmonyInstance.Patch(metodo, transpiler: transpiler);
                    quantidade++;
                }
                HarmonyInstance.Patch(build, prefix: new HarmonyMethod(typeof(TraducaoMod), nameof(AntesDeCriarPainel)),
                    postfix: new HarmonyMethod(typeof(TraducaoMod), nameof(DepoisDeCriarPainel)));
                HarmonyInstance.Patch(fill, prefix: new HarmonyMethod(typeof(TraducaoMod), nameof(AtualizarIdioma)));
                LoggerInstance.Msg($"Tradução aplicada a {quantidade} métodos do TurfWars original.");
            }
            catch (Exception ex)
            {
                HarmonyInstance.UnpatchSelf();
                LoggerInstance.Error("Falha ao aplicar a tradução do TurfWars: " + ex);
            }
        }

        private static StreamReader AbrirRecurso(string nome) =>
            new(typeof(TraducaoMod).Assembly.GetManifestResourceStream(nome) ??
                throw new FileNotFoundException(nome));

        public static string Traduzir(string original, string portugues) =>
            idioma?.Value == Idioma.English ? original : portugues;

        private static IEnumerable<CodeInstruction> TraduzirInstrucoes(
            IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var traduzir = AccessTools.Method(typeof(TraducaoMod), nameof(Traduzir));
            int rename = 0;
            foreach (var ins in instructions)
            {
                if (ins.opcode != OpCodes.Ldstr || !(ins.operand is string literal))
                {
                    yield return ins;
                    continue;
                }
                string traducao;
                if (literal == "Turf" && __originalMethod.DeclaringType.Name == "TurfApp" &&
                    (__originalMethod.Name == "get_AppTitle" || __originalMethod.Name == "get_IconLabel"))
                    traducao = "Território";
                else if (literal == "Rename" && __originalMethod.Name == "BuildCrew" && ++rename == 2)
                    traducao = "Renomear";
                else if (literal == "Turf" || (literal == "Turf Wars" && __originalMethod.Name != "Build") ||
                    !Textos.TryGetValue(literal, out traducao))
                {
                    yield return ins;
                    continue;
                }
                var chamada = new CodeInstruction(OpCodes.Call, traduzir);
                chamada.blocks.AddRange(ins.blocks.Where(block => block.blockType == ExceptionBlockType.EndExceptionBlock));
                ins.blocks.RemoveAll(block => block.blockType == ExceptionBlockType.EndExceptionBlock);
                yield return ins;
                yield return new CodeInstruction(OpCodes.Ldstr, traducao);
                yield return chamada;
            }
        }

        private static void AntesDeCriarPainel(GameObject __0, out int __state) =>
            __state = __0 != null ? __0.transform.childCount : 0;

        private static void DepoisDeCriarPainel(object __instance, GameObject __0, int __state)
        {
            if (__0 == null || __0.transform.childCount <= __state) return;
            var painel = Paineis.GetValue(__instance, _ => new PainelTraduzido());
            painel.Container = __0;
            painel.Root = __0.transform.GetChild(__state).gameObject;
            painel.Idioma = idioma.Value;
        }

        private static void AtualizarIdioma(object __instance)
        {
            if (!Paineis.TryGetValue(__instance, out var painel) || painel.Reconstruindo ||
                painel.Idioma == idioma.Value || painel.Container == null || painel.Root == null ||
                !painel.Container.activeInHierarchy) return;

            var anterior = painel.Root;
            painel.Reconstruindo = true;
            try
            {
                build.Invoke(__instance, new object[] { painel.Container });
                if (painel.Root != anterior)
                {
                    anterior.SetActive(false);
                    UnityEngine.Object.Destroy(anterior);
                }
            }
            catch (Exception ex)
            {
                mod.LoggerInstance.Warning("Falha ao atualizar o idioma da tela TurfWars: " + ex.GetBaseException().Message);
            }
            finally
            {
                painel.Idioma = idioma.Value;
                painel.Reconstruindo = false;
            }
        }
    }
}
