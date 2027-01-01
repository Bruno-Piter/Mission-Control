# 5. Ficar no MassTransit 8

Aceita em janeiro de 2027.

A versão 9 exige licença comercial. A 8 continua Apache-2.0, mas o suporte oficial terminou em 31/12/2026, segundo o [FAQ](https://massient.com/#faq) e o [anúncio](https://github.com/MassTransit/MassTransit/blob/v8.5.8/doc/content/1.introduction/v9-announcement.md) dos autores.

## Decisão

Ficar na 8.5.13, a última da linha, com a versão escrita [num arquivo só](../../Directory.Packages.props).

## Alternativas rejeitadas

- **MassTransit 9.** Quem clonasse o repositório precisaria de uma licença para rodar.
- **Wolverine, ou só o cliente do RabbitMQ.** Seria reescrever topologia, tentativas e outbox para chegar ao mesmo comportamento. É a saída, se aparecer uma falha de segurança que a 8 não vai corrigir.

## Custo

- Não há mais correções prometidas. O build avisa quando um pacote entra na lista de vulnerabilidades do NuGet, e é preciso olhar esse aviso.
- A [imagem](https://github.com/MassTransit/docker-rabbitmq/blob/master/Dockerfile) que os autores usam nos testes traz o RabbitMQ 4.3, e aqui ele é 4.4. Quem cobre a diferença são os testes de integração, que usam o broker e o banco de verdade.
- A troca, no dia em que vier, mexe em [Messaging.cs](../../src/ServiceDefaults/Messaging.cs), nos filtros ao lado dele, nos hosts e consumidores, no outbox da `order-api` e no código de apoio aos testes. O console lê e reenvia com o cliente puro do RabbitMQ, mas conhece o envelope e os headers de falha do MassTransit.
