# 4. O que "reenviar" garante, e até quando

Aceita em janeiro de 2027.

## Decisão

Reenviar é devolver a mensagem à fila de onde ela veio, com o mesmo id, e anotar isso [numa transação](../../src/AdminApi/Resending/ResendRunner.cs) que fica aberta até o broker confirmar.

- **Direto para a fila** em que ela falhou, e não pela exchange do evento.
- **Com `mandatory`.** Sem isso, o broker confirma e descarta a mensagem de uma fila que não existe mais.
- **Uma por vez.** Dá para parar no meio, e um reenvio interrompido por uma queda continua de onde estava.

A confirmação do broker só diz que a mensagem está na fila. Quem avisa que ela foi processada é o serviço que a processou, com um [evento](../../src/ServiceDefaults/ResentFilter.cs). Até lá a tela diz só "devolvida à fila".

## O que não garante

- **Uma entrega só.** Se houver uma queda entre a confirmação e o commit, a mensagem é enviada de novo. Um broker sem disco ou sem memória segura quem publica, e cada tentativa sem confirmação também deixa uma cópia. Quem consome aguenta a repetição.
- **Ordem** entre as mensagens.
- **Que ainda faça sentido.** Reenviar na quinta uma cobrança de segunda cobra na quinta.

## Até quando é seguro reenviar uma cobrança

Duas coisas impedem a segunda cobrança: a linha em `charges`, que não expira, e a chave no provedor, que expira. A Stripe apaga as chaves [a partir de 24 horas](https://docs.stripe.com/api/idempotent_requests) e trata a próxima requisição como nova.

O caso perigoso é o da cobrança que o provedor fez e cuja resposta ninguém entendeu. Não há linha, só a chave. Se a cobrança for reenviada depois do prazo, o provedor cobra outra vez. Por isso, quando há cobranças com mais de um dia, o console avisa ao lado dos botões, antes mesmo do teste com uma: o certo é olhar o extrato do provedor primeiro. Antes do reenvio do grupo inteiro, o console diz também por quanto tempo a chave costuma valer.

O simulador só perde as chaves quando reinicia. Reiniciá-lo antes do reenvio reproduz este caso, mas o extrato dele também recomeça do zero, então a cobrança em dobro não aparece.

## Alternativa rejeitada

Publicar o evento de novo pela exchange. Os serviços que não tiveram problema receberiam a mensagem outra vez.

## Custo

Dois estados no lugar de um, e um evento a mais em todo serviço. Se esse evento se perder, a falha fica como "devolvida" até alguém a descartar.

Testes: [ResendTests](../../tests/IntegrationTests/ResendTests.cs) e [GroupResendTests](../../tests/IntegrationTests/GroupResendTests.cs).
