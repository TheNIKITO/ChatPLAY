# ChatPLAY

Chat da **Twitch** e do **YouTube** juntos numa doca do **OBS**, com emotes.

- Emotes da Twitch, 7TV, BTTV e FFZ, e emojis personalizados do YouTube
- Não pede login, chave de API nem conta de desenvolvedor
- Leve: um programa Windows pequeno (uns 30 MB de memória, quase nada de processador)
- Se um moderador apaga uma mensagem ou bane alguém, ela some da doca também

## Como usar

1. Baixe o **ChatPLAY.exe** em [Releases](../../releases) e abra.
2. Na janela, coloque o seu canal da Twitch e/ou do YouTube e clique em **Salvar canais**.
3. Clique em **Copiar** para copiar o endereço `http://127.0.0.1:4545/doca`.
4. No OBS: menu **Docas → Docas de navegador personalizadas**, nome `ChatPLAY`, cole o endereço e clique em **Aplicar**.
5. A janela do ChatPLAY mostra **Conexão feita com o OBS ✓**.

Fechar a janela deixa o ChatPLAY rodando perto do relógio. Para sair de verdade, clique com o botão direito no ícone e escolha **Sair**.
Marque **Abrir junto com o Windows** para ele já estar pronto quando o OBS abrir.

### YouTube

Coloque `@seucanal` ou o link do canal. O ChatPLAY acha sozinho a live que estiver no ar e procura de novo a cada minuto quando não tem live.
Também dá para colar o link direto de uma live.

## Compilar

Precisa do .NET 9 SDK.

```powershell
dotnet publish -c Release -o dist
```
