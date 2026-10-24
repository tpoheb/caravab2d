using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Граничные случаи колоды; каждый сценарий отображается отдельно в отчёте.</summary>
public static class DeckRegressionChecks
{
    private sealed class Card : ICard
    {
        public string CardName => "TestCard";
        public string Description => "";
        public CardDeckType DeckType => CardDeckType.Shadow;
    }

    public static void Register(Action<string, Action> add)
    {
        add("Колода: дубли, null и удаление", CheckMembership);
        add("Колода: фильтр и неположительные веса", CheckEligibility);
        add("Колода: сумма весов больше int.MaxValue", CheckLargeWeights);
        add("Колода: перемешивание сохраняет состав", CheckShuffle);
        add("Колода: воспроизводимость по seed", CheckDeterminism);
    }

    private static void CheckMembership()
    {
        var deck = new CardDeck();
        var card = new Card();
        deck.AddRange(new ICard[] { null, card, card });
        Require(deck.Count == 1 && ReferenceEquals(deck.Peek(), card), "Добавление создало дубль или null.");
        Require(deck.Peek() == card && deck.Count == 1, "Предпросмотр изменил колоду.");
        Require(!deck.Take(new Card()) && deck.Count == 1, "Удаление чужой карты изменило колоду.");
        Require(deck.Take(card) && !deck.Take(card) && deck.IsEmpty, "Карта должна удаляться ровно один раз.");
        Require(deck.Peek() == null && deck.Draw() == null, "Пустая колода вернула карту.");
        deck.Add(card); deck.Clear(); deck.Clear();
        Require(deck.Count == 0 && deck.Cards.Count == 0, "Очистка оставила карты.");
    }

    private static void CheckEligibility()
    {
        var deck = new CardDeck();
        var allowed = new Card(); var excluded = new Card(); var zero = new Card(); var negative = new Card();
        deck.AddRange(new ICard[] { excluded, zero, negative, allowed });
        ICard drawn = deck.Draw(c => c != excluded, c => c == zero ? 0 : c == negative ? -5 : 1);
        Require(drawn == allowed && deck.Count == 3, "Выбрана запрещённая карта или карта с неположительным весом.");
        Require(deck.Draw(c => c != excluded, c => c == negative ? -5 : 0) == null && deck.Count == 3,
            "Неудачный розыгрыш должен сохранять колоду.");
        Require(deck.Draw(c => c == excluded) == excluded && deck.Count == 2, "Фильтрация удалила другую карту.");
    }

    private static void CheckLargeWeights()
    {
        var cards = new ICard[] { new Card(), new Card(), new Card() };
        for (int seed = 0; seed < 64; seed++)
        {
            UnityEngine.Random.InitState(seed);
            var deck = new CardDeck(); deck.AddRange(cards);
            var remaining = new HashSet<ICard>(cards);
            while (!deck.IsEmpty)
                Require(remaining.Remove(deck.Draw(null, _ => int.MaxValue)), "Переполнение суммы весов или повтор карты.");
            Require(remaining.Count == 0, "Не все карты вытянуты.");
        }
    }

    private static void CheckShuffle()
    {
        var deck = new CardDeck();
        deck.Shuffle();
        var first = new Card(); deck.Add(first); deck.Shuffle();
        Require(deck.Peek() == first, "Перемешивание одной карты изменило состав.");
        for (int i = 0; i < 35; i++) deck.Add(new Card());
        var expected = new HashSet<ICard>(deck.Cards);
        for (int i = 0; i < 100; i++)
        {
            deck.Shuffle();
            Require(deck.Count == 36 && expected.SetEquals(deck.Cards), "Перемешивание потеряло или продублировало карты.");
        }
        while (!deck.IsEmpty) Require(expected.Remove(deck.Draw()), "Повтор карты до исчерпания колоды.");
        Require(expected.Count == 0, "Карты потерялись при розыгрыше.");
    }

    private static void CheckDeterminism()
    {
        var cards = new ICard[] { new Card(), new Card(), new Card(), new Card() };
        var first = DrawSequence(cards);
        var second = DrawSequence(cards);
        for (int i = 0; i < first.Count; i++)
            Require(first[i] == second[i], "Один seed дал разные последовательности.");
    }

    private static List<ICard> DrawSequence(ICard[] cards)
    {
        UnityEngine.Random.InitState(8421);
        var deck = new CardDeck(); deck.AddRange(cards); deck.Shuffle();
        var result = new List<ICard>();
        for (int i = 0; i < cards.Length; i++)
        {
            var card = deck.Draw();
            Require(card != null, "Непустая колода не выдала карту.");
            result.Add(card);
        }
        Require(deck.IsEmpty, "Розыгрыш не опустошил колоду.");
        return result;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
