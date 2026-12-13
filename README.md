# Ritmo Foco

Aplicativo de foco para Windows x64 com perfis locais, bloqueio temporário de domínios e confirmação por digitação para liberação antecipada.

## Compilar e instalar

1. No Windows x64, execute `Compilar.cmd`.
2. No Windows PowerShell de 64 bits, aberto como administrador na pasta do projeto, execute o seguinte comando após conferir a origem do código.

   ```powershell
   .\Instalar.ps1 -Sha256 (Get-FileHash -LiteralPath .\RitmoFoco.exe -Algorithm SHA256).Hash
   ```

   O comando acima serve para uma compilação própria. Para um binário recebido, compare com o SHA-256 fornecido separadamente pelo editor.

3. Abra **Ritmo Foco** pelo menu Iniciar. O executável é instalado em `Arquivos de Programas\Ritmo Foco`. Para remover a instalação, termine a sessão ativa, feche o aplicativo e execute `.\Instalar.ps1 -Desinstalar` como administrador.

O código compila sem dependências externas usando o compilador do .NET Framework 4.x do Windows. A compilação de desenvolvimento ainda depende de certificado do editor para uma distribuição comercial assinada.

## Teste guiado

Abra **Teste de 1 minuto** na tela de preparação. A prévia lista os endereços de demonstração `example.org` e `www.example.org`. O teste usa o mesmo bloqueio das sessões normais. Na liberação, o app confere se as regras foram removidas e verifica o acesso aos dois endereços por HTTPS. Se a rede impedir a verificação, o app informa isso separadamente.

O cronômetro flutuante fica acima das outras janelas durante a sessão. Use o X para ocultá-lo ou o botão **Mostrar cronômetro** para trazê-lo de volta. Se fechar o Ritmo Foco durante o teste, o Agendador de Tarefas continua cuidando da liberação e o app confere o resultado quando for reaberto.

## Segurança

- A interface comum delega alterações do sistema a um auxiliar elevado. O auxiliar exibe e confere a frase antes de liberar uma sessão ativa.
- O auxiliar só funciona a partir da instalação com permissões protegidas. O instalador confere o SHA-256 antes de publicar o executável na pasta de instalação.
- Uma tarefa de recuperação independente trata sessões vencidas na inicialização do Windows e a cada cinco minutos. O bloqueio altera o arquivo `hosts` e limpa o cache do resolvedor local. Conexões já abertas ou aplicativos que usam resolução de nomes própria podem escapar do bloqueio.
- O Ritmo Foco ajuda a manter um compromisso pessoal. Administradores do Windows continuam com controle sobre o sistema.

## Testes

`TestSession.ps1` exercita o mecanismo de bloqueio em um arquivo temporário. `Check.cs` contém as verificações da interface, dos perfis e da decisão de liberação. Valide a instalação e a recuperação agendada em um Windows de teste antes de distribuir.
