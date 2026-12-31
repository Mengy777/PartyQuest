using System;
using System.Collections.Generic;
using UnityEngine;
using static PartyQuest.SessionSettings;

namespace PartyQuest
{
    public sealed partial class MapSelectionMenu
    {
        private readonly List<(Collider hit, Action run)> buttons = new List<(Collider, Action)>();
        private static readonly string[] russianChoices = { "Поговорить", "Привет", "Закрыть", "Планы" };
        private const int Modes = 1, Phone = 2, Options = 3, Catalog = 4, Weather = 5, Games = 6;
        private Transform progress;
        private bool showingLoading;
        private int page, offset, score, target;
        private float deadline;
        private string status = "";
        private Material normal, accent;
        public bool InSession { get; private set; }
        private QuestPlayer Player => anchor.GetComponentInParent<QuestPlayer>();

        internal void ShowPhone(Transform view, HouseLife world)
        {
            anchor = view; life = world; InSession = true;
            page = Phone; status = Player.RaceResult;
            Build(view, MapVariant.Base, false);
            if (IsOpen) life?.SetPaused(true);
            else InSession = false;
        }

        private void Go(int next, string note = "")
        {
            Vector3 p = root.transform.position;
            Quaternion q = root.transform.rotation;
            ClearVisuals();
            page = next; status = note;
            Build(anchor, MapVariant.Base, false);
            if (IsOpen) { root.transform.SetPositionAndRotation(p, q); Physics.SyncTransforms(); }
        }

        private void Row(string label, int row, Action action, int side = 0, bool highlight = false)
        {
            var hit = Button(label, 0.265f - row * 0.125f, side == 0 ? 1.12f : 0.543f,
                highlight ? accent : normal, Color.white, 0.105f, side * 0.29f);
            buttons.Add((hit, action));
        }

        private void Option(string text, int row, int side, Action change)
        {
            Row(text, row, () => { change(); Go(Options); }, side);
        }

