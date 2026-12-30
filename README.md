# Bateria e configurações do AULA F75

App para Windows que mostra a bateria do teclado **AULA F75** e muda as configurações dele: luzes, cores, teclas e atalhos.

![Tela de configuração](docs/tela.png)

> Projeto independente, sem ligação com a AULA. Foi testado em um único teclado. Use por sua conta e risco.

## Funciona no meu teclado?

Só no **AULA F75 sem fio** (com receptor 2.4G). Outros modelos da AULA usam os mesmos números USB, por isso o app confere o código do teclado antes de ler ou gravar as configurações e recusa os outros.

| | Identificação USB |
|---|---|
| Receptor 2.4G | `3554:FA09` |
| Teclado no cabo | `258A:010C` |

O Bluetooth não é suportado.

## O que faz

**Bateria** (com a chave do teclado em 2.4G)
- Porcentagem e se está carregando, na janela e no ícone perto do relógio.
- Aviso quando chega a 20%.
- Opção de iniciar com o Windows.

**Configurações**
- **Iluminação:** efeito, brilho, velocidade, cor e luz lateral.
- **Cores por tecla:** clique ou arraste para pintar.
- **Teclas:** troque por outra tecla, atalho, mídia, mouse ou função, na camada normal e com `Fn`.
- **Aparelho:** tempo para dormir, botão giratório, sistema, filtro de toque duplo e bloqueio da tecla Windows.
- **Backup:** salvar, carregar e voltar ao original.

**Giro do botão** (só com o app aberto)
- Rolar a página, rolar para os lados, zoom, trocar de faixa ou teclas à sua escolha.
- Escolha em **Aparelho > Giro, com o app aberto**. Vale na hora, sem o cabo, desde que o **Botão giratório** esteja em Volume.
- As teclas de volume deste teclado passam a fazer o mesmo que o giro. O volume de outros aparelhos não muda.
- Não funciona sobre janelas abertas como administrador.

## Instalar

Precisa de Windows 10 ou 11 de 64 bits.

1. Baixe o `BateriaTeclado.zip` na [página de versões](https://github.com/Pedrov-Santos/bateria-teclado-aula-f75/releases/latest).
2. Extraia numa pasta em que você possa gravar, como Documentos. O app guarda o backup do teclado nessa pasta.
3. Abra o `BateriaTeclado.exe`.

O arquivo não é assinado, então o Windows pode mostrar um aviso ao abrir. Se preferir, gere o app você mesmo.

### Gerar a partir do código

Não é preciso instalar nada: o compilador já vem no Windows. Clique em **Code > Download ZIP**, extraia, abra o PowerShell na pasta e rode:

```powershell
powershell -ExecutionPolicy Bypass -File compilar.ps1
```

### Encerrar

Fechar a janela não encerra o app. Para encerrar, clique com o botão direito no ícone perto do relógio e escolha **Sair**.

## Mudar as configurações

1. Conecte o cabo USB e mude a chave do teclado para o modo USB. O cabo precisa ser de dados; alguns só carregam.
2. Espere o app ler o teclado. Na primeira vez, ele salva um backup em `backups/original-cabo.f75`. **Não apague esse arquivo.**
3. Faça as mudanças e clique em **Aplicar no teclado**. Não digite nem tire o cabo até terminar.
4. Volte a chave para 2.4G. As configurações ficam guardadas no teclado.

No 2.4G, o app mostra as configurações só para consulta.

### Por que não grava pelo 2.4G?

Pacotes se perdem no rádio. Segundo o projeto [aula-f75-hub](https://github.com/bakiakyol/aula-f75-hub), uma gravação assim deixou um F75 sem digitar até o firmware ser regravado. Por isso este app só grava pelo cabo e confere cada gravação lendo de volta.

## Se algo der errado

- **Desfazer tudo:** em **Aparelho**, clique em **Voltar ao original** e depois em **Aplicar no teclado**.
- **Padrão de fábrica:** segure `Fn + Esc` no teclado. Apaga suas configurações.
- **O teclado não aparece no cabo:** confira se a chave está em USB e teste outro cabo.
- **A bateria não aparece:** ponha a chave em 2.4G e aperte uma tecla para acordar o teclado.

Para ver a bateria sem o app, com a chave em 2.4G, segure `Fn + B`: as teclas de `1` a `0` acendem, cada uma valendo 10%.

## O que não faz

- Gravar macros: não há comando confirmado para isso pelo cabo.
- Gravar no teclado outra função para o giro do botão. No próprio teclado, só há volume e iluminação; as outras funções dependem do app aberto.
- Mostrar a bateria no modo USB.
- Mostrar a bateria na luz ao lado do `Esc`, que só tem quatro modos fixos.

## O que já foi testado

Num AULA F75 real: leitura da bateria, leitura das configurações pelo cabo e pelo 2.4G, e gravação com restauração de luz lateral, efeito, paleta, cores por tecla e um atalho com `Fn`. No giro do botão, zoom e rolagem da página, com o teclado no cabo.

Ainda sem teste no teclado: giro do botão no 2.4G, rolagem para os lados, troca de faixa, teclas à escolha e volume de outros aparelhos; tempo para dormir, sistema, filtro de toque duplo, bloqueio da tecla Windows e troca de teclas da camada normal.

## Código

| Arquivo | Conteúdo |
|---|---|
| `BateriaTeclado.cs` | Bateria, ícone e janela principal |
| `Configurar.cs` | Tela de configuração |
| `F75.cs` | Leitura e gravação pelo cabo, backup |
| `Consulta24G.cs` | Leitura pelo 2.4G, sem nenhuma gravação |
| `Giro.cs` | Funções do giro do botão no Windows |
| `Tabelas.cs` | Efeitos, posições das teclas e ações |

Se for mexer no código, leia antes as regras de segurança no início de `F75.cs`. Alguns comandos desse teclado alteram o firmware.

## Créditos e licença

Licença [MIT](LICENSE). O protocolo do teclado vem do trabalho de outros projetos de código aberto, listados em [LICENCAS.txt](LICENCAS.txt).
