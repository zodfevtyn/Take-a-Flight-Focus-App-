using System.Globalization;
using System.Text;
using TakeAFlight.App.Models;

namespace TakeAFlight.App.Services;

public sealed class FlightCatalog
{
    private static readonly string AirportData = """
        PVG|ZSPD|上海|Shanghai|中国|CN|31.1443|121.8080|8
        SHA|ZSSS|上海|Shanghai|中国|CN|31.1979|121.3363|8
        PEK|ZBAA|北京|Beijing|中国|CN|40.0799|116.6031|8
        PKX|ZBAD|北京|Beijing|中国|CN|39.5098|116.4105|8
        CAN|ZGGG|广州|Guangzhou|中国|CN|23.3924|113.2988|8
        SZX|ZGSZ|深圳|Shenzhen|中国|CN|22.6393|113.8107|8
        HKG|VHHH|香港|Hong Kong|中国|CN|22.3080|113.9185|8
        TPE|RCTP|台北|Taipei|中国台湾|TW|25.0797|121.2342|8
        CTU|ZUUU|成都|Chengdu|中国|CN|30.5785|103.9471|8
        KMG|ZPPP|昆明|Kunming|中国|CN|25.1019|102.9292|8
        XIY|ZLXY|西安|Xi'an|中国|CN|34.4471|108.7516|8
        CKG|ZUCK|重庆|Chongqing|中国|CN|29.7192|106.6417|8
        XMN|ZSAM|厦门|Xiamen|中国|CN|24.5440|118.1279|8
        NKG|ZSNJ|南京|Nanjing|中国|CN|31.7420|118.8620|8
        HGH|ZSHC|杭州|Hangzhou|中国|CN|30.2295|120.4344|8
        WUH|ZHHH|武汉|Wuhan|中国|CN|30.7838|114.2081|8
        NRT|RJAA|东京|Tokyo|日本|JP|35.7720|140.3929|9
        HND|RJTT|东京|Tokyo|日本|JP|35.5494|139.7798|9
        KIX|RJBB|大阪|Osaka|日本|JP|34.4273|135.2440|9
        ICN|RKSI|首尔|Seoul|韩国|KR|37.4602|126.4407|9
        SIN|WSSS|新加坡|Singapore|新加坡|SG|1.3644|103.9915|8
        BKK|VTBS|曼谷|Bangkok|泰国|TH|13.6900|100.7501|7
        KUL|WMKK|吉隆坡|Kuala Lumpur|马来西亚|MY|2.7456|101.7072|8
        MNL|RPLL|马尼拉|Manila|菲律宾|PH|14.5086|121.0194|8
        SGN|VVTS|胡志明市|Ho Chi Minh City|越南|VN|10.8188|106.6520|7
        HAN|VNBW|河内|Hanoi|越南|VN|21.2212|105.8071|7
        DEL|VIDP|新德里|New Delhi|印度|IN|28.5562|77.1000|5.5
        BOM|VABB|孟买|Mumbai|印度|IN|19.0896|72.8656|5.5
        DXB|OMDB|迪拜|Dubai|阿联酋|AE|25.2532|55.3657|4
        DOH|OTHH|多哈|Doha|卡塔尔|QA|25.2731|51.6081|3
        IST|LTFM|伊斯坦布尔|Istanbul|土耳其|TR|41.2753|28.7519|3
        RUH|OERK|利雅得|Riyadh|沙特阿拉伯|SA|24.9576|46.6988|3
        TLV|LLBG|特拉维夫|Tel Aviv|以色列|IL|32.0114|34.8867|2
        LHR|EGLL|伦敦|London|英国|GB|51.4700|-0.4543|0
        LGW|EGKK|伦敦|London|英国|GB|51.1481|-0.1901|0
        CDG|LFPG|巴黎|Paris|法国|FR|49.0097|2.5479|1
        AMS|EHAM|阿姆斯特丹|Amsterdam|荷兰|NL|52.3105|4.7683|1
        FRA|EDDF|法兰克福|Frankfurt|德国|DE|50.0379|8.5622|1
        MUC|EDDM|慕尼黑|Munich|德国|DE|48.3538|11.7861|1
        MAD|LEMD|马德里|Madrid|西班牙|ES|40.4722|-3.5608|1
        BCN|LEBL|巴塞罗那|Barcelona|西班牙|ES|41.2974|2.0833|1
        FCO|LIRF|罗马|Rome|意大利|IT|41.8003|12.2389|1
        ZRH|LSZH|苏黎世|Zurich|瑞士|CH|47.4647|8.5492|1
        VIE|LOWW|维也纳|Vienna|奥地利|AT|48.1103|16.5697|1
        CPH|EKCH|哥本哈根|Copenhagen|丹麦|DK|55.6180|12.6560|1
        ARN|ESSA|斯德哥尔摩|Stockholm|瑞典|SE|59.6519|17.9186|1
        OSL|ENGM|奥斯陆|Oslo|挪威|NO|60.1939|11.1004|1
        HEL|EFHK|赫尔辛基|Helsinki|芬兰|FI|60.3172|24.9633|2
        DUB|EIDW|都柏林|Dublin|爱尔兰|IE|53.4213|-6.2701|0
        LIS|LPPT|里斯本|Lisbon|葡萄牙|PT|38.7742|-9.1342|0
        ATH|LGAV|雅典|Athens|希腊|GR|37.9364|23.9445|2
        WAW|EPWA|华沙|Warsaw|波兰|PL|52.1657|20.9671|1
        PRG|LKPR|布拉格|Prague|捷克|CZ|50.1008|14.2600|1
        SVO|UUEE|莫斯科|Moscow|俄罗斯|RU|55.9726|37.4146|3
        JFK|KJFK|纽约|New York|美国|US|40.6413|-73.7781|-5
        EWR|KEWR|纽瓦克|Newark|美国|US|40.6895|-74.1745|-5
        LAX|KLAX|洛杉矶|Los Angeles|美国|US|33.9416|-118.4085|-8
        SFO|KSFO|旧金山|San Francisco|美国|US|37.6213|-122.3790|-8
        SEA|KSEA|西雅图|Seattle|美国|US|47.4502|-122.3088|-8
        ORD|KORD|芝加哥|Chicago|美国|US|41.9742|-87.9073|-6
        DFW|KDFW|达拉斯|Dallas|美国|US|32.8998|-97.0403|-6
        ATL|KATL|亚特兰大|Atlanta|美国|US|33.6407|-84.4277|-5
        MIA|KMIA|迈阿密|Miami|美国|US|25.7959|-80.2870|-5
        BOS|KBOS|波士顿|Boston|美国|US|42.3656|-71.0096|-5
        IAD|KIAD|华盛顿|Washington|美国|US|38.9531|-77.4565|-5
        YYZ|CYYZ|多伦多|Toronto|加拿大|CA|43.6777|-79.6248|-5
        YVR|CYVR|温哥华|Vancouver|加拿大|CA|49.1967|-123.1815|-8
        YUL|CYUL|蒙特利尔|Montreal|加拿大|CA|45.4706|-73.7408|-5
        MEX|MMMX|墨西哥城|Mexico City|墨西哥|MX|19.4361|-99.0719|-6
        GRU|SBGR|圣保罗|São Paulo|巴西|BR|-23.4356|-46.4731|-3
        EZE|SABE|布宜诺斯艾利斯|Buenos Aires|阿根廷|AR|-34.8222|-58.5358|-3
        BOG|SKBO|波哥大|Bogotá|哥伦比亚|CO|4.7016|-74.1469|-5
        LIM|SPJC|利马|Lima|秘鲁|PE|-12.0219|-77.1143|-5
        SCL|SCEL|圣地亚哥|Santiago|智利|CL|-33.3930|-70.7858|-4
        CAI|HECA|开罗|Cairo|埃及|EG|30.1219|31.4056|2
        CMN|GMMN|卡萨布兰卡|Casablanca|摩洛哥|MA|33.3675|-7.5900|1
        CPT|FACT|开普敦|Cape Town|南非|ZA|-33.9715|18.6021|2
        JNB|FAOR|约翰内斯堡|Johannesburg|南非|ZA|-26.1337|28.2426|2
        NBO|HKJK|内罗毕|Nairobi|肯尼亚|KE|-1.3192|36.9278|3
        ADD|HAAB|亚的斯亚贝巴|Addis Ababa|埃塞俄比亚|ET|8.9779|38.7993|3
        LOS|DNMM|拉各斯|Lagos|尼日利亚|NG|6.5774|3.3212|1
        SYD|YSSY|悉尼|Sydney|澳大利亚|AU|-33.9399|151.1753|10
        MEL|YMML|墨尔本|Melbourne|澳大利亚|AU|-37.6690|144.8410|10
        BNE|YBBN|布里斯班|Brisbane|澳大利亚|AU|-27.3842|153.1175|10
        PER|YPPH|珀斯|Perth|澳大利亚|AU|-31.9385|115.9672|8
        AKL|NZAA|奥克兰|Auckland|新西兰|NZ|-37.0082|174.7920|13
        HNL|PHNL|檀香山|Honolulu|美国|US|21.3187|-157.9224|-10
        """;

