# GTA VI Launcher

- Use C#/.NET 10 e WPF. Mantenha a execução, configurações e snapshots em Launcher.Core.
- Desktop e Direct compartilham a configuração relativa ao diretório dos executáveis. Um atalho guarda um GUID de perfil e o launcher visual começa sem seleção.
- Use a documentação versionada do Clancy para flags e variáveis. Não distribua ou edite os binários, o launcher.ini, ou os assets do Clancy e do jogo.
- O backup inclui saves e storage. Confirme SHA-256 antes de publicar cópias. Restaure para uma pasta nova e só troque o perfil ativo após validação. Não faça testes com os saves do usuário.
- A cópia local do Drive e o upload remoto exigem verificações distintas.
- Execute `dotnet build`, `dotnet run --project tests/Launcher.Core.Tests` e `scripts/Publish.ps1`.
