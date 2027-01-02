namespace Darkraise.Tests.Inference.Evaluation;

/// <summary>Neutral translations, their references, and what sacreBLEU 2.6.0 gives them as chrF and chrF++.</summary>
internal static class ReferenceScores
{
    public const double Chrf = 74.375744;
    public const double ChrfPlus = 75.073940;
    public const double ChrfPlusPlus = 73.922502;

    public static readonly (string Translation, string Reference, double Chrf, double ChrfPlusPlus)[] Lines =
    [
        (
            "The bread shop on the corner opens at seven every morning.",
            "The bakery on the corner opens at seven every morning.",
            82.526566,
            82.860977
        ),
        (
            "The on bakery the corner opens at seven every morning.",
            "The bakery on the corner opens at seven every morning.",
            85.538249,
            85.403686
        ),
        (
            "the bakery on the corner opens at seven every",
            "The bakery on the corner opens at seven every morning.",
            81.876453,
            79.956229
        ),
        (
            "She shut the window because the rain was getting stronger.",
            "She closed the window because the rain was getting stronger.",
            84.430525,
            84.690977
        ),
        (
            "She closed window the because the rain was getting stronger.",
            "She closed the window because the rain was getting stronger.",
            85.223330,
            85.167497
        ),
        (
            "she closed the window because the rain was",
            "She closed the window because the rain was getting stronger.",
            69.844301,
            68.782452
        ),
        (
            "Our train departs from platform 9, not from platform 6.",
            "Our train leaves from platform 9, not from platform 6.",
            82.515349,
            83.573519
        ),
        (
            "Our train leaves platform from 9, not from platform 6.",
            "Our train leaves from platform 9, not from platform 6.",
            84.241625,
            84.772128
        ),
        ("our train leaves from platform 9, not", "Our train leaves from platform 9, not from platform 6.", 69.610794, 67.375653),
        (
            "Please water the plants two times a week, but never at noon.",
            "Please water the plants twice a week, but never at noon.",
            86.712040,
            86.643886
        ),
        (
            "Please water the plants a twice week, but never at noon.",
            "Please water the plants twice a week, but never at noon.",
            86.238798,
            86.554098
        ),
        ("please water the plants twice a week,", "We counted thirty-two geese on the frozen pond.", 12.334367, 10.674543),
        (
            "The old bridge was fixed last autumn; it now carries buses again.",
            "The old bridge was repaired last autumn; it now carries buses again.",
            85.523471,
            86.334904
        ),
        (
            "The old bridge was repaired autumn; last it now carries buses again.",
            "The old bridge was repaired last autumn; it now carries buses again.",
            86.250419,
            86.803199
        ),
        (
            "the old bridge was repaired last autumn;",
            "The old bridge was repaired last autumn; it now carries buses again.",
            61.398260,
            59.243594
        ),
        (
            "He wanted to know whether the library was still open.",
            "He asked whether the library was still open.",
            80.044967,
            79.602869
        ),
        ("He asked whether the library was open. still", "He asked whether the library was still open.", 84.979398, 85.609549),
        ("he asked whether the library was still", "He asked whether the library was still open.", 85.036539, 80.746818),
        (
            "Two cats were sleeping on the warm roof of the garage.",
            "Two cats slept on the warm roof of the garage.",
            78.457247,
            79.831160
        ),
        (
            "Two cats slept on the warm roof the of garage.",
            "Two cats slept on the warm roof of the garage.",
            84.979398,
            84.984549
        ),
        ("two cats slept on the warm roof of", "Two cats slept on the warm roof of the garage.", 72.710915, 70.926195),
        (
            "\"Where did you put the keys?\" my brother wanted to know.",
            "\"Where did you put the keys?\" my brother asked.",
            82.921721,
            83.149210
        ),
        (
            "\"Where you did put the keys?\" my brother asked.",
            "\"Where did you put the keys?\" my brother asked.",
            81.660780,
            82.836494
        ),
        ("\"where did you put the keys?\"", "Our train leaves from platform 9, not from platform 6.", 4.084967, 3.063725),
        (
            "The recipe requires 250 g of flour, two eggs and a pinch of salt.",
            "The recipe needs 250 g of flour, two eggs and a pinch of salt.",
            85.446164,
            86.647410
        ),
        (
            "The recipe needs 250 g of flour, two eggs a and pinch of salt.",
            "The recipe needs 250 g of flour, two eggs and a pinch of salt.",
            90.090307,
            90.067730
        ),
        (
            "the recipe needs 250 g of flour, two eggs and",
            "The recipe needs 250 g of flour, two eggs and a pinch of salt.",
            74.353657,
            72.140913
        ),
        (
            "Nobody understood why the clock had stopped at half past three.",
            "Nobody knew why the clock had stopped at half past three.",
            83.679268,
            84.488561
        ),
        (
            "Nobody why knew the clock had stopped at half past three.",
            "Nobody knew why the clock had stopped at half past three.",
            85.755334,
            85.907409
        ),
        ("nobody knew why the clock had", "Nobody knew why the clock had stopped at half past three.", 51.297464, 49.364604),
        (
            "A thin path leads through the forest to the lake.",
            "A narrow path leads through the forest to the lake.",
            83.889247,
            84.287314
        ),
        (
            "A narrow path through leads the forest to the lake.",
            "A narrow path leads through the forest to the lake.",
            87.249790,
            86.687343
        ),
        (
            "a narrow path leads through the forest to the",
            "A narrow path leads through the forest to the lake.",
            87.394360,
            84.106856
        ),
        (
            "The meeting has been postponed to Thursday, 14:30.",
            "The meeting has been moved to Thursday, 14:30.",
            83.283044,
            83.462874
        ),
        (
            "The meeting has been moved to 14:30. Thursday,",
            "The meeting has been moved to Thursday, 14:30.",
            85.831743,
            86.596029
        ),
        ("the meeting has been moved to", "He asked whether the library was still open.", 12.728459, 11.034607),
        (
            "Children were playing with kites on the beach (it was very windy).",
            "Children were flying kites on the beach (it was very windy).",
            83.925418,
            84.555068
        ),
        (
            "Children were flying kites the on beach (it was very windy).",
            "Children were flying kites on the beach (it was very windy).",
            87.094806,
            87.196104
        ),
        (
            "children were flying kites on the beach (it",
            "Children were flying kites on the beach (it was very windy).",
            72.669097,
            70.513847
        ),
        (
            "I would rather go on foot than wait for the next bus.",
            "I would rather walk than wait for the next bus.",
            79.623244,
            80.309944
        ),
        (
            "I would rather walk than wait the for next bus.",
            "I would rather walk than wait for the next bus.",
            81.127640,
            82.095730
        ),
        ("i would rather walk than wait", "I would rather walk than wait for the next bus.", 62.595978, 58.776957),
        (
            "The museum's new wing displays maps from the 16th century.",
            "The museum's new wing shows maps from the 16th century.",
            84.083400,
            84.437863
        ),
        (
            "The museum's new wing shows maps from 16th the century.",
            "The museum's new wing shows maps from the 16th century.",
            83.884661,
            84.163496
        ),
        ("the museum's new wing shows", "The museum's new wing shows maps from the 16th century.", 51.279648, 49.108350),
        (
            "Turn left after the post office, then go forward on.",
            "Turn left after the post office, then go straight on.",
            76.885171,
            79.350966
        ),
        (
            "Turn left after the post office, then go on. straight",
            "Turn left after the post office, then go straight on.",
            88.863010,
            89.374530
        ),
        (
            "turn left after the post office, then go straight",
            "The recipe needs 250 g of flour, two eggs and a pinch of salt.",
            14.492437,
            11.723309
        ),
        (
            "My neighbour plants tomatoes, beans and sunflowers.",
            "My neighbour grows tomatoes, beans and sunflowers.",
            83.737618,
            83.290739
        ),
        (
            "My neighbour tomatoes, grows beans and sunflowers.",
            "My neighbour grows tomatoes, beans and sunflowers.",
            81.387464,
            81.353098
        ),
        ("my neighbour grows tomatoes, beans", "My neighbour grows tomatoes, beans and sunflowers.", 68.417544, 65.512950),
        (
            "If the lamp is red, the machine is still warming up.",
            "If the light is red, the machine is still warming up.",
            84.158950,
            85.075950
        ),
        (
            "If the light is red, the machine is still up. warming",
            "If the light is red, the machine is still warming up.",
            88.580108,
            89.351748
        ),
        ("if the light is red, the machine is", "If the light is red, the machine is still warming up.", 65.682658, 65.280479),
        (
            "They painted the kitchen yellow and the hall lamp-blue.",
            "They painted the kitchen yellow and the hall light-blue.",
            85.930427,
            85.421279
        ),
        (
            "They painted the kitchen yellow the and hall light-blue.",
            "They painted the kitchen yellow and the hall light-blue.",
            85.377479,
            84.866443
        ),
        ("they painted the kitchen yellow", "They painted the kitchen yellow and the hall light-blue.", 58.001770, 53.761839),
        (
            "The movie was long, yet nobody left before the end!",
            "The film was long, yet nobody left before the end!",
            84.636024,
            85.164342
        ),
        (
            "The film was long, nobody yet left before the end!",
            "The film was long, yet nobody left before the end!",
            81.265056,
            82.539701
        ),
        ("the film was long, yet", "The meeting has been moved to Thursday, 14:30.", 8.677504, 7.874652),
        (
            "Snow fell all night, and by morning the street was quiet.",
            "Snow fell all night, and by morning the street was silent.",
            86.718410,
            86.995220
        ),
        (
            "Snow fell all and night, by morning the street was silent.",
            "Snow fell all night, and by morning the street was silent.",
            84.223497,
            85.042623
        ),
        (
            "snow fell all night, and by morning the street was",
            "Snow fell all night, and by morning the street was silent.",
            85.369743,
            83.646499
        ),
        ("Could you send me the pictures from the trip?", "Could you send me the photos from the trip?", 79.170785, 80.359354),
        ("Could send you me the photos from the trip?", "Could you send me the photos from the trip?", 79.747043, 80.643616),
        ("could you send me the photos from", "Could you send me the photos from the trip?", 75.981259, 72.421305),
        (
            "The cost went up from $4.50 to $5.25 within a month.",
            "The price went up from $4.50 to $5.25 within a month.",
            83.373886,
            84.716100
        ),
        (
            "The price went up from to $4.50 $5.25 within a month.",
            "The price went up from $4.50 to $5.25 within a month.",
            84.303833,
            86.304798
        ),
        ("the price went up from $4.50 to $5.25", "The price went up from $4.50 to $5.25 within a month.", 70.698634, 69.745972),
        (
            "Grandfather repairs watches in a tiny room under the stairs.",
            "Grandfather repairs watches in a small room under the stairs.",
            85.054645,
            85.155676
        ),
        (
            "Grandfather repairs watches in a small room under stairs. the",
            "Grandfather repairs watches in a small room under the stairs.",
            90.704821,
            90.528615
        ),
        (
            "grandfather repairs watches in a small",
            "The museum's new wing shows maps from the 16th century.",
            11.612228,
            8.709171
        ),
        ("We saw thirty-two geese on the frozen pond.", "We counted thirty-two geese on the frozen pond.", 78.895104, 79.686918),
        (
            "We thirty-two counted geese on the frozen pond.",
            "We counted thirty-two geese on the frozen pond.",
            82.138851,
            81.916638
        ),
        ("we counted thirty-two", "We counted thirty-two geese on the frozen pond.", 46.419385, 39.921521),
        ("The garden is quiet.", "The garden is quiet.", 100.000000, 100.000000),
        ("The garden is quiet", "The garden is quiet.", 94.324942, 91.109962),
        ("Yes", "Yes, please", 25.587525, 28.872894),
        ("Yes.", "No.", 10.416667, 16.304348),
        ("a", "a", 100.000000, 100.000000),
        ("", "An empty translation", 0.000000, 0.000000),
        ("An empty reference", "", 0.000000, 0.000000),
        ("  spaces   between\u0009words  ", "spaces between words", 100.000000, 100.000000),
        ("...", "Wait...", 37.105070, 33.092085),
        ("(hi)", "( hi )", 100.000000, 72.761194),
        ("(hello", "hello)", 59.166667, 50.625000),
        ("go go go go", "go go", 74.226306, 75.595985),
        ("go go", "go go go go", 41.859831, 43.643607),
        ("ab", "abcdefgh", 23.404255, 15.602837),
        ("Он читает книгу у окна.", "Она читает газету у окна.", 46.068296, 47.902567),
        ("Ein Käfer sitzt auf der Blüte", "Ein Käfer saß auf einer Blüte", 55.197909, 52.231765),
        ("天気がいいので散歩しましょう。", "天気がよいから散歩しよう。", 20.838698, 17.861741),
        ("Good morning 🌞🌞", "Good morning 🌞 🌻", 90.212056, 78.874921),
        ("🌻", "🌻🌞", 55.555556, 27.777778),
        ("no\u00A0break\u2003space", "no break space", 100.000000, 100.000000),
        ("a\u001Cseparator b", "a separator\u001Fb", 100.000000, 100.000000),
        ("zero\u200Bwidth", "zero width", 53.380029, 45.754310),
        ("e\u0301te\u0301", "été", 9.803922, 7.352941),
        ("“Quoted”, he said", "\"Quoted\", he said", 61.376124, 63.740426),
        ("one-two-three", "one two three", 43.992201, 37.707601),
    ];
}