    private static readonly string RouteData = """
        PVG|HND|全日空|NH|A321neo|140|380,620,860,1100|NH 919
        PVG|NRT|日本航空|JL|B787-8|190|400,690,980,1210|JL 087
        SHA|HND|中国东方航空|MU|A320neo|175|360,610,890,1160|MU 575
        PEK|HND|全日空|NH|A321neo|210|370,650,930,1200|NH 963
        PEK|NRT|中国国际航空|CA|A330-300|220|410,700,990,1240|CA 925
        PKX|HND|中国东方航空|MU|A321neo|215|390,680,970,1250|MU 571
        CAN|HND|中国南方航空|CZ|A321neo|295|350,660,970,1230|CZ 385
        HKG|HND|香港航空|HX|A330-300|300|360,700,1040,1260|HX 598
        TPE|HND|长荣航空|BR|A321neo|175|390,690,990,1250|BR 190
        ICN|HND|大韩航空|KE|B737-800|155|390,700,1010,1270|KE 703
        PVG|ICN|中国东方航空|MU|A320|120|350,630,910,1190|FM 906
        PEK|ICN|大韩航空|KE|B737-900|135|380,680,980,1280|KE 860
        SHA|ICN|中国国际航空|CA|A321|125|400,710,1020,1290|CA 139
        PVG|SIN|中国东方航空|MU|B737-800|340|360,700,1050,1290|MU 567
        PEK|SIN|新加坡航空|SQ|B787-9|390|400,760,1120,1310|SQ 801
        HKG|SIN|国泰航空|CX|A321neo|250|370,720,1070,1300|CX 715
        PVG|BKK|中国东方航空|MU|A320|340|390,750,1110,1320|MU 541
        PEK|BKK|泰国国际航空|TG|A330-300|320|420,780,1140,1350|TG 614
        HKG|BKK|国泰航空|CX|A330-300|175|400,760,1120|CX 709
        SIN|BKK|新加坡航空|SQ|B787-8|145|360,720,1080|SQ 474
        SIN|KUL|新加坡航空|SQ|A320|70|360,660,960,1260|SQ 104
        BKK|KUL|泰国国际航空|TG|A320|155|390,750,1110|TG 418
        MNL|HKG|国泰航空|CX|A321neo|115|370,730,1090|CX 907
        SGN|SIN|新加坡航空|SQ|A321|150|400,760,1120|SQ 178
        HAN|BKK|越南航空|VN|A321|155|380,740,1100|VN 613
        PVG|DEL|中国东方航空|MU|A330-300|435|400,790,1180|MU 563
        DEL|DXB|阿联酋航空|EK|B777-300ER|210|370,730,1090|EK 545
        BOM|DXB|阿联酋航空|EK|B777-300ER|195|390,750,1110|EK 505
        DXB|DOH|卡塔尔航空|QR|A350-900|80|360,660,960,1260|QR 1040
        DXB|LHR|阿联酋航空|EK|A380-800|460|420,810,1200|EK 004
        DOH|LHR|卡塔尔航空|QR|B777-300ER|450|430,820,1210|QR 002
        IST|LHR|土耳其航空|TK|A321neo|275|390,750,1110|TK 1980
        RUH|DXB|阿联酋航空|EK|B777-200LR|155|360,720,1080|EK 702
        TLV|FRA|汉莎航空|LH|A320neo|270|380,740,1100|LH 683
        PVG|LHR|维珍大西洋航空|VS|A350-1000|770|410,790,1170|VS 250
        PEK|LHR|英国航空|BA|B777-200ER|680|430,810,1190|BA 038
        SHA|LHR|英国航空|BA|B777-300ER|800|420,800,1180|BA 168
        HKG|LHR|国泰航空|CX|B777-300ER|800|400,780,1160|CX 253
        PVG|CDG|中国东方航空|MU|B777-300ER|780|400,780,1160|MU 553
        PEK|CDG|法国航空|AF|B777-300ER|700|430,810,1190|AF 381
        SIN|LHR|新加坡航空|SQ|A380-800|820|410,790,1170|SQ 318
        SIN|CDG|法国航空|AF|B777-200ER|810|420,800,1180|AF 257
        LHR|JFK|英国航空|BA|B777-300ER|480|390,750,1110|BA 117
        LHR|LAX|英国航空|BA|B777-300ER|690|410,790,1170|BA 287
        CDG|JFK|法国航空|AF|B777-300ER|520|400,780,1160|AF 011
        CDG|LAX|法国航空|AF|B777-300ER|760|420,800,1180|AF 065
        FRA|JFK|汉莎航空|LH|B747-8|510|390,750,1110|LH 400
        FRA|SFO|汉莎航空|LH|A340-600|730|410,790,1170|LH 454
        AMS|JFK|荷兰皇家航空|KL|B777-300ER|495|380,740,1100|KL 641
        AMS|LAX|荷兰皇家航空|KL|B787-10|700|420,800,1180|KL 601
        MAD|JFK|美国航空|AA|B787-9|520|400,780,1160|AA 611
        MAD|MEX|西班牙国家航空|IB|A350-900|680|410,790,1170|IB 6401
        FCO|JFK|意大利航空|ITA|A330-900|550|390,750,1110|ITA 611
        ZRH|JFK|瑞士国际航空|LX|B777-300ER|540|410,790,1170|LX 12
        DUB|JFK|爱尔兰航空|EI|A330-300|455|400,780,1160|EI 104
        BCN|JFK|美国航空|AA|A321XLR|550|390,750,1110|AA 195
        LIS|JFK|葡萄牙航空|TP|A321XLR|500|410,790,1170|TP 210
        CPH|JFK|北欧航空|SK|A330-300|530|420,800,1180|SK 907
        ARN|JFK|北欧航空|SK|A330-300|525|400,780,1160|SK 925
        OSL|JFK|挪威航空|DY|B787-9|520|410,790,1170|DY 701
        HEL|JFK|芬兰航空|AY|A350-900|540|430,810,1190|AY 021
        WAW|JFK|波兰航空|LO|B787-8|590|420,800,1180|LO 012
        PRG|JFK|捷克航空|OK|A330-900|565|410,790,1170|OK 901
        SVO|JFK|俄罗斯航空|SU|A330-300|570|430,810,1190|SU 102
        LHR|SIN|新加坡航空|SQ|A380-800|790|410,790,1170|SQ 322
        LHR|HKG|国泰航空|CX|B777-300ER|780|420,800,1180|CX 252
        LHR|SYD|澳洲航空|QF|A380-800|1140|410,790,1170|QF 002
        CDG|SYD|澳洲航空|QF|B787-9|1190|420,800,1180|QF 006
        FRA|SIN|新加坡航空|SQ|A380-800|750|400,780,1160|SQ 327
        FRA|DEL|印度航空|AI|B787-8|510|420,800,1180|AI 131
        CAI|LHR|英国航空|BA|B777-300ER|310|390,750,1110|BA 155
        CMN|CDG|法国航空|AF|A320neo|185|370,730,1090|AF 1901
        CPT|LHR|英国航空|BA|B777-300ER|730|410,790,1170|BA 0590
        JNB|LHR|英国航空|BA|A350-1000|690|420,800,1180|BA 056
        NBO|LHR|肯尼亚航空|KQ|B787-8|540|400,780,1160|KQ 101
        ADD|FRA|埃塞俄比亚航空|ET|B787-8|450|390,750,1110|ET 708
        LOS|LHR|英国航空|BA|B777-300ER|425|410,790,1170|BA 078
        PVG|SFO|中国东方航空|MU|A350-900|660|420,800,1180|MU 589
        PEK|SFO|中国国际航空|CA|B777-300ER|675|410,790,1170|CA 985
        SHA|LAX|中国东方航空|MU|B777-300ER|720|430,810,1190|MU 583
        HKG|LAX|国泰航空|CX|A350-1000|760|410,790,1170|CX 880
        NRT|SFO|全日空|NH|B787-9|545|390,750,1110|NH 107
        HND|LAX|日本航空|JL|A350-900|635|400,780,1160|JL 062
        ICN|LAX|大韩航空|KE|A380-800|750|410,790,1170|KE 012
        SIN|SFO|新加坡航空|SQ|A350-900|950|410,790,1170|SQ 034
        SIN|LAX|新加坡航空|SQ|A350-900|900|420,800,1180|SQ 038
        HNL|LAX|夏威夷航空|HA|A330-200|350|370,730,1090|HA 002
        SFO|SEA|阿拉斯加航空|AS|B737-900|135|350,630,910,1190|AS 218
        LAX|SEA|阿拉斯加航空|AS|B737-900|150|360,660,960,1260|AS 1280
        SFO|JFK|联合航空|UA|B787-9|330|400,780,1160|UA 23
        LAX|JFK|美国航空|AA|A321XLR|330|390,750,1110|AA 300
        ORD|LHR|美国航空|AA|B787-9|465|410,790,1170|AA 91
        ORD|CDG|美国航空|AA|B787-9|480|400,780,1160|AA 46
        ATL|LHR|达美航空|DL|A350-900|520|420,800,1180|DL 3
        MIA|MAD|美国航空|AA|B787-9|510|410,790,1170|AA 108
        BOS|LHR|维珍大西洋航空|VS|A330-900|390|380,740,1100|VS 138
        IAD|CDG|法国航空|AF|A330-300|470|400,780,1160|AF 49
        YYZ|LHR|加拿大航空|AC|B787-8|475|410,790,1170|AC 857
        YVR|HKG|国泰航空|CX|B777-300ER|755|420,800,1180|CX 889
        YUL|CDG|加拿大航空|AC|B787-9|455|400,780,1160|AC 879
        MEX|MAD|西班牙国家航空|IB|A350-900|650|410,790,1170|IB 6400
        GRU|LIS|葡萄牙航空|TP|A330-900|610|420,800,1180|TP 141
        GRU|MIA|美国航空|AA|B787-9|570|410,790,1170|AA 951
        EZE|MAD|西班牙国家航空|IB|A350-900|780|420,800,1180|IB 1252
        BOG|MAD|西班牙国家航空|IB|A350-900|590|410,790,1170|IB 6014
        LIM|MIA|美国航空|AA|B787-8|355|400,780,1160|AA 919
        SCL|MAD|西班牙国家航空|IB|A350-900|775|420,800,1180|IB 6833
        SYD|SIN|新加坡航空|SQ|B737-800|480|390,750,1110|SQ 212
        MEL|SIN|新加坡航空|SQ|B787-9|455|400,780,1160|SQ 218
        BNE|SIN|新加坡航空|SQ|A330-300|470|410,790,1170|SQ 235
        PER|SIN|新加坡航空|SQ|A320neo|300|380,740,1100|SQ 225
        SYD|LAX|澳洲航空|QF|B787-9|780|420,800,1180|QF 12
        MEL|LAX|澳洲航空|QF|B787-9|850|410,790,1170|QF 16
        AKL|LAX|新西兰航空|NZ|B787-9|750|400,780,1160|NZ 5
        AKL|SFO|新西兰航空|NZ|B787-9|690|410,790,1170|NZ 8
        SYD|HNL|夏威夷航空|HA|A330-200|540|400,780,1160|HA 458
        LHR|MAD|西班牙国家航空|IB|A320neo|160|350,630,910,1190|IB 3150
        LHR|AMS|荷兰皇家航空|KL|B737-800|85|350,630,910,1190|KL 1009
        CDG|FRA|汉莎航空|LH|A320neo|90|360,660,960,1260|LH 1027
        FRA|MUC|汉莎航空|LH|A320neo|65|350,630,910,1190|LH 1035
        BCN|FCO|意大利航空|ITA|A320neo|110|370,730,1090|IT 3065
        MAD|FCO|意大利航空|ITA|A320neo|155|390,750,1110|IT 3081
        ZRH|VIE|奥地利航空|OS|B737-800|105|360,660,960,1260|OS 417
        ATH|FCO|意大利航空|ITA|A320neo|140|400,760,1120|IT 119
        PRG|WAW|波兰航空|LO|E190|90|350,630,910,1190|LO 626
        CPH|ARN|北欧航空|SK|A320neo|85|370,730,1090|SK 533
        OSL|HEL|北欧航空|SK|A320neo|115|390,750,1110|SK 795
        ARN|HEL|芬兰航空|AY|A320|85|360,660,960,1260|AY 117
        DUB|LHR|爱尔兰航空|EI|A320|85|360,660,960,1260|EI 160
        LIS|MAD|葡萄牙航空|TP|A320neo|95|370,730,1090|TP 1027
        CAI|ADD|埃塞俄比亚航空|ET|B737-800|245|390,750,1110|ET 671
        JNB|NBO|肯尼亚航空|KQ|B737-800|240|400,760,1120|KQ 762
        ADD|NBO|埃塞俄比亚航空|ET|B737-800|105|360,660,960,1260|ET 637
        CPT|JNB|南非航空|SA|B737-800|135|370,730,1090|SA 323
        GRU|EZE|阿根廷航空|AR|B737-800|140|360,660,960,1260|AR 1175
        BOG|LIM|哥伦比亚航空|AV|A320neo|180|390,750,1110|AV 027
        SCL|LIM|哥伦比亚航空|AV|A320neo|170|370,730,1090|AV 161
        LIM|SCL|智利航空|LA|A320neo|165|380,740,1100|LA 541
        MEX|LAX|美国航空|AA|B737-800|235|400,760,1120|AA 168
        DFW|MIA|美国航空|AA|A321|190|350,630,910,1190|AA 1119
        BOS|JFK|捷蓝航空|B6|A321|75|360,660,960,1260|B6 33
        ATL|JFK|达美航空|DL|A321|135|390,750,1110|DL 1723
        YYZ|JFK|加拿大航空|AC|E190|105|370,730,1090|AC 776
        YVR|LAX|加拿大航空|AC|B737-800|195|400,760,1120|AC 558
        HNL|SFO|联合航空|UA|B787-9|325|410,790,1170|UA 342
        """;

