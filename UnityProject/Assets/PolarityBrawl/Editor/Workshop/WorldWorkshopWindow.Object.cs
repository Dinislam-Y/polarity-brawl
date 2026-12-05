using System;
using PolarityBrawl.Authoring;
using PolarityBrawl.Runtime;
using UnityEditor;
using UnityEngine;

namespace PolarityBrawl.Workshop.Editor
{
    public sealed partial class WorldWorkshopWindow
    {
        void DrawObject()
        {
            if(target==null){EditorGUILayout.HelpBox("Выберите предмет на карте или разместите prefab из каталога.",MessageType.Info);return;}
            if(EditorUtility.IsPersistent(target))
            {
                EditorGUILayout.HelpBox("Исходный prefab защищён. Создайте рабочий экземпляр, испытайте, затем выберите цель сохранения.",MessageType.Info);
                if(WorkshopUIProbe.Button("Создать рабочий экземпляр"))Execute(()=>{
                    var view=SceneView.lastActiveSceneView;
                    WorkshopWorld.Place(target,view!=null?view.pivot:Vector3.zero,Quaternion.identity,target.transform.localScale);
                });return;
            }
            var source=PrefabUtility.GetCorrespondingObjectFromSource(target);
            EditorGUILayout.LabelField("Исходный prefab",EditorStyles.boldLabel);
            EditorGUILayout.SelectableLabel(source!=null?AssetDatabase.GetAssetPath(source):"Авторский объект сцены",EditorStyles.wordWrappedLabel,GUILayout.Height(34));
            if(target.GetComponent<WorkshopObjectAuthoring>()==null && WorkshopUIProbe.Button("Подготовить авторский профиль"))Execute(()=>WorkshopObjects.Author(target));
            if(target.GetComponent<RuntimeCollectibleBody>()==null)
            {
                EditorGUILayout.HelpBox("Нет игрового RuntimeCollectibleBody: предмет пока является оформлением. Поглощение не проверяется.",MessageType.Warning);
                if(WorkshopUIProbe.Button("Подготовить как поглощаемый предмет"))Execute(()=>WorkshopInstall.Collectible(target));
            }
            DrawGroupTransform();
            DrawTransform();
            EditorGUILayout.Space();EditorGUILayout.LabelField("ФИЗИКА",EditorStyles.boldLabel);
            var rb=target.GetComponent<Rigidbody>();var profile=target.GetComponent<WorkshopObjectAuthoring>();
            if(rb!=null)
            {
                EditorGUI.BeginChangeCheck();float mass=EditorGUILayout.FloatField("Масса Rigidbody, кг",rb.mass);WorkshopUIProbe.Mark("mass",GUILayoutUtility.GetLastRect());
                if(EditorGUI.EndChangeCheck())Execute(()=>WorkshopObjects.SetMass(target,mass));
                if(profile!=null && profile.hasBalanceOverride)
                {
                    EditorGUILayout.LabelField("Награда",(profile.valueHalfUnits*.5).ToString("G6")+"  (до округления "+(profile.rawValueHalfUnits*.5).ToString("G6")+")");
                    EditorGUILayout.LabelField("Базовая масса / награда",profile.referenceMass.ToString("G6")+" / "+(profile.referenceValueHalfUnits*.5).ToString("G6"));
                }
                if(advanced)
                {
                    EditorGUI.BeginChangeCheck();float ld=EditorGUILayout.FloatField("Линейное демпфирование",rb.linearDamping);
                    float ad=EditorGUILayout.FloatField("Угловое демпфирование",rb.angularDamping);
                    bool gravity=EditorGUILayout.Toggle("Авторская гравитация",target.TryGetComponent<RuntimeCollectibleBody>(out var physicsOwner)?physicsOwner.WorkshopAuthoredGravity:rb.useGravity);
                    bool kinematic=EditorGUILayout.Toggle("Авторская кинематика",physicsOwner!=null?physicsOwner.WorkshopAuthoredKinematic:rb.isKinematic);
                    var constraints=(RigidbodyConstraints)EditorGUILayout.EnumFlagsField("Авторские ограничения",physicsOwner!=null?physicsOwner.WorkshopAuthoredConstraints:rb.constraints);
                    if(EditorGUI.EndChangeCheck())Execute(()=>{
                        WorkshopObjects.RequireEditable(target);
                        if(!float.IsFinite(ld)||ld<0||!float.IsFinite(ad)||ad<0)throw new ArgumentException("Демпфирование должно быть конечным и неотрицательным.");
                        WorkshopJournal.Edit("Параметры физики",rb,()=>{rb.linearDamping=ld;rb.angularDamping=ad;rb.useGravity=gravity;rb.isKinematic=kinematic;rb.constraints=constraints;});
                        WorkshopObjects.Invalidate(target,true);
                    });
                    EditorGUILayout.HelpBox("В Play ограничения могут назначаться мотором и стадией поглощения. Гравитация и дополнительная сила поглощения — разные механизмы.",MessageType.None);
                }
            }
            var body=target.GetComponent<RuntimeCollectibleBody>();
            if(body!=null)
            {
                EditorGUI.BeginChangeCheck();var mobility=(GroundedMobility)EditorGUILayout.EnumPopup("Подвижность на земле",body.Mobility);
                if(EditorGUI.EndChangeCheck())Execute(()=>{WorkshopObjects.RequireEditable(target);WorkshopJournal.Edit("Подвижность",body,()=>body.ConfigureGroundedMobility(mobility));});
                EditorGUILayout.LabelField("Состояние",body.State.ToString()+(EditorApplication.isPlaying?" · runtime":" · до запуска"));
            }
            DrawOwnership();DrawColliders();DrawDiagnostics();DrawExtraDiagnosticOptions();
        }
        void DrawTransform()
        {
            EditorGUILayout.LabelField("ПОЛОЖЕНИЕ И РАЗМЕР",EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();var p=EditorGUILayout.Vector3Field(localAxes?"Локальная позиция, м":"Положение, м",localAxes?target.transform.localPosition:target.transform.position);WorkshopUIProbe.Mark("position",GUILayoutUtility.GetLastRect());
            var r=EditorGUILayout.Vector3Field(localAxes?"Локальный поворот, °":"Поворот, °",localAxes?target.transform.localEulerAngles:target.transform.eulerAngles);WorkshopUIProbe.Mark("rotation",GUILayoutUtility.GetLastRect());
            if(EditorGUI.EndChangeCheck())Execute(()=>{
                WorkshopObjects.RequireEditable(target);
                if(!float.IsFinite(p.sqrMagnitude)||!float.IsFinite(r.sqrMagnitude))throw new ArgumentException("Невалидные координаты.");
                WorkshopJournal.Edit("Перемещение / поворот",target.transform,()=>{if(localAxes)target.transform.SetLocalPositionAndRotation(p,Quaternion.Euler(r));else target.transform.SetPositionAndRotation(p,Quaternion.Euler(r));});
                WorkshopObjects.Invalidate(target);
            });
            var old=target.transform.localScale;EditorGUI.BeginChangeCheck();Vector3 scale;
            if(advanced)scale=EditorGUILayout.Vector3Field("Масштаб X/Y/Z",old);
            else {float value=EditorGUILayout.FloatField("Общий масштаб",old.x);WorkshopUIProbe.Mark("proportional-scale",GUILayoutUtility.GetLastRect());scale=Mathf.Abs(old.x)>1e-6f?old*(value/old.x):Vector3.one*value;}
            if(EditorGUI.EndChangeCheck())Execute(()=>WorkshopObjects.SetScale(target,scale));
            var bounds=WorkshopGeometry.WorldBounds(target);EditorGUILayout.LabelField("Видимые габариты, м",bounds.size.ToString("F3"));
        }
        void DrawColliders()
        {
            EditorGUILayout.Space();EditorGUILayout.LabelField("ОБОЛОЧКИ",EditorStyles.boldLabel);
            foreach(var collider in target.GetComponentsInChildren<Collider>(true))
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(collider.GetType().Name+" · "+collider.gameObject.name,EditorStyles.boldLabel);
                if(collider is MeshCollider)EditorGUILayout.HelpBox("Для MeshCollider показаны мировые габариты; это не точная выпуклая оболочка PhysX. Примитивы показываются по их физическим размерам.",MessageType.None);
                if(collider is BoxCollider||collider is SphereCollider||collider is CapsuleCollider)
                    if(WorkshopUIProbe.Button(editingCollider==collider?"Завершить правку оболочки мышью":"Править оболочку мышью"))
                    {editingCollider=editingCollider==collider?null:collider;SetTool(WorkshopTool.Select);SceneView.RepaintAll();}
                EditorGUI.BeginChangeCheck();bool enabled=EditorGUILayout.Toggle("Включён",collider.enabled);
                bool trigger=advanced?EditorGUILayout.Toggle("Триггер",collider.isTrigger):collider.isTrigger;
                Vector3 centre=Vector3.zero,size=Vector3.one;float radius=0,height=0;int direction=1;
                if(collider is BoxCollider b){centre=EditorGUILayout.Vector3Field("Центр",b.center);size=EditorGUILayout.Vector3Field("Размер",b.size);WorkshopUIProbe.Mark("collider-size",GUILayoutUtility.GetLastRect());}
                else if(collider is SphereCollider s){centre=EditorGUILayout.Vector3Field("Центр",s.center);radius=EditorGUILayout.FloatField("Радиус",s.radius);}
                else if(collider is CapsuleCollider c){centre=EditorGUILayout.Vector3Field("Центр",c.center);radius=EditorGUILayout.FloatField("Радиус",c.radius);height=EditorGUILayout.FloatField("Высота",c.height);direction=EditorGUILayout.Popup("Ось",c.direction,new[]{"X","Y","Z"});}
                if(EditorGUI.EndChangeCheck())Execute(()=>{
                    WorkshopObjects.RequireEditable(target);WorkshopScaleMath.RequirePositive(size,"size");
                    if(!float.IsFinite(centre.sqrMagnitude)||collider is not BoxCollider&&collider is not MeshCollider&&(!float.IsFinite(radius)||radius<=0)||collider is CapsuleCollider&&(!float.IsFinite(height)||height<radius*2))throw new ArgumentException("Невалидные размеры оболочки.");
                    WorkshopJournal.Edit("Форма коллайдера",collider,()=>{
                        collider.enabled=enabled;collider.isTrigger=trigger;
                        if(collider is BoxCollider box){box.center=centre;box.size=size;}
                        if(collider is SphereCollider sphere){sphere.center=centre;sphere.radius=radius;}
                        if(collider is CapsuleCollider capsule){capsule.center=centre;capsule.radius=radius;capsule.height=height;capsule.direction=direction;}
                    });
                    var a=WorkshopObjects.Author(target);WorkshopJournal.Edit("Защита ручного профиля",a,()=>{a.manualColliders=true;a.revision++;});WorkshopObjects.Invalidate(target);
                });
                if(advanced)
                {
                    var mat=collider.sharedMaterial;float friction=mat!=null?mat.dynamicFriction:.6f,bounce=mat!=null?mat.bounciness:0;
                    EditorGUI.BeginChangeCheck();friction=EditorGUILayout.Slider("Трение",friction,0,1);bounce=EditorGUILayout.Slider("Упругость",bounce,0,1);
                    if(EditorGUI.EndChangeCheck())Execute(()=>{
                        WorkshopObjects.RequireEditable(target);var clone=mat!=null?UnityEngine.Object.Instantiate(mat):new PhysicsMaterial("Workshop Physics");
                        clone.dynamicFriction=friction;clone.staticFriction=friction;clone.bounciness=bounce;
                        WorkshopJournal.Edit("Свой материал физики",collider,()=>collider.sharedMaterial=clone);
                    });
                }
                if(!EditorApplication.isPlaying && WorkshopUIProbe.Button("Удалить эту оболочку"))
                {Execute(()=>WorkshopObjects.RemoveCollider(target,collider));break;}
            }
            using(new EditorGUILayout.HorizontalScope())
            {
                if(WorkshopUIProbe.Button("+ Ящик"))Execute(()=>WorkshopObjects.AddCollider(target,0));
                if(WorkshopUIProbe.Button("+ Сфера"))Execute(()=>WorkshopObjects.AddCollider(target,1));
                if(WorkshopUIProbe.Button("+ Капсула"))Execute(()=>WorkshopObjects.AddCollider(target,2));
                if(WorkshopUIProbe.Button("Предложить подгонку"))Execute(()=>colliderProposal=WorkshopObjects.ProposeCollider(target));
            }
            if(colliderProposal.HasValue)
            {
                var proposal=colliderProposal.Value;
                EditorGUILayout.HelpBox("Предложение по геометрии меша, не по прозрачности текстуры. Это не успешное испытание. Существующие физические оболочки будут заменены одним BoxCollider.",MessageType.Warning);
                proposal.center=EditorGUILayout.Vector3Field("Предложенный центр",proposal.center);proposal.size=EditorGUILayout.Vector3Field("Предложенный размер",proposal.size);colliderProposal=proposal;
                using(new EditorGUILayout.HorizontalScope())
                {
                    if(WorkshopUIProbe.Button("Применить предложение"))Execute(()=>{WorkshopObjects.ApplyColliderProposal(target,proposal);colliderProposal=null;});
                    if(WorkshopUIProbe.Button("Отменить предложение"))colliderProposal=null;
                }
            }
        }
        void DrawDiagnostics()
        {
            EditorGUILayout.Space();EditorGUILayout.LabelField("ДИАГНОСТИКА — ОТДЕЛЬНЫЕ СЛОИ",EditorStyles.boldLabel);
            using(new EditorGUILayout.HorizontalScope())
            {
                visualLayer=WorkshopUIProbe.Toggle(visualLayer,"Габариты");colliderLayer=WorkshopUIProbe.Toggle(colliderLayer,"Коллайдеры");
                captureLayer=WorkshopUIProbe.Toggle(captureLayer,"Capture");supportLayer=WorkshopUIProbe.Toggle(supportLayer,"Опора");skeletonLayer=WorkshopUIProbe.Toggle(skeletonLayer,"Кости");
            }
            if(!observation.HasValue){EditorGUILayout.HelpBox("Для причин поглощения нужен запущенный игровой тик. Рамки в Edit Mode не являются тестом.",MessageType.Info);return;}
            var d=observation.Value;
            EditorGUILayout.LabelField("Наблюдение",d.Stage+" · fixedTime="+d.FixedTime.ToString("F3"));
            if(Time.fixedTime-d.FixedTime>.1f)EditorGUILayout.HelpBox("Снимок устарел: объект не проверялся в последних тиках.",MessageType.Warning);
            EditorGUILayout.LabelField("Диаметр отверстия",(d.Radius*2).ToString("F3")+" м");
            if(d.Stage=="Broadphase")EditorGUILayout.LabelField("Проверка",d.Overlap?"Рядом с отверстием":"Вне предварительной области поиска");
            else if(!d.Eligible)EditorGUILayout.HelpBox("Реальная геометрия не проходит допуск по размеру. Уменьшение только коллайдера это не исправит.",MessageType.Warning);
            else if(d.Stage=="Surface")
            {
                EditorGUILayout.LabelField("Полностью внутри",d.FullyInside?"Да":"Нет");
                EditorGUILayout.LabelField("Сечение внутри",d.SectionInside?"Да":"Нет");
                EditorGUILayout.LabelField("Центр поддерживается",d.CentreSupported?"Да":"Нет");
                EditorGUILayout.LabelField("Точки опоры",d.Supports.Length.ToString());
                if(!d.FullyInside&&!d.SectionInside)EditorGUILayout.HelpBox("Сечение выходит за отверстие; проверьте отмеченные точки и опору.",MessageType.Info);
            }
        }
    }
}