        private void DrawPage()
        {
            var panel = CreateMaterial(new Color(0.024f,0.043f,0.081f,0.96f));
            panel.renderQueue = 2990;
            normal = CreateMaterial(new Color(0.09f,0.155f,0.24f,0.96f));
            accent = CreateMaterial(new Color(0.018f,0.33f,0.31f,1));
            textMaterial = CreateMaterial(Color.white, true);
            Box("Panel", Vector3.zero, new Vector3(1.3f,1.1f,0.035f), panel);
            Box("Top edge", new Vector3(0,0.538f,-0.02f),new Vector3(1.3f,0.012f,0.01f),accent);
            string title = page == Modes ? T("New game","Новая игра") : page == Options ? T("Settings","Настройки") :
                page == Weather ? T("Sky","Погода") : page == Catalog ? T("Objects","Предметы") :
                page == Games ? T("Quick tap","На скорость") : InSession ? T("Phone","Телефон") : "PartyQuest";
            Label(title, new Vector3(0,0.419f,-0.036f),1.08f,0.085f,new Color(0.61f,1,0.92f));
            string backText = T("Back","Назад");
            switch (page)
            {
                case 0:
                    Row(T("New game","Новая игра"),2,()=>Go(Modes),0,true);
                    if (SandboxSnapshot.Exists) Row(T("Continue","Продолжить"),3,LoadGame);
                    Row(T("Settings","Настройки"),4,()=>Go(Options));
                    showingLoading = life != null && !life.RosterReady;
                    if (showingLoading)
                    {
                        Label(T("Preparing house","Загрузка дома"),new Vector3(0,0.277f,-0.036f),1.02f,0.044f,Color.white);
                        Box("Progress track",new Vector3(0,0.2f,-0.029f),new Vector3(1.1f,0.018f,0.008f),normal);
                        progress=Box("Residents loaded",new Vector3(-0.55f,0.2f,-0.038f),new Vector3(0.001f,0.02f,0.008f),accent).transform;
                    }
                    break;
                case Modes:
                    Row(T("Normal","Обычный"),2,()=>StartMode(false),0,true);
                    Row(T("Free mode","Свободный режим"),3,()=>StartMode(true));
                    Row(backText,5,()=>Go(0));
                    break;
                case Phone:
                    Row(T("Resume","Продолжить"),0,Close,0,true);
                    Row(T("Save","Сохранить"),1,()=>Go(Phone,SaveGame()),-1);
                    Row(T("Load","Загрузить"),1,LoadGame,1);
                    Row(Player.Sitting ? T("Stand","Встать") : T("Sit nearby","Сесть рядом"),2,()=>{
                        if (Player.ToggleSeat()) Close(); else Go(Phone,T("Stand with your back to a free seat","Встань спиной к свободному месту"));
                    },-1);
                    Row(T("Sky","Погода"),2,()=>Go(Weather),1);
                    Row(T("Settings","Настройки"),3,()=>Go(Options),-1);
                    Row(T("Quick tap","На скорость"),3,()=>{score=0; NextTarget();},1);
                    Row(Player.Racing ? T("Stop route","Остановить маршрут") : T("Route to yard","Маршрут во двор"),5,()=>{
                        if (Player.ToggleRoute()) Close(); else Go(Phone,T("Stand on clear floor","Встань на свободный участок пола"));
                    });
                    if (Player.Tools != null) Row(T("Create object","Создать предмет"),4,()=>{offset=0; Go(Catalog);});
                    break;
                case Options:
                    Option(T("Speed ","Скорость ")+ComfortSettings.MoveSpeed.ToString("F1"),0,-1,ComfortSettings.CycleSpeed);
                    Option(ComfortSettings.SmoothTurn ? T("Smooth turn","Плавный поворот") : T("Turn ","Поворот ")+ComfortSettings.SnapDegrees,0,1,ComfortSettings.CycleTurn);
                    Option(T("Sound ","Звук ")+ComfortSettings.EffectsLabel,1,-1,ComfortSettings.CycleEffects);
                    Option(T("Ambience ","Фон ")+ComfortSettings.AmbienceLabel,1,1,ComfortSettings.CycleAmbience);
                    Option(T("Vignette ","Виньетка ")+(ComfortSettings.VignetteEnabled ? "+" : "-"),2,-1,ComfortSettings.ToggleVignette);
                    Option(Lite ? T("Economy","Экономия") : T("Quality","Качество"),2,1,()=>{ Lite=!Lite; Apply(); });
                    Option(Ru ? "Русский" : "English",3,-1,()=>{ Ru=!Ru; Apply(); });
                    Option(T("Outfit ","Одежда ")+(Style+1),3,1,()=>{Style=(Style+1)%3; Apply(); Player?.ApplyStyle();});
                    if (InSession && !Player.Sitting) Option(T("Set eye height","Настроить рост"),4,0,Player.Calibrate);
                    Row(backText,5,()=>Go(InSession ? Phone : 0));
                    break;
                case Catalog:
                    var tools = Player.Tools;
                    int count = tools.Count(false);
                    for (int j=0;j<6 && offset+j<count;j++)
                    {
                        int index=offset+j;
                        Row(tools.NameAt(false,index),j/2,()=>{
                            string result=tools.Spawn(false,index);
                            if (result.StartsWith("Spawned",StringComparison.Ordinal)) Close();
                            else Go(Catalog,T(result,"Проверь место впереди и лимит предметов"));
                        }, j%2==0 ? -1 : 1);
                    }
                    if (offset>0) Row("<",3,()=>{offset-=6; Go(Catalog);},-1);
                    if (offset+6<count) Row(">",3,()=>{offset+=6; Go(Catalog);},1);
                    Row(T("Clear created","Убрать созданные")+"  "+tools.SpawnedCount+"/24",4,()=>{tools.ClearSpawned();Go(Catalog);});
                    Row(backText,5,()=>Go(Phone));
                    break;
                case Weather:
                    Row(T("Night","Ночь"),0,()=>{HouseWeather.Day=false;Go(Weather);},0,!HouseWeather.Day);
                    Row(T("Day","День"),1,()=>{HouseWeather.Day=true;Go(Weather);},0,HouseWeather.Day);
                    for (int j=0;j<3;j++)
                    {
                        int mode=j;
                        Row(j==0 ? T("Clear","Ясно") : j==1 ? T("Rain","Дождь") : T("Storm","Гроза"),
                            j+2,()=>{HouseWeather.Mode=mode;Go(Weather);},0,HouseWeather.Mode==j);
                    }
                    Row(backText,5,()=>Go(Phone));
                    break;
                case Games:
                    for (int j=0;j<8;j++)
                    {
                        int i=j;
                        Row(i==target ? "[ + ]" : "-",i/2,()=>Tap(i),i%2==0 ? -1 : 1,i==target);
                    }
                    Row(backText,5,()=>Go(Phone));
                    break;
            }
            Label(status!="" ? status : InSession ? T("Y / Tab   Close","Y / Tab   Закрыть") : T("Right trigger   Select    /    Y   Phone","Правый триггер   Выбор    /    Y   Телефон"),
                new Vector3(0,-0.472f,-0.032f),1.17f,0.033f,Color.white);
        }

        private void NextTarget()
        {
            target=(target+UnityEngine.Random.Range(1,8))%8;
            deadline=Time.unscaledTime+Mathf.Max(0.85f,3-score*0.12f);
            Go(Games,T("Score ","Счёт ")+score);
        }
        private void Tap(int i)
        {
            if (i!=target || Time.unscaledTime>deadline) { Go(Phone,T("Score ","Счёт ")+score); return; }
            score++; NextTarget();
        }
        private void StartMode(bool free)
        {
            if (Player != null) Player.BeginSession(free); else Close();
        }
        private void LoadGame()
        {
            if (!SandboxSnapshot.Load()) Go(page,T("Could not load","Не удалось загрузить"));
        }
        private string SaveGame()
        {
            string message = SandboxSnapshot.Save(life,Player.Tools);
            return message=="Sandbox saved" ? T("Saved","Сохранено") : T(message,"Мир ещё загружается или запись недоступна");
        }
    }
}
