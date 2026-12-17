namespace FishingAutomation;

internal static class SeasonThreePlan
{
    internal static readonly string[] Classes = "전사 궁수 마법사 힐러 음유시인 도적".Split();
    internal static readonly string[] Armor = "중갑 경갑 천옷".Split();
    internal static readonly string[] Parts = "전체(반지2개) 무기 목걸이 반지1개 모자 상의 하의 장갑 신발".Split();

    internal static string Source(string name) => name.Split('의')[0] switch
    {
        "야생" => "피오드 1", "삼림" => "피오드 2", "공명" => "룬다 1", "파동" => "룬다 2",
        "동토" => "서리 계곡 1", "한파" => "서리 계곡 2", "복수" => "페론 심층 1", "모독" => "페론 심층 2",
        "탐닉" => "해저에 버려진 신전", "망집" => "환영의 닻", "복종" => "진홍의 요람", _ => "미확인"
    };

    // https://mabinogimobile.nexon.com/News/Notice/3604750
    internal static Dictionary<string,int> Needs(bool cold, int job, int armor, int part)
    {
        var result = new Dictionary<string,int>();
        void Add(int slot, string stone, int frost, int severe)
        {
            if (part != 0 && slot != part) return;
            int count = (cold ? severe : frost) * (part == 0 && slot == 3 ? 2 : 1);
            string name = stone + (frost == 0 ? "의 마력석" : "의 영혼석");
            if (count > 0) result[name] = result.GetValueOrDefault(name) + count;
        }
        Add(1,"복수",9,80);
        Add(1,job % 2 == 0 ? "파동" : "공명",15,75);
        Add(1,job % 2 == 0 ? "동토" : "한파",16,90);
        Add(1,"복종 망집 탐닉 망집 복종 탐닉".Split()[job],0,15);
        Add(2,"복수",4,30); Add(2,"모독",4,30); Add(2,"파동",10,50); Add(2,"한파",14,75);
        Add(2,"망집",0,5); Add(2,"복종",0,5);
        Add(3,"모독",6,55); Add(3,"야생",8,40); Add(3,"동토",12,60); Add(3,"탐닉",0,8);
        string[] magic = { "탐닉","망집","복종" };
        for (int i = 0; i < 5; i++)
        {
            int slot = i + 4;
            Add(slot,i is 1 or 2 ? "모독" : "복수",5,40);
            if (i < 3)
            {
                Add(slot,new[]{"삼림 삼림 삼림","삼림 삼림 야생","야생 야생 삼림"}[armor].Split()[i],7,35);
                Add(slot,new[]{"한파 한파 동토","동토 한파 한파","동토 동토 한파"}[armor].Split()[i],12,55);
                Add(slot,magic[i],0,8);
            }
            else
            {
                Add(slot,"동토",7,35); Add(slot,"한파",7,35); Add(slot,magic[armor],0,8);
            }
        }
        return result;
    }
}
