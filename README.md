# Turf Of Wars – By MatheuzPatoo

Tradução PT-BR do Turf Wars 1.4.4, mod da Wood Studios para Schedule I.

## Instalação

Use Schedule I IL2CPP com MelonLoader 0.7.3, S1API 3.2.3 (fork do Bars) e o pacote original do Turf Wars 1.4.4. Com o jogo fechado, faça uma cópia da DLL original e copie `Mods/FortifyYourBase.TurfWars.dll` deste repositório para a pasta `Mods` do jogo.

Português brasileiro é o padrão. Para usar inglês, copie `Ingles/UserData/TurfWars.en.txt` para a pasta `UserData` do jogo e reinicie. Para voltar ao português, remova o arquivo e reinicie.

## Desenvolvimento

Edite `Fonte/textos.txt` em UTF-8, com uma entrada `original|tradução` por linha. Rode o comando abaixo no PowerShell 7 a partir da raiz do repositório. O caminho em `-Game` deve apontar para uma instalação com a DLL original do Turf Wars.

```powershell
./Fonte/Gerar.ps1 -Game 'C:\Program Files (x86)\Steam\steamapps\common\Schedule I' -Output (Join-Path $PWD 'Mods\FortifyYourBase.TurfWars.dll')
```

A DLL publicada mantém o alvo .NET 6. O teste da tradução dentro do jogo está pendente.