    private readonly List<Airport> airports;
    private readonly Dictionary<(string Origin, string Destination), List<RouteDefinition>> routesByPair;
    private readonly IReadOnlyList<RouteDefinition> routes;
    private readonly Lazy<IReadOnlyList<GlobeRoute>> ambientRoutes;

    public FlightCatalog()
    {
        airports = AirportData.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ParseAirport).ToList();
        routes = RouteData.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ParseRoute).ToArray();
        routesByPair = routes.GroupBy(r => (r.Origin, r.Destination))
            .ToDictionary(g => g.Key, g => g.ToList());
        ambientRoutes = new Lazy<IReadOnlyList<GlobeRoute>>(BuildAmbientRoutes);
    }

    public IReadOnlyList<Airport> Airports => airports;
    public IReadOnlyList<RouteDefinition> Routes => routes;

    public Airport? FindAirport(string iata) => airports.FirstOrDefault(a => a.Iata.Equals(iata, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<FlightOption> FindFlights(RouteChoice pair, TimeOnly requestedTime, DateTime date)
    {
        var demo = routesByPair.GetValueOrDefault((pair.Origin.IataCode, pair.Destination.IataCode));
        var historical = HistoricalFlightCatalog.FindFlights(pair, demo ?? []);
        return historical.Count > 0
            ? historical.OrderBy(flight => CircularMinuteDistance(flight.Departure.TotalMinutes, requestedTime.ToTimeSpan().TotalMinutes))
                .ThenBy(flight => flight.Departure)
                .ToArray()
            : FindFlights(pair.Origin.DisplayCode, pair.Destination.DisplayCode, requestedTime, date);
    }

    public IReadOnlyList<FlightOption> FindFlights(string origin, string destination, TimeOnly requestedTime, DateTime date)
    {
        var key = (origin.ToUpperInvariant(), destination.ToUpperInvariant());
        if (!routesByPair.TryGetValue(key, out var routes))
            return Array.Empty<FlightOption>();

        var originAirport = FindAirport(origin)!;
        var destinationAirport = FindAirport(destination)!;
        var distanceKm = RouteDistance.Between(originAirport, destinationAirport);
        return routes.SelectMany(route => route.Departures.Select(minutes =>
            {
                var departure = TimeSpan.FromMinutes(minutes);
                var arrival = departure + TimeSpan.FromMinutes(route.DurationMinutes);
                return new FlightOption
                {
                    Route = route,
                    Departure = departure,
                    Arrival = arrival,
                    FlightNumber = route.FlightPrefix,
                    AirlineName = route.AirlineDisplayName,
                    Aircraft = route.Aircraft,
                    DepartureLocal = date.Date + departure,
                    Source = "Offline demo timetable",
                    DistanceKm = distanceKm,
                    OriginCity = originAirport.CityEnglish,
                    DestinationCity = destinationAirport.CityEnglish,
                    UtcOffsetDifference = destinationAirport.UtcOffset - originAirport.UtcOffset
                };
            }))
            .OrderBy(f => CircularMinuteDistance(f.Departure.TotalMinutes, requestedTime.ToTimeSpan().TotalMinutes))
            .ThenBy(f => f.Departure)
            .Take(4)
            .ToArray();
    }

    public IReadOnlyList<FlightOption> FindWorldFlights(WorldAirport origin, WorldAirport destination, TimeOnly requestedTime, DateTime date)
    {
        var distance = RouteDistance.Between(origin, destination);
        var duration = Math.Max(45, (int)Math.Ceiling(distance / 13.5 / 5) * 5 + 35);
        var requestedMinutes = (int)Math.Round(requestedTime.ToTimeSpan().TotalMinutes / 30) * 30;
        var offsets = new[] { 0, 30, -30, 60 };
        var definition = new RouteDefinition
        {
            Origin = origin.DisplayCode,
            Destination = destination.DisplayCode,
            AirlineName = "Offline route estimate",
            AirlineCode = "TAF",
            Aircraft = "Schedule unavailable",
            DurationMinutes = duration,
            Departures = offsets.Select(offset => (requestedMinutes + offset + 1440) % 1440).ToArray(),
            FlightPrefix = "TAF —"
        };
        return offsets.Select((offset, index) =>
        {
            var departure = TimeSpan.FromMinutes((requestedMinutes + offset + 1440) % 1440);
            return new FlightOption
            {
                Route = definition,
                Departure = departure,
                Arrival = departure + TimeSpan.FromMinutes(duration),
                FlightNumber = $"TAF {index + 1:D2}",
                AirlineName = "Offline route estimate",
                Aircraft = "Schedule unavailable",
                DepartureLocal = date.Date + departure,
                Source = "Static route · estimated times, not a live timetable",
                DistanceKm = distance,
                OriginCity = origin.Municipality,
                DestinationCity = destination.Municipality,
                UtcOffsetDifference = 0
            };
        }).ToArray();
    }

    public static double CircularMinuteDistance(double first, double second)
    {
        var direct = Math.Abs(first - second) % 1440;
        return Math.Min(direct, 1440 - direct);
    }

    public IReadOnlyList<GlobeRoute> AmbientRoutes() => ambientRoutes.Value;

    private IReadOnlyList<GlobeRoute> BuildAmbientRoutes()
    {
        var pairs = new List<(Airport Origin, Airport Destination)>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        void AddPair(Airport origin, Airport destination)
        {
            if (origin.Iata == destination.Iata || !keys.Add($"{origin.Iata}>{destination.Iata}")) return;
            pairs.Add((origin, destination));
        }

        foreach (var route in routes)
        {
            var origin = FindAirport(route.Origin)!;
            var destination = FindAirport(route.Destination)!;
            AddPair(origin, destination);
            AddPair(destination, origin);
        }

        foreach (var group in airports.GroupBy(a => a.CountryCode).Where(g => g.Count() >= 3))
        {
            var limit = group.Key switch
            {
                "US" => 30,
                "CN" => 26,
                "AU" => 10,
                _ => 8
            };
            var candidates = group
                .SelectMany(origin => group
                    .Where(destination => destination.Iata.CompareTo(origin.Iata, StringComparison.Ordinal) > 0)
                    .Select(destination => new
                    {
                        Origin = origin,
                        Destination = destination,
                        Distance = RouteDistance.Between(origin, destination)
                    }))
                .Where(pair => pair.Distance is >= 180 and <= 4500)
                .OrderBy(pair => pair.Distance)
                .Take(limit);
            foreach (var pair in candidates)
            {
                AddPair(pair.Origin, pair.Destination);
                AddPair(pair.Destination, pair.Origin);
            }
        }

        return pairs.Select((pair, index) => new GlobeRoute
        {
            Origin = pair.Origin.Iata,
            Destination = pair.Destination.Iata,
            StartLat = pair.Origin.Latitude,
            StartLon = pair.Origin.Longitude,
            EndLat = pair.Destination.Latitude,
            EndLon = pair.Destination.Longitude,
            Accent = index % 3 == 0 ? "#F2C879" : "#7EE8D6",
            Phase = (index * 0.173) % 1,
            Speed = 0.016,
            DistanceKm = RouteDistance.Between(pair.Origin, pair.Destination)
        }).ToArray();
    }

    private static Airport ParseAirport(string line)
    {
        var p = line.Split('|');
        return new Airport
        {
            Iata = p[0], Icao = p[1], City = p[2], CityEnglish = p[3], Country = p[4], CountryCode = p[5],
            Latitude = double.Parse(p[6], CultureInfo.InvariantCulture),
            Longitude = double.Parse(p[7], CultureInfo.InvariantCulture),
            UtcOffset = double.Parse(p[8], CultureInfo.InvariantCulture)
        };
    }

    private static RouteDefinition ParseRoute(string line)
    {
        var p = line.Split('|');
        return new RouteDefinition
        {
            Origin = p[0], Destination = p[1], AirlineName = p[2], AirlineCode = p[3], Aircraft = p[4],
            DurationMinutes = int.Parse(p[5], CultureInfo.InvariantCulture),
            Departures = p[6].Split(',').Select(int.Parse).ToArray(),
            FlightPrefix = p[7]
        };
    }
}
