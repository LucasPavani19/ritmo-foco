# Desenvolvimento do Ritmo Foco

## Compilar o aplicativo e o instalador

1. No Windows x64, execute `Compilar.cmd`.
2. Com NSIS 3.13 ou posterior disponível, execute no PowerShell:

   ```powershell
   .\Compilar-Instalador.ps1
   ```

   Se `makensis.exe` estiver fora do PATH, informe o caminho com `-Makensis`. O instalador compilado aparece em `dist`.

## Instalação manual para desenvolvimento

No Windows PowerShell de 64 bits, aberto como administrador na pasta do projeto, execute o seguinte comando após conferir a origem do código.

   ```powershell
   .\Instalar.ps1 -Sha256 (Get-FileHash -LiteralPath .\RitmoFoco.exe -Algorithm SHA256).Hash
   ```

   O comando acima serve para uma compilação própria. Para um binário recebido, compare com o SHA-256 fornecido separadamente pelo editor.

Abra **Ritmo Foco** pelo menu Iniciar. O executável é instalado em `Arquivos de Programas\Ritmo Foco`. Para remover a instalação manual, mantenha Session.ps1 junto ao instalador, feche o aplicativo e execute `.\Instalar.ps1 -Desinstalar` como administrador.

O código compila sem dependências externas usando o compilador do .NET Framework 4.x do Windows. A compilação de desenvolvimento ainda depende de certificado do editor para uma distribuição comercial assinada.

## Testes

No Windows PowerShell 5.1 x64, na raiz do projeto, execute os comandos abaixo. Os testes de bloqueio usam um arquivo temporário. A suíte gráfica precisa de uma área de trabalho interativa.

```powershell
.\Compilar.cmd test
.\dist\RitmoFoco.Check.exe
.\dist\RitmoFoco.Check.exe --audio
.\dist\RitmoFoco.Check.exe --focus
.\TestSession.ps1
.\TestRollback.ps1
```

Em **Testar abertura da frase**, clique no botão da janela de teste. O teste abre um segundo processo e verifica o primeiro plano, a janela proprietária, o campo de digitação e a expiração. Os processos de teste têm o mesmo nível de permissão.

Antes de promover uma versão a estável, valide em uma VM Windows limpa com UAC e Defender ativos. Instale, inicie uma sessão curta com um domínio de teste, confirme o bloqueio e o retorno do acesso no navegador. Teste a recuperação após falha da tarefa principal, a atualização durante uma sessão sem prazo e a remoção durante o foco. Confira se os perfis foram preservados e se as entradas do aplicativo saíram do hosts.

## Compilação pelo GitHub Actions

O workflow **Compilação Windows** roda em pushes para main, tags v* e pull requests para main. Também pode ser iniciado manualmente pela aba Actions. Em uma tag, o número deve corresponder à versão do produto.

Quando o workflow passa, baixe **RitmoFoco-Windows-x64** em **Artifacts** na página da execução. O pacote inclui o instalador sem assinatura digital e o SHA-256. A publicação como release é feita separadamente. Os testes gráficos e a validação de instalação real continuam sendo executados em uma sessão Windows interativa.
