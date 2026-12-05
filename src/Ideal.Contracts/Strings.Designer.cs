using System.Resources;

namespace Ideal.Contracts;

public static class Strings
{
    private static readonly ResourceManager _rm =
        new ResourceManager("Ideal.Contracts.Strings", typeof(Strings).Assembly);

    public static string Nom_de_cat_gorie_vide_0 => _rm.GetString("Nom_de_cat_gorie_vide_0") ?? "Nom_de_cat_gorie_vide_0";
    public static string Dossier_parent_supprim_1 => _rm.GetString("Dossier_parent_supprim_1") ?? "Dossier_parent_supprim_1";
    public static string Cl__machine_illisible_2 => _rm.GetString("Cl__machine_illisible_2") ?? "Cl__machine_illisible_2";
    public static string La_cl__de_donn_es_doit_faire_32_octets_3 => _rm.GetString("La_cl__de_donn_es_doit_faire_32_octets_3") ?? "La_cl__de_donn_es_doit_faire_32_octets_3";
    public static string Emplacement_de_cl__trop_volumineux_4 => _rm.GetString("Emplacement_de_cl__trop_volumineux_4") ?? "Emplacement_de_cl__trop_volumineux_4";
    public static string Coffre_de_cl_s_vide_5 => _rm.GetString("Coffre_de_cl_s_vide_5") ?? "Coffre_de_cl_s_vide_5";
    public static string En_t_te_de_coffre_invalide_6 => _rm.GetString("En_t_te_de_coffre_invalide_6") ?? "En_t_te_de_coffre_invalide_6";
    public static string Conflit_d_tect____la_version_du_serveur_7 => _rm.GetString("Conflit_d_tect____la_version_du_serveur_7") ?? "Conflit_d_tect____la_version_du_serveur_7";
    public static string Op_ration_refus_e_8 => _rm.GetString("Op_ration_refus_e_8") ?? "Op_ration_refus_e_8";
    public static string Op_ration_d_j__appliqu_e_9 => _rm.GetString("Op_ration_d_j__appliqu_e_9") ?? "Op_ration_d_j__appliqu_e_9";
    public static string r_ussie_et_v_rifi_e_10 => _rm.GetString("r_ussie_et_v_rifi_e_10") ?? "r_ussie_et_v_rifi_e_10";
    public static string crite_mais_non_v_rifi_e_11 => _rm.GetString("crite_mais_non_v_rifi_e_11") ?? "crite_mais_non_v_rifi_e_11";
    public static string chec_12 => _rm.GetString("chec_12") ?? "chec_12";
    public static string Sauvegarde__chou_e_13 => _rm.GetString("Sauvegarde__chou_e_13") ?? "Sauvegarde__chou_e_13";
    public static string IDEAL_est_d_j__configur_14 => _rm.GetString("IDEAL_est_d_j__configur_14") ?? "IDEAL_est_d_j__configur_14";
    public static string Un_appairage_est_d_j__en_cours_15 => _rm.GetString("Un_appairage_est_d_j__en_cours_15") ?? "Un_appairage_est_d_j__en_cours_15";
    public static string L_appairage_a_expir___Recommencez_16 => _rm.GetString("L_appairage_a_expir___Recommencez_16") ?? "L_appairage_a_expir___Recommencez_16";
    public static string Trop_de_tentatives___l_appairage_a__t__a_17 => _rm.GetString("Trop_de_tentatives___l_appairage_a__t__a_17") ?? "Trop_de_tentatives___l_appairage_a__t__a_17";
    public static string Cha_ne_d_authentification_courte__SAS__i_18 => _rm.GetString("Cha_ne_d_authentification_courte__SAS__i_18") ?? "Cha_ne_d_authentification_courte__SAS__i_18";
    public static string Appairage_termin_19 => _rm.GetString("Appairage_termin_19") ?? "Appairage_termin_19";
    public static string chec_de_l__mission_du_certificat_d_appa_20 => _rm.GetString("chec_de_l__mission_du_certificat_d_appa_20") ?? "chec_de_l__mission_du_certificat_d_appa_20";
    public static string Impossible_d__mettre_le_certificat_d_app_21 => _rm.GetString("Impossible_d__mettre_le_certificat_d_app_21") ?? "Impossible_d__mettre_le_certificat_d_app_21";
    public static string IDEAL_Server_a__chou__au_d_marrage_22 => _rm.GetString("IDEAL_Server_a__chou__au_d_marrage_22") ?? "IDEAL_Server_a__chou__au_d_marrage_22";
    public static string Protection_machine_indisponible___la_con_23 => _rm.GetString("Protection_machine_indisponible___la_con_23") ?? "Protection_machine_indisponible___la_con_23";
    public static string ERREUR__IDEAL_est_d_j__configur__sur_ce_24 => _rm.GetString("ERREUR__IDEAL_est_d_j__configur__sur_ce_24") ?? "ERREUR__IDEAL_est_d_j__configur__sur_ce_24";
    public static string Certificat_de_sonde_g_n_r___IDEAL_SYNC_P_25 => _rm.GetString("Certificat_de_sonde_g_n_r___IDEAL_SYNC_P_25") ?? "Certificat_de_sonde_g_n_r___IDEAL_SYNC_P_25";
    public static string non_v_rifi_e_26 => _rm.GetString("non_v_rifi_e_26") ?? "non_v_rifi_e_26";
    public static string IDEAL_n_est_pas_configur____le_service_d_27 => _rm.GetString("IDEAL_n_est_pas_configur____le_service_d_27") ?? "IDEAL_n_est_pas_configur____le_service_d_27";
    public static string Aucune_protection_machine_disponible_pou_28 => _rm.GetString("Aucune_protection_machine_disponible_pou_28") ?? "Aucune_protection_machine_disponible_pou_28";
    public static string La_cl__de_donn_es_ne_peut_pas__tre_d_ver_29 => _rm.GetString("La_cl__de_donn_es_ne_peut_pas__tre_d_ver_29") ?? "La_cl__de_donn_es_ne_peut_pas__tre_d_ver_29";
    public static string Autorit__de_certification_absente___r_g_30 => _rm.GetString("Autorit__de_certification_absente___r_g_30") ?? "Autorit__de_certification_absente___r_g_30";
    public static string IDEAL_est_d_j__configur__sur_ce_poste_31 => _rm.GetString("IDEAL_est_d_j__configur__sur_ce_poste_31") ?? "IDEAL_est_d_j__configur__sur_ce_poste_31";
    public static string Une_configuration_est_d_j__en_cours_32 => _rm.GetString("Une_configuration_est_d_j__en_cours_32") ?? "Une_configuration_est_d_j__en_cours_32";
    public static string La_protection_machine__DPAPI__est_indisp_33 => _rm.GetString("La_protection_machine__DPAPI__est_indisp_33") ?? "La_protection_machine__DPAPI__est_indisp_33";
    public static string La_cl__h_rit_e__dek_bin__est_corrompue_34 => _rm.GetString("La_cl__h_rit_e__dek_bin__est_corrompue_34") ?? "La_cl__h_rit_e__dek_bin__est_corrompue_34";
    public static string chec_de_la_pr_paration_de_la_configurat_35 => _rm.GetString("chec_de_la_pr_paration_de_la_configurat_35") ?? "chec_de_la_pr_paration_de_la_configurat_35";
    public static string Impossible_de_prot_ger_la_cl__de_donn_es_36 => _rm.GetString("Impossible_de_prot_ger_la_cl__de_donn_es_36") ?? "Impossible_de_prot_ger_la_cl__de_donn_es_36";
    public static string La_configuration_a_expir___Recommencez_37 => _rm.GetString("La_configuration_a_expir___Recommencez_37") ?? "La_configuration_a_expir___Recommencez_37";
    public static string Trop_de_tentatives___la_configuration_a_38 => _rm.GetString("Trop_de_tentatives___la_configuration_a_38") ?? "Trop_de_tentatives___la_configuration_a_38";
    public static string Jeton_IPC_introuvable___le_serveur_n_est_39 => _rm.GetString("Jeton_IPC_introuvable___le_serveur_n_est_39") ?? "Jeton_IPC_introuvable___le_serveur_n_est_39";
    public static string Authentification_IPC_refus_e_40 => _rm.GetString("Authentification_IPC_refus_e_40") ?? "Authentification_IPC_refus_e_40";
    public static string IPC_non_connect_41 => _rm.GetString("IPC_non_connect_41") ?? "IPC_non_connect_41";
    public static string Le_serveur_a_ferm__la_connexion_42 => _rm.GetString("Le_serveur_a_ferm__la_connexion_42") ?? "Le_serveur_a_ferm__la_connexion_42";
    public static string Serveur_arr_t_43 => _rm.GetString("Serveur_arr_t_43") ?? "Serveur_arr_t_43";
    public static string Aucune_r_ponse_du_service_IDEAL_44 => _rm.GetString("Aucune_r_ponse_du_service_IDEAL_44") ?? "Aucune_r_ponse_du_service_IDEAL_44";
    public static string v_rifi_e_45 => _rm.GetString("v_rifi_e_45") ?? "v_rifi_e_45";
    public static string Cr_ation_de_la_cl__en_cours_46 => _rm.GetString("Cr_ation_de_la_cl__en_cours_46") ?? "Cr_ation_de_la_cl__en_cours_46";
    public static string La_configuration_a__chou_47 => _rm.GetString("La_configuration_a__chou_47") ?? "La_configuration_a__chou_47";
    public static string Le_service_IDEAL_n_a_pas_r_pondu_48 => _rm.GetString("Le_service_IDEAL_n_a_pas_r_pondu_48") ?? "Le_service_IDEAL_n_a_pas_r_pondu_48";
    public static string Code_copi___Collez_le_dans_votre_gestion_49 => _rm.GetString("Code_copi___Collez_le_dans_votre_gestion_49") ?? "Code_copi___Collez_le_dans_votre_gestion_49";
    public static string Cochez_la_case_pour_confirmer_que_vous_a_50 => _rm.GetString("Cochez_la_case_pour_confirmer_que_vous_a_50") ?? "Cochez_la_case_pour_confirmer_que_vous_a_50";
    public static string La_biblioth_que_est_cr__e_et_le_serveur_51 => _rm.GetString("La_biblioth_que_est_cr__e_et_le_serveur_51") ?? "La_biblioth_que_est_cr__e_et_le_serveur_51";
    public static string Configuration_termin_e_52 => _rm.GetString("Configuration_termin_e_52") ?? "Configuration_termin_e_52";
    public static string tat_du_serveur_53 => _rm.GetString("tat_du_serveur_53") ?? "tat_du_serveur_53";
    public static string IDEAL___serveur_arr_t_54 => _rm.GetString("IDEAL___serveur_arr_t_54") ?? "IDEAL___serveur_arr_t_54";
    public static string Le_service_IDEAL_ne_r_pond_pas__Ouvrez_I_55 => _rm.GetString("Le_service_IDEAL_ne_r_pond_pas__Ouvrez_I_55") ?? "Le_service_IDEAL_ne_r_pond_pas__Ouvrez_I_55";
    public static string Le_service_IDEAL_ne_r_pond_pas_56 => _rm.GetString("Le_service_IDEAL_ne_r_pond_pas_56") ?? "Le_service_IDEAL_ne_r_pond_pas_56";
}
